using Ddon.Desktop.Core.Annotations;

namespace Demo.DdonDesktop.Avalonia.Events;

/// <summary>
/// 原生端 → 前端 的定时推送事件。
/// [BridgeEvent(Name = "...")] 决定前端 <c>ui.on(name)</c> 使用的事件名，
/// 不写 Name 时使用类型名（DemoTickEvent）。
/// </summary>
[BridgeEvent(Name = "demo.tick")]
public sealed class DemoTickEvent
{
    public long Sequence { get; set; }

    public DateTime Time { get; set; }

    public int IntervalMs { get; set; }

    public double UptimeSeconds { get; set; }
}

/// <summary>原生端 → 前端 的即时通知事件（启动/停止推送、异常提示等）。</summary>
[BridgeEvent(Name = "demo.notice")]
public sealed class DemoNoticeEvent
{
    public string Level { get; set; } = "info";

    public string Title { get; set; } = string.Empty;

    public string Message { get; set; } = string.Empty;

    public DateTime Time { get; set; }
}

/// <summary>前端 → 原生端 的事件负载（ui.publish('client.message', ...)）。</summary>
public sealed class ClientMessage
{
    public string Text { get; set; } = string.Empty;

    public string Sender { get; set; } = "匿名";

    public DateTime? Time { get; set; }
}

/// <summary>原生端收到前端事件后，回推给前端的事件（演示事件双向闭环）。</summary>
[BridgeEvent(Name = "demo.clientEcho")]
public sealed class ClientEchoEvent
{
    public string Text { get; set; } = string.Empty;

    public string Sender { get; set; } = string.Empty;

    public DateTime ReceivedAt { get; set; }

    public int Total { get; set; }
}
