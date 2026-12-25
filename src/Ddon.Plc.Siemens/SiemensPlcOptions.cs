namespace Ddon.Plc.Siemens;

public sealed class SiemensPlcOptions
{
    public string Ip { get; set; } = "192.168.0.1";
    public int Port { get; set; } = 102;
    public short Rack { get; set; } = 0;
    public short Slot { get; set; } = 1;

    /// <summary>S7.Net CpuType 枚举名称，如 S71500、S71200、S7300、S7400。</summary>
    public string CpuType { get; set; } = "S71500";

    public int ReadTimeoutMs { get; set; } = 2000;
    public int WriteTimeoutMs { get; set; } = 2000;

    /// <summary>断线后是否在下一次读写时自动重连；默认 true。</summary>
    public bool AutoReconnect { get; set; } = true;

    /// <summary>自动重连的最小退避时间（毫秒），默认 1000。</summary>
    public int ReconnectMinDelayMs { get; set; } = 1000;

    /// <summary>自动重连的最大退避时间（毫秒），默认 30000。</summary>
    public int ReconnectMaxDelayMs { get; set; } = 30000;
}
