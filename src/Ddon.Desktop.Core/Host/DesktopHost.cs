using Ddon.Desktop.Core.Transport;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Ddon.Desktop.Core.Host;

public class DesktopHost
{
    private WebApplication? _app;
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);

    public async Task<WebApplication> StartAsync(string[] args, Action<DesktopHostBuilder> configure)
    {
        var builder = new DesktopHostBuilder();
        configure(builder);

        var webBuilder = WebApplication.CreateBuilder(args);

        webBuilder.WebHost.UseUrls(builder.Urls);
        webBuilder.Logging.ClearProviders();
        foreach (var la in builder.LoggingActions)
            la(webBuilder.Logging);

        webBuilder.Services.AddDesktop();
        foreach (var sa in builder.ServiceActions)
            sa(webBuilder.Services);

        webBuilder.Services.AddCors(o =>
        {
            o.AddDefaultPolicy(p => p.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader());
        });
        webBuilder.Services.AddControllers()
            .AddApplicationPart(typeof(BridgeController).Assembly)
            .AddJsonOptions(o => o.JsonSerializerOptions.PropertyNameCaseInsensitive = true);

        var app = webBuilder.Build();

        // 部分 .NET 版本下 WebHost.UseUrls 不会同步到 WebApplication.Urls，
        // 这里显式写入，避免回退到默认的 http://localhost:5000
        app.Urls.Clear();
        foreach (var url in builder.Urls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            app.Urls.Add(url);

        app.UseCors();
        app.UseWebSockets();
        app.Use(async (context, next) =>
        {
            if (context.Request.Path.Value?.Equals("/api/bridge/ws", StringComparison.OrdinalIgnoreCase) == true)
            {
                var browserTransport = context.RequestServices.GetRequiredService<BrowserTransport>();
                await browserTransport.HandleWebSocketAsync(context);
                return;
            }

            await next();
        });
        foreach (var aa in builder.ApplicationActions)
            aa(app);
        app.UseFileServer();
        app.MapControllers();
        
        await app.StartAsync();
        _app = app;

        foreach (var ia in builder.InitActions)
            await ia(app.Services);

        return app;
    }

    /// <summary>
    /// 停止并释放当前宿主；多次调用安全且会等待前一次停止完成。
    /// </summary>
    public async Task StopAsync()
    {
        await _lifecycleGate.WaitAsync().ConfigureAwait(false);
        try
        {
            var app = _app;
            _app = null;
            if (app is null)
                return;

            try
            {
                await app.StopAsync().ConfigureAwait(false);
            }
            finally
            {
                await app.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }
}
