using Ddon.Desktop.Core.Bridge;
using Ddon.Desktop.Core.Platform;
using Ddon.Desktop.Core.State;
using Ddon.Desktop.Core.Transport;
using Microsoft.Extensions.DependencyInjection;

namespace Ddon.Desktop.Core.Host;

public static class DesktopServiceCollectionExtensions
{
    public static IServiceCollection AddDesktop(this IServiceCollection services)
    {
        services.AddSingleton<BridgeEventBus>();
        services.AddSingleton<BridgeInvoker>();
        services.AddSingleton<BrowserTransport>();
        // 默认提供浏览器传输作为 ITransport；桌面宿主可继续追加自己的传输，所有传输都会收到事件广播
        services.AddSingleton<ITransport>(sp => sp.GetRequiredService<BrowserTransport>());
        services.AddSingleton<IUiBridge, UiBridge>();
        services.AddSingleton<IBridgeDispatcher, BridgeDispatcher>();
        services.AddSingleton<BridgeStateManager>();
        services.AddSingleton<BridgeStateService>();
        services.AddHttpClient();
        return services;
    }

    /// <summary>
    /// 登记一个自动同步状态：从 DI 解析 T 实例，状态对象调用 NotifyChanged 后把最新快照同步给前端。
    /// </summary>
    public static IServiceCollection AddBridgeState<T>(this IServiceCollection services, string name)
        where T : BridgeState
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("状态名称不能为空", nameof(name));

        services.AddSingleton<T>();
        services.AddSingleton(new BridgeStateRegistration(name, typeof(T)));
        return services;
    }

    public static IServiceCollection AddDesktopTransport<T>(this IServiceCollection services)
        where T : class, ITransport
    {
        services.AddSingleton<T>();
        services.AddSingleton<ITransport>(sp => sp.GetRequiredService<T>());
        return services;
    }

    public static IServiceCollection AddPlatformService<TInterface, TImplementation>(this IServiceCollection services)
        where TInterface : class, IPlatformService
        where TImplementation : class, TInterface
    {
        services.AddSingleton<TInterface, TImplementation>();
        return services;
    }
}
