using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Ddon.Desktop.Core.Host;

public class DesktopHostBuilder
{
    public string Urls { get; set; } = "http://localhost:5000";

    internal List<Action<IServiceCollection>> ServiceActions { get; } = new();
    internal List<Action<ILoggingBuilder>> LoggingActions { get; } = new();
    internal List<Action<WebApplication>> ApplicationActions { get; } = new();
    internal List<Func<IServiceProvider, Task>> InitActions { get; } = new();

    public DesktopHostBuilder UseUrls(string urls)
    {
        Urls = urls;
        return this;
    }

    public DesktopHostBuilder ConfigureServices(Action<IServiceCollection> configure)
    {
        ServiceActions.Add(configure);
        return this;
    }

    /// <summary>在 WebApplicationBuilder 阶段配置日志（此时默认 Provider 已被清空）。</summary>
    public DesktopHostBuilder ConfigureLogging(Action<ILoggingBuilder> configure)
    {
        LoggingActions.Add(configure);
        return this;
    }

    /// <summary>
    /// 在 CORS 之后、UseFileServer / MapControllers 之前追加中间件（如异常处理、Swagger）。
    /// </summary>
    public DesktopHostBuilder ConfigureApplication(Action<WebApplication> configure)
    {
        ApplicationActions.Add(configure);
        return this;
    }

    public DesktopHostBuilder OnInitialized(Func<IServiceProvider, Task> action)
    {
        InitActions.Add(action);
        return this;
    }
}
