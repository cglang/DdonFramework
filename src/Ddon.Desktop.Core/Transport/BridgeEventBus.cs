using Microsoft.Extensions.Logging;

namespace Ddon.Desktop.Core.Transport;

/// <summary>
/// 全局事件订阅总线：WebView 与浏览器通道共用同一份订阅表，保证前端事件只分发一次。
/// </summary>
public sealed class BridgeEventBus
{
    private readonly BridgeEventSubscriptions _subscriptions = new();

    /// <summary>
    /// 创建事件总线并接入事件处理器异常日志。
    /// </summary>
    public BridgeEventBus(ILogger<BridgeEventBus>? logger = null)
    {
        _subscriptions.HandlerError = (name, ex) =>
            logger?.LogError(ex, "事件处理器执行失败: {EventName}", name);
    }

    /// <summary>订阅前端事件。</summary>
    public void On<T>(string eventName, Action<T> handler) => _subscriptions.Add(eventName, handler);

    /// <summary>移除指定事件名下的全部订阅。</summary>
    public void Off(string eventName) => _subscriptions.Remove(eventName);

    /// <summary>获取指定事件名下的订阅者数量。</summary>
    public int SubscriberCount(string eventName) => _subscriptions.Count(eventName);

    /// <summary>触发指定事件的订阅处理器。</summary>
    public void Emit(string eventName, object? data = null) => _subscriptions.Invoke(eventName, data);

    /// <summary>触发指定事件的订阅处理器（异步形式）。</summary>
    public Task EmitAsync(string eventName, object? data = null)
    {
        _subscriptions.Invoke(eventName, data);
        return Task.CompletedTask;
    }
}
