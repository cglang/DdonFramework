using System.Reflection;
using Ddon.Desktop.Core.Annotations;
using Ddon.Desktop.Core.Platform;
using Ddon.Desktop.Core.Transport;

namespace Ddon.Desktop.Core.Bridge;

/// <summary>
/// 前端桥接门面：向所有已注册传输广播事件，并通过共享事件总线处理后端订阅。
/// </summary>
public class UiBridge : IUiBridge
{
    private readonly IReadOnlyList<ITransport> _transports;
    private readonly BridgeEventBus _eventBus;
    private readonly Dictionary<string, IPlatformService> _platformServices = new();

    /// <summary>
    /// 创建桥接门面；事件会依次发送到全部已注册传输（WebView / 浏览器）。
    /// </summary>
    public UiBridge(IEnumerable<ITransport> transports, BridgeEventBus eventBus)
    {
        _transports = transports.ToList();
        _eventBus = eventBus;
    }

    /// <summary>按事件模型推送事件。</summary>
    public Task PublishAsync<T>(T eventData) where T : class
        => PublishAsync(EventName<T>(), eventData);

    /// <summary>按显式事件名推送到全部前端传输。</summary>
    public async Task PublishAsync(string eventName, object? data = null)
    {
        foreach (var transport in _transports)
            await transport.PublishAsync(eventName, data);
    }

    /// <summary>订阅前端发布的事件。</summary>
    public void On<T>(string eventName, Action<T> handler) => _eventBus.On(eventName, handler);

    /// <summary>移除指定事件名的全部订阅。</summary>
    public void Off(string eventName) => _eventBus.Off(eventName);

    /// <summary>
    /// 事件名解析：优先使用 <see cref="BridgeEventAttribute.Name"/>，否则使用类型名。
    /// 前端 <c>ui.on(name)</c> 与后端 <c>PublishAsync</c> 因此可以一一对应。
    /// </summary>
    public static string EventName<T>() where T : class
        => typeof(T).GetCustomAttribute<BridgeEventAttribute>()?.Name is { Length: > 0 } name
            ? name
            : typeof(T).Name;

    /// <summary>登记平台服务。</summary>
    public void RegisterPlatformService<T>(string key, T service) where T : class, IPlatformService
    {
        _platformServices[key] = service;
    }

    /// <summary>按名称获取平台服务。</summary>
    public T? GetPlatformService<T>(string key) where T : class, IPlatformService
    {
        return _platformServices.TryGetValue(key, out var service) ? service as T : null;
    }
}
