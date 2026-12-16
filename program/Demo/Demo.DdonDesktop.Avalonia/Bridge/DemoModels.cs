namespace Demo.DdonDesktop.Avalonia.Bridge;

/// <summary>invoke 示例：多参数 / 复杂对象入参。</summary>
public sealed class CalcRequest
{
    public double Left { get; set; }

    public double Right { get; set; }

    /// <summary>add | subtract | multiply | divide</summary>
    public string Op { get; set; } = "add";
}

/// <summary>invoke 示例：复杂对象返回值。</summary>
public sealed class CalcResult
{
    public double Value { get; set; }

    public string Expression { get; set; } = string.Empty;

    public DateTime ComputedAt { get; set; }
}

/// <summary>定时推送参数。</summary>
public sealed class TickerOptions
{
    public int IntervalMs { get; set; } = 1000;
}

/// <summary>定时推送状态。</summary>
public sealed class TickerStatus
{
    public bool Running { get; set; }

    public int IntervalMs { get; set; }

    public long Sequence { get; set; }

    public int SubscriberCount { get; set; }

    public DateTime? StartedAt { get; set; }

    public string EventName { get; set; } = "demo.tick";
}

/// <summary>宿主/运行环境信息（演示桥接返回结构化数据）。</summary>
public sealed class HostInfo
{
    public string AppName { get; set; } = string.Empty;

    public string Version { get; set; } = string.Empty;

    public string Environment { get; set; } = string.Empty;

    public string MachineName { get; set; } = string.Empty;

    public string UserName { get; set; } = string.Empty;

    public string OsDescription { get; set; } = string.Empty;

    public string ProcessArchitecture { get; set; } = string.Empty;

    public bool Is64BitProcess { get; set; }

    public string FrameworkDescription { get; set; } = string.Empty;

    public string ClrVersion { get; set; } = string.Empty;

    public int ProcessId { get; set; }

    public int ProcessorCount { get; set; }

    public double WorkingSetMb { get; set; }

    public string BaseDirectory { get; set; } = string.Empty;

    public string CurrentDirectory { get; set; } = string.Empty;

    public string BackendUrl { get; set; } = string.Empty;

    public string FrontendUrl { get; set; } = string.Empty;

    public DateTime StartedAt { get; set; }

    public double UptimeSeconds { get; set; }

    public int BridgeServiceCount { get; set; }

    public int BridgeMethodCount { get; set; }
}

/// <summary>原生端收到的前端事件记录。</summary>
public sealed class ClientMessageRecord
{
    public string Text { get; set; } = string.Empty;

    public string Sender { get; set; } = string.Empty;

    public DateTime ReceivedAt { get; set; }
}

/// <summary>服务端动态订阅的前端事件状态。</summary>
public sealed class ServerSubscriptionInfo
{
    public string EventName { get; set; } = string.Empty;

    public int Count { get; set; }

    public string? LastPayload { get; set; }

    public DateTime? LastTime { get; set; }
}

/// <summary>当前桥接传输层信息。</summary>
public sealed class TransportInfo
{
    /// <summary>WebView / Http</summary>
    public string Kind { get; set; } = string.Empty;

    public string Type { get; set; } = string.Empty;

    /// <summary>是否支持原生端主动推送事件（WebView 消息通道）。</summary>
    public bool SupportsPush { get; set; }

    /// <summary>本次调用方：WebView（原生消息） / Http（浏览器 /api/bridge）。</summary>
    public string Caller { get; set; } = string.Empty;

    public string[] SubscribedEvents { get; set; } = [];
}

/// <summary>平台能力清单（用于前端展示能力矩阵）。</summary>
public sealed class PlatformCapabilities
{
    public string Host { get; set; } = "Avalonia";

    public IReadOnlyList<PlatformCapability> Items { get; set; } = [];
}

public sealed class PlatformCapability
{
    public string Key { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public bool Supported { get; set; }

    /// <summary>生效范围：webview（仅桌面宿主） / both（桌面与浏览器均可）。</summary>
    public string Scope { get; set; } = "webview";

    /// <summary>前端调用入口。</summary>
    public string Endpoint { get; set; } = string.Empty;
}
