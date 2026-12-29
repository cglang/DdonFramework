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

    /// <summary>状态内容版本号，单调递增</summary>
    public long Version { get; init; }

    /// <summary>状态对象的最新完整快照</summary>
    public object? Data { get; init; }
}

/// <summary>
/// 状态快照响应：__state.get 的返回值，包含版本号与当前快照。
/// </summary>
public sealed class BridgeStateSnapshot
{
    /// <summary>状态内容版本号，单调递增</summary>
    public long Version { get; init; }

    /// <summary>状态对象的最新完整快照</summary>
    public object? Data { get; init; }
}

/// <summary>
/// 自动状态同步管理器：订阅状态对象的变更通知，通过单 worker 合并后按版本顺序推送快照。
/// </summary>
public sealed class BridgeStateManager : IDisposable
{
    /// <summary>内部状态同步通道使用的事件名</summary>
    public const string StatePatchEvent = "__state.patch";

    private readonly IUiBridge _bridge;
    private readonly IServiceProvider _serviceProvider;
    private readonly object _gate = new();
    private readonly Dictionary<string, StateEntry> _states = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _dirtyGate = new();
    private readonly HashSet<string> _dirty = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _wakeup = new(0, 1);
    private readonly CancellationTokenSource _cts = new();
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private int _initialized;
    private int _disposed;

    /// <summary>
    /// 创建状态同步管理器。
    /// </summary>
    public BridgeStateManager(IUiBridge bridge, IServiceProvider serviceProvider)
    {
        _bridge = bridge;
        _serviceProvider = serviceProvider;
    }

    /// <summary>
    /// 按名称获取状态对象的最新快照与版本号；未注册时返回 null。
    /// </summary>
    public BridgeStateSnapshot? GetSnapshot(string name)
    {
        EnsureInitialized();

        lock (_gate)
        {
            if (!_states.TryGetValue(name, out var entry))
                return null;

            var json = entry.State.Read(() => JsonSerializer.Serialize((object)entry.State, JsonOptions));
            using var document = JsonDocument.Parse(json);
            return new BridgeStateSnapshot
            {
                Version = entry.Version,
                Data = document.RootElement.Clone()
            };
        }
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
                var state = (BridgeState)_serviceProvider.GetRequiredService(registration.StateType);

                string initialJson;
                try
                {
                    initialJson = state.Read(() => JsonSerializer.Serialize((object)state, JsonOptions));
                }
                catch (Exception)
                {
                    initialJson = string.Empty;
                }

                _states[registration.Name] = new StateEntry(state, initialJson);
                state.Changed += () => MarkDirty(registration.Name);
            }

            Volatile.Write(ref _initialized, 1);
            _ = Task.Run(WorkerLoopAsync);
        }
    }

    /// <summary>
    /// 标记状态已变化并唤醒唯一 worker，由 worker 合并并顺序推送。
    /// </summary>
    private void MarkDirty(string name)
    {
        if (Volatile.Read(ref _disposed) == 1)
            return;

        lock (_dirtyGate)
            _dirty.Add(name);

        try
        {
            _wakeup.Release();
        }
        catch (SemaphoreFullException)
        {
            // 已有待处理的唤醒信号
        }
        catch (ObjectDisposedException)
        {
        }
    }

    /// <summary>
    /// 唯一的后台推送循环：按顺序处理变化状态，保证同一状态的新快照不会乱序。
    /// </summary>
    private async Task WorkerLoopAsync()
    {
        while (true)
        {
            try
            {
                await _wakeup.WaitAsync(_cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            string[] names;
            lock (_dirtyGate)
            {
                if (_dirty.Count == 0)
                    continue;

                names = _dirty.ToArray();
                _dirty.Clear();
            }

            foreach (var name in names)
            {
                try
                {
                    await PublishSnapshotAsync(name).ConfigureAwait(false);
                }
                catch
                {
                    // 单个状态序列化或推送失败不影响其它状态，下次变更会重试
                }
            }
        }
    }

    /// <summary>
    /// 在状态锁内序列化快照；内容变化时递增版本号并推送给前端。
    /// </summary>
    private async Task PublishSnapshotAsync(string name)
    {
        BridgeStatePatch? patch = null;

        lock (_gate)
        {
            if (!_states.TryGetValue(name, out var entry))
                return;

            var json = entry.State.Read(() => JsonSerializer.Serialize((object)entry.State, JsonOptions));
            if (string.Equals(json, entry.LastJson, StringComparison.Ordinal))
                return;

            entry.LastJson = json;
            entry.Version++;

            using var document = JsonDocument.Parse(json);
            patch = new BridgeStatePatch
            {
                Name = name,
                Version = entry.Version,
                Data = document.RootElement.Clone()
            };
        }

        await _bridge.PublishAsync(StatePatchEvent, patch).ConfigureAwait(false);
    }

    /// <summary>
    /// 释放后台推送循环。
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
            return;

        _cts.Cancel();
        try
        {
            _wakeup.Release();
        }
        catch
        {
        }
    }

    /// <summary>
    /// 单个状态对象的同步元数据。
    /// </summary>
    private sealed class StateEntry
    {
        /// <summary>创建状态同步元数据。</summary>
        public StateEntry(BridgeState state, string lastJson)
        {
            State = state;
            LastJson = lastJson;
        }

        /// <summary>状态对象实例</summary>
        public BridgeState State { get; }

        /// <summary>当前版本号（初始基线版本为 1）</summary>
        public long Version { get; set; } = 1;

        /// <summary>上一次已序列化/已推送的 JSON 快照</summary>
        public string LastJson { get; set; }
    }
}
