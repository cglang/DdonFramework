# Ddon.VitrinPLC — PLC 统一内存镜像框架

## 架构总览

```
┌─────────────────────────────────────────────────┐
│  业务层  UI / MES / SCADA / Dashboard           │
│  ↓ 多 PLC: 注入 IPlcHub → .For("name")         │
├─────────────────────────────────────────────────┤
│  Tag API 层  TagService                         │
│  ├── Get<T>    → 读内存镜像（无 IO）             │
│  ├── SetAsync  → 直接写 PLC + 返回 WriteResult   │
│  └── Subscribe → 注册变化回调                   │
├─────────────────────────────────────────────────┤
│  内存镜像层  PlcMemoryMirror（只读）             │
│  DB1 → byte[512]   DB2 → byte[256]              │
│  M   → byte[2048]  D   → byte[20000]            │
├─────────────────────────────────────────────────┤
│  同步引擎  PlcSyncEngine                        │
│  每 200ms：读PLC → 替换Mirror → 检测变化 → 通知  │
├─────────────────────────────────────────────────┤
│  协议层  IPlcClient                             │
│  SiemensClient │ MitsubishiClient │ OmronClient  │
│  （或外部自定义实现）                            │
└─────────────────────────────────────────────────┘
```

## 四大设计原则

| # | 原则 | 说明 |
|---|------|------|
| 1 | PLC 是真实源 | 任何状态最终以 PLC 当前值为准 |
| 2 | 内存镜像只读 | 业务写操作不修改本地镜像 |
| 3 | 写入立即下发 | `SetAsync` 直接写 PLC，不经过镜像 |
| 4 | 下周期再反映 | UI 在 200ms 后才看到新值，是刻意的延迟换一致性 |

---

## 多 PLC 模式（AddVitrinPlc）

适合同时连接多台不同品牌 PLC 的场景，注入 `IPlcHub` 按名称访问各台 PLC。

每台 PLC 拥有**独立**的 SyncEngine、MemoryMirror 和 TagService，互不干扰。

### 注册

```csharp
services.AddVitrinPlc(builder =>
{
    // 西门子
    builder.AddSiemens("main",
        c => { c.Ip = "192.168.1.10"; c.Port = 102; },
        h =>
        {
            h.ScanInterval = 200;
            h.MapTag("Temp",  "DB1.DBD0",    PlcDataType.Float);
            h.MapTag("Run",   "DB1.DBX10.0", PlcDataType.Bool);
        });

    // 三菱
    builder.AddMitsubishi("sub",
        c => { c.Ip = "192.168.1.20"; },
        h =>
        {
            h.ScanInterval = 500;
            h.MapTag("Speed",  "D100", PlcDataType.Int16);
            h.MapTag("Alarm",  "M200", PlcDataType.Bool);
        });

    // 欧姆龙
    builder.AddOmron("omron",
        c => { c.Ip = "192.168.1.30"; c.Port = 9600; },
        h =>
        {
            h.MapTag("Pressure", "D50", PlcDataType.Float);
        });
});
```

### 使用

```csharp
public class MyService(IPlcHub hub)
{
    public void Read()
    {
        float temp  = hub.For("main").Get<float>("Temp");
        short speed = hub.For("sub").Get<short>("Speed");
    }

    public async Task WriteAsync()
    {
        await hub.For("main").SetAsync("Run", true);
    }

    public void Watch()
    {
        hub.For("sub").Subscribe<short>("Speed", v => Console.WriteLine($"速度: {v}"));
    }

    public void ListAll()
    {
        foreach (var name in hub.Names)
            Console.WriteLine($"已注册 PLC: {name}");
    }
}
```

---

## 接入自定义 PLC 客户端

实现 `IPlcClient` 接口，然后通过以下任一方式注册。

### 方式一：直接传入实例

```csharp
var myClient = new MyCustomPlcClient("192.168.1.100");

services.AddVitrinPlc(builder =>
{
    builder.AddClient("custom", myClient, h =>
    {
        h.ScanInterval = 300;
        h.MapTag("Valve", "X0", PlcDataType.Bool);
        h.MapTag("Flow",  "D0", PlcDataType.Float);
    });
});
```

### 方式二：实现 IPlcClientFactory（推荐，支持延迟创建）

```csharp
// 1. 实现工厂
public class MyPlcClientFactory : IPlcClientFactory
{
    private readonly string _ip;

    public MyPlcClientFactory(string ip) => _ip = ip;

    public IPlcClient Create(string name) => new MyCustomPlcClient(name, _ip);
}

// 2. 注册
services.AddVitrinPlc(builder =>
{
    builder.AddClientFactory("custom", new MyPlcClientFactory("192.168.1.100"), h =>
    {
        h.MapTag("Valve", "X0", PlcDataType.Bool);
    });
});
```

### IPlcClient 接口定义

```csharp
public interface IPlcClient : IDisposable
{
    string Name { get; }
    bool IsConnected { get; }
    Task ConnectAsync(CancellationToken ct = default);
    Task DisconnectAsync(CancellationToken ct = default);
    Task<byte[]> ReadBytesAsync(string area, int start, int length, CancellationToken ct = default);
    Task WriteBytesAsync(string address, byte[] data, CancellationToken ct = default);
}
```

---

## 支持地址格式

| 品牌 | 示例地址 | 说明 |
|------|----------|------|
| 西门子 | `DB1.DBD0` | DB 块双字（Float/Int32） |
| 西门子 | `DB1.DBX10.5` | DB 块第 10 字节第 5 位 |
| 西门子 | `DB1.DBW4` / `DB1.DBB8` | DB 块字 / 字节 |
| 三菱 | `D100` / `M200` / `X0` / `Y0` | D/M/X/Y 区 |
| 欧姆龙 | `D100` / `W0` / `CIO0` | DM/W/CIO 区 |
| Modbus | `400001` / `000001` | 保持寄存器/线圈 |

> 字符串：`PlcDataType.String` 恒为 **ASCII 定长**。西门子 `STRING` 结构（2 字节头）、`WString`、UTF-8 等编码不在框架内处理 —— 需要时按 `Byte` 点位读写，或用 `session.Mirror.GetRegion(regionKey)` 取原始字节自行解码。
> 字节序：`EndianFormat` 对**所有多字节类型语义统一**（`ABCD` 全大端、`DCBA` 全小端），按整型配对即可，浮点自动跟随。
> Bool 写入：Client 若实现可选能力接口 `IPlcBitWriter`（如 `SiemensClient` 用 S7 原子位写）则按位下发；否则回退为按**整字节**下发（读镜像旧字节 → 只改目标位 → 写回 1 字节）。两种路径都请避免上位机与 PLC 同时写同一字节。
>
> 西门子当前**只支持 DB 块**，`M` / `I` / `Q` / `T` / `C` / `PI` 区域已移除，写入这些地址会在注册阶段直接抛 `NotSupportedException`。
> 多 DB 块（`DB100` / `DB200` / `DB300` …）天然支持：每个 DB 独立成一个镜像区域，各发一次读取请求。

## 写入时序

```
t=0ms   SetAsync("Run", true)
         └→ 直接写 PLC
         └→ Mirror.Run = false（不变）
         └→ 返回 WriteResult { Success=true, NeedConfirmByScan=true }

t=200ms  SyncEngine.ScanOnce()
         └→ 读 PLC → PLC.Run = true
         └→ Mirror.Run = true（更新）
         └→ ChangeNotifier → Subscribe 回调触发
```

## 断线与超时

- **自动重连**：链路断开（协议层实现可选接口 `IPlcFailureClassifier` 判定为 `Connection`）后进入重连状态机，退避 1s→2s→4s→8s→16s→30s（封顶），每轮最多尝试一次；`IPlcSyncEngine.IsLinkDown` 可查。
- **配置错误不重连**：`WrongVarFormat` 等按 `Configuration` 分类，只隔离该区域，其它区域继续刷新。
- **单轮预算**：`h.ScanTimeout = 1000`（毫秒，0=不限制）—— 超预算即跳过本轮剩余区域，避免一个 DB 卡死拖垮整轮。
- **超时**：`SiemensOptions.ReadTimeout / WriteTimeout`（默认 2000ms）替代 S7.Net 的 10000ms 默认值；连接阶段支持 `CancellationToken`。

## 不适用场景

> ⚠️ 此架构**不适合**以下场景，这些必须在 PLC 本地执行：
> - 高频运动控制
> - 毫秒级联锁
> - 安全停机控制（SIL）
