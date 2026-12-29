using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using Ddon.Desktop.Core.Protocol;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Ddon.Desktop.Core.Transport;

/// <summary>
/// 浏览器模式传输：HTTP 负责 invoke 与事件发布，WebSocket 负责后端向前端推送事件。
/// </summary>
public class BrowserTransport : ITransport
{
    private readonly BridgeEventBus _eventBus;
    private readonly ConcurrentDictionary<Guid, WebSocketConnection> _connections = new();

    /// <summary>创建浏览器传输。</summary>
    public BrowserTransport(BridgeEventBus eventBus)
    {
        _eventBus = eventBus;
    }

    /// <summary>
    /// 处理浏览器建立的 WebSocket 连接，保持接收循环直到客户端断开。
    /// </summary>
    public async Task HandleWebSocketAsync(HttpContext context)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        var id = Guid.NewGuid();
        _connections[id] = new WebSocketConnection(socket);

        // 宿主停止时主动结束接收循环，避免 Kestrel 等待长连接直到 ShutdownTimeout
        var stopping = context.RequestServices.GetService<IHostApplicationLifetime>()?.ApplicationStopping
                       ?? CancellationToken.None;
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, stopping);

        try
        {
            var buffer = new byte[1024];
            while (socket.State == WebSocketState.Open && !linkedCts.IsCancellationRequested)
            {
                var result = await socket.ReceiveAsync(buffer, linkedCts.Token);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "closed", CancellationToken.None);
                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (WebSocketException)
        {
        }
        finally
        {
            _connections.TryRemove(id, out _);
            if (socket.State == WebSocketState.Open)
            {
                try
                {
                    await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "closed", CancellationToken.None);
                }
                catch
                {
                }
            }
        }
    }

    /// <summary>
    /// 把事件广播给所有已连接的浏览器客户端。
    /// </summary>
    public async Task PublishAsync(string eventName, object? data = null)
    {
        if (_connections.IsEmpty)
            return;

        var message = BridgeMessageProtocol.SerializeEnvelope(
            "event",
            new BridgeEvent { Name = eventName, Data = data });
        var bytes = Encoding.UTF8.GetBytes(message);

        foreach (var pair in _connections)
        {
            var connection = pair.Value;
            await connection.SendLock.WaitAsync();
            try
            {
                if (connection.Socket.State != WebSocketState.Open)
                {
                    _connections.TryRemove(pair.Key, out _);
                    continue;
                }

                await connection.Socket.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None);
            }
            catch
            {
                _connections.TryRemove(pair.Key, out _);
            }
            finally
            {
                connection.SendLock.Release();
            }
        }
    }

    /// <summary>触发本地订阅的原生端事件处理器。</summary>
    public Task EmitAsync(string eventName, object? data = null) => _eventBus.EmitAsync(eventName, data);

    /// <summary>订阅指定事件名。</summary>
    public void On<T>(string eventName, Action<T> handler) => _eventBus.On(eventName, handler);

    /// <summary>移除指定事件名的全部订阅。</summary>
    public void Off(string eventName) => _eventBus.Off(eventName);

    /// <summary>获取指定事件名的订阅者数量。</summary>
    public int SubscriberCount(string eventName) => _eventBus.SubscriberCount(eventName);

    /// <summary>浏览器模式无需注入脚本。</summary>
    public Task InjectBridgeAsync() => Task.CompletedTask;

    /// <summary>浏览器模式通过 HTTP/WebSocket 通信，不处理统一消息入口。</summary>
    public Task HandleMessage(string message) => Task.CompletedTask;

    /// <summary>单个浏览器 WebSocket 连接及其发送锁。</summary>
    private sealed class WebSocketConnection
    {
        /// <summary>创建连接包装。</summary>
        public WebSocketConnection(WebSocket socket)
        {
            Socket = socket;
        }

        /// <summary>底层 WebSocket。</summary>
        public WebSocket Socket { get; }

        /// <summary>避免同一连接并发发送消息的互斥锁。</summary>
        public SemaphoreSlim SendLock { get; } = new(1, 1);
    }
}
