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
            if (_plc?.IsConnected == true) return;
            if (!Enum.TryParse<CpuType>(_options.CpuType, ignoreCase: true, out var cpuType))
                throw new ArgumentException($"无效的西门子 CPU 类型：{_options.CpuType}");

            _plc?.Close();
            _plc = new S7.Net.Plc(cpuType, _options.Ip, _options.Port, _options.Rack, _options.Slot)
            {
                ReadTimeout = _options.ReadTimeoutMs,
                WriteTimeout = _options.WriteTimeoutMs,
            };

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            await _plc.OpenAsync(timeout.Token);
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
            _plc?.Close();
            _plc = null;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<byte[]> ReadBytesAsync(string area, int start, int length, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var plc = EnsureConnected();
            var db = ParseDbNumber(area);
            return await plc.ReadBytesAsync(DataType.DataBlock, db, start, length, ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task WriteBytesAsync(string area, int start, byte[] data, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var plc = EnsureConnected();
            var db = ParseDbNumber(area);
            await plc.WriteBytesAsync(DataType.DataBlock, db, start, data);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task WriteBitAsync(string area, int byteOffset, int bitIndex, bool value, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var plc = EnsureConnected();
            var db = ParseDbNumber(area);
            await plc.WriteBitAsync(DataType.DataBlock, db, byteOffset, bitIndex, value, ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    private S7.Net.Plc EnsureConnected()
    {
        if (_plc is null || !_plc.IsConnected)
            throw new InvalidOperationException("西门子 PLC 未连接，请先调用 ConnectAsync。");
        return _plc;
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
        try { _plc?.Close(); } catch (SocketException) { } catch { /* ignore */ }
        _plc = null;
        _gate.Dispose();
    }

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }
}
