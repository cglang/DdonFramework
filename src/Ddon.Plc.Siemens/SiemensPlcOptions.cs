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
}
