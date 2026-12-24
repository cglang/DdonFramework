using System.Buffers.Binary;
using System.Text;
using Ddon.Plc.Core;
using Ddon.Plc.Demo;
using Ddon.Plc.Siemens;
using Ddon.Plc.Core.Transport;

Console.OutputEncoding = Encoding.UTF8;
Console.WriteLine("=== 西门子 PLC 内存镜像基础库 Demo ===");
Console.WriteLine();

var configPath = Path.Combine(AppContext.BaseDirectory, "plc-addresses.json");
var plcConfigPath = Path.Combine(AppContext.BaseDirectory, "plc-config.json");
var plcConfig = DemoPlcConnectionConfig.Load(plcConfigPath);

Console.WriteLine($"PLC 连接配置：IP={plcConfig.Ip}:{plcConfig.Port}，Rack={plcConfig.Rack}，Slot={plcConfig.Slot}，CPU={plcConfig.CpuType}，模拟模式={plcConfig.UseSimulation}");
Console.WriteLine();

SimulatedPlcTransport? simulated = null;
IPlcTransport transport;
if (plcConfig.UseSimulation)
{
    simulated = new SimulatedPlcTransport(new SiemensAddressParser());
    SeedPlcData(simulated);
    simulated.SeedBytes("DB6010", 760, Int32BigEndian(88888));
    transport = simulated;
}
else
{
    transport = new SiemensPlcTransport(plcConfig.ToSiemensOptions());
}

using var plc = new DemoLinePlc(transport, configPath);

var allEvents = new List<string>();
var weightEvents = new List<string>();

plc.PointChanged += (_, e) =>
{
    allEvents.Add($"{e.PropertyName}: {FormatValue(e.OldValue)} -> {FormatValue(e.NewValue)} (来源={e.Source})");
    Console.WriteLine($"[事件 PointChanged] {e.PropertyName} [{e.Address}] {FormatValue(e.OldValue)} -> {FormatValue(e.NewValue)}，来源={e.Source}");
};
plc.PropertyChanged += (_, e) => Console.WriteLine($"[事件 PropertyChanged] {e.PropertyName}");
using var subscription = plc.Subscribe<int>(
    nameof(DemoLinePlc.Auto1PlanWeight),
    (oldValue, newValue) => weightEvents.Add($"{oldValue} -> {newValue}"));

Console.WriteLine("1. 连接并首次扫描（扫描不会触发状态更改事件）");
await plc.ConnectAsync();

var scanEventCountBefore = allEvents.Count;
await plc.ScanAsync();
Console.WriteLine($"   Auto1PlanWeight = {plc.Auto1PlanWeight}");
Console.WriteLine($"   Auto1Error      = {plc.Auto1Error}");
Console.WriteLine($"   RunFlag         = {plc.RunFlag}");
Console.WriteLine($"   LineName        = {plc.LineName}");
Console.WriteLine($"   Temperature     = {plc.Temperature}");
Console.WriteLine($"   RecipeName      = {plc.RecipeName}");
Console.WriteLine($"   RfidBytes       = {Convert.ToHexString(plc.RfidBytes)}");
Console.WriteLine($"   StatusWord      = {plc.StatusWord} (直接地址 DB30.DBW10)");
Check(allEvents.Count == scanEventCountBefore, "首次扫描不应触发任何状态更改事件");
await Task.Delay(100);
Check(plc.WeightChangeHandlerCount == 0, "首次扫描默认不应派发 [PlcOnChanged] 处理方法");
Check(plc.StatusWordInitialScanCount == 1, "显式 TriggerOnInitialScan=true 时首次扫描应派发 [PlcOnChanged] 处理方法");
Check(!plc.IsRisingEdgeLatched<bool>(nameof(DemoLinePlc.RunFlag), true), "首次扫描不应锁存变化");
if (plcConfig.UseSimulation)
{
    Check(plc.Auto1PlanWeight == 12345, "首次扫描应读取到 Auto1PlanWeight=12345");
}
Console.WriteLine($"   扫描后事件总数 = {allEvents.Count}（未触发事件，符合预期）");
Console.WriteLine();


Console.WriteLine("2. 属性赋值（只修改镜像，触发变化事件，不写 PLC）");
var rawWeightBeforeLocalSet = DecodeInt32BigEndian(await transport.ReadBytesAsync("DB6010", 540, 4));
plc.Auto1PlanWeight = 23456;
Check(weightEvents.Count == 1, "属性赋值应触发强类型订阅事件");
var rawWeightAfterLocalSet = DecodeInt32BigEndian(await transport.ReadBytesAsync("DB6010", 540, 4));
Check(rawWeightAfterLocalSet == rawWeightBeforeLocalSet, "属性赋值不应直接写 PLC");
Console.WriteLine($"   PLC 原始值仍为 = {rawWeightAfterLocalSet}");
Console.WriteLine();

Console.WriteLine("3. 将镜像值写入 PLC（WritePointAsync）");
await plc.WritePointAsync(nameof(DemoLinePlc.Auto1PlanWeight));
var rawWeightAfterWrite = DecodeInt32BigEndian(await transport.ReadBytesAsync("DB6010", 540, 4));
Check(rawWeightAfterWrite == 23456, "WritePointAsync 应把当前镜像值写入 PLC");
Console.WriteLine($"   PLC 原始值变为 = {rawWeightAfterWrite}");
Console.WriteLine();

Console.WriteLine("4. WriteAsync 直接写 PLC 并触发事件");
await plc.WriteAsync((short)-345, nameof(DemoLinePlc.Auto1Error));
Check(DecodeInt16BigEndian(await transport.ReadBytesAsync("DB6010", 544, 2)) == -345, "WriteAsync 应写入 PLC");
Console.WriteLine($"   Auto1Error = {plc.Auto1Error}");
await plc.WriteAsync(true, nameof(DemoLinePlc.RunFlag));
Console.WriteLine($"   RunFlag    = {plc.RunFlag}");
Console.WriteLine();

Console.WriteLine("5. 模拟外部 PLC 改变后扫描（扫描静默更新，不触发事件）");
await transport.WriteBytesAsync("DB6010", 540, Int32BigEndian(54321));
var eventCountBeforeRescan = allEvents.Count;
await plc.ScanAsync();
Check(plc.Auto1PlanWeight == 54321, "扫描应加载 PLC 最新值 54321");
Check(allEvents.Count == eventCountBeforeRescan, "扫描加载 PLC 数据不应触发状态更改事件");
Console.WriteLine($"   Auto1PlanWeight = {plc.Auto1PlanWeight}，事件总数保持 {allEvents.Count}（未触发，符合预期）");
Console.WriteLine();

Console.WriteLine("6. 统一字节序切换（大端 / 小端）");
plc.ReloadAddressConfig(configPath);
await plc.ScanAsync();
plc.Endian = PlcEndian.BigEndian;
Console.WriteLine($"   BigEndian    => Auto1PlanWeight = {plc.Auto1PlanWeight}");
plc.Endian = PlcEndian.LittleEndian;
Console.WriteLine($"   LittleEndian => Auto1PlanWeight = {plc.Auto1PlanWeight}");
plc.Endian = PlcEndian.BigEndian;
Console.WriteLine();

Console.WriteLine("7. 字符串自定义编码与 byte[] 读写");
await plc.WriteAsync("新配方-B", nameof(DemoLinePlc.RecipeName));
Check(plc.RecipeName == "新配方-B", "UTF8 字符串写入后读取应一致");
Console.WriteLine($"   RecipeName(UTF8) = {plc.RecipeName}");
await plc.WriteAsync("LINE-02", nameof(DemoLinePlc.LineName));
Console.WriteLine($"   LineName(ASCII)  = {plc.LineName}");

var newRfid = new byte[] { 0x31, 0x31, 0x30, 0x33, 0x30, 0x34, 0x30, 0x32, 0x30, 0x30 };
await plc.WriteAsync(newRfid, nameof(DemoLinePlc.RfidBytes));
Console.WriteLine($"   RfidBytes        = {Convert.ToHexString(plc.RfidBytes)}");
Console.WriteLine();

Console.WriteLine("8. 动态重新加载地址配置文件（把 Auto1PlanWeight 改到 DB6010.DBD760）");
var tempConfigPath = Path.Combine(Path.GetTempPath(), $"plc-addresses-{Guid.NewGuid():N}.json");
var originalJson = await File.ReadAllTextAsync(configPath);
await File.WriteAllTextAsync(tempConfigPath, originalJson.Replace("DB6010.DBD540", "DB6010.DBD760"));
await transport.WriteBytesAsync("DB6010", 760, Int32BigEndian(88888));
try
{
    plc.ReloadAddressConfig(tempConfigPath);
    await plc.ScanAsync();
    Check(plc.Auto1PlanWeight == 88888, "重载配置后应从新地址 DB6010.DBD760 读取 88888");
    Console.WriteLine($"   重载后 Auto1PlanWeight = {plc.Auto1PlanWeight}（来自新地址 DB6010.DBD760）");

    plc.ReloadAddressConfig(configPath);
    await plc.ScanAsync();
    Console.WriteLine($"   恢复原配置后 Auto1PlanWeight = {plc.Auto1PlanWeight}（来自 DB6010.DBD540）");
}
finally
{
    if (File.Exists(tempConfigPath)) File.Delete(tempConfigPath);
}
Console.WriteLine();

Console.WriteLine("9. 当前镜像与上一次 PLC 数据对比（上升沿检测）");
await transport.WriteBytesAsync("DB6010", 544, Int16BigEndian(0));
await plc.ScanAsync();
await transport.WriteBytesAsync("DB6010", 544, Int16BigEndian(1));
await plc.ScanAsync();
Check(plc.Auto1Error == 1, "扫描后当前镜像应为 1");
Check(plc.GetPrevious<short>(nameof(DemoLinePlc.Auto1Error)) == 0, "上一次 PLC 数据应为 0");
Check(plc.IsRisingEdge<short>(nameof(DemoLinePlc.Auto1Error), 1), "0->1 应检测为上升沿");
await Task.Delay(100);
Check(plc.Auto1ErrorChanges.Count == 1 && plc.Auto1ErrorChanges[0] == (0, 1),
    "[PlcOnChanged] 0->1 应自动调用绑定方法并收到旧值/新值");
var (errorCurrent, errorPrevious) = plc.GetCurrentAndPrevious<short>(nameof(DemoLinePlc.Auto1Error));
Check(errorCurrent == 1 && errorPrevious == 0, "GetCurrentAndPrevious 应返回当前 1、上一次 0");
Console.WriteLine($"   Auto1Error 当前={errorCurrent}，上一次 PLC={errorPrevious}，IsRisingEdge={plc.IsRisingEdge<short>(nameof(DemoLinePlc.Auto1Error), 1)}");

await plc.ScanAsync();
Check(!plc.IsRisingEdge<short>(nameof(DemoLinePlc.Auto1Error), 1), "未再次变化时不应再检测为上升沿");
Check(plc.GetPrevious<short>(nameof(DemoLinePlc.Auto1Error)) == 1, "再次扫描后上一次 PLC 数据应更新为 1");
await Task.Delay(100);
Check(plc.Auto1ErrorChanges.Count == 1, "值未变化时不应重复触发 [PlcOnChanged] 处理方法");
Console.WriteLine($"   再次扫描（值未变化）：IsRisingEdge={plc.IsRisingEdge<short>(nameof(DemoLinePlc.Auto1Error), 1)}，上一次 PLC={plc.GetPrevious<short>(nameof(DemoLinePlc.Auto1Error))}");
Console.WriteLine();

Console.WriteLine("10. 点位映射信息");
foreach (var info in plc.GetPointInfos())
{
    Console.WriteLine($"   {info.PropertyName,-16} {info.ConfigKey,-16} -> {info.Address,-14} 类型={info.PropertyType,-7} 长度={info.Length,-3} 编码={info.Encoding}");
}
Console.WriteLine();

Console.WriteLine("=== Demo 全部校验通过 ===");

static void SeedPlcData(SimulatedPlcTransport transport)
{
    transport.SeedBytes("DB6010", 540, Int32BigEndian(12345));
    transport.SeedBytes("DB6010", 544, Int16BigEndian(-12));
    transport.SeedBytes("DB6010", 560, SingleBigEndian(36.5f));
    transport.SeedBytes("DB6010", 600, Pad(Encoding.UTF8.GetBytes("配方A-2026"), 20));
    transport.SeedBytes("DB6010", 620, new byte[] { 0x31, 0x30, 0x32, 0x30, 0x33, 0x30, 0x31, 0x30, 0x30, 0x30 });

    // DB30.DBX0.0 = true
    transport.SeedBytes("DB30", 0, new byte[] { 0x01 });
    // DB30.DBB20 起 16 字节 ASCII
    transport.SeedBytes("DB30", 20, Pad(Encoding.ASCII.GetBytes("LINE-01"), 16));
    // DB30.DBW10 = 258
    transport.SeedBytes("DB30", 10, Int16BigEndian(258));
}

static byte[] Int16BigEndian(short value)
{
    var bytes = new byte[2];
    BinaryPrimitives.WriteInt16BigEndian(bytes, value);
    return bytes;
}

static byte[] Int32BigEndian(int value)
{
    var bytes = new byte[4];
    BinaryPrimitives.WriteInt32BigEndian(bytes, value);
    return bytes;
}

static byte[] SingleBigEndian(float value)
{
    var bytes = new byte[4];
    BinaryPrimitives.WriteInt32BigEndian(bytes, BitConverter.SingleToInt32Bits(value));
    return bytes;
}

static short DecodeInt16BigEndian(byte[] bytes)
    => BinaryPrimitives.ReadInt16BigEndian(bytes);

static int DecodeInt32BigEndian(byte[] bytes)
    => BinaryPrimitives.ReadInt32BigEndian(bytes);

static byte[] Pad(byte[] source, int length)
{
    var result = new byte[length];
    Buffer.BlockCopy(source, 0, result, 0, Math.Min(source.Length, length));
    return result;
}

static string FormatValue(object? value)
{
    if (value is null) return "null";
    if (value is byte[] bytes) return "0x" + Convert.ToHexString(bytes);
    if (value is bool b) return b ? "true" : "false";
    return value.ToString() ?? string.Empty;
}

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException("校验失败：" + message);
}
