using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Ddon.Desktop.Core.Host;

public class DesktopHost
{
    private WebApplication? _app;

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

    public async Task StopAsync()
    {
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }
}
