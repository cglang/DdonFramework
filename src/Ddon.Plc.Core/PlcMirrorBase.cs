using System.Collections.Concurrent;
using System.ComponentModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Ddon.Plc.Core.Attributes;
using Ddon.Plc.Core.Configuration;
using Ddon.Plc.Core.Transport;

namespace Ddon.Plc.Core;

/// <summary>点位值变化来源。</summary>
public enum PlcChangeSource
{
    /// <summary>通过镜像属性 Set 本地修改。</summary>
    LocalSet = 0,

    /// <summary>通过 WriteAsync / WritePointAsync 写入 PLC 后引起的镜像更新。</summary>
    PlcWrite = 1,
}

/// <summary>点位访问类型。</summary>
public enum PlcPointAccessKind
{
    /// <summary>读取点位。</summary>
    Read = 0,

    /// <summary>本地镜像属性写入（不写 PLC）。</summary>
    LocalSet = 1,

    /// <summary>写入 PLC 点位。</summary>
    PlcWrite = 2,
}

/// <summary>点位访问日志事件参数。</summary>
public sealed class PlcPointAccessEventArgs : EventArgs
{
    public required string PropertyName { get; init; }
    public required string Address { get; init; }
    public required string ConfigKey { get; init; }
    public required PlcPointAccessKind Kind { get; init; }
    public object? Value { get; init; }
    public DateTime Timestamp { get; init; } = DateTime.Now;
}

/// <summary>点位变化事件参数。</summary>
public sealed class PlcPointChangedEventArgs : EventArgs
{
    /// <summary>发生变化的点位属性名。</summary>
    public required string PropertyName { get; init; }

    /// <summary>特性中标注的原始地址或配置名。</summary>
    public required string ConfigKey { get; init; }

    /// <summary>解析后的实际 PLC 地址。</summary>
    public required string Address { get; init; }

    /// <summary>变化前的值。</summary>
    public required object? OldValue { get; init; }

    /// <summary>变化后的值。</summary>
    public required object? NewValue { get; init; }

    /// <summary>变化来源。</summary>
    public required PlcChangeSource Source { get; init; }

    /// <summary>事件触发时间。</summary>
    public DateTime Timestamp { get; init; } = DateTime.Now;
}

/// <summary>点位值变化处理方法执行异常的事件参数。</summary>
public sealed class PlcPointChangeHandlerErrorEventArgs : EventArgs
{
    /// <summary>发生变化的点位属性名。</summary>
    public required string PropertyName { get; init; }

    /// <summary>绑定的处理方法名。</summary>
    public required string MethodName { get; init; }

    /// <summary>处理方法抛出的异常。</summary>
    public required Exception Exception { get; init; }
}

/// <summary>
/// 单台 PLC 的内存镜像基类。每个子类对应一台 PLC（或一个 PLC 点位模型），
/// 属性通过 <see cref="PlcPointAttribute"/> 标注地址与范围。
/// 模型内部保存两份数据：当前镜像（最新一次扫描到的 PLC 数据）与上一次扫描到的 PLC 数据，
/// 供上升沿/变化检测对比使用。
/// </summary>
public abstract class PlcMirrorBase : INotifyPropertyChanged, IDisposable, IAsyncDisposable
{
    /// <summary>扫描分段时允许合并的最大地址间隙（字节）。</summary>
    private const int MaxScanGap = 32;

    private readonly IPlcTransport _transport;
    private readonly object _sync = new();
    private readonly SemaphoreSlim _ioGate = new(1, 1);

    /// <summary>当前类型编译得到的点位描述映射（以属性名为键）。</summary>
    private Dictionary<string, PlcPointDescriptor> _points = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>合并后的扫描段列表，用于一次读取减少通信次数。</summary>
    private List<ScanSegment> _scanSegments = [];

    /// <summary>每个 PLC 区域对应的本地内存镜像缓冲区（当前镜像，最新一次扫描到的 PLC 数据）。</summary>
    private readonly Dictionary<string, byte[]> _buffers = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>每个 PLC 区域上一次扫描到的 PLC 数据，用于与当前镜像对比检测上升沿/变化。</summary>
    private readonly Dictionary<string, byte[]> _previousBuffers = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>自上次消费以来发生过变化的点位名集合，用于轮询频率与扫描频率不一致时锁存上升沿。</summary>
    private readonly HashSet<string> _changedPoints = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>扫描过程中捕获的点位变化处理通知队列。</summary>
    private readonly ConcurrentQueue<PlcChangeNotification> _changeNotifications = new();
    private readonly SemaphoreSlim _changeNotificationSignal = new(0, int.MaxValue);
    private readonly CancellationTokenSource _dispatchCts = new();
    private readonly Task _dispatchTask;

    /// <summary>地址配置版本号；扫描期间若配置变更则丢弃本次扫描结果。</summary>
    private int _addressVersion;

    /// <summary>下一次成功提交的扫描是否视为初始扫描：初始扫描默认静默，不锁存变化也不派发事件。</summary>
    private bool _initialScanPending = true;

    /// <summary>构造镜像实例。</summary>
    /// <param name="transport">底层 PLC 传输层。</param>
    /// <param name="addressConfigPath">可选的点位地址配置文件路径。</param>
    /// <param name="endian">多字节数值字节序，默认大端。</param>
    /// <param name="isSimulation">是否使用模拟 PLC（供界面/调试展示）。</param>
    protected PlcMirrorBase(
        IPlcTransport transport,
        string? addressConfigPath = null,
        PlcEndian endian = PlcEndian.BigEndian,
        bool isSimulation = false)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        Endian = endian;
        IsSimulation = isSimulation;

        if (!string.IsNullOrWhiteSpace(addressConfigPath))
        {
            AddressConfigPath = PlcAddressConfigLoader.ResolvePath(addressConfigPath);
            var config = PlcAddressConfigLoader.Load(AddressConfigPath, requireExists: true);
            CompileAndInitialize(config);
        }
        else
        {
            CompileAndInitialize(new Dictionary<string, string>());
        }

        _dispatchTask = Task.Run(DispatchLoopAsync);
    }

    /// <summary>
    /// 点位绑定的变化处理方法执行异常时触发；异常不会中断扫描与其他处理方法，
    /// 订阅方（如 DI 集成的日志）可记录处理错误。
    /// </summary>
    public event EventHandler<PlcPointChangeHandlerErrorEventArgs>? HandlerError;

    /// <summary>属性值发生变化时触发（供 WPF/绑定等使用）。</summary>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>所有点位值因属性赋值或 PLC 写入发生变化时触发；扫描加载 PLC 数据不会触发。</summary>
    public event EventHandler<PlcPointChangedEventArgs>? PointChanged;

    /// <summary>点位读取、本地镜像写入、PLC 点位写入时触发，用于外部审计/日志记录。</summary>
    public event Action<PlcPointAccessEventArgs>? PointAccessed;

    /// <summary>当前点位地址配置文件路径。</summary>
    public string? AddressConfigPath { get; private set; }

    /// <summary>统一字节序开关：大端 / 小端。</summary>
    public PlcEndian Endian { get; set; } = PlcEndian.BigEndian;

    /// <summary>当前是否已与 PLC 建立连接。</summary>
    public bool IsConnected => _transport.IsConnected;

    /// <summary>是否为模拟 PLC 传输层。</summary>
    public bool IsSimulation { get; }

    /// <summary>最后一次扫描完成时间。</summary>
    public DateTime? LastScanTime { get; private set; }

    /// <summary>扫描版本号，每完成一次扫描递增。</summary>
    public long ScanVersion { get; private set; }

    /// <summary>连接 PLC。</summary>
    public Task ConnectAsync(CancellationToken ct = default) => _transport.ConnectAsync(ct);

    /// <summary>连接 PLC 并立即执行一次扫描。</summary>
    public async Task ConnectAndScanAsync(CancellationToken ct = default)
    {
        await ConnectAsync(ct);
        await ScanAsync(ct);
    }

    /// <summary>断开 PLC 连接。</summary>
    public Task DisconnectAsync(CancellationToken ct = default) => _transport.DisconnectAsync(ct);

    /// <summary>同步释放传输层与内部同步资源。</summary>
    public void Dispose()
    {
        OnDisposing();
        StopChangeDispatch();
        _ioGate.Dispose();
        _transport.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>异步释放传输层与内部同步资源。</summary>
    public async ValueTask DisposeAsync()
    {
        OnDisposing();
        StopChangeDispatch();
        await _transport.DisposeAsync();
        _ioGate.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>释放前的扩展钩子，子类可重写以取消自身启动的后台任务。</summary>
    protected virtual void OnDisposing() { }

    private void StopChangeDispatch()
    {
        try { _dispatchCts.Cancel(); } catch { }
        try { _changeNotificationSignal.Release(); } catch { }
        try { _dispatchTask.Wait(TimeSpan.FromSeconds(1)); } catch { }
        _changeNotificationSignal.Dispose();
        _dispatchCts.Dispose();
    }

    // ------------------------------------------------------------------ 属性读写（内存镜像）

    /// <summary>从本地内存镜像读取点位属性值。</summary>
    /// <param name="propertyName">点位属性名；默认由调用方属性名自动传入。</param>
    protected T Get<T>([CallerMemberName] string? propertyName = null)
    {
        object? value;
        PlcPointAccessEventArgs accessArgs;
        lock (_sync)
        {
            var point = GetPointLocked(propertyName);
            if (point.PropertyType != typeof(T))
            {
                throw new InvalidOperationException(
                    $"点位属性 {point.PropertyName} 的类型为 {point.PropertyType.Name}，不能按 {typeof(T).Name} 读取。");
            }

            var buffer = EnsureBufferLocked(point);
            value = PlcValueCodec.Read(
                point.PropertyType, buffer, point.ByteOffset, point.BitIndex,
                point.Length, point.StringEncoding, Endian);
            accessArgs = new PlcPointAccessEventArgs
            {
                PropertyName = point.PropertyName,
                Address = point.ResolvedAddress,
                ConfigKey = point.ConfigKey,
                Kind = PlcPointAccessKind.Read,
                Value = value,
            };
        }

        RaisePointAccessed(accessArgs);
        return (T)value!;
    }

    /// <summary>写入点位属性值到本地内存镜像；值变化时触发变更事件（不会写入 PLC）。</summary>
    /// <param name="value">要写入的值。</param>
    /// <param name="propertyName">点位属性名；默认由调用方属性名自动传入。</param>
    protected void Set<T>(T value, [CallerMemberName] string? propertyName = null)
    {
        PlcPointDescriptor point;
        object? oldValue;
        object? newValue;

        lock (_sync)
        {
            point = GetPointLocked(propertyName);
            if (point.PropertyType != typeof(T))
            {
                throw new InvalidOperationException(
                    $"点位属性 {point.PropertyName} 的类型为 {point.PropertyType.Name}，不能按 {typeof(T).Name} 写入。");
            }

            var buffer = EnsureBufferLocked(point);
            // 先记录旧值，写入后再读一遍得到实际生效的新值
            oldValue = PlcValueCodec.CloneForEvent(PlcValueCodec.Read(
                point.PropertyType, buffer, point.ByteOffset, point.BitIndex,
                point.Length, point.StringEncoding, Endian));

            PlcValueCodec.Write(
                point.PropertyType, buffer, point.ByteOffset, point.BitIndex,
                point.Length, point.StringEncoding, value, Endian);

            newValue = PlcValueCodec.CloneForEvent(PlcValueCodec.Read(
                point.PropertyType, buffer, point.ByteOffset, point.BitIndex,
                point.Length, point.StringEncoding, Endian));
        }

        RaisePointAccessed(new PlcPointAccessEventArgs
        {
            PropertyName = point.PropertyName,
            Address = point.ResolvedAddress,
            ConfigKey = point.ConfigKey,
            Kind = PlcPointAccessKind.LocalSet,
            Value = newValue,
        });

        // 仅在值确实发生变化时触发事件
        if (!PlcValueCodec.ValuesEqual(oldValue, newValue))
            RaiseChanged(point, oldValue, newValue, PlcChangeSource.LocalSet);
    }

    // ------------------------------------------------------------------ PLC 写入

    /// <summary>写入 PLC 并同步更新本地镜像；值发生变化时触发属性变更事件。</summary>
    public async Task WriteAsync<T>(
        T value,
        [CallerMemberName] string? propertyName = null,
        CancellationToken ct = default)
    {
        var initialPoint = ResolvePoint(propertyName);
        var result = await WriteCoreAsync(initialPoint, value, ct);
        if (!PlcValueCodec.ValuesEqual(result.OldValue, result.NewValue))
            RaiseChanged(result.Point, result.OldValue, result.NewValue, PlcChangeSource.PlcWrite);
    }

    /// <summary>将当前镜像中的指定属性值写入 PLC。</summary>
    public async Task WritePointAsync(string propertyName, CancellationToken ct = default)
    {
        var point = ResolvePoint(propertyName);
        object? currentValue;

        // 从本地镜像读取当前值作为待写入数据
        lock (_sync)
        {
            point = GetPointLocked(propertyName);
            var buffer = EnsureBufferLocked(point);
            currentValue = PlcValueCodec.CloneForEvent(PlcValueCodec.Read(
                point.PropertyType, buffer, point.ByteOffset, point.BitIndex,
                point.Length, point.StringEncoding, Endian));
        }

        var result = await WriteCoreAsync(point, currentValue, ct);
        if (!PlcValueCodec.ValuesEqual(result.OldValue, result.NewValue))
            RaiseChanged(result.Point, result.OldValue, result.NewValue, PlcChangeSource.PlcWrite);
    }

    /// <summary>写入核心逻辑：串行访问传输层，写入 PLC 后同步更新本地镜像。</summary>
    private async Task<(PlcPointDescriptor Point, object? OldValue, object? NewValue)> WriteCoreAsync(
        PlcPointDescriptor initialPoint,
        object? value,
        CancellationToken ct)
    {
        await _ioGate.WaitAsync(ct);
        try
        {
            var point = await WritePlcLockedAsync(initialPoint, value, ct);

            // 写入成功后将新值同步到本地内存镜像
            object? oldValue;
            object? newValue;
            lock (_sync)
            {
                var buffer = EnsureBufferLocked(point);
                oldValue = PlcValueCodec.CloneForEvent(PlcValueCodec.Read(
                    point.PropertyType, buffer, point.ByteOffset, point.BitIndex,
                    point.Length, point.StringEncoding, Endian));

                PlcValueCodec.Write(
                    point.PropertyType, buffer, point.ByteOffset, point.BitIndex,
                    point.Length, point.StringEncoding, value, Endian);

                newValue = PlcValueCodec.CloneForEvent(PlcValueCodec.Read(
                    point.PropertyType, buffer, point.ByteOffset, point.BitIndex,
                    point.Length, point.StringEncoding, Endian));
            }

            RaisePointAccessed(new PlcPointAccessEventArgs
            {
                PropertyName = point.PropertyName,
                Address = point.ResolvedAddress,
                ConfigKey = point.ConfigKey,
                Kind = PlcPointAccessKind.PlcWrite,
                Value = newValue,
            });

            return (point, oldValue, newValue);
        }
        finally
        {
            _ioGate.Release();
        }
    }

    /// <summary>把值编码并写入 PLC，不修改本地镜像；调用方须已持有 _ioGate。</summary>
    private async Task<PlcPointDescriptor> WritePlcLockedAsync(
        PlcPointDescriptor initialPoint,
        object? value,
        CancellationToken ct)
    {
        PlcPointDescriptor point;
        byte[]? payload = null;
        lock (_sync)
        {
            // 重新获取点位描述，防止等待期间地址配置被重载
            point = GetPointLocked(initialPoint.PropertyName);
            ValidateValue(point, value);

            // 非 bool 点位需先将值编码为字节负载；bool 点位使用位写入接口
            if (point.PropertyType != typeof(bool))
            {
                payload = PlcValueCodec.EncodePayload(
                    point.PropertyType, point.Length, point.StringEncoding, value, Endian);
            }
        }

        if (point.PropertyType == typeof(bool))
            await _transport.WriteBitAsync(point.Area, point.ByteOffset, point.BitIndex, (bool)value!, ct);
        else
            await _transport.WriteBytesAsync(point.Area, point.ByteOffset, payload!, ct);
        return point;
    }

    /// <summary>供 PlcPoint&lt;T&gt; 读取点位当前镜像值。</summary>
    /// <param name="propertyName">点位属性名。</param>
    internal T GetPointValue<T>(string propertyName) => Get<T>(propertyName);

    /// <summary>供 PlcPoint&lt;T&gt; 直接写入 PLC：串行写入，不修改镜像（镜像在下一次 ScanAsync 时更新）。</summary>
    /// <param name="propertyName">点位属性名。</param>
    /// <param name="value">要写入的值。</param>
    /// <param name="ct">取消令牌。</param>
    internal async Task WritePointToPlcAsync<T>(string propertyName, T value, CancellationToken ct)
    {
        await _ioGate.WaitAsync(ct);
        try
        {
            var point = await WritePlcLockedAsync(ResolvePoint(propertyName), value, ct);
            RaisePointAccessed(new PlcPointAccessEventArgs
            {
                PropertyName = point.PropertyName,
                Address = point.ResolvedAddress,
                ConfigKey = point.ConfigKey,
                Kind = PlcPointAccessKind.PlcWrite,
                Value = PlcValueCodec.CloneForEvent(value),
            });
        }
        finally
        {
            _ioGate.Release();
        }
    }

    private void RaisePointAccessed(PlcPointAccessEventArgs args)
    {
        var handlers = PointAccessed;
        if (handlers is null) return;
        foreach (var handler in handlers.GetInvocationList().Cast<Action<PlcPointAccessEventArgs>>())
        {
            try { handler(args); } catch { /* 日志/订阅异常不影响点位操作 */ }
        }
    }

    // ------------------------------------------------------------------ 扫描加载（不触发事件）

    /// <summary>
    /// 从 PLC 读取所有点位所在区段到内存镜像。扫描更新不会触发 PropertyChanged / PointChanged 事件。
    /// </summary>
    public async Task ScanAsync(CancellationToken ct = default)
    {
        await _ioGate.WaitAsync(ct);
        try
        {
            List<ScanSegment> segments;
            int version;
            lock (_sync)
            {
                segments = _scanSegments.ToList();
                version = _addressVersion;
            }

            var reads = new List<(ScanSegment Segment, byte[] Data)>(segments.Count);

            // 依次读取每个扫描段的原始字节（不持有 _sync 锁，避免阻塞本地读写）
            foreach (var segment in segments)
            {
                ct.ThrowIfCancellationRequested();
                var data = await _transport.ReadBytesAsync(segment.Area, segment.Start, segment.Length, ct);
                reads.Add((segment, data));
            }

            var committed = false;
            var notifications = new List<PlcChangeNotification>();
            lock (_sync)
            {
                // 扫描期间若地址配置已重载，则丢弃本次扫描结果
                if (version != _addressVersion) return;

                // 将读取到的字节写入当前镜像，并把扫描前的镜像保存为上一次 PLC 数据
                foreach (var (segment, data) in reads)
                {
                    var current = EnsureBufferLocked(_buffers, segment.Area, segment.Start + segment.Length);
                    var previous = EnsurePreviousBufferLocked(segment.Area, segment.Start + segment.Length);
                    var copyLength = Math.Min(data.Length, segment.Length);
                    if (copyLength > 0)
                    {
                        Buffer.BlockCopy(current, segment.Start, previous, segment.Start, copyLength);
                        Buffer.BlockCopy(data, 0, current, segment.Start, copyLength);
                    }
                }

                // 对比本帧与上一帧 PLC 数据，锁存发生变化的点位并收集绑定的事件通知
                UpdateChangedPointsLocked(notifications);

                ScanVersion++;
                LastScanTime = DateTime.Now;
                _initialScanPending = false;
                committed = true;
            }

            if (committed)
            {
                foreach (var notification in notifications)
                    EnqueueChangeNotification(notification);
                OnScanCompleted();
            }
        }
        finally
        {
            _ioGate.Release();
        }
    }

    /// <summary>
    /// 扫描提交后的扩展钩子，基类默认无操作。
    /// 子类可重写以在扫描后刷新派生状态/触发事件；实现应保持同步且轻量，不要在此调用扫描或写入。
    /// </summary>
    protected virtual void OnScanCompleted()
    {
    }

    // ------------------------------------------------------------------ 地址配置动态重载

    /// <summary>
    /// 重新加载点位地址配置文件。重载会重建点位映射并清空内存镜像，请随后调用 ScanAsync 重新读取 PLC。
    /// </summary>
    public void ReloadAddressConfig(string? configPath = null)
    {
        var path = configPath is null
            ? AddressConfigPath
            : PlcAddressConfigLoader.ResolvePath(configPath);

        var config = path is null
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            : PlcAddressConfigLoader.Load(path, requireExists: true);

        lock (_sync)
        {
            AddressConfigPath = path;
            // 重建点位映射与扫描段，并清空旧镜像数据（当前数据与上一次 PLC 数据）
            CompileLocked(config);
            _buffers.Clear();
            _previousBuffers.Clear();
            _changedPoints.Clear();
            EnsureAllBuffersLocked();
            _addressVersion++;
            _initialScanPending = true;
        }
    }

    /// <summary>使用内存字典直接重载地址映射（动态修改地址，无需配置文件）。</summary>
    public void ReloadAddresses(IReadOnlyDictionary<string, string> addresses)
    {
        ArgumentNullException.ThrowIfNull(addresses);
        lock (_sync)
        {
            // 仅替换地址映射，不改变配置文件路径
            CompileLocked(addresses);
            _buffers.Clear();
            _previousBuffers.Clear();
            _changedPoints.Clear();
            EnsureAllBuffersLocked();
            _addressVersion++;
            _initialScanPending = true;
        }
    }

    // ------------------------------------------------------------------ 事件订阅

    /// <summary>按属性名订阅强类型变化事件，返回可取消订阅的对象。</summary>
    public IDisposable Subscribe<T>(string propertyName, Action<T?, T?> handler)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(propertyName);
        ArgumentNullException.ThrowIfNull(handler);

        EventHandler<PlcPointChangedEventArgs> listener = (_, e) =>
        {
            if (!string.Equals(e.PropertyName, propertyName, StringComparison.OrdinalIgnoreCase)) return;
            // 类型不匹配时回退为默认值，避免订阅回调抛出异常
            var oldValue = e.OldValue is T oldTyped ? oldTyped : default;
            var newValue = e.NewValue is T newTyped ? newTyped : default;
            handler(oldValue, newValue);
        };

        PointChanged += listener;
        return new EventSubscription(() => PointChanged -= listener);
    }

    // ------------------------------------------------------------------ 当前帧与上一次 PLC 数据对比

    /// <summary>读取上一次扫描成功时从 PLC 读取到的点位值。</summary>
    /// <param name="propertyName">点位属性名。</param>
    public T GetPrevious<T>(string propertyName)
    {
        lock (_sync)
        {
            var point = GetPointLocked(propertyName);
            ValidatePointType<T>(point);
            var previousBuffer = EnsurePreviousBufferLocked(point.Area, point.ByteOffset + point.Length);
            var value = PlcValueCodec.Read(
                point.PropertyType, previousBuffer, point.ByteOffset, point.BitIndex,
                point.Length, point.StringEncoding, Endian);
            return (T)value!;
        }
    }

    /// <summary>同时读取当前镜像值与上一次扫描到的 PLC 值，用于变化/上升沿对比。</summary>
    /// <param name="propertyName">点位属性名。</param>
    public (T Current, T Previous) GetCurrentAndPrevious<T>(string propertyName)
    {
        lock (_sync)
        {
            var point = GetPointLocked(propertyName);
            ValidatePointType<T>(point);
            var currentBuffer = EnsureBufferLocked(point);
            var previousBuffer = EnsurePreviousBufferLocked(point.Area, point.ByteOffset + point.Length);
            var current = PlcValueCodec.Read(
                point.PropertyType, currentBuffer, point.ByteOffset, point.BitIndex,
                point.Length, point.StringEncoding, Endian);
            var previous = PlcValueCodec.Read(
                point.PropertyType, previousBuffer, point.ByteOffset, point.BitIndex,
                point.Length, point.StringEncoding, Endian);
            return ((T)current!, (T)previous!);
        }
    }

    /// <summary>
    /// 判断点位是否相对上一次扫描到的 PLC 值发生“上升沿”：
    /// 当前镜像值等于 <paramref name="targetValue"/>，且上一次 PLC 数据不等于该值
    /// （例如存盘信号 非 1 → 1、称量状态 非 3 → 3）。
    /// </summary>
    /// <param name="propertyName">点位属性名。</param>
    /// <param name="targetValue">目标值，类型需与点位属性类型一致。</param>
    public bool IsRisingEdge<T>(string propertyName, T targetValue)
    {
        lock (_sync)
        {
            var point = GetPointLocked(propertyName);
            ValidatePointType<T>(point);
            var currentBuffer = EnsureBufferLocked(point);
            var previousBuffer = EnsurePreviousBufferLocked(point.Area, point.ByteOffset + point.Length);
            var current = PlcValueCodec.Read(
                point.PropertyType, currentBuffer, point.ByteOffset, point.BitIndex,
                point.Length, point.StringEncoding, Endian);
            var previous = PlcValueCodec.Read(
                point.PropertyType, previousBuffer, point.ByteOffset, point.BitIndex,
                point.Length, point.StringEncoding, Endian);
            return PlcValueCodec.ValuesEqual(current, targetValue)
                && !PlcValueCodec.ValuesEqual(previous, targetValue);
        }
    }

    /// <summary>
    /// 判断点位是否相对上一次扫描到的 PLC 值发生数值上升（bool：false→true；数值类型：上一次值 &lt; 当前值）。
    /// </summary>
    /// <param name="propertyName">点位属性名。</param>
    public bool IsRisingEdge(string propertyName)
    {
        lock (_sync)
        {
            var point = GetPointLocked(propertyName);
            var currentBuffer = EnsureBufferLocked(point);
            var previousBuffer = EnsurePreviousBufferLocked(point.Area, point.ByteOffset + point.Length);
            var current = PlcValueCodec.Read(
                point.PropertyType, currentBuffer, point.ByteOffset, point.BitIndex,
                point.Length, point.StringEncoding, Endian);
            var previous = PlcValueCodec.Read(
                point.PropertyType, previousBuffer, point.ByteOffset, point.BitIndex,
                point.Length, point.StringEncoding, Endian);
            if (previous is bool previousBool && current is bool currentBool)
                return !previousBool && currentBool;
            if (previous is string || previous is byte[])
                return false;
            if (previous is IComparable comparable && current is not null
                && previous.GetType() == current.GetType())
                return comparable.CompareTo(current) < 0;
            return false;
        }
    }

    /// <summary>
    /// 判断点位是否存在“尚未消费的上升沿锁存”：自上次消费以来该点位发生过变化，
    /// 且当前镜像值等于 <paramref name="targetValue"/>（如存盘信号 非 1→1、称量状态 非 3→3）。
    /// 适合业务轮询频率与 PLC 扫描频率不一致时使用；成功处理后需调用 <see cref="AcknowledgeChanged"/> 消费。
    /// </summary>
    public bool IsRisingEdgeLatched<T>(string propertyName, T targetValue)
    {
        lock (_sync)
        {
            var point = GetPointLocked(propertyName);
            ValidatePointType<T>(point);
            if (!_changedPoints.Contains(point.PropertyName)) return false;
            var currentBuffer = EnsureBufferLocked(point);
            var current = PlcValueCodec.Read(
                point.PropertyType, currentBuffer, point.ByteOffset, point.BitIndex,
                point.Length, point.StringEncoding, Endian);
            return PlcValueCodec.ValuesEqual(current, targetValue);
        }
    }

    /// <summary>
    /// 检测并消费一次上升沿锁存：存在未消费的变化、当前值等于目标值时清除锁存并返回 true。
    /// </summary>
    public bool TryConsumeRisingEdge<T>(string propertyName, T targetValue)
    {
        lock (_sync)
        {
            var point = GetPointLocked(propertyName);
            ValidatePointType<T>(point);
            if (!_changedPoints.Contains(point.PropertyName)) return false;
            var currentBuffer = EnsureBufferLocked(point);
            var current = PlcValueCodec.Read(
                point.PropertyType, currentBuffer, point.ByteOffset, point.BitIndex,
                point.Length, point.StringEncoding, Endian);
            if (!PlcValueCodec.ValuesEqual(current, targetValue)) return false;
            _changedPoints.Remove(point.PropertyName);
            return true;
        }
    }

    /// <summary>消费点位的变化锁存（业务处理成功后调用，避免同一变化被重复处理）。</summary>
    public void AcknowledgeChanged(string propertyName)
    {
        lock (_sync)
        {
            var point = GetPointLocked(propertyName);
            _changedPoints.Remove(point.PropertyName);
        }
    }

    private void UpdateChangedPointsLocked(List<PlcChangeNotification> notifications)
    {
        foreach (var point in _points.Values)
        {
            if (!_buffers.TryGetValue(point.Area, out var current) ||
                !_previousBuffers.TryGetValue(point.Area, out var previous))
                continue;

            var offset = point.ByteOffset;
            bool changed;
            if (point.PropertyType == typeof(bool))
            {
                var mask = (byte)(1 << point.BitIndex);
                changed = ((current[offset] ^ previous[offset]) & mask) != 0;
            }
            else
            {
                changed = !current.AsSpan(offset, point.Length)
                    .SequenceEqual(previous.AsSpan(offset, point.Length));
            }

            if (!changed) continue;

            // 初始扫描默认静默：不锁存变化，仅显式启用 TriggerOnInitialScan 的处理方法可按条件派发
            var isInitialScan = _initialScanPending;
            if (!isInitialScan) _changedPoints.Add(point.PropertyName);
            if (point.ChangeHandlers.Count == 0) continue;

            var oldValue = PlcValueCodec.Read(
                point.PropertyType, previous, offset, point.BitIndex,
                point.Length, point.StringEncoding, Endian);
            var newValue = PlcValueCodec.Read(
                point.PropertyType, current, offset, point.BitIndex,
                point.Length, point.StringEncoding, Endian);

            foreach (var handler in point.ChangeHandlers)
            {
                if (isInitialScan && !handler.TriggerOnInitialScan) continue;
                if (!MatchesChangeTrigger(handler, oldValue, newValue)) continue;
                notifications.Add(new PlcChangeNotification
                {
                    PropertyName = point.PropertyName,
                    Handler = handler,
                    OldValue = PlcValueCodec.CloneForEvent(oldValue),
                    NewValue = PlcValueCodec.CloneForEvent(newValue),
                });
            }
        }
    }

    private static bool MatchesChangeTrigger(
        PlcPointChangeHandlerDescriptor handler,
        object? oldValue,
        object? newValue)
    {
        switch (handler.Trigger)
        {
            case PlcChangeTrigger.AnyChange:
                return !PlcValueCodec.ValuesEqual(oldValue, newValue);
            case PlcChangeTrigger.RisingTo:
                return PlcValueCodec.ValuesEqual(newValue, handler.TargetValue)
                    && !PlcValueCodec.ValuesEqual(oldValue, handler.TargetValue);
            case PlcChangeTrigger.RisingEdge:
                return ComparePointValues(oldValue, newValue) < 0;
            case PlcChangeTrigger.FallingEdge:
                return ComparePointValues(oldValue, newValue) > 0;
            default:
                return false;
        }
    }

    private static int? ComparePointValues(object? oldValue, object? newValue)
    {
        if (oldValue is null || newValue is null || oldValue.GetType() != newValue.GetType())
            return null;
        if (oldValue is string || oldValue is byte[])
            return null;
        if (oldValue is IComparable comparable)
            return comparable.CompareTo(newValue);
        return null;
    }

    private void EnqueueChangeNotification(PlcChangeNotification notification)
    {
        _changeNotifications.Enqueue(notification);
        try { _changeNotificationSignal.Release(); }
        catch (ObjectDisposedException) { }
    }

    private async Task DispatchLoopAsync()
    {
        var ct = _dispatchCts.Token;
        while (!ct.IsCancellationRequested)
        {
            try { await _changeNotificationSignal.WaitAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }

            while (_changeNotifications.TryDequeue(out var notification))
                await DispatchNotificationAsync(notification, ct).ConfigureAwait(false);
        }
    }

    private async Task DispatchNotificationAsync(PlcChangeNotification notification, CancellationToken ct)
    {
        var handler = notification.Handler;
        try
        {
            object?[] parameters = handler.Signature switch
            {
                PlcChangeHandlerSignature.NewValue => [notification.NewValue],
                PlcChangeHandlerSignature.OldAndNew => [notification.OldValue, notification.NewValue],
                PlcChangeHandlerSignature.OldNewAndToken => [notification.OldValue, notification.NewValue, ct],
                _ => [],
            };

            object? result;
            try { result = handler.Method.Invoke(this, parameters); }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            { throw ex.InnerException; }

            if (result is Task task)
                await task.ConfigureAwait(false);
            else if (result is ValueTask valueTask)
                await valueTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // 镜像释放时取消，忽略处理方法的中断异常
        }
        catch (Exception ex)
        {
            RaiseHandlerError(new PlcPointChangeHandlerErrorEventArgs
            {
                PropertyName = notification.PropertyName,
                MethodName = handler.MethodName,
                Exception = ex,
            });
        }
    }

    private void RaiseHandlerError(PlcPointChangeHandlerErrorEventArgs args)
    {
        var handlers = HandlerError;
        if (handlers is null) return;
        foreach (var handler in handlers.GetInvocationList().Cast<EventHandler<PlcPointChangeHandlerErrorEventArgs>>())
        {
            try { handler(this, args); } catch { /* 日志/订阅异常不影响派发 */ }
        }
    }

    private sealed class PlcChangeNotification
    {
        public required string PropertyName { get; init; }
        public required PlcPointChangeHandlerDescriptor Handler { get; init; }
        public object? OldValue { get; init; }
        public object? NewValue { get; init; }
    }

    private static void ValidatePointType<T>(PlcPointDescriptor point)
    {
        if (point.PropertyType != typeof(T))
        {
            throw new InvalidOperationException(
                $"点位属性 {point.PropertyName} 的类型为 {point.PropertyType.Name}，不能按 {typeof(T).Name} 读取。");
        }
    }

    /// <summary>获取当前所有点位的解析信息（按属性名排序）。</summary>
    public IReadOnlyList<PlcPointInfo> GetPointInfos()
    {
        lock (_sync)
        {
            return _points.Values
                .OrderBy(x => x.PropertyName, StringComparer.OrdinalIgnoreCase)
                .Select(x => new PlcPointInfo(
                    x.PropertyName,
                    x.PropertyType.Name,
                    x.ConfigKey,
                    x.ResolvedAddress,
                    x.Area,
                    x.ByteOffset,
                    x.BitIndex,
                    x.IsBit,
                    x.Length,
                    x.StringEncoding.WebName,
                    x.Description))
                .ToList();
        }
    }

    // ------------------------------------------------------------------ 内部辅助

    /// <summary>编译点位并初始化镜像缓冲区。</summary>
    private void CompileAndInitialize(IReadOnlyDictionary<string, string> addressConfig)
    {
        lock (_sync)
        {
            CompileLocked(addressConfig);
            _buffers.Clear();
            _previousBuffers.Clear();
            _changedPoints.Clear();
            EnsureAllBuffersLocked();
            _addressVersion++;
        }
    }

    /// <summary>在持有 _sync 锁的前提下编译点位并重建扫描段。</summary>
    private void CompileLocked(IReadOnlyDictionary<string, string> addressConfig)
    {
        _points = PlcPointCompiler.Compile(GetType(), addressConfig, _transport.AddressParser);
        BuildScanSegmentsLocked();
    }

    /// <summary>按区域将点位合并为扫描段：地址相邻且间隙不超过 MaxScanGap 的点位会合并到同一段。</summary>
    private void BuildScanSegmentsLocked()
    {
        var segments = new List<ScanSegment>();
        foreach (var group in _points.Values.GroupBy(x => x.Area, StringComparer.OrdinalIgnoreCase))
        {
            var ordered = group.OrderBy(x => x.ByteOffset).ThenBy(x => x.Length).ToList();
            if (ordered.Count == 0) continue;

            var currentStart = ordered[0].ByteOffset;
            var currentEnd = ordered[0].ByteOffset + ordered[0].Length;

            // 遍历排序后的点位，合并重叠或间隙较小的区间
            for (var i = 1; i < ordered.Count; i++)
            {
                var start = ordered[i].ByteOffset;
                var end = ordered[i].ByteOffset + ordered[i].Length;
                if (start <= currentEnd + MaxScanGap)
                {
                    if (end > currentEnd) currentEnd = end;
                }
                else
                {
                    segments.Add(new ScanSegment(group.Key, currentStart, currentEnd - currentStart));
                    currentStart = start;
                    currentEnd = end;
                }
            }

            segments.Add(new ScanSegment(group.Key, currentStart, currentEnd - currentStart));
        }

        _scanSegments = segments;
    }

    /// <summary>确保所有点位涉及的当前镜像与上一次 PLC 数据缓冲区都已分配。</summary>
    private void EnsureAllBuffersLocked()
    {
        foreach (var point in _points.Values)
        {
            EnsureBufferLocked(point);
            EnsurePreviousBufferLocked(point.Area, point.ByteOffset + point.Length);
        }
    }

    /// <summary>确保指定点位所需的镜像缓冲区存在且长度足够。</summary>
    private byte[] EnsureBufferLocked(PlcPointDescriptor point)
        => EnsureBufferLocked(_buffers, point.Area, point.ByteOffset + point.Length);

    /// <summary>确保上一次扫描数据的缓冲区存在且长度足够。</summary>
    private byte[] EnsurePreviousBufferLocked(string area, int length)
        => EnsureBufferLocked(_previousBuffers, area, length);

    /// <summary>确保指定区域的缓冲区存在且长度不小于指定值，不足时扩容并保留原数据。</summary>
    private static byte[] EnsureBufferLocked(Dictionary<string, byte[]> buffers, string area, int length)
    {
        if (!buffers.TryGetValue(area, out var buffer))
        {
            buffer = new byte[Math.Max(0, length)];
            buffers[area] = buffer;
            return buffer;
        }

        if (buffer.Length >= length) return buffer;
        var next = new byte[length];
        Buffer.BlockCopy(buffer, 0, next, 0, buffer.Length);
        buffers[area] = next;
        return next;
    }

    /// <summary>线程安全地按属性名解析点位描述。</summary>
    private PlcPointDescriptor ResolvePoint(string? propertyName)
    {
        lock (_sync)
        {
            return GetPointLocked(propertyName);
        }
    }

    /// <summary>在持有 _sync 锁的前提下按属性名查找点位描述。</summary>
    private PlcPointDescriptor GetPointLocked(string? propertyName)
    {
        if (string.IsNullOrWhiteSpace(propertyName))
            throw new ArgumentException("点位属性名不能为空", nameof(propertyName));

        if (!_points.TryGetValue(propertyName, out var point))
        {
            throw new KeyNotFoundException(
                $"未找到点位属性 {GetType().Name}.{propertyName}（请确认已标注 [PlcPoint] 并重新加载地址配置）。");
        }

        return point;
    }

    /// <summary>校验待写入的值非空且类型与点位属性匹配。</summary>
    private static void ValidateValue(PlcPointDescriptor point, object? value)
    {
        if (value is null)
        {
            if (point.PropertyType.IsValueType)
                throw new ArgumentNullException(nameof(value), $"点位属性 {point.PropertyName} 类型为 {point.PropertyType.Name}，不能写入 null。");
            return;
        }

        if (!point.PropertyType.IsInstanceOfType(value))
        {
            throw new InvalidOperationException(
                $"点位属性 {point.PropertyName} 类型为 {point.PropertyType.Name}，不能写入 {value.GetType().Name}。");
        }
    }

    /// <summary>触发属性变更与点位变化事件。</summary>
    private void RaiseChanged(
        PlcPointDescriptor point,
        object? oldValue,
        object? newValue,
        PlcChangeSource source)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(point.PropertyName));
        PointChanged?.Invoke(this, new PlcPointChangedEventArgs
        {
            PropertyName = point.PropertyName,
            ConfigKey = point.ConfigKey,
            Address = point.ResolvedAddress,
            OldValue = oldValue,
            NewValue = newValue,
            Source = source,
        });
    }

    /// <summary>扫描段描述：区域名、起始字节偏移与长度。</summary>
    private sealed record ScanSegment(string Area, int Start, int Length);

    /// <summary>事件订阅句柄，调用 Dispose 时取消对应事件监听（幂等）。</summary>
    private sealed class EventSubscription : IDisposable
    {
        private Action? _dispose;
        public EventSubscription(Action dispose) => _dispose = dispose;
        public void Dispose() => Interlocked.Exchange(ref _dispose, null)?.Invoke();
    }
}
