using System.Text.Json;
using Ddon.Plc.Siemens;

namespace Ddon.Plc.Demo;

/// <summary>Demo PLC 连接配置（plc-config.json）。</summary>
public sealed class DemoPlcConnectionConfig
{
    public bool UseSimulation { get; set; } = true;
    public string Ip { get; set; } = "192.168.20.21";
    public int Port { get; set; } = 102;
    public short Rack { get; set; }
    public short Slot { get; set; }
    public string CpuType { get; set; } = "S71500";
    public int ReadTimeoutMs { get; set; } = 2000;
    public int WriteTimeoutMs { get; set; } = 2000;

    public static DemoPlcConnectionConfig Load(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"未找到 PLC 连接配置文件：{path}", path);

        var json = File.ReadAllText(path);
        var config = JsonSerializer.Deserialize<DemoPlcConnectionConfig>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        });
        return config ?? throw new InvalidDataException($"PLC 连接配置文件内容为空或格式错误：{path}");
    }

    public SiemensPlcOptions ToSiemensOptions() => new()
    {
        Ip = Ip,
        Port = Port,
        Rack = Rack,
        Slot = Slot,
        CpuType = CpuType,
        ReadTimeoutMs = ReadTimeoutMs,
        WriteTimeoutMs = WriteTimeoutMs,
    };
}
