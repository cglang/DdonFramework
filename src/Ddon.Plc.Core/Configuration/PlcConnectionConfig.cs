using System.Text.Json;

namespace Ddon.Plc.Core.Configuration;

/// <summary>PLC 连接配置（plc-config.json）。</summary>
public sealed class PlcConnectionConfig
{
    /// <summary>是否在程序启动后自动连接 PLC。</summary>
    public bool AutoConnect { get; set; } = true;

    /// <summary>全局模拟开关：true 使用模拟 PLC，false 使用真实西门子 PLC。</summary>
    public bool UseSimulation { get; set; } = true;

    /// <summary>点位地址配置文件（相对 plc-config.json 所在目录或绝对路径）。</summary>
    public string AddressConfigFile { get; set; } = "plc-addresses.json";

    /// <summary>后台扫描周期（毫秒）。</summary>
    public int ScanIntervalMs { get; set; } = 200;

    /// <summary>线体/称量 PLC 连接配置。</summary>
    public PlcEndpointConfig Line { get; set; } = new()
    {
        Ip = "192.168.20.21",
    };

    /// <summary>堆垛机 PLC 连接配置。</summary>
    public PlcEndpointConfig Stacker { get; set; } = new()
    {
        Ip = "192.168.20.201",
    };

    /// <summary>加载 PLC 连接配置文件。</summary>
    public static PlcConnectionConfig Load(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"未找到 PLC 连接配置文件：{path}", path);

        var json = File.ReadAllText(path);
        var config = JsonSerializer.Deserialize<PlcConnectionConfig>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        }) ?? throw new InvalidDataException($"PLC 连接配置文件内容为空或格式错误：{path}");

        config.Line ??= new PlcEndpointConfig { Ip = "192.168.20.21" };
        config.Stacker ??= new PlcEndpointConfig { Ip = "192.168.20.201" };
        if (string.IsNullOrWhiteSpace(config.AddressConfigFile))
            config.AddressConfigFile = "plc-addresses.json";
        if (config.ScanIntervalMs < 50)
            config.ScanIntervalMs = 50;
        return config;
    }

    /// <summary>解析指定 PLC 是否使用模拟模式：单台配置优先，否则使用全局开关。</summary>
    public bool IsSimulation(PlcEndpointConfig endpoint)
        => endpoint.UseSimulation ?? UseSimulation;
}

/// <summary>单台 PLC 的连接参数。</summary>
public sealed class PlcEndpointConfig
{
    /// <summary>单台覆盖模拟开关；为空时使用全局 UseSimulation。</summary>
    public bool? UseSimulation { get; set; }

    public string Ip { get; set; } = "192.168.0.1";

    public int Port { get; set; } = 102;

    public short Rack { get; set; }

    public short Slot { get; set; }

    /// <summary>S7.Net CpuType 枚举名称，如 S71500、S71200、S7300、S7400。</summary>
    public string CpuType { get; set; } = "S71500";

    public int ReadTimeoutMs { get; set; } = 2000;

    public int WriteTimeoutMs { get; set; } = 2000;
}
