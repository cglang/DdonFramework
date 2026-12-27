namespace Ddon.Plc.Siemens;

/// <summary>
/// 单台 PLC 的宿主配置（从配置文件绑定）：在西门子连接参数基础上增加模拟开关、点位配置路径与扫描间隔。
/// </summary>
public sealed class SiemensPlcHostOptions : SiemensPlcOptions
{
    /// <summary>是否使用模拟传输层（无 PLC 时调试用）；默认 false。</summary>
    public bool UseSimulation { get; set; }

    /// <summary>点位地址配置文件路径（plc-addresses.json），相对路径基于程序运行目录。</summary>
    public string AddressConfigPath { get; set; } = string.Empty;

    /// <summary>后台定时扫描间隔（毫秒），默认 100。</summary>
    public int ScanIntervalMs { get; set; } = 100;

    /// <summary>启动后是否由后台服务自动连接（断开后也会自动重连）；为 false 时需手动调用 ConnectAsync。默认 true。</summary>
    public bool AutoConnect { get; set; } = true;
}
