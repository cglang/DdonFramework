using System.Text.Json;
using Ddon.Desktop.Core.Protocol;

namespace Ddon.Desktop.Core.Transport;

public class WebViewTransport : ITransport
{
    private readonly BridgeEventSubscriptions _subscriptions = new();

    public WebViewTransport()
    {
        _subscriptions.HandlerError = (name, ex) => HandlerError?.Invoke(name, ex);
    }

    public Func<string, object?, Task<object?>>? OnInvoke { get; set; }

    public dynamic? ChromeWebView { get; set; }

    /// <summary>用于把消息切回 UI 线程（WebView2 只能在创建它的 UI 线程上访问）</summary>
    public Action<Action>? Dispatcher { get; set; }

    /// <summary>事件处理器内部异常（不会中断其它订阅者）。</summary>
    public Action<string, Exception>? HandlerError { get; set; }

    public async Task PublishAsync(string eventName, object? data = null)
    {
        PostMessage("event", new BridgeEvent { Name = eventName, Data = data });
        await Task.CompletedTask;
    }

    public Task EmitAsync(string eventName, object? data = null)
    {
        _subscriptions.Invoke(eventName, data);
        return Task.CompletedTask;
    }

    public void On<T>(string eventName, Action<T> handler) => _subscriptions.Add(eventName, handler);

    public void Off(string eventName) => _subscriptions.Remove(eventName);

    public int SubscriberCount(string eventName) => _subscriptions.Count(eventName);

    public async Task HandleMessage(string messageJson)
    {
        // 消息一次性反序列化为具体的对象,避免反复用 JsonDocument 取数
        WebViewMessage? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<WebViewMessage>(messageJson, _jsonOptions);
        }
        catch (JsonException)
        {
            // 非桥接协议消息（例如 WebView2 自身的调试消息）直接忽略
            return;
        }

        if (envelope is null || string.IsNullOrEmpty(envelope.Type))
            return;

        switch (envelope.Type)
        {
            case "invoke" when OnInvoke is not null:
                await HandleIncomingInvoke(envelope.Data);
                break;

            case "event":
                await HandleIncomingEvent(envelope.Data);
                break;
        }
    }

    private async Task HandleIncomingInvoke(JsonElement? data)
    {
        if (data is not { } element) return;
        var request = JsonSerializer.Deserialize<BridgeRequest>(element, _jsonOptions);
        if (request is null) return;

        try
        {
            var result = await OnInvoke!(request.Method, request.Payload);
            PostMessage("response", new BridgeResponse
            {
                Id = request.Id,
                Success = true,
                Data = result
            });
        }
        catch (Exception ex)
        {
            PostMessage("response", new BridgeResponse
            {
                Id = request.Id,
                Success = false,
                Error = ex.Message
            });
        }
    }

    private Task HandleIncomingEvent(JsonElement? data)
    {
        if (data is not { } element) return Task.CompletedTask;
        var bridgeEvent = JsonSerializer.Deserialize<BridgeEvent>(element, _jsonOptions);
        if (bridgeEvent is null) return Task.CompletedTask;

        _subscriptions.Invoke(bridgeEvent.Name, bridgeEvent.Data);
        return Task.CompletedTask;
    }

    public Task InjectBridgeAsync()
    {
        // WebView2 通过原生消息通道通信，无需注入脚本
        return Task.CompletedTask;
    }

    private void PostMessage(string type, object data)
    {
        var message = JsonSerializer.Serialize(new { type, data }, _jsonOptions);

        void Send() => ChromeWebView?.PostWebMessageAsString(message);

        if (Dispatcher is null)
            Send();
        else
            Dispatcher(Send);
    }

    /// <summary>
    /// 统一使用 Web 默认命名策略（camelCase），与 HTTP 模式下的 ASP.NET Core
    /// 序列化结果保持一致，前端可以用同一套字段名处理两种模式。
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);
}
