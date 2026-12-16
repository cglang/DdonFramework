using System.Net.Http.Json;
using Ddon.Desktop.Core.Protocol;

namespace Ddon.Desktop.Core.Transport;

/// <summary>
/// 浏览器模式传输：前端通过 HTTP 调用 <c>/api/bridge/*</c>。
/// 注意：浏览器模式下原生端 → 前端的实时推送需要前端自行轮询，
/// WebView 模式才具备原生消息通道。
/// </summary>
public class BrowserTransport : ITransport
{
    private readonly HttpClient _httpClient;
    private readonly BridgeEventSubscriptions _subscriptions = new();

    public BrowserTransport(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task PublishAsync(string eventName, object? data = null)
    {
        await _httpClient.PostAsJsonAsync("/api/bridge/event", new BridgeEvent
        {
            Name = eventName,
            Data = data
        });
    }

    public Task EmitAsync(string eventName, object? data = null)
    {
        _subscriptions.Invoke(eventName, data);
        return Task.CompletedTask;
    }

    public void On<T>(string eventName, Action<T> handler) => _subscriptions.Add(eventName, handler);

    public void Off(string eventName) => _subscriptions.Remove(eventName);

    public int SubscriberCount(string eventName) => _subscriptions.Count(eventName);

    public Task InjectBridgeAsync()
    {
        return Task.CompletedTask;
    }

    public Task HandleMessage(string message)
    {
        return Task.CompletedTask;
    }
}
