using System.Collections.Concurrent;
using System.Text.Json;
using Ddon.Desktop.Core.Annotations;
using Ddon.Desktop.Core.Bridge;
using Ddon.Desktop.Core.Transport;
using Demo.DdonDesktop.Avalonia.Bridge;
using Microsoft.AspNetCore.Http;

namespace Demo.DdonDesktop.Avalonia.Services;

/// <summary>
/// 演示 Bridge 的「运行时能力」：
/// 1. 自省：列出全部 [BridgeService] / [BridgeMethod]（前端据此生成调用面板）；
/// 2. 服务端二次调用：原生端内部再走一次 IBridgeDispatcher；
/// 3. 服务端动态订阅/退订前端事件，并查看订阅状态；
/// 4. 查看当前传输层种类（WebView 消息 / HTTP）。
/// </summary>
[BridgeService(Name = "bridge")]
public sealed class BridgeShowcaseService
{
    private readonly IBridgeDispatcher _dispatcher;
    private readonly IUiBridge _bridge;
    private readonly ITransport _transport;
    private readonly IHttpContextAccessor _httpContextAccessor;

    private readonly ConcurrentDictionary<string, ServerSubscription> _subscriptions =
        new(StringComparer.OrdinalIgnoreCase);

    public BridgeShowcaseService(
        IBridgeDispatcher dispatcher,
        IUiBridge bridge,
        ITransport transport,
        IHttpContextAccessor httpContextAccessor)
    {
        _dispatcher = dispatcher;
        _bridge = bridge;
        _transport = transport;
        _httpContextAccessor = httpContextAccessor;
    }

    /// <summary>自省：全部桥接服务与方法。</summary>
    [BridgeMethod]
    public IReadOnlyList<BridgeServiceDescriptor> Describe() => _dispatcher.Describe();

    /// <summary>原生端内部再次调用桥接方法（演示 dispatcher 可组合复用）。</summary>
    [BridgeMethod]
    public Task<object?> Invoke(string method, JsonElement? payload)
    {
        if (string.IsNullOrWhiteSpace(method))
            throw new ArgumentException("method 不能为空");

        return _dispatcher.DispatchAsync(method, payload);
    }

    /// <summary>原生端动态订阅前端事件（事件负载会以原始 JSON 保存）。</summary>
    [BridgeMethod]
    public void Subscribe(string eventName)
    {
        if (string.IsNullOrWhiteSpace(eventName))
            throw new ArgumentException("eventName 不能为空");

        _subscriptions.GetOrAdd(eventName, name =>
        {
            var subscription = new ServerSubscription(name);
            _bridge.On<JsonElement>(name, subscription.Record);
            return subscription;
        });
    }

    /// <summary>退订指定事件名下的全部原生端订阅。</summary>
    [BridgeMethod]
    public void Unsubscribe(string eventName)
    {
        if (string.IsNullOrWhiteSpace(eventName))
            return;

        _bridge.Off(eventName);
        _subscriptions.TryRemove(eventName, out _);
    }

    /// <summary>查看原生端订阅状态（次数 / 最后一次负载）。</summary>
    [BridgeMethod]
    public IReadOnlyList<ServerSubscriptionInfo> Subscriptions()
        => [.. _subscriptions.Values.Select(item => item.Snapshot()).OrderBy(item => item.EventName)];

    /// <summary>原生端内部触发一次事件（仅触发原生端订阅者，不推送到前端）。</summary>
    [BridgeMethod]
    public Task Emit(string eventName, JsonElement? payload) => _transport.EmitAsync(eventName, payload);

    /// <summary>当前传输层信息。</summary>
    [BridgeMethod]
    public TransportInfo GetTransportInfo() => new()
    {
        Kind = _transport is WebViewTransport ? "WebView" : "Http",
        Type = _transport.GetType().Name,
        SupportsPush = _transport is WebViewTransport,
        Caller = _httpContextAccessor.HttpContext is null ? "WebView" : "Http",
        SubscribedEvents = [.. _subscriptions.Keys.OrderBy(key => key)]
    };

    /// <summary>供服务内部使用的订阅记录。</summary>
    private sealed class ServerSubscription(string eventName)
    {
        private readonly object _gate = new();
        private int _count;
        private string? _lastPayload;
        private DateTime? _lastTime;

        public void Record(JsonElement payload)
        {
            lock (_gate)
            {
                _count++;
                _lastPayload = payload.ValueKind == JsonValueKind.Undefined
                    ? null
                    : Truncate(payload.GetRawText());
                _lastTime = DateTime.Now;
            }
        }

        public ServerSubscriptionInfo Snapshot()
        {
            lock (_gate)
            {
                return new ServerSubscriptionInfo
                {
                    EventName = eventName,
                    Count = _count,
                    LastPayload = _lastPayload,
                    LastTime = _lastTime
                };
            }
        }

        private static string Truncate(string value)
            => value.Length <= 512 ? value : value[..512] + "…";
    }
}
