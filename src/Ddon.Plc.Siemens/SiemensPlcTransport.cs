using System.Net.Sockets;
using S7.Net;
using Ddon.Plc.Core;
using Ddon.Plc.Core.Transport;

namespace Ddon.Plc.Siemens;

/// <summary>西门子 S7 PLC 传输实现（基于 S7.Net），当前支持 DB 区域读写。</summary>
public sealed class SiemensPlcTransport : IPlcTransport
{
    private readonly SiemensPlcOptions _options;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private S7.Net.Plc? _plc;

    /// <summary>下次允许自动重连的时间（UTC），用于指数退避。</summary>
    private DateTime _nextReconnectUtc = DateTime.MinValue;

    /// <summary>连续自动重连失败次数。</summary>
    private int _reconnectAttempts;

    public SiemensPlcTransport(SiemensPlcOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    public bool IsConnected => _plc?.IsConnected == true;

    /// <inheritdoc />
    public IPlcAddressParser AddressParser { get; } = new SiemensAddressParser();

    public async Task ConnectAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            // 显式连接不受退避限制，成功后重置重连状态
            await OpenLockedAsync(ct);
            _reconnectAttempts = 0;
            _nextReconnectUtc = DateTime.MinValue;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task DisconnectAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            ResetConnectionLocked();
            _reconnectAttempts = 0;
            _nextReconnectUtc = DateTime.MinValue;
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<byte[]> ReadBytesAsync(string area, int start, int length, CancellationToken ct = default)
    {
        var db = ParseDbNumber(area);
        return ExecuteAsync(
            plc => plc.ReadBytesAsync(DataType.DataBlock, db, start, length, ct),
            ct);
    }

    public Task WriteBytesAsync(string area, int start, byte[] data, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(data);
        var db = ParseDbNumber(area);
        return ExecuteAsync(
            async plc =>
            {
                await plc.WriteBytesAsync(DataType.DataBlock, db, start, data);
                return true;
            },
            ct);
    }

    public Task WriteBitAsync(string area, int byteOffset, int bitIndex, bool value, CancellationToken ct = default)
    {
        var db = ParseDbNumber(area);
        return ExecuteAsync(
            async plc =>
            {
                await plc.WriteBitAsync(DataType.DataBlock, db, byteOffset, bitIndex, value, ct);
                return true;
            },
            ct);
    }

    /// <summary>在持有 _gate 的情况下执行一次 PLC 操作；未连接时按退避自动重连，连接类异常时重置连接并重试一次。</summary>
    private async Task<T> ExecuteAsync<T>(Func<S7.Net.Plc, Task<T>> operation, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                var plc = await EnsureConnectedLockedAsync(ct);
                try
                {
                    return await operation(plc);
                }
                catch (Exception ex) when (attempt == 0 && IsConnectionFailure(ex))
                {
                    // 链路类异常：丢弃旧连接，下一次循环尝试重连并重试一次
                    ResetConnectionLocked();
                }
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>在持有 _gate 的情况下确保连接可用；未连接且到达重试时间时自动连接，失败则记录指数退避。</summary>
    private async Task<S7.Net.Plc> EnsureConnectedLockedAsync(CancellationToken ct)
    {
        if (_plc?.IsConnected == true) return _plc;
        if (!_options.AutoReconnect)
            throw new InvalidOperationException("西门子 PLC 未连接，请先调用 ConnectAsync。");

        var now = DateTime.UtcNow;
        if (now < _nextReconnectUtc)
            throw new InvalidOperationException(
                $"西门子 PLC 未连接，重连退避中（{Math.Ceiling((_nextReconnectUtc - now).TotalSeconds):F0}s 后重试）。");

        try
        {
            await OpenLockedAsync(ct);
            _reconnectAttempts = 0;
            _nextReconnectUtc = DateTime.MinValue;
            return _plc!;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            _reconnectAttempts++;
            _nextReconnectUtc = DateTime.UtcNow + NextReconnectDelay(_reconnectAttempts);
            throw;
        }
    }

    /// <summary>在持有 _gate 的情况下建立底层 S7 连接，已有连接时直接返回。</summary>
    private async Task OpenLockedAsync(CancellationToken ct)
    {
        if (_plc?.IsConnected == true) return;
        if (!Enum.TryParse<CpuType>(_options.CpuType, ignoreCase: true, out var cpuType))
            throw new ArgumentException($"无效的西门子 CPU 类型：{_options.CpuType}");

        ResetConnectionLocked();
        _plc = new S7.Net.Plc(cpuType, _options.Ip, _options.Port, _options.Rack, _options.Slot)
        {
            ReadTimeout = _options.ReadTimeoutMs,
            WriteTimeout = _options.WriteTimeoutMs,
        };

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        await _plc.OpenAsync(timeout.Token);
    }

    /// <summary>按指数退避计算下一次重连等待时间（默认 1s→2s→4s→…→30s 封顶）。</summary>
    private TimeSpan NextReconnectDelay(int attempt)
    {
        var minMs = Math.Max(1, _options.ReconnectMinDelayMs);
        var maxMs = Math.Max(minMs, _options.ReconnectMaxDelayMs);
        var factor = Math.Min(Math.Max(0, attempt - 1), 10);
        var delayMs = Math.Min(maxMs, minMs * (1L << factor));
        return TimeSpan.FromMilliseconds(delayMs);
    }

    /// <summary>判断异常是否属于链路/连接类错误，只有此类错误才触发重连。</summary>
    private static bool IsConnectionFailure(Exception exception) => exception switch
    {
        S7.Net.PlcException
        {
            ErrorCode: ErrorCode.ConnectionError
                or ErrorCode.IPAddressNotAvailable
                or ErrorCode.SendData
                or ErrorCode.ReadData
                or ErrorCode.WriteData
                or ErrorCode.WrongNumberReceivedBytes
        } => true,
        SocketException or IOException or TimeoutException => true,
        _ => exception.InnerException is not null && IsConnectionFailure(exception.InnerException),
    };

    /// <summary>关闭并丢弃当前底层连接（忽略关闭异常）。</summary>
    private void ResetConnectionLocked()
    {
        try { _plc?.Close(); } catch { /* ignore */ }
        _plc = null;
    }

    private static int ParseDbNumber(string area)
    {
        area = (area ?? string.Empty).Trim().ToUpperInvariant();
        if (area.StartsWith("DB", StringComparison.Ordinal) && int.TryParse(area[2..], out var db) && db > 0)
            return db;
        throw new NotSupportedException($"当前西门子传输仅支持 DB 区域，无法识别区域：{area}");
    }

    public void Dispose()
    {
        ResetConnectionLocked();
        _gate.Dispose();
    }

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }
}
