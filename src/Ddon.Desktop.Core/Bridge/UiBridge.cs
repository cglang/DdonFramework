using System.Reflection;
using Ddon.Desktop.Core.Annotations;
using Ddon.Desktop.Core.Platform;
using Ddon.Desktop.Core.Transport;

namespace Ddon.Desktop.Core.Bridge;

public class UiBridge : IUiBridge
{
    private readonly ITransport _transport;
    private readonly BrowserTransport _browserTransport;
    private readonly Dictionary<string, IPlatformService> _platformServices = new();

    /// <summary>
    /// 创建桥接门面；同时负责把事件同步给浏览器 WebSocket 客户端。
    /// </summary>
    public UiBridge(ITransport transport, BrowserTransport browserTransport)
    {
        _transport = transport;
        _browserTransport = browserTransport;
    }

    /// <summary>按事件模型推送事件。</summary>
    public Task PublishAsync<T>(T eventData) where T : class
        => PublishAsync(EventName<T>(), eventData);

    /// <summary>按显式事件名推送事件到当前传输及浏览器客户端。</summary>
    public async Task PublishAsync(string eventName, object? data = null)
    {
        await _transport.PublishAsync(eventName, data);
        if (!ReferenceEquals(_transport, _browserTransport))
            await _browserTransport.PublishAsync(eventName, data);
    }

    public void On<T>(string eventName, Action<T> handler) => _transport.On(eventName, handler);

    public void Off(string eventName) => _transport.Off(eventName);

    /// <summary>
    /// 事件名解析：优先使用 <see cref="BridgeEventAttribute.Name"/>，否则使用类型名。
    /// 前端 <c>ui.on(name)</c> 与后端 <c>PublishAsync</c> 因此可以一一对应。
    /// </summary>
    public static string EventName<T>() where T : class
        => typeof(T).GetCustomAttribute<BridgeEventAttribute>()?.Name is { Length: > 0 } name
            ? name
            : typeof(T).Name;

    public void RegisterPlatformService<T>(string key, T service) where T : class, IPlatformService
    {
        _platformServices[key] = service;
    }

    public T? GetPlatformService<T>(string key) where T : class, IPlatformService
    {
        return _platformServices.TryGetValue(key, out var service) ? service as T : null;
    }
}
