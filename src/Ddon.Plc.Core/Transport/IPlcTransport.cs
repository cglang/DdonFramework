namespace Ddon.Plc.Core.Transport;

/// <summary>PLC 原始字节读写传输层。每个实例对应一台 PLC（例如西门子 PLC）。</summary>
public interface IPlcTransport : IAsyncDisposable, IDisposable
{
    /// <summary>当前是否已连接。</summary>
    bool IsConnected { get; }

    /// <summary>该传输层对应的协议地址解析器。</summary>
    IPlcAddressParser AddressParser { get; }

    /// <summary>建立与 PLC 的连接。</summary>
    Task ConnectAsync(CancellationToken ct = default);

    /// <summary>断开与 PLC 的连接。</summary>
    Task DisconnectAsync(CancellationToken ct = default);

    /// <summary>读取指定区域（如 DB6010）从 start 开始的 length 字节。</summary>
    Task<byte[]> ReadBytesAsync(string area, int start, int length, CancellationToken ct = default);

    /// <summary>写入指定区域从 start 开始的字节数据。</summary>
    Task WriteBytesAsync(string area, int start, byte[] data, CancellationToken ct = default);

    /// <summary>写入指定区域的某一位。</summary>
    Task WriteBitAsync(string area, int byteOffset, int bitIndex, bool value, CancellationToken ct = default);
}
