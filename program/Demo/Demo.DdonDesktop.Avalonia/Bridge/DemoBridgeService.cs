using System.Diagnostics;
using Ddon.Desktop.Core.Annotations;
using Ddon.Desktop.Core.Bridge;
using Ddon.Desktop.Core.Transport;
using Demo.DdonDesktop.Avalonia.Events;
using Demo.DdonDesktop.Avalonia.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Demo.DdonDesktop.Avalonia.Bridge;

/// <summary>
/// invoke / 事件推送 能力的演示服务：前端通过 <c>ui.invoke('demo.xxx')</c> 调用。
/// </summary>
[BridgeService(Name = "demo")]
public sealed class DemoBridgeService
{
    private static readonly DateTime StartedAt = DateTime.Now;

    private readonly IUiBridge _bridge;
    private readonly ITransport _transport;
    private readonly IBridgeDispatcher _dispatcher;
    private readonly IConfiguration _configuration;
    private readonly ClientEventBridgeService _clientEvents;
    private readonly ILogger<DemoBridgeService> _logger;

    private readonly object _tickerGate = new();
    private Timer? _ticker;
    private int _intervalMs = 1000;
    private long _sequence;
    private DateTime? _tickerStartedAt;
    private int _publishing;

    public DemoBridgeService(
        IUiBridge bridge,
        ITransport transport,
        IBridgeDispatcher dispatcher,
        IConfiguration configuration,
        ClientEventBridgeService clientEvents,
        ILogger<DemoBridgeService> logger)
    {
        _bridge = bridge;
        _transport = transport;
        _dispatcher = dispatcher;
        _configuration = configuration;
        _clientEvents = clientEvents;
        _logger = logger;
    }

    // ------------------------------------------------------------------
    // 1. invoke 基础能力：同步返回 / 异步返回 / 无返回值 / 多参数 / 复杂对象
    // ------------------------------------------------------------------

    /// <summary>同步方法：立即返回字符串。</summary>
    [BridgeMethod]
    public string Echo(string text) => $"echo: {text}";

    /// <summary>同步方法 + 多参数（payload 需要是 { a, b } 形式的 JSON 对象）。</summary>
    [BridgeMethod]
    public int Add(int a, int b) => a + b;

    /// <summary>同步方法返回 DateTime（前端拿到 ISO 字符串）。</summary>
    [BridgeMethod]
    public DateTime GetServerTime() => DateTime.Now;

    /// <summary>异步方法：Task&lt;T&gt; 的返回值会被自动 await。</summary>
    [BridgeMethod]
    public async Task<DateTime> GetServerTimeAsync()
    {
        await Task.Delay(50);
        return DateTime.Now;
    }

    /// <summary>异步方法 + 多参数 + 延迟（演示长耗时调用，前端可观察耗时）。</summary>
    [BridgeMethod]
    public async Task<string> DelayEcho(string text, int delayMs)
    {
        await Task.Delay(Math.Clamp(delayMs, 0, 10_000));
        return $"{text}（延迟 {delayMs}ms 返回）";
    }

    /// <summary>复杂对象入参 + 复杂对象返回值。</summary>
    [BridgeMethod]
    public CalcResult Calc(CalcRequest request)
    {
        var value = request.Op?.ToLowerInvariant() switch
        {
            "add" => request.Left + request.Right,
            "subtract" => request.Left - request.Right,
            "multiply" => request.Left * request.Right,
            "divide" => request.Right == 0
                ? throw new DivideByZeroException("除数不能为 0")
                : request.Left / request.Right,
            _ => throw new InvalidOperationException($"不支持的操作：{request.Op}")
        };

        return new CalcResult
        {
            Value = value,
            Expression = $"{request.Left} {request.Op} {request.Right} = {value}",
            ComputedAt = DateTime.Now
        };
    }

    /// <summary>无返回值方法（void）：前端 resolve 为 null。</summary>
    [BridgeMethod]
    public void Noop(string? note = null)
    {
        _logger.LogInformation("demo.noop 被调用，note={Note}", note);
    }

    /// <summary>异常会以 error 回传给前端 Promise 的 reject。</summary>
    [BridgeMethod]
    public Task ThrowError(string message) => throw new InvalidOperationException($"服务端主动抛出的异常：{message}");

    // ------------------------------------------------------------------
    // 2. 宿主信息（结构化返回值）
    // ------------------------------------------------------------------

    [BridgeMethod]
    public HostInfo GetHostInfo()
    {
        var process = Process.GetCurrentProcess();
        var uptime = DateTime.Now - StartedAt;
        var services = _dispatcher.Describe();

        return new HostInfo
        {
            AppName = _configuration["Window:Title"] ?? "Ddon Desktop Bridge Demo",
            Version = typeof(DemoBridgeService).Assembly.GetName().Version?.ToString() ?? "-",
            Environment = _configuration["Demo:Environment"] ?? "-",
            MachineName = System.Environment.MachineName,
            UserName = System.Environment.UserName,
            OsDescription = System.Runtime.InteropServices.RuntimeInformation.OSDescription,
            ProcessArchitecture = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(),
            Is64BitProcess = System.Environment.Is64BitProcess,
            FrameworkDescription = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
            ClrVersion = System.Environment.Version.ToString(),
            ProcessId = System.Environment.ProcessId,
            ProcessorCount = System.Environment.ProcessorCount,
            WorkingSetMb = Math.Round(process.WorkingSet64 / 1024d / 1024d, 1),
            BaseDirectory = AppContext.BaseDirectory,
            CurrentDirectory = System.Environment.CurrentDirectory,
            BackendUrl = _configuration["Demo:BackendUrl"] ?? string.Empty,
            FrontendUrl = _configuration["Demo:FrontendUrl"] ?? string.Empty,
            StartedAt = StartedAt,
            UptimeSeconds = Math.Round(uptime.TotalSeconds, 1),
            BridgeServiceCount = services.Count,
            BridgeMethodCount = services.Sum(service => service.Methods.Count)
        };
    }

    // ------------------------------------------------------------------
    // 3. 原生端 → 前端 事件推送
    // ------------------------------------------------------------------

    /// <summary>发布一条自定义通知事件（前端订阅 demo.notice 即可收到）。</summary>
    [BridgeMethod]
    public Task PublishNotice(string level, string title, string message)
    {
        return _bridge.PublishAsync(new DemoNoticeEvent
        {
            Level = string.IsNullOrWhiteSpace(level) ? "info" : level,
            Title = title,
            Message = message,
            Time = DateTime.Now
        });
    }

    /// <summary>启动定时推送（demo.tick 事件）。</summary>
    [BridgeMethod]
    public async Task<TickerStatus> StartTicker(TickerOptions? options)
    {
        var interval = Math.Clamp(options?.IntervalMs ?? 1000, 100, 60_000);

        lock (_tickerGate)
        {
            _ticker?.Dispose();
            _intervalMs = interval;
            _sequence = 0;
            _tickerStartedAt = DateTime.Now;
            _ticker = new Timer(OnTick, null, interval, interval);
        }

        await _bridge.PublishAsync(new DemoNoticeEvent
        {
            Level = "success",
            Title = "推送已启动",
            Message = $"每 {interval}ms 推送一次 {UiBridge.EventName<DemoTickEvent>()}",
            Time = DateTime.Now
        });

        return GetTickerStatus();
    }

    /// <summary>停止定时推送。</summary>
    [BridgeMethod]
    public async Task<TickerStatus> StopTicker()
    {
        lock (_tickerGate)
        {
            _ticker?.Dispose();
            _ticker = null;
        }

        await _bridge.PublishAsync(new DemoNoticeEvent
        {
            Level = "warning",
            Title = "推送已停止",
            Message = $"已推送 {_sequence} 条 demoTick 事件",
            Time = DateTime.Now
        });

        return GetTickerStatus();
    }

    /// <summary>查询推送状态（含当前前端订阅者数量）。</summary>
    [BridgeMethod]
    public TickerStatus GetTickerStatus()
    {
        lock (_tickerGate)
        {
            return new TickerStatus
            {
                Running = _ticker is not null,
                IntervalMs = _intervalMs,
                Sequence = _sequence,
                SubscriberCount = _transport.SubscriberCount(UiBridge.EventName<DemoTickEvent>()),
                StartedAt = _tickerStartedAt,
                EventName = UiBridge.EventName<DemoTickEvent>()
            };
        }
    }

    private void OnTick(object? state)
    {
        // 上一次推送还没结束就跳过，避免事件堆积
        if (Interlocked.Exchange(ref _publishing, 1) == 1)
            return;

        _ = PublishTickAsync();
    }

    private async Task PublishTickAsync()
    {
        try
        {
            var sequence = Interlocked.Increment(ref _sequence);
            DateTime startedAt;
            lock (_tickerGate)
                startedAt = _tickerStartedAt ?? DateTime.Now;

            await _bridge.PublishAsync(new DemoTickEvent
            {
                Sequence = sequence,
                Time = DateTime.Now,
                IntervalMs = Volatile.Read(ref _intervalMs),
                UptimeSeconds = Math.Round((DateTime.Now - startedAt).TotalSeconds, 1)
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "推送 demoTick 事件失败");
        }
        finally
        {
            Interlocked.Exchange(ref _publishing, 0);
        }
    }

    // ------------------------------------------------------------------
    // 4. 前端 → 原生端 事件（由 ClientEventBridgeService 订阅后缓存）
    // ------------------------------------------------------------------

    [BridgeMethod]
    public IReadOnlyList<ClientMessageRecord> GetClientMessages() => _clientEvents.Snapshot();

    [BridgeMethod]
    public int ClearClientMessages() => _clientEvents.Clear();
}
