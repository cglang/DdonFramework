namespace Ddon.Plc.Core.Transport;

/// <summary>模拟 PLC 传输层，用于 Demo、单元测试或无硬件联调。</summary>
public sealed class SimulatedPlcTransport : IPlcTransport
{
    private readonly object _sync = new();

    /// <summary>创建模拟传输层。</summary>
    /// <param name="addressParser">由调用方指定模拟的协议地址解析器。</param>
    public SimulatedPlcTransport(IPlcAddressParser addressParser)
    {
        AddressParser = addressParser ?? throw new ArgumentNullException(nameof(addressParser));
    }

    /// <inheritdoc />
    public IPlcAddressParser AddressParser { get; }
    /// <summary>内存区域字典：区域名（如 DB6010）映射到对应的模拟字节内存。</summary>
    private readonly Dictionary<string, byte[]> _memory = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>当前是否已连接。</summary>
    public bool IsConnected { get; private set; }

    /// <summary>可选：模拟读写耗时（毫秒）。</summary>
    public int LatencyMs { get; set; }

    /// <summary>模拟连接，仅设置连接标记。</summary>
    public Task ConnectAsync(CancellationToken ct = default)
    {
        IsConnected = true;
        return Task.CompletedTask;
    }

    /// <summary>模拟断开连接，仅重置连接标记。</summary>
    public Task DisconnectAsync(CancellationToken ct = default)
    {
        IsConnected = false;
        return Task.CompletedTask;
    }

    /// <summary>从模拟内存读取指定区域的字节；超出实际长度部分补 0。</summary>
    public async Task<byte[]> ReadBytesAsync(string area, int start, int length, CancellationToken ct = default)
    {
        ThrowIfDisconnected();
        await DelayAsync(ct);
        lock (_sync)
        {
            var buffer = EnsureArea(area);
            var result = new byte[length];
            // 根据起始偏移与请求长度计算可复制的实际字节数
            var available = Math.Max(0, Math.Min(length, buffer.Length - start));
            if (available > 0 && start >= 0)
                Buffer.BlockCopy(buffer, start, result, 0, available);
            return result;
        }
    }

    /// <summary>向模拟内存写入指定区域的数据，不足时自动扩容。</summary>
    public async Task WriteBytesAsync(string area, int start, byte[] data, CancellationToken ct = default)
    {
        ThrowIfDisconnected();
        await DelayAsync(ct);
        ArgumentNullException.ThrowIfNull(data);
        lock (_sync)
        {
            EnsureCapacity(area, start + data.Length);
            Buffer.BlockCopy(data, 0, _memory[area], start, data.Length);
        }
    }

    /// <summary>向模拟内存写入单个位（0~7）。</summary>
    public async Task WriteBitAsync(string area, int byteOffset, int bitIndex, bool value, CancellationToken ct = default)
    {
        ThrowIfDisconnected();
        await DelayAsync(ct);
        if (bitIndex is < 0 or > 7) throw new ArgumentOutOfRangeException(nameof(bitIndex));
        lock (_sync)
        {
            EnsureCapacity(area, byteOffset + 1);
            var buffer = _memory[area];
            // 设置或清除目标位，保持同字节其他位不变
            if (value) buffer[byteOffset] = (byte)(buffer[byteOffset] | (1 << bitIndex));
            else buffer[byteOffset] = (byte)(buffer[byteOffset] & ~(1 << bitIndex));
        }
    }

    /// <summary>直接注入原始字节（模拟外部设备改变）。不触发镜像事件。</summary>
    public void SeedBytes(string area, int start, byte[] data)
    {
        lock (_sync)
        {
            EnsureCapacity(area, start + data.Length);
            Buffer.BlockCopy(data, 0, _memory[area], start, data.Length);
        }
    }

    /// <summary>读取当前模拟内存中的原始字节快照（用于验证写入结果）。</summary>
    public byte[] SnapshotBytes(string area, int start, int length)
    {
        lock (_sync)
        {
            var buffer = EnsureArea(area);
            var result = new byte[length];
            var available = Math.Max(0, Math.Min(length, buffer.Length - start));
            if (available > 0 && start >= 0)
                Buffer.BlockCopy(buffer, start, result, 0, available);
            return result;
        }
    }

    /// <summary>释放资源（模拟传输层无底层资源需要释放）。</summary>
    public void Dispose() { }

    /// <summary>异步释放资源（模拟传输层无底层资源需要释放）。</summary>
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    /// <summary>未连接时抛出异常。</summary>
    private void ThrowIfDisconnected()
    {
        if (!IsConnected) throw new InvalidOperationException("模拟 PLC 未连接，请先调用 ConnectAsync。");
    }

    /// <summary>按配置延迟模拟读写耗时；未设置延迟时仅检查取消令牌。</summary>
    private async Task DelayAsync(CancellationToken ct)
    {
        if (LatencyMs > 0) await Task.Delay(LatencyMs, ct);
        else ct.ThrowIfCancellationRequested();
    }

    /// <summary>获取指定区域的模拟内存，不存在时创建空数组。</summary>
    private byte[] EnsureArea(string area)
    {
        if (!_memory.TryGetValue(area, out var buffer))
        {
            buffer = [];
            _memory[area] = buffer;
        }
        return buffer;
    }

    /// <summary>确保指定区域的模拟内存至少具有指定长度，不足时自动扩容并保留原有数据。</summary>
    private void EnsureCapacity(string area, int length)
    {
        var buffer = EnsureArea(area);
        if (buffer.Length >= length) return;
        var next = new byte[length];
        Buffer.BlockCopy(buffer, 0, next, 0, buffer.Length);
        _memory[area] = next;
    }
}
