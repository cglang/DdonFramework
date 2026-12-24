namespace Ddon.Plc.Core;

/// <summary>多字节数值的统一字节序。西门子 S7 默认大端。</summary>
public enum PlcEndian
{
    /// <summary>大端字节序（高字节在前），西门子 S7 默认使用。</summary>
    BigEndian = 0,

    /// <summary>小端字节序（低字节在前）。</summary>
    LittleEndian = 1,
}
