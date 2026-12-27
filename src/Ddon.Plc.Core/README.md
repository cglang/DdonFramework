# Ddon.Plc - PLC 内存镜像基础库

一个 PLC 一个镜像类：每个 PLC 建立独立的实体类并继承 `PlcMirrorBase`，通过属性上的 `[PlcPoint]` 标注点位地址与范围，静态类型直接读写点位，底层仍是 PLC 数据的内存镜像。

本目录包含：

```
DdonFramework/
├── src/Ddon.Plc.Core/                 通用 PLC 内存镜像基础库（与品牌无关）
│   ├── Attributes/PlcPointAttribute.cs
│   ├── Configuration/PlcAddressConfigLoader.cs
│   ├── PlcMirrorBase.cs               内存镜像基类、事件、扫描、配置重载
│   ├── PlcPointCompiler.cs            属性点位编译与协议无关校验
│   ├── IPlcAddressParser.cs           协议无关地址模型与地址解析接口
│   ├── PlcValueCodec.cs               类型编解码与大/小端处理
│   └── Transport/                     传输接口与模拟传输
├── src/Ddon.Plc.Siemens/              西门子实现（S7.Net 传输 + 西门子 DB 地址）
│   ├── SiemensPlcOptions.cs
│   ├── SiemensAddressParser.cs        西门子 DB 地址解析与协议校验
│   └── SiemensPlcTransport.cs
└── program/Ddon.Plc.Demo/             可运行示例（引用 Core 与 Siemens）
```

## 已实现能力

- **西门子地址解析**：`DB6010.DBD540`、`DB6010.DBW44`、`DB6010.DBX1.1`、`DB6010.DBB100`（由 `SiemensAddressParser` 负责，并校验 DB 号、位号范围以及 B/W/D 与类型的字节长度匹配）
- **属性标注点位**：`[PlcPoint("配置名称或直接地址", Length = ..., Encoding = "...")]`
- **配置文件名称映射地址**：支持 `plc-addresses.json` 的 `points` 或根对象映射
- **动态重载地址**：`ReloadAddressConfig()` / `ReloadAddressConfig(path)` / `ReloadAddresses(dict)`
- **静态类型属性**：`bool/byte/sbyte/short/ushort/int/uint/long/ulong/float/double/string/byte[]`
- **字符串自定义编码**：`ASCII`、`UTF8`、`Unicode`、`GBK` 等（内置注册 CodePages）
- **统一字节序开关**：`plc.Endian = PlcEndian.BigEndian / LittleEndian`
- **连接与配置**：Core 不做连接配置加载（避免协议泄漏），连接参数由协议包/宿主自行绑定（参考 Demo 的 `DemoPlcConnectionConfig` + `SiemensPlcTransportFactory`）；`PlcMirrorBase` 提供 `ConnectAsync` / `ConnectAndScanAsync` / `ScanAsync` / `DisconnectAsync`、`IsConnected`、`IsSimulation`、扫描后钩子 `OnScanCompleted()`
- **断线自动重连**（`SiemensPlcTransport`）：读写时发现未连接则按 `1s→2s→4s→8s→16s→30s` 指数退避自动重连；连接类异常会丢弃旧连接并立即重试一次；地址/配置类异常不重连；可通过 `SiemensPlcOptions.AutoReconnect` / `ReconnectMinDelayMs` / `ReconnectMaxDelayMs` 调整
- **内存镜像扫描**：`ScanAsync()` 一次扫描加载 PLC 数据，不触发状态更改事件；
  **首次扫描（含重载地址配置后的下一次扫描）默认完全静默**：不锁存变化、不派发 `[PlcOnChanged]` 处理方法
- **双帧数据与上升沿对比**：模型内部保存“当前读取到的 PLC 数据”和“上一次读取到的 PLC 数据”两份缓冲；
  - `GetPrevious<T>(name)`：读取上一次扫描到的 PLC 值
  - `GetCurrentAndPrevious<T>(name)`：同时读取当前镜像值与上一次 PLC 值
  - `IsRisingEdge<T>(name, targetValue)`：当前值等于目标值且上一次 PLC 值不等于目标值（如 0→1、非 3→3）
  - `IsRisingEdge(name)`：bool `false→true` 或数值递增
  - `IsRisingEdgeLatched<T>(name, targetValue)` / `TryConsumeRisingEdge<T>(name, targetValue)` / `AcknowledgeChanged(name)`：
    扫描时对比“当前帧 vs 上一帧 PLC 数据”并锁存变化，业务轮询可直接消费上升沿，无需自行缓存上一帧值
- **点位值变化事件 `[PlcOnChanged]`**：
  - 直接标注在 DeviceModel 的点位属性上，绑定当前类中的实例方法；扫描发现值变化时自动派发调用
  - 支持触发条件 `AnyChange`（默认）、`RisingEdge`、`FallingEdge`、`RisingTo`（配合 `TargetValue`）
  - `TriggerOnInitialScan = true` 可让该处理方法在首次扫描时也按触发条件派发；默认 `false`（首次扫描静默）
  - 支持签名：`M()`、`M(T newValue)`、`M(T oldValue, T newValue)`、`M(T oldValue, T newValue, CancellationToken)`，
    返回 `void` / `Task` / `ValueTask`
  - 方法在独立后台队列中串行执行（不占用扫描锁，可安全写 PLC / 访问数据库），异常通过 `HandlerError` 事件通知且不中断扫描
- **状态修改与事件订阅**：
  - 属性赋值：只修改镜像并触发 `PropertyChanged` / `PointChanged`
  - `WritePointAsync(name)`：把当前镜像值写入 PLC
  - `WriteAsync(value, name)`：写入 PLC、同步镜像并触发变化事件
  - `PlcPoint<T>` 包裹属性：属性声明为 `public PlcPoint<int> X => new(this);`，`模型.X.Value` 读镜像值，`await 模型.X.WriteAsync(值)` 直接写 PLC（镜像在下一次扫描时更新）
  - `plc.Subscribe<T>("属性名", (oldValue, newValue) => ...)` 强类型订阅
- **模拟传输层**：`SimulatedPlcTransport`，无 PLC 也可运行 Demo

## 使用方式

### 1. 定义一台 PLC 的镜像类

```csharp
public sealed class DemoLinePlc : PlcMirrorBase
{
    public DemoLinePlc(IPlcTransport transport, string configPath)
        : base(transport, configPath, PlcEndian.BigEndian)
    {
    }

    [PlcPoint("Auto1PlanWeight", Description = "自动1计划重量")]
    public int Auto1PlanWeight
    {
        get => Get<int>();
        set => Set(value);
    }

    [PlcPoint("RunFlag")]
    public bool RunFlag
    {
        get => Get<bool>();
        set => Set(value);
    }

    [PlcPoint("RecipeName", Length = 20, Encoding = "UTF8")]
    public string RecipeName
    {
        get => Get<string>();
        set => Set(value);
    }

    [PlcPoint("RfidBytes", Length = 10)]
    public byte[] RfidBytes
    {
        get => Get<byte[]>();
        set => Set(value);
    }

    // 也可以直接写地址，不走配置文件名称
    [PlcPoint("DB30.DBW10")]
    public ushort StatusWord
    {
        get => Get<ushort>();
        set => Set(value);
    }
}
```

#### 绑定点位值变化事件

```csharp
[PlcPoint("Auto1Error", Description = "自动1误差")]
[PlcOnChanged(nameof(OnAuto1ErrorChanged), Trigger = PlcChangeTrigger.RisingTo, TargetValue = (short)1)]
public short Auto1Error
{
    get => Get<short>();
    set => Set(value);
}

private async Task OnAuto1ErrorChanged(short oldValue, short newValue, CancellationToken ct)
{
    // PLC 扫描发现 Auto1Error 从非 1 变为 1 时自动执行
}
```

支持在同一个点位属性上叠加多个 `[PlcOnChanged]`（`AllowMultiple = true`）；处理方法不存在、签名不支持或 `RisingTo`
缺少/无法转换 `TargetValue` 时，会在构建镜像（编译点位）时直接抛出异常。

### 2. 配置文件

`plc-addresses.json`：

```json
{
  "points": {
    "Auto1PlanWeight": "DB6010.DBD540",
    "RunFlag": "DB30.DBX0.0",
    "RecipeName": "DB6010.DBB600",
    "RfidBytes": "DB6010.DBB620"
  }
}
```

### 3. 扫描、订阅与写入

```csharp
var transport = new SimulatedPlcTransport(); // 实际使用 new SiemensPlcTransport(options)
using var plc = new DemoLinePlc(transport, "plc-addresses.json");
await plc.ConnectAsync();

// 订阅变化
plc.PointChanged += (_, e) =>
    Console.WriteLine($"{e.PropertyName}: {e.OldValue} -> {e.NewValue} [{e.Source}]");
using var sub = plc.Subscribe<int>(
    nameof(DemoLinePlc.Auto1PlanWeight),
    (oldValue, newValue) => Console.WriteLine($"重量变化：{oldValue} -> {newValue}"));

// 扫描加载 PLC 数据（不触发变化事件）
await plc.ScanAsync();
Console.WriteLine(plc.Auto1PlanWeight);

// 双帧对比：当前镜像 vs 上一次扫描到的 PLC 数据
Console.WriteLine($"上一次 PLC 值 = {plc.GetPrevious<int>(nameof(DemoLinePlc.Auto1PlanWeight))}");
var (current, previous) = plc.GetCurrentAndPrevious<int>(nameof(DemoLinePlc.Auto1PlanWeight));
Console.WriteLine($"当前={current}，上一次={previous}");
if (plc.IsRisingEdge<short>(nameof(DemoLinePlc.Auto1Error), 1))
    Console.WriteLine("Auto1Error 从非 1 变为 1（上升沿）");

// 扫描已锁存上升沿，业务轮询可直接消费（无需自行缓存上一帧）
if (plc.TryConsumeRisingEdge<short>(nameof(DemoLinePlc.Auto1Error), 1))
    Console.WriteLine("消费到 Auto1Error 从非 1 变为 1 的上升沿");

// 修改镜像并触发事件（不写 PLC）
plc.Auto1PlanWeight = 23456;

// 把镜像值写回 PLC
await plc.WritePointAsync(nameof(DemoLinePlc.Auto1PlanWeight));

// 直接写入 PLC 并触发事件
await plc.WriteAsync("新配方", nameof(DemoLinePlc.RecipeName));

// 动态重载地址配置文件
plc.ReloadAddressConfig();
await plc.ScanAsync();

// 统一切换字节序
plc.Endian = PlcEndian.LittleEndian;
```

### 4. 连接真实西门子 PLC

Demo 的连接配置在 `demo/Ddon.Plc.Demo/plc-config.json`：

```json
{
  "useSimulation": true,
  "ip": "192.168.20.21",
  "port": 102,
  "rack": 0,
  "slot": 0,
  "cpuType": "S71500",
  "readTimeoutMs": 2000,
  "writeTimeoutMs": 2000
}
```

- `useSimulation = true`：使用 `SimulatedPlcTransport` 运行完整 Demo；
- `useSimulation = false`：按配置的 IP/端口/Rack/Slot/CPU 使用 `SiemensPlcTransport` 连接真实 PLC，并执行完整 Demo（包含读写、事件、字节序、配置重载等全部步骤）。

手动创建传输层的示例：

```csharp
var transport = new SiemensPlcTransport(new SiemensPlcOptions
{
    Ip = "192.168.20.21",
    Port = 102,
    Rack = 0,
    Slot = 0,
    CpuType = "S71500",
});
using var plc = new DemoLinePlc(transport, "plc-addresses.json");
await plc.ConnectAsync();
await plc.ScanAsync();
```

### 5. 依赖注入注册（西门子）

```csharp
// appsettings.json：每台 PLC 一个配置节点（连接参数 + 点位配置路径 + 扫描间隔）
// "LinePlc": { "UseSimulation": false, "Ip": "192.168.0.1", "Rack": 0, "Slot": 1,
//              "AddressConfigPath": "plc-addresses.json", "ScanIntervalMs": 100, "AutoConnect": true }

services.AddSiemensPlc<DemoLinePlc>("LinePlc"); // 配置从容器中的 IConfiguration 读取 "LinePlc" 节点
```

- 模型以单例注册，并注册后台服务：`AutoConnect`（默认 true）为 true 时启动即连接，断开后自动重连；之后按 `ScanIntervalMs` 循环 `ScanAsync`；失败只记录日志并 1 秒后重试。宿主停止时主动断开连接。
- 日志：DI 注册时自动调用 `plc.AttachLogger(logger)`，点位读取/镜像写入记 Debug，PLC 写入记 Information，变化处理异常记 Error；需要自定义时可继续订阅 `PointAccessed` / `HandlerError`。
- 模型类需提供构造函数 `(IPlcTransport transport, string addressConfigPath)`。
- 配置字段见 `SiemensPlcHostOptions`（继承 `SiemensPlcOptions`）。

## 运行 Demo

```bash
cd DdonFramework
dotnet run --project program/Ddon.Plc.Demo
```

Demo 已覆盖：DI 注册与后台扫描、扫描静默加载、属性本地修改事件、写入 PLC、外部变化扫描、大/小端切换、UTF8/ASCII 字符串、byte[]、配置文件地址动态重载及点位映射打印，所有断言校验通过。
