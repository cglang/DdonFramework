using System.Text.Json;
using Ddon.Desktop.Core.Bridge;
using Ddon.Desktop.Core.Protocol;

namespace Ddon.Desktop.Core.Transport;

/// <summary>
/// WebView 传输基类：统一消息协议解析、invoke/event 分发与事件广播，
/// 派生类只需实现底层消息发送与脚本执行。
/// </summary>
public abstract class WebViewTransportBase : ITransport
{
    private readonly BridgeInvoker _invoker;
    private readonly BridgeEventBus _eventBus;

    /// <summary>创建 WebView 传输基类。</summary>
    protected WebViewTransportBase(BridgeInvoker invoker, BridgeEventBus eventBus)
    {
        _invoker = invoker;
        _eventBus = eventBus;
    }

    /// <summary>把协议 JSON 文本发送给 WebView 页面。</summary>
    protected abstract Task SendRawAsync(string json);

    /// <summary>在 WebView 页面中执行脚本。</summary>
    protected abstract Task SendScriptAsync(string script);

    /// <summary>接收 WebView 消息并按桥接协议分发。</summary>
    public async Task HandleMessage(string messageJson)
    {
        WebViewMessage? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<WebViewMessage>(messageJson, BridgeMessageProtocol.JsonOptions);
        }
        catch (JsonException)
        {
            // 非桥接协议消息直接忽略
            return;
        }

        if (envelope is null || string.IsNullOrEmpty(envelope.Type))
            return;

        switch (envelope.Type)
        {
            case "invoke":
                await HandleInvokeAsync(envelope.Data);
                break;

            case "event":
                HandleEvent(envelope.Data);
                break;
        }
    }

    /// <summary>把后端事件推送给前端。</summary>
    public Task PublishAsync(string eventName, object? data = null)
        => SendEnvelopeAsync("event", new BridgeEvent { Name = eventName, Data = data });

    /// <summary>通知页面执行桥接初始化。</summary>
    public Task InjectBridgeAsync()
        => SendScriptAsync("window.injectBridge && window.injectBridge()");

    /// <summary>触发前端事件订阅处理器。</summary>
    public Task EmitAsync(string eventName, object? data = null) => _eventBus.EmitAsync(eventName, data);

    /// <summary>订阅前端事件。</summary>
    public void On<T>(string eventName, Action<T> handler) => _eventBus.On(eventName, handler);

    /// <summary>移除指定事件名下的全部订阅。</summary>
    public void Off(string eventName) => _eventBus.Off(eventName);

    /// <summary>获取指定事件名下的订阅者数量。</summary>
    public int SubscriberCount(string eventName) => _eventBus.SubscriberCount(eventName);

    /// <summary>处理前端 invoke 消息并回传响应。</summary>
    private async Task HandleInvokeAsync(JsonElement? data)
    {
        if (data is not { } element)
            return;

        BridgeRequest? request;
        try
        {
            request = JsonSerializer.Deserialize<BridgeRequest>(element, BridgeMessageProtocol.JsonOptions);
        }
        catch (JsonException)
        {
            return;
        }

        if (request is null)
            return;

        var response = await _invoker.InvokeAsync(request.Id, request.Method, request.Payload);
        await SendEnvelopeAsync("response", response);
    }

    /// <summary>处理前端发布的事件消息。</summary>
    private void HandleEvent(JsonElement? data)
    {
        if (data is not { } element)
            return;

        BridgeEvent? bridgeEvent;
        try
        {
            bridgeEvent = JsonSerializer.Deserialize<BridgeEvent>(element, BridgeMessageProtocol.JsonOptions);
        }
        catch (JsonException)
        {
            return;
        }

        if (bridgeEvent is null)
            return;

        _eventBus.Emit(bridgeEvent.Name, bridgeEvent.Data);
    }

    /// <summary>按统一信封格式发送消息。</summary>
    private Task SendEnvelopeAsync(string type, object data)
        => SendRawAsync(BridgeMessageProtocol.SerializeEnvelope(type, data));
}
