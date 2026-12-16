using System.Collections.Concurrent;
using Ddon.Desktop.Core.Annotations;
using Ddon.Desktop.Core.Bridge;
using Demo.DdonDesktop.Avalonia.Bridge;
using Demo.DdonDesktop.Avalonia.Events;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Demo.DdonDesktop.Avalonia.Services;

/// <summary>
/// 演示「前端 → 原生端」事件：
/// 前端 <c>ui.publish('client.message', { text, sender })</c>
/// → <see cref="IUiBridge"/> 注册的处理器
/// → 回推一条 <see cref="ClientEchoEvent"/> 给前端（形成事件闭环）。
/// </summary>
public sealed class ClientEventBridgeService : IHostedService
{
    /// <summary>前端发布事件时使用的事件名。</summary>
    public const string ClientMessageEvent = "client.message";

    private readonly IUiBridge _bridge;
    private readonly ILogger<ClientEventBridgeService> _logger;

    private readonly ConcurrentQueue<ClientMessageRecord> _messages = new();
    private const int MaxMessages = 100;

    public ClientEventBridgeService(IUiBridge bridge, ILogger<ClientEventBridgeService> logger)
    {
        _bridge = bridge;
        _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _bridge.On<ClientMessage>(ClientMessageEvent, OnClientMessage);
        _logger.LogInformation("已订阅前端事件 {EventName}", ClientMessageEvent);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _bridge.Off(ClientMessageEvent);
        return Task.CompletedTask;
    }

    private void OnClientMessage(ClientMessage message)
    {
        var record = new ClientMessageRecord
        {
            Text = message.Text,
            Sender = string.IsNullOrWhiteSpace(message.Sender) ? "匿名" : message.Sender,
            ReceivedAt = DateTime.Now
        };

        _messages.Enqueue(record);
        while (_messages.Count > MaxMessages && _messages.TryDequeue(out _))
        {
        }

        _logger.LogInformation("收到前端事件：{Sender} → {Text}", record.Sender, record.Text);

        // 处理器是同步签名，这里异步回推事件（不阻塞事件总线）
        _ = EchoAsync(record);
    }

    private async Task EchoAsync(ClientMessageRecord record)
    {
        try
        {
            await _bridge.PublishAsync(new ClientEchoEvent
            {
                Text = record.Text,
                Sender = record.Sender,
                ReceivedAt = record.ReceivedAt,
                Total = _messages.Count
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "回推 clientEcho 事件失败");
        }
    }

    public IReadOnlyList<ClientMessageRecord> Snapshot() => [.. _messages.Reverse()];

    public int Clear()
    {
        var count = 0;
        while (_messages.TryDequeue(out _))
            count++;
        return count;
    }
}
