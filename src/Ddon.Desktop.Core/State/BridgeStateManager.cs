using System.Text.Json;
using Ddon.Desktop.Core.Bridge;
using Microsoft.Extensions.DependencyInjection;

namespace Ddon.Desktop.Core.State;

/// <summary>
/// 状态注册信息：把 DI 中的某个类型注册为指定名称的自动同步状态。
/// </summary>
public sealed record BridgeStateRegistration(string Name, Type StateType);

/// <summary>
/// 状态快照变更消息：由框架内部发送给前端，业务代码无需关心。
/// </summary>
public sealed class BridgeStatePatch
{
    /// <summary>状态名称</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>状态对象的最新完整快照</summary>
    public object? Data { get; init; }
}

/// <summary>
/// 自动状态同步管理器：监听状态对象调用 <see cref="BridgeState.NotifyChanged"/>，
/// 收到通知后把状态对象的最新快照推送给前端。
/// </summary>
public sealed class BridgeStateManager
{
    /// <summary>内部状态同步通道使用的事件名</summary>
    public const string StatePatchEvent = "__state.patch";

    private readonly IUiBridge _bridge;
    private readonly IServiceProvider _serviceProvider;
    private readonly Dictionary<string, object> _states = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _lastSnapshots = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private int _initialized;

    /// <summary>
    /// 创建状态同步管理器。
    /// </summary>
    public BridgeStateManager(IUiBridge bridge, IServiceProvider serviceProvider)
    {
        _bridge = bridge;
        _serviceProvider = serviceProvider;
    }

    /// <summary>
    /// 按名称获取状态对象快照；未注册时返回 null。
    /// </summary>
    public object? GetSnapshot(string name)
    {
        EnsureInitialized();
        lock (_gate)
            return _states.TryGetValue(name, out var state) ? state : null;
    }

    /// <summary>
    /// 首次访问时解析 DI 中全部已登记的状态对象，并订阅状态更新通知。
    /// </summary>
    private void EnsureInitialized()
    {
        if (Volatile.Read(ref _initialized) == 1)
            return;

        lock (_gate)
        {
            if (_initialized == 1)
                return;

            foreach (var registration in _serviceProvider.GetServices<BridgeStateRegistration>())
            {
                var state = _serviceProvider.GetRequiredService(registration.StateType);
                _states[registration.Name] = state;

                if (state is BridgeState bridgeState)
                    bridgeState.Changed += () => MarkDirty(registration.Name);

                try
                {
                    _lastSnapshots[registration.Name] = JsonSerializer.Serialize(state, JsonOptions);
                }
                catch (Exception)
                {
                    _lastSnapshots[registration.Name] = string.Empty;
                }
            }

            Volatile.Write(ref _initialized, 1);
        }
    }

    /// <summary>
    /// 状态对象调用 NotifyChanged 后，异步推送最新快照。
    /// </summary>
    private void MarkDirty(string name)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await PublishSnapshotAsync(name).ConfigureAwait(false);
            }
            catch
            {
                // 页面未就绪或序列化失败时忽略，下次状态更新会再次触发
            }
        });
    }

    /// <summary>
    /// 序列化指定状态对象；内容与上次一致时跳过，否则推送给前端。
    /// </summary>
    private async Task PublishSnapshotAsync(string name)
    {
        object? state;
        lock (_gate)
        {
            if (!_states.TryGetValue(name, out state))
                return;
        }

        var json = JsonSerializer.Serialize(state, JsonOptions);

        lock (_gate)
        {
            if (_lastSnapshots.TryGetValue(name, out var last) && last == json)
                return;

            _lastSnapshots[name] = json;
        }

        using var document = JsonDocument.Parse(json);
        await _bridge.PublishAsync(StatePatchEvent, new BridgeStatePatch
        {
            Name = name,
            Data = document.RootElement.Clone()
        }).ConfigureAwait(false);
    }
}
