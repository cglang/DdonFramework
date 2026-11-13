namespace Ddon.Desktop.Core.Transport;

public interface ITransport
{
    Task InjectBridgeAsync();

    Task HandleMessage(string message);

    /// <summary>原生端 → 前端 推送事件。</summary>
    Task PublishAsync(string eventName, object? data = null);

    /// <summary>
    /// 本地触发事件处理器：用于「前端 → 原生端」的事件（WebView 消息或 /api/bridge/event）。
    /// </summary>
    Task EmitAsync(string eventName, object? data = null);

    void On<T>(string eventName, Action<T> handler);

    void Off(string eventName);

    /// <summary>当前事件名下的订阅者数量（用于前端展示订阅状态）。</summary>
    int SubscriberCount(string eventName);
}
