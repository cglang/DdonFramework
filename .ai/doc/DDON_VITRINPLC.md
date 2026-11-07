# Ddon.VitrinPLC — PLC 统一内存镜像框架（工作原理分析）

> 分析对象：`src/Ddon.VitrinPLC`（50 个源文件 / 约 3100 行，net8.0）
> 分析依据：源码逐文件通读（2026-07 之后的版本，含 `Clients/Mitsubishi/McProtocol*`）
> 最近变更：**P1 编译期解析（CompiledTag）+ P2 读取规划下沉（IPlcReadPlanner）**，见 §18
> 核验方式：下文所有结论均可定位到 `文件:行号`；标注 ⚠️ 的为代码事实层面的缺陷，标注 ❓ 的为未验证实现

---

## 1. 一句话原理

> **用「周期批量读 + 本地内存镜像 + 新旧快照差分」把 PLC 的字节内存变成可零延迟读取的 .NET 对象视图；写操作绕过镜像直接下发 PLC，下一扫描周期再由镜像"确认"生效。**

具体拆成 5 步循环：

```
① 按区域(RegionKey)把 Tag 分组          → ② 每个区域算出一个字节窗口 [minOff, maxOff)
③ 一次批量读 PLC 拿到窗口字节             → ④ 原子替换镜像 + 与旧快照逐 Tag 比对
⑤ 有差异 → 触发订阅回调 / ScanCompleted  → 200ms 后再来一次
```

这是典型的**数字孪生/镜像模型**（PLC 为唯一事实源，本地只做投影），不是"读缓存"，因为镜像永远被整体替换而不是增量合并。

---

## 2. 定位与使用方

| 项 | 内容 |
|---|---|
| 项目类型 | 类库（`Ddon.VitrinPLC`），NuGet 包 + `GeneratePackageOnBuild` |
| 目标框架 | `net8.0` |
| 外部依赖 | `S7netplus`（西门子）、`Microsoft.Extensions.{Hosting.Abstractions,DI,Logging.Abstractions,Options.ConfigurationExtensions}`、`System.Text.Json` |
| 主要使用方 | `program/VitrinRuntime/VitrinRuntime.Desktop`（Avalonia 上位机运行时） |
| 定位 | 上位机/HMI/MES 侧的 PLC 数据总线：读多写少、秒级/百毫秒级、允许一个扫描周期的延迟 |

**不负责**：运动控制、毫秒级联锁、SIL 安全逻辑 —— 这些必须在 PLC 内部完成。

---

## 3. 分层结构

```
┌──────────────────────────────────────────────────────────────────┐
│ L4 业务层      IPlcHub.For("plcName") → IPlcSession               │
│                Get<T>() / SetAsync() / Subscribe<T>()             │
├──────────────────────────────────────────────────────────────────┤
│ L3 镜像层      PlcMemoryMirror : IPlcMemoryMirror                 │
│                RegionKey → MemoryRegion → BufferSlice(byte[])     │
│                Version / LastUpdateTime / ApplySnapshot(原子替换)  │
├──────────────────────────────────────────────────────────────────┤
│ L2 同步层      PlcSyncEngine : IPlcSyncEngine                     │
│                后台 while 循环：ScanOnceAsync()，默认 200ms       │
│                只执行计划：Planner.Plan(tags) → 读 → 替换 → 差分  │
├──────────────────────────────────────────────────────────────────┤
│ L1 协议层      IPlcClient + IPlcAddressParser + IPlcReadPlanner   │
│                SiemensClient / MitsubishiClient / McProtocolClient │
│                OmronClient / 自定义实现                            │
│                ★ 寻址语法、窗口对齐、分块上限 全部由这一层决定     │
└──────────────────────────────────────────────────────────────────┘
        支撑：TagRegistry（Tag 编译表，注册时 parse 一次 → CompiledTag）、
              ChangeNotifier（订阅分发）、PlcCodec + PlcByteSize（字节↔值）、
              BlockReadPlanner（默认读取规划）、PlcServiceFactory（对象图装配）
```

数据流严格单向：**PLC → Client → Mirror → Session → 业务**；写操作是旁路：**Session → Client → PLC**（不进镜像）。

### 目录与文件职责

| 路径 | 职责 |
|---|---|
| `Abstractions/` (12 个文件) | **必需**：`IPlcHub`、`IPlcSession`、`IPlcMemoryMirror`、`IPlcSyncEngine`、`IPlcClient`、`IPlcClientFactory`、`IPlcAddressParser`、`IPlcReadPlanner`、`ITagRegistry`、`IChangeNotifier`；**可选能力**：`IPlcBitWriter`（按位写）、`IPlcFailureClassifier`（链路/配置错误分类） |
| `Models/` (10 个) | `TagDefinition`、**`CompiledTag`（Tag + 已解析地址 + 字节数，唯一向下传递的 Tag 形态）**、`PlcDataType`、`EndianFormat`、`ParsedAddress`、`MemoryRegion`、`MemoryRegionInfo`、`RegionConfig`、`TagChange`、`WriteResult`、`ScanCompletedEventArgs` |
| `SyncEngine/` | `PlcSyncEngine`（扫描主循环，只做编排：连接状态机 + 执行计划 + 区域隔离 + 差分） |
| `TagEngine/` | `PlcSession`（业务入口）、`TagRegistry`（ConcurrentDictionary）、`ChangeNotifier`（订阅分发） |
| `Clients/` | `SiemensClient`(S7.Net)、`MitsubishiClient`(手写 MC 3E，Builder 用此实现)、`OmronClient`(手写 FINS/TCP)、`Clients/Mitsubishi/`(另一套 MC 1E/3E/4E 协议族，VitrinRuntime 用此实现) |
| `AddressParsers/` | Siemens / Mitsubishi / Omron / Modbus 四种地址解析器（随 Client 注入，**每台 PLC 可有不同语法**）；只在两个边界被调用，见 §10 |
| 根目录 | `VitrinPlcBuilder`（注册 DSL）、`PlcHub`、`PlcMemoryMirror`、`PlcServiceFactory`、`PlcHostOptions`、`BlockReadPlanner`（默认 `IPlcReadPlanner`）、`PlcCodec`、`PlcByteSize`、`BufferSlice`、`VitrinPlcHostedService`、`PlcMirrorServiceCollectionExtensions` |

---

## 4. 启动链路（谁在什么时候 new 了什么）

```
services.AddVitrinPlc(b => {...})                      PlcMirrorServiceCollectionExtensions:17
  ├─ 立即执行 configure(builder)  → 收集 List<PlcHostDescriptor>
  │     descriptor = { Name, Func<IServiceProvider,IPlcClient> ClientFactory, PlcHostOptions }
  │     ★ 客户端是「延迟工厂」，此时不连 PLC
  ├─ AddSingleton<PlcHub>(sp => ...)                   ← 首次解析时才真正构造
  │     foreach descriptor:
  │        client = descriptor.ClientFactory(sp)       ★ 需要 ILoggerFactory
  │        group  = PlcServiceFactory.Build(client, descriptor.Options, sp)
  │        sessions[name] = group.Session
  │        engines[name]  = group.Engine
  │     return new PlcHub(sessions, engines, sp)
  ├─ AddSingleton<IPlcHub>(sp => sp.GetRequiredService<PlcHub>())
  └─ AddHostedService<VitrinPlcHostedService>()        ← Host 启动时调用 hub.StartAllAsync()
```

`PlcServiceFactory.Build`（PlcServiceFactory.cs:11）为**每台 PLC 建一套完全独立的对象图**：

```
TagRegistry(client.Parser)                            ← ★ Parser 只在这里出现（编译边界）
  └─ Register(options.Tags) → CompiledTag（parse + 计算字节数，只做一次）
  ↓
PlcMemoryMirror(options.Endian)                        ← 不再依赖 Parser
  ├─ register(options.Regions)                        ← ⚠️ 只取 Key/Area，Start/Length 仍被丢弃
  └─ register(每个 CompiledTag 的 RegionKey/Area)      ← 重复注册会被 try/catch 吞掉
  ↓
ChangeNotifier
  ↓
PlcSyncEngine(client, mirror, registry, notifier, options.ScanInterval, logger)   ← ActivatorUtilities
PlcSession   (registry, mirror, notifier, client, options.Endian, logger)
```

> `PlcSyncEngine` / `PlcMemoryMirror` / `PlcSession` **都不再持有 `IPlcAddressParser`**：热路径上零地址解析。

> 多 PLC 的隔离点：**Registry / Mirror / Notifier / Engine / Session 五件套各自一份**，不同 PLC 之间不共享任何状态（除了日志与 `IServiceProvider`）。

`VitrinPlcHostedService` 只做两件事：`StartAsync → hub.StartAllAsync()`、`StopAsync → hub.StopAllAsync()`（VitrinPlcHostedService.cs:14/17）。

⚠️ `StartAllAsync` 是**串行 await**（PlcHub.cs:69）。任何一台 PLC 的 `ConnectAsync` 抛异常，异常会冒泡到 `IHostedService.StartAsync` → **整个宿主启动失败，后面排队的 PLC 根本不会启动**。

---

## 5. 内存镜像的关键：`BufferSlice` 的 offset 语义

这是理解整个框架的地基，容易误解：

```csharp
public sealed class BufferSlice            // BufferSlice.cs
{
    private readonly byte[] _data;
    private readonly int _offset;          // 该字节段在「区域坐标」中的起始偏移

    public int Length => _data.Length;     // 长度只属于 _data，不含 offset
    public byte ReadByte(int index)        // index 是区域绝对偏移，内部减 _offset
        => (uint)(index - _offset) < (uint)_data.Length ? _data[index - _offset] : (byte)0;
    public byte[] ReadBytes(int index, int count)  // 越界部分补 0，不抛异常
}
```

含义：**`BufferSlice` 不只是"一段字节"，而是"区域中 [offset, offset+Length) 这一段字节的窗口"**。所有 Tag 的 `ParsedAddress.ByteOffset` 都是区域绝对偏移，直接用来索引，越界自动读 0 —— 因此**镜像不必是完整区域，只需要覆盖 Tag 窗口**。

`MemoryRegion`（Models/MemoryRegion.cs）用 `ReaderWriterLockSlim` 保护引用替换：

```csharp
public BufferSlice Replace(BufferSlice newData)  // 写锁内换引用，O(1)
public byte[] GetSnapshot()                      // 读锁内 Clone（当前没人调用）
```

`PlcMemoryMirror.ApplySnapshot`（PlcMemoryMirror.cs:33）在替换后 `Interlocked.Increment(ref _version)` 并刷新 `LastUpdateTime`，这就是 `Version` / `LastUpdateTime` 两个健康度指标的来源（VitrinRuntime 用它判断"是否已连上"）。

⚠️ **区域初始状态是空快照**：`RegisterRegion` 建的是 `new BufferSlice([], 0)`，即 `Length == 0`。首次扫描完成前 `Get<T>()` 全部返回 `0/false/""`（ReadByte 越界返回 0），不会抛异常 —— 这也是"未连接时读到全 0"的根因。
✅ `MemoryRegion.StartOffset` 现在跟随快照（`_data.Offset`），`GetRegionInfo()` 会返回真实窗口起点（P2 之后镜像层能拿到对齐后的 offset）。

---

## 6. 扫描循环（核心算法）

`PlcSyncEngine.RunLoopAsync`（PlcSyncEngine.cs:69）：

```
while (!ct.IsCancellationRequested)
{
    sw = Stopwatch.StartNew();
    try { await ScanOnceAsync(ct); } catch (Exception e) { LogWarning; }   // 单周期失败不退出
    delay = ScanInterval - sw.Elapsed; if (delay > 0) await Task.Delay(delay);
}
```

即**固定周期（默认 200ms）**而非固定间隔：扫描耗时会从等待中扣除，保证节奏。

每轮开始先走**连接状态机**（`EnsureLinkAsync`）：链路正常才扫描；处于断线状态时按 1s→2s→4s→8s→16s→30s 指数退避重连（每轮最多尝试一次），退避期间直接跳过本轮。
链路断开（读到 Connection 类异常，或 `client.IsConnected == false`）时**立即中断本轮**并把未刷新区域计入 `FailedRegions`，不对后续区域做无谓等待。

**单轮预算**：`PlcHostOptions.ScanTimeout`（ms，默认 0=不限制）超时后跳过本轮剩余区域，避免"一个 DB 卡住 → 后面所有 DB 陪等"。

**失败分类**（可选能力 `IPlcFailureClassifier`）：

| 分类 | 含义 | 引擎动作 |
|---|---|---|
| `Connection` | 掉线 / 拒绝连接 / 收发失败 | 进入重连流程（中断本轮） |
| `Configuration` | 地址越界 / DB 不存在等 | 仅隔离该区域（A3），**不重连** |
| `Unknown`（未实现分类器时的启发式） | — | `client.IsConnected == false` 视为 Connection，否则按区域错误 |

`IPlcSyncEngine.IsLinkDown` 暴露给 UI 显示"重连中"。

`ScanOnceAsync`（PlcSyncEngine.cs:100）细节 —— **引擎只做编排，不含任何寻址知识**：

```csharp
var plan = GetPlan();                                  // ★ 缓存：_client.Planner.Plan(_registry.GetCompiled())

foreach (var region in plan)                           // 每个区域一份计划
{
    var newData = await ReadRegionAsync(region, ct);   // ① 按 Blocks 发请求并拼成一个窗口
    var oldData = _mirror.ApplySnapshot(region.RegionKey, newData);   // ② 每区域只替换一次

    foreach (var tag in region.Tags)                   // ③ 用 CompiledTag 直接差分，零 parse
    {
        var oldV = ReadValue(oldData, tag);
        var newV = ReadValue(newData, tag);
        if (!Equals(oldV, newV)) changes.Add(new TagChange{ Tag = tag.Definition, ... });
    }
}

if (changes.Count > 0) _notifier.NotifyChanges(changes);      // ④ 分发订阅
ScanCompleted?.Invoke(this, new ScanCompletedEventArgs{...}); // ⑤ 周期事件
```

`ReadRegionAsync` 的分块拼接（PlcSyncEngine.cs:178）：

```
单个块且长度正好 = 窗口 → 直接用返回的 byte[]（零拷贝快路径）
否则：new byte[region.Length] → 逐块 ReadBytesAsync(block.Area, block.StartOffset, block.Length)
      → Buffer.BlockCopy 到 (block.StartOffset - region.StartOffset)
      → new BufferSlice(buffer, region.StartOffset)      // offset 仍用窗口起点
```

设计要点：

1. **寻址/对齐/分块全部下沉**：`IPlcReadPlanner`（默认 `BlockReadPlanner`）负责 `RegionKey` 分组、`[minStart, maxEnd)` 窗口、`align` 对齐、`maxBlockLength` 拆分；引擎只按计划执行。位软元件打包、S7 PDU 上限、MC 900 字上限这类协议细节，今后只改 Client 的 `Planner`。
2. **计划缓存 + 事件失效**：`_plan` 由 `ITagRegistry.TagRegistered` / `TagUnregistered` 置空（`Volatile.Write`），下一周期重建。**每周期不再 `GetAll()`、不再建分组字典**（消除文档旧版 §15 #8）。
3. **每区域一次 `ApplySnapshot`（不变量）**：即使区域被拆成多个 `Blocks`，也是先拼成一个完整窗口再整体替换 —— 否则后一块会覆盖前一块，镜像丢数据。
4. **请求合并**：同一区域的所有 Tag 合并为尽量少的请求（对齐后可能多读几个字节，换更少的往返）。
5. **差分基于解码后的值**：`Equals(oldV, newV)` 比较的是装箱值而不是原始字节 → 未映射的字节变化不触发通知。
6. **整窗替换**：区域长度 = 当前 Tag 窗口长度；`MapRegion` 的 512 ❓仍不参与（只取 Key/Area）。
7. **变化通知是同步回调**：在扫描线程内直接调用订阅者（见 §9 ⚠️）。

### 时序图（一次读 + 一次写）

```
业务线程            PlcSyncEngine(200ms)                IPlcClient            PLC
   │                        │                                │                 │
   │  Get<float>("Temp")    │                                │                 │
   ├──→ Mirror.Read (0 IO) │                                │                 │
   │                        │  ScanOnce: plan.Blocks → Read  │                 │
   │                        ├───────────────────────────────→├─── 3E/S7 帧 ───→│
   │                        │←───────────── bytes ───────────┤←── 响应 ────────┤
   │                        │ ApplySnapshot + 差分            │                 │
   │←── Subscribe 回调 ─────┤ NotifyChanges                  │                 │
   │                        │                                │                 │
   │  SetAsync("Run",true)  │                                │                 │
   ├── WriteBytesAsync ─────┼───────────────────────────────→├─── 写帧 ───────→│
   │←── WriteResult(NeedConfirmByScan=true)                  │                 │
   │  （镜像仍是旧值！）     │ 下个周期读到 Run=true → 差分 → 回调              │
```

---

## 7. 编解码：`PlcCodec` + `EndianFormat` + `PlcByteSize`

`PlcByteSize.Get`（PlcByteSize.cs）—— 计算 Tag 占用字节，决定扫描窗口大小：

| 类型 | 字节 | 类型 | 字节 |
|---|---|---|---|
| Bool | 1（按位访问同一字节） | UInt32 | 4 |
| Byte | 1 | Float | 4 |
| Int16 / UInt16 | 2 | Double | 8 |
| Int32 | 4 | String | `StringLength`（≤0 则 256），**ASCII 定长** |

`EndianFormat`（ABCD/BADC/CDAB/DCBA）描述 **PLC 的存储顺序**，语义对**所有多字节类型统一**（这是 A1 修复的核心保证）：

| 值 | 含义 | 2 字节 | 4 字节 | 8 字节 | 典型设备 |
|---|---|---|---|---|---|
| `ABCD` (0) | 大端（MSB first） | 大端 | 大端 | 大端 | **Siemens（全部类型）** |
| `BADC` (1) | 字节交换 | 交换 | 相邻字节交换 | 相邻字节交换 | — |
| `CDAB` (2) | 字交换 | 小端 | 相邻 16 位字交换 | 每 4 字节内字交换 | Omron（`AddOmron` 预设） |
| `DCBA` (3) | 小端（LSB first） | 小端 | 小端 | 小端 | Mitsubishi（`AddMitsubishi` 预设） |

实现方式（`PlcCodec.cs`）：

```csharp
ReadFloat (4)  => BitConverter.Int32BitsToSingle(ReadInt32(...))   // 浮点复用整型字节序
ReadDouble(8)  => BitConverter.Int64BitsToDouble(ReadInt64(...))
EncodeFloat    => EncodeInt32(BitConverter.SingleToInt32Bits(v), endian)
```

> ✅ **A1 已修**：以前 `Float` 走 `BitConverter` + 交换表、`ABCD` 直接原样返回 → 在小端宿主上被当成小端，与 `Int32` 的"大端"语义**相反**（Siemens REAL 必错）。现在浮点/双精度完全复用整型路径，`ABCD` 对所有类型一律大端（已通过"全类型 × 4 字节序 往返一致"矩阵验证）。
> ⚠️ **迁移提示**：以前"整型对、浮点错"是必然的（同一 `EndianFormat` 不可能同时正确）。修复后**只需按整型把 `Endian` 配对**：Siemens=`ABCD`、三菱=`DCBA`、Omron=`CDAB`，浮点自动跟随正确。

字符串：**框架只提供 ASCII 定长语义（有意设计）**。

| 类型 | 偏移/结构 | 读写行为 |
|---|---|---|
| `String` | 用户给的地址即首字符 | 裸 ASCII，`TrimEnd('\0')`；写按 `StringLength` 补 0 |

> **不实现 `S7String`（刻意设计）**：S7 的 `STRING` 结构（2 字节 MaxLen/ActLen 头）以及其他编码（UTF-8 / `WString` / BCD 等）不在框架内处理。
> 需要时由业务层自行处理：声明 `Byte` 点位逐字节读写，或通过 `session.Mirror.GetRegion(regionKey)` 取原始字节自行解码。
> 理由：编码/结构属于**应用协议层**，塞进核心编解码会让 `PlcCodec` 变成"品牌格式转换器"，与"字节镜像 + 类型视图"的定位冲突。

品牌默认字节序由 `VitrinPlcBuilder` 预设，可被 `h => h.Endian = ...` 覆盖（VitrinPlcBuilder.cs:46/61/76）。`AddClient`/`AddClientFactory` 默认 `ABCD`。

⚠️ `PlcCodec.Read<T>` 末尾 `(T)Convert.ChangeType(value, typeof(T))`：`Get<short>` 读一个 `UInt16` Tag 会抛 `InvalidCastException`（ushort→short 需显式转换）；业务侧应与 Tag 的 `PlcDataType` 保持一致。规避写法：统一用 `Subscribe<object>` / `Get<object>`（VitrinRuntime 的 `TagSubscriptionManager` 就是这么做的）。

---

## 8. 读写路径

### 8.1 读（零 IO）

```csharp
PlcSession.Get<T>(name)                     // TagEngine/PlcSession.cs:42
  → TagRegistry.ResolveCompiled(name)       // 未注册 → KeyNotFoundException；命中即 CompiledTag（无 parse）
  → PlcMemoryMirror.Read<T>(compiled)       // PlcMemoryMirror.cs:51
      → GetRegion(tag.RegionKey)            // 拿当前 BufferSlice 引用（无锁）
      → PlcCodec.Read<T>(slice, tag.Address, tag.StringLength, Endian)   // ★ 直接用编译好的偏移
```

全程无 IO、无锁（只读一次引用），耗时 ~百纳秒级；**代价是"值是上一次扫描的"**。

### 8.2 写（直接下发，不动镜像）

```csharp
PlcSession.SetAsync<T>(name, value)          // TagEngine/PlcSession.cs:48
  → ResolveCompiled(name)                   // 已编译，不再 parse
  → bytes = PlcCodec.Encode(...)
  → if (type == Bool) {                    // ★ 读-改-写：先取镜像里该字节，只改目标 bit
        bytes[0] = SetBit(mirror.GetRegion(RegionKey).ReadByte(StartOffset), BitIndex, value)
    }
  → await _client.WriteBytesAsync(compiled.Address, bytes)   // ★ 传 ParsedAddress，Client 不再解析
  → return WriteResult.Ok(...) { NeedConfirmByScan = true }
```

三个关键设计：

1. **写不写镜像**（原则 3）：写完镜像不变，UI 在下一周期才会看到新值。换来的是"镜像永远等于 PLC 的一次真实快照"，不会出现"本地以为写成功其实 PLC 没接受"的假象（`NeedConfirmByScan = true` 就是在提示这一点）。
2. **Bool 写：Client 支持位写则原子写，否则回退整字节 RMW**（`PlcSession.SetAsync`）：
   ```csharp
   if (tag.Type == PlcDataType.Bool && _client is IPlcBitWriter bitWriter)
       await bitWriter.WriteBitAsync(addr, value, ct);          // ★ PLC 侧保证原子性
   else
   {
       var bytes = PlcCodec.Encode(value, tag.Type, _endian, addr.ByteOffset, addr.BitIndex, tag.StringLength);
       bytes[0] = SetBit(mirror.GetRegion(addr.RegionKey).ReadByte(addr.ByteOffset), addr.BitIndex, value);
       await _client.WriteBytesAsync(addr, bytes, ct);          // 整字节下发（1 字节）
   }
   ```
   - **`IPlcBitWriter` 是可选能力接口**：`IPlcClient` 的写契约保持"按字节写"不变，支持按位写的协议（当前仅 `SiemensClient`，内部用 `S7.Net.WriteBitAsync`）自行实现即可，第三方 Client **零改动**继续走 RMW。
   - 位写路径：镜像不被读取也不被修改，**同字节多 bit 连续写不再互相覆盖**，也不会抹掉 PLC 侧对该字节其它位的修改。
   - RMW 回退路径的已知代价（接受）：同一字节上两个 bit 在一个扫描周期内先后写，后一次会用更旧的镜像字节覆盖前一次 → 靠"上位机与 PLC 不共写同一字节"的约定规避（详见 `DDON_VITRINPLC_SIEMENS.md` §10.7 F 方案）。
   > 备选方案"写前现读 PLC 真值"已评估并否决（每次写多 1 次往返、新增"写依赖读成功"失败模式），见 `DDON_VITRINPLC_SIEMENS.md` §10。

3. **写路径不再二次解析**：`IPlcClient` 新增 `WriteBytesAsync(ParsedAddress, byte[])` 重载，`PlcSession` 直接传编译好的 `CompiledTag.Address`。旧的 `WriteBytesAsync(string, byte[])` 保留为兼容入口（内部 `Parser.Parse` 后转调，Parser 仍在 Client 边界内）；接口用默认实现（DIM）把 `ParsedAddress → string` 兜底，因此外部自定义 Client **不必改**也能继续编译运行。

> 历史说明：曾存在的 `WriteCommandService` / `IWriteCommandService`（与 `PlcSession.SetAsync` 重复的写实现）**已删除** —— 删除前核查确认 0 处实例化、0 处 DI 注册、0 处注入/解析，属纯死代码。写入能力只保留 `PlcSession.SetAsync` 一条路径。

---

## 9. 变化通知：`ChangeNotifier`

```csharp
ConcurrentDictionary<string /*tagName*/, List<Subscription>> _subs;   // OrdinalIgnoreCase
object _listLock;                                                      // 保护 List
```

- `Subscribe<T>(name, Action<T>)` 与 `Subscribe<T>(name, Action<T,T>)` 两种签名，回调里 `Convert.ChangeType` 到 `T`（异常被吞掉 → 静默不触发）。
- `Subscription : IDisposable` → `Dispose()` 置 `_disposed` 并从列表移除，**不用 WeakReference，无泄漏**。
- `NotifyChanges(changes)`：按 Tag 名找订阅列表，跳过已 Dispose 的并顺带清理（惰性 GC）。
- 未注册订阅的 Tag 变化不产生任何开销差异（只是查字典 miss）。

⚠️ `NotifyChanges` **在持有 `_listLock` 的情况下同步调用用户回调**（ChangeNotifier.cs:74-84）。回调慢 → 直接拖慢扫描周期；回调里若有阻塞 IO 会连锁影响其他 PLC 之外的同实例行为。VitrinRuntime 的规避方式：回调里只 `Task.Run` 投递到 EventBus（TagSubscriptionManager.cs）。
⚠️ 无"批次边界"：每次 `NotifyChanges` 内部逐 Tag 触发，订阅者无法感知"这一轮扫描一共变了哪些"；需要整批语义请用 `IPlcSyncEngine.ScanCompleted` 事件（`ScanCompletedEventArgs.Changes`）。

`IPlcSyncEngine.ScanCompleted` 每周期都触发（无论有没有变化），带 `Version` / `Elapsed` / `Changes` / **`FailedRegions`**，适合做健康监控与批量入库。

✅ **A3 已修（区域级故障隔离）**：`ScanOnceAsync` 对**每个区域**单独 `try/catch`（`OperationCanceledException` 照旧上抛），
某个 DB 读取失败时：① 该区域本轮跳过（保留旧快照）② 其余区域继续刷新 ③ `FailedRegions` 上报 ④ 日志首次 `Error`、之后每 50 次一条 `Warning`、恢复时打 `Information`。
以前一个 DB 出错会中断整轮扫描，后面的 DB 全部不刷新、`ScanCompleted` 也不触发。

---

## 10. 地址解析（4 个 Parser，随 Client 注入）

`IPlcClient.Parser` 属性把"地址语法"绑定到"协议实现"，因此**同一次部署里 Siemens 用 `DB1.DBD0`、三菱用 `D100`、自定义设备随便定义**都不会冲突。

P1 之后 `IPlcAddressParser` 只在这两个边界被调用（P2 之后引擎/镜像/会话完全不认识它）：

| 边界 | 位置 | 时机 |
|---|---|---|
| 注册编译 | `TagRegistry.Register` → `CompiledTag.Compile`（TagRegistry.cs:54） | 每 Tag 一次（`MapTag` / `AddTag`） |
| 字符串 API | 各 Client 的 `WriteBytesAsync(string, ...)` 默认实现 | 仅当调用方仍传字符串地址 |

### 西门子：仅支持 DB 块（M/I/Q/T/C 已移除）

S7 的寻址空间按"区"划分，协议层用 **any-pointer 的 area code** 表达。**本框架按需求把西门子收窄为「只支持 DB 块」**，
M/I/Q/T/C/PI 一律在解析阶段就明确报错（`NotSupportedException`），不做静默降级。

| 区 | 德语 | 含义 | 地址示例 | area code | `S7.Net.DataType` | 本框架 |
|---|---|---|---|---|---|---|
| DB | Datenbaustein | 数据块 | `DB100.DBD0` | 0x84 | `DataBlock` | ✅ **唯一支持** |
| M | Merker | 位存储器 / 中间继电器 | `M0.0` / `MW10` | 0x83 | `Memory` | ❌ 已移除 |
| I | Eingang | 输入映像区 | `I0.0` / `IW0` | 0x81 | `Input` | ❌ 已移除 |
| Q | Ausgang | 输出映像区 | `Q0.0` / `QB4` | 0x82 | `Output` | ❌ 已移除 |
| T | Zeit | 定时器（当前值，字） | `T1` | 0x1D | `Timer` | ❌ 已移除 |
| C | Zähler | 计数器（当前值，字） | `C1` | 0x1C | `Counter` | ❌ 已移除 |
| PI/PQ | Peripherie | 直接访问外设 | `PIW304` | 0x80/0x81/0x82 | — | ❌ 不支持 |

代码依据：
- `SiemensAddressParser` 只有一条正则：`DB<n>.DB[DWBX]<off>[.<bit>]`，其余全部抛
  `NotSupportedException("…当前仅支持 DB 块地址（如 DB1.DBD0）… M/I/Q/T/C 区域已移除")`；并校验 `DB 块号 > 0`、`位号 0~7`、`DBX` 必须带位号。
- `SiemensClient` 只有 `ParseDbNumber`（`"DB100" → 100`），读写固定 `DataType.DataBlock`，不存在"区域码被丢弃"的歧义。
- 与工程约定一致：**PLC ↔ 上位机的数据交换一律建模成 DB 块**（DB100/200/300…），M 区留给 PLC 内部逻辑。

> 将来若要重新支持 M/I/Q：Parser 扩正则（并补 `MB<n>` 字节），Client 里按 `Area` 选 `DataType.Memory/Input/Output`，
> 引擎/镜像/Planner **无需改动**（`RegionKey` 会自然变成 `"M"`/`"I"`/`"Q"`，与多 DB 完全同构）。T/C 建议只读（需 S5TIME/BCD，`PlcDataType` 无此类型）。

### SiemensAddressParser
仅支持 DB 块（`DB0` 非法、`DBX` 必须带位号、位号 0~7）：

| 地址 | RegionKey/Area | ByteOffset | BitIndex | IsBit |
|---|---|---|---|---|
| `DB1.DBB8` | `DB1` | 8 | 0 | false |
| `DB1.DBW4` | `DB1` | 4 | 0 | false |
| `DB1.DBD0` | `DB1` | 0 | 0 | false |
| `DB1.DBX10.5` | `DB1` | 10 | 5 | true |

拒绝示例：`M0.0`、`MW10`、`MB10`、`I0.0`、`Q0.0`、`T1`、`C1`、`PIW304`、`DB0.DBD0`、`DB1.DBX10`、`DB1.DBW4.9`。

### MitsubishiAddressParser
| 类别 | 区域 | ByteOffset | BitIndex | IsBit |
|---|---|---|---|---|
| 字软元件 | `D`,`W`,`R`,`SD` | `偏移 × 2` | 0 | false |
| 位软元件 | `M`,`X`,`Y`,`B`,`SM` | `偏移 ÷ 8`（向下取整） | `偏移 % 8` | true |

### OmronAddressParser
`D`,`W`,`H`,`CIO`,`DM`,`C`,`T` → `ByteOffset = 偏移 × 2`，**不支持位地址**（无 `D100.01`）。❓ 真实 FINS 地址语义（DM/CIO 的位访问、EM 区）未覆盖。

### ModbusAddressParser
6 位十进制；`< 100000` → `COIL`，否则 → `HOLDING`；`ByteOffset = (值 % 100000 - 1) × 2`。
⚠️ **没有任何内置 Client 使用它**，需自行实现 `IPlcClient` 并设置 `Parser = new ModbusAddressParser()`。

---

## 11. 协议客户端

> 西门子链路的专项缺陷分析与整改路线见 **`DDON_VITRINPLC_SIEMENS.md`**（A1 浮点字节序、A2 S7 STRING、
> 区域级故障隔离、重连/超时、PDU 动态定块、`ReadMultipleVars` 跨 DB 合并等）。

### 11.1 SiemensClient（唯一依赖第三方库）
`S7netplus` 的 `S7.Net.Plc`，`SemaphoreSlim(1,1)` 串行化所有请求（S7 连接不允许并发事务）。
`SiemensOptions`: `Ip/Port(102)/Rack(0)/Slot(1)/CpuType(S71500)`。
`Planner = new BlockReadPlanner(maxBlockLength: 200)` —— 用 200 字节上限规避 PDU 超长读。

**多 DB 块（DB100 / DB200 / DB300 …）天然支持**：`SiemensAddressParser` 把每个 DB 解析成独立的
`RegionKey = Area = "DB100" / "DB200" / …`，`Planner` 按 `RegionKey` 分组 → **每个 DB 一份区域计划、一次独立请求**，
镜像里也是**一 DB 一个 `MemoryRegion`**，互不覆盖。P1/P2 前后行为完全一致（分组键一直就是 `RegionKey`）。

实测（fake client 记录的请求序列）：

```
tags: DB100.DBD0, DB100.DBW4, DB200.DBD0, DB300.DBD64, DB300.DBW100, DB300.DBX400.3
plan: DB100[0..6)  DB200[0..4)  DB300[64..401)
请求: DB100[0+6)  DB300[64+200)  DB300[264+137)  DB200[0+4)      ← 4 次（DB300 因 >200 字节被拆 2 块）
镜像: DB100(len 6, off 0) / DB200(len 4, off 0) / DB300(len 337, off 64)
```

请求数公式：`Σ_每个DB ceil(该DB窗口字节 / maxBlockLength)`。所以 **DB 越多、请求越多**（S7 协议一次读只能针对一个区域）。

两个可优化点（P2 让它们变得"只改 Client"）：
1. **块大小改动态**：`S7.Net.Plc.MaxPDUSize` 连接后才可知，可用 `maxBlockLength = MaxPDUSize - 18`（S7.Net 自带 `AssertPduSizeForRead`），S7-1500 的 960 字节 PDU 就不会被固定 200 白白拆成 5 段。
2. **跨 DB 一次 PDU**：S7 支持一个 PDU 里放多个读项，`S7.Net` 对应 `ReadMultipleVarsAsync(List<DataItem>)`，
   可在 `SiemensClient` 里实现 P3 的 `ReadTagsAsync(tags)`：一次往返拿回 DB100/DB200/DB300 三个块（受 PDU 上限约束），
   引擎仍按区域各自 `ApplySnapshot` 一次，语义不变。

### 11.0 各 Client 的 Planner（P2 新增，协议细节的归属地）

| Client | Planner | 解决的问题 |
|---|---|---|
| `SiemensClient` | `BlockReadPlanner(maxBlockLength: 200)` | PDU 上限，超长自动拆块 |
| `MitsubishiClient` | `BlockReadPlanner(align: 2, maxBlockLength: 1800)` | 字寻址对齐 + 900 字上限 |
| `McProtocolClient` | `BlockReadPlanner(align: 2, maxBlockLength: MaxWords*2)` | 同上；`align: 2` 直接消灭了"奇偏移错位 1 字节" |
| `OmronClient` | `BlockReadPlanner(align: 2, maxBlockLength: 1000)` | 字寻址对齐 |
| 外部自定义 | 不实现则用 `BlockReadPlanner.Default`（align=1，不拆分） | 零改动向后兼容 |

### 11.2 两套三菱实现（⚠️ 重复实现）

| 实现 | 帧格式 | 使用方 | 特点 |
|---|---|---|---|
| `Clients/MitsubishiClient.cs` | 手写 MC **3E** 二进制，仅 12 个软元件 | `VitrinPlcBuilder.AddMitsubishi()` | 读写帧硬编码；`ReceiveReadResponse` 按 11 字节头 + 长度读 |
| `Clients/Mitsubishi/McProtocolClient.cs` + `McProtocol`/`McProtocolBase`/`McProtocolCommand`/`McProtocolDeviceType`/`McProtocolFrame` | MC **1E / 3E / 4E**（序号、网络号可配），32 种软元件 | 手工 `new McProtocolClient(...)`（VitrinRuntime 用它） | 支持 KeepAlive、`>900` 字自动分块（git: *"PLC读取字数超过MC协议960上限时自动按照900拆分"*）、`IsIncorrectResponse` 重试 10 次 |

两套实现功能重叠、行为不一致（Builder 注册的是旧实现），是当前最明显的架构债。

⚠️ 位软元件与奇数长度问题（`Clients/MitsubishiClient.cs`）：
- `ReadBytesAsync` 用 `length / 2` 当字数 → **窗口长度是奇数（例如只有 1 个 Bool → 1 字节）时字数为 0**，响应长度与期望错位。
- 位软元件用"位单位子命令 0x01"读，返回 `ceil(points/2)` 字节，与代码假设的 `length` 字节不一致。

⚠️ 位写入问题（`McProtocolClient`）：
- `WriteBytesAsync`：`devicePoints = data.Length / 2`、`deviceAddress = addr.ByteOffset / 2`。Bool 的编码结果只有 1 字节 → **点数为 0，写位实际是空操作**；位软元件地址换算也应使用"位编号"而非 `字节偏移/2`。

✅ 奇偏移错位（原 `McProtocolClient.cs:50`）**已由 P2 修复**：`Planner = BlockReadPlanner(align: 2)` 保证窗口起点恒为偶数，`start / 2` 不再丢 1 字节。

### 11.3 OmronClient（FINS/TCP）
`ConnectAsync` 做节点地址握手，`BuildFinsRead/Write`（MRES/SRC = 0101/0102），`SemaphoreSlim` 串行化。

⚠️ **当前实现不可用**：`WrapFins`（OmronClient.cs:157-169）里 `var frame = new byte[finsCmd.Length + 8];` 却在 `offset = 16` 处 `BlockCopy(finsCmd.Length)` 字节 → 需要 `finsCmd.Length + 16` → 每次调用必然抛 `ArgumentException("目标数组不够长")`，读写都走不通。此外 FINS/TCP 头 `length` 字段应为 `FINS 帧长 + 8`，代码写的是 `+ 4`。**结论：欧姆龙支持目前只是骨架，需重写后再用。**

---

## 12. 扩展点

| 扩展方式 | 用法 | 适用 |
|---|---|---|
| 自定义客户端（实例） | `builder.AddClient("name", new MyClient(...), h => ...)` | 已有单例、想自行控制生命周期 |
| 自定义客户端（工厂） | `builder.AddClientFactory("name", new MyFactory(...), h => ...)` | 需要延迟创建、支持多实例 |
| 自定义地址语法 | 实现 `IPlcAddressParser`，在 `IPlcClient.Parser` 返回 | 自定义协议/特殊地址 |
| 自定义读取策略 | 实现 `IPlcReadPlanner` 并从 `IPlcClient.Planner` 返回（对齐/分块/按名批量读） | OPC UA 等非字节窗口协议 |
| 运行时加 PLC | `await hub.AddPlcAsync("line2", client, h => { h.MapTag(...); })` | 上位机"新增设备"按钮（VitrinRuntime 走这条路） |
| 运行时删 PLC | `await hub.RemovePlcAsync("line2")` | 断连/删设备，内部先 `StopAsync` 再移除字典项 |
| 运行时加/删 Tag | `session.AddTag(new TagDefinition(...))` / `session.RemoveTag(name)` | 组态点位热更新 |

`AddPlcAsync` 的失败回滚：`Engine.StartAsync` 抛异常时会把 `_engines`/`_sessions` 里的项移除（PlcHub.cs:49-58），不会留下半初始化状态。

`IPlcClient` 最小契约（Abstractions/IPlcClient.cs）：

```csharp
string Name { get; }
bool IsConnected { get; }
IPlcAddressParser Parser { get; }                 // ★ 地址语法随客户端走
IPlcReadPlanner Planner => BlockReadPlanner.Default;   // ★ 默认实现(DIM)，外部客户端可不实现
Task ConnectAsync/DisconnectAsync(CancellationToken)
Task<byte[]> ReadBytesAsync(string area, int start, int length, CancellationToken)  // start/length 均为字节
Task WriteBytesAsync(string address, byte[] data, CancellationToken)                // 兼容入口
Task WriteBytesAsync(ParsedAddress address, byte[] data, CancellationToken)         // ★ 新入口(DIM 兜底)
```

> 两个新成员都用**默认接口实现（DIM）**：外部自定义 `IPlcClient` 不改一行也能继续编译，并自动获得"默认规划器 + ParsedAddress→string 兜底"。

---

## 13. 实际落地：VitrinRuntime.Desktop 的用法

这是"框架怎么被真正用起来"的参考实现，也解释了若干设计取舍：

```
App.axaml.cs:29       services.AddVitrinPlc(builder => { });   // ★ 启动时 0 台 PLC（配置在 JSON 里）
App.axaml.cs:33       services.AddSingleton<IPlcConfigStore, JsonPlcConfigStore>();
App.axaml.cs:40-48    PlcManager / PlcDataService / TagSubscriptionManager / LuaEngineService
App.axaml.cs:50       services.AddHostedService<AutoConnectHostedService>();   // 自动连接 AutoConnect=true 的 PLC
```

1. **设备是运行时对象**：`PlcManager.AddPlc` → `_hub.AddPlcAsync(name, client, host => { ScanInterval; Endian; MapTag(...) })`，
   Tag 全名约定为 `PLC名.分组名.点位名`（PlcManager.cs:`GetFullTagName`），因为 `TagRegistry` 是扁平字典，靠命名约定表达层级。
2. **字节序按品牌硬编码**：`req.PlcType == "Siemens" ? ABCD : DCBA`（PlcManager.cs）—— 说明当前只有 Siemens / Mitsubishi 两条真实可用路径。
3. **订阅 → 事件总线 → 前端 / 历史 / Lua**：
   ```
   session.Subscribe<object>(fullName, (old,new) => Task.Run(() => eventBus.PublishAsync(TagValueChangedEvent)))
     ├─ TagValueChangedFrontendHandler → Dispatcher.UIThread → IUiBridge.PublishAsync  → Web 前端
     ├─ TagValueChangedHistoryHandler  → JsonTagHistoryStore（点位历史）
     └─ LuaEventBridgeService          → Lua 的 OnTagValueChanged(evt)
   ```
   `TagSubscriptionManager` 用 `Subscribe<object>` 规避了 `Convert.ChangeType` 的类型陷阱。
4. **前端轮询 vs 推送**：列表页 `PlcDataService.ListTags` 直接 `session.Get<T>()` 读镜像（零 IO，可以随便刷），实时刷新靠订阅推送。

---

## 14. 设计原则与取舍

| # | 原则 | 实现位置 | 代价 |
|---|---|---|---|
| 1 | PLC 是唯一事实源 | 每周期整窗替换镜像 | 镜像可能"回退"（PLC 侧被改） |
| 2 | 镜像只读 | 没有任何 `Mirror.Write` API | 写入后 UI 不立即变 |
| 3 | 写入直接下发 | `PlcSession.SetAsync` → `WriteBytesAsync` | 写结果只能"猜"，需 `NeedConfirmByScan` |
| 4 | 下一个周期才反映 | 差分驱动通知 | 200ms 延迟，画面有 1 帧滞后 |
| 5 | 请求合并 | 按 RegionKey 聚合 + min/max 窗口 | 读多余字节；区域越大越浪费 |
| 6 | 每个 PLC 一套对象图 | `PlcServiceFactory` | 10 台 PLC = 10 个扫描线程/定时循环 |

**为什么不直接读 PLC？** 上位机点位可达数百个，逐点读会打爆 PLC 的并发连接数（S7 一般 4~8 个连接、三菱 MC 一连接一事务）。镜像模型把"读"变成"每 200ms 一次批量读"，把"看"变成"读本地内存"，这是工业上位机的标准做法。

**为什么不用完整区域镜像（`byte[20000]`）？** 旧版文档提到过 `M → byte[2048]`、`D → byte[20000]`，当前实现已改为"按 Tag 窗口"。原因是完整镜像会让 `D` 区每周期都读 40KB，而通常只用到其中几百字节；窗口模型把开销压到"实际用到的地址跨度"。

---

## 15. 已知问题清单（按影响排序）

| # | 问题 | 位置 | 影响 |
|---|---|---|---|
| 1 | `OmronClient.WrapFins` 数组长度不足，必然抛异常 | `Clients/OmronClient.cs:157-169` | 欧姆龙完全不可用 |
| 2 | 位软元件写入点数为 0（Bool 只编码 1 字节，`1/2 = 0`） | `Clients/Mitsubishi/McProtocolClient.cs:75-76` | 三菱写 M/X/Y 等位无效 |
| 3 | ~~Siemens M/I/Q 区落到 DB0~~ | ✅ 已按需求收窄：**只支持 DB 块**，M/I/Q/T/C 在解析阶段明确报错 | — |
| ~~4~~ | ~~无重连机制~~ | ✅ B1 已修：`IPlcFailureClassifier` + 连接状态机（指数退避、`IsLinkDown`） | — |
| 5 | `StartAllAsync` 串行，一台失败导致宿主启动失败 | `PlcHub.cs:69-73` | 多 PLC 场景隐患 |
| ~~6~~ | ~~Bool 写入 RMW 丢更新~~ | ✅ A4 已修：`IPlcBitWriter` 可选能力，`SiemensClient` 走 `S7.Net.WriteBitAsync`；未实现者回退 RMW | — |
| 7 | 通知回调在 `_listLock` 内同步执行 | `TagEngine/ChangeNotifier.cs:74` | 慢回调拖慢扫描周期 |

> 超时与扫描预算（B2/B3）的协议侧落地见 `DDON_VITRINPLC_SIEMENS.md` §3：`SiemensOptions.ReadTimeout/WriteTimeout`（默认 2000ms，替代 S7.Net 的 10000ms）、`_plc.OpenAsync(ct)` 可取消、`PlcHostOptions.ScanTimeout` 单轮预算。
> 区域健康状态（`PlcRegionState`）经评估**不作为问题**，用 `ScanCompleted.FailedRegions` + 日志 + `IsLinkDown` 覆盖。
| ~~8~~ | ~~每周期重建 List/Dictionary~~ | ✅ P2 已修：计划缓存 + 事件失效 | — |
| ~~9~~ | ~~每次 `Get<T>` 重新解析地址~~ | ✅ P1 已修：`CompiledTag` | — |
| 10 | 三菱两套实现并存（`MitsubishiClient` vs `McProtocolClient`），行为不一致 | `Clients/` 下 | 维护成本、踩坑风险 |
| ~~11~~ | ~~奇偏移窗口错位 1 字节~~ | ✅ P2 已修：planner `align: 2` | — |
| 12 | `MapRegion` 的 `Start/Length` 仍被忽略（`StartOffset` 已修复） | `PlcServiceFactory.cs:23` | 配置项部分形同虚设 |
| ~~13~~ | ~~`WriteCommandService` / `IWriteCommandService` 死代码~~ | ✅ 已删除（核查确认无任何调用点） | — |
| 14 | `Get<T>` 的类型必须与 Tag 的 `PlcDataType` 一致（`Convert.ChangeType` 陷阱） | `PlcCodec.cs:25` | `Get<short>` 读 UInt16 抛异常 |
| 15 | 新增协议需改 `VitrinPlcBuilder`（无插件式注册） | `VitrinPlcBuilder.cs` | 扩展要动框架代码 |
| ~~16~~ | ~~`PlcCodec` 浮点/整数字节序语义不一致~~ | ✅ A1 已修：`Float/Double` 复用 `Int32/Int64` 字节序路径，`ABCD` 对所有类型统一为大端 | 迁移：按整型把 `Endian` 配对即可（Siemens=ABCD） |
| 17 | 仅支持 ASCII 字符串（**有意设计**）：S7 `STRING` 头、UTF-8/`WString`/BCD 不处理 | `PlcCodec` | 需要时按 `Byte` 点位或 `Mirror.GetRegion()` 取原始字节自行解码 |

---

## 16. 二次开发/排查指引

**常见现象 → 定位点**

| 现象 | 优先检查 |
|---|---|
| 读数全是 0 / false | ① 引擎是否 `IsRunning`；② `Mirror.LastUpdateTime` 是否 `> DateTime.MinValue`；③ 首次扫描前本来就是全 0 |
| Tag 读出来位序/字节序错乱 | `PlcHostOptions.Endian`（Siemens=ABCD、三菱=DCBA、欧姆龙=CDAB） |
| 某个 Tag 从不触发变化通知 | Tag 名大小写/全名（`PLC.组.点位`）是否与 `MapTag` 一致；该 Tag 是否已被 `Unregister` |
| `KeyNotFoundException: Tag 'xxx' 未注册` | `MapTag` 是否漏了；运行时是否先 `AddTag` 再 `Get` |
| 写入返回成功但设备没动 | 协议实现的写路径（尤其三菱位写入、Siemens 非 DB 区）；`WriteResult.NeedConfirmByScan` 表示还需等扫描确认 |
| 扫描周期性报 Warning | 日志里的异常（协议解析、连接断开）；`ScanCompleted.Elapsed` 是否持续 > `ScanInterval` |
| 欧姆龙连不上/一读就异常 | 见 §15 #1，需重写 `WrapFins` |

**加一个新品牌的最短路径**

1. 写 `XxxAddressParser : IPlcAddressParser` → 产出 `RegionKey / Area / ByteOffset / BitIndex / IsBit`。
2. 写 `XxxClient : IPlcClient`，`Parser = new XxxAddressParser()`；`ReadBytesAsync(area, byteStart, byteLength)` **必须返回正好 `byteLength` 字节**（不足补 0），`WriteBytesAsync` 自行 Parse 地址。
3. 用 `builder.AddClient("name", new XxxClient(...), h => { h.Endian=...; h.MapTag(...); })` 注册 —— **不必修改框架代码**。

**调试开关**：`ChangeNotifier` 无日志、`PlcSyncEngine` 只在 `LogTrace` 打变化明细；排查差分问题时把 `Ddon.VitrinPLC.SyncEngine.PlcSyncEngine` 调到 `Trace`。

---

## 17. 版本与文档同步提示

- 「四大设计原则」「多 PLC 隔离」「运行时 Add/Remove PLC/Tag」三条主线自 v7.0.16 以来未变。
- 旧版本文档中的 `AddressParser.cs`（统一解析器）、`PlcClientType.cs`、`PlcMirrorOptions.cs`、`PlcType` 静态类、`AddPlcMirror()` 单 PLC API **已于当前代码中删除**，阅读老文档时请忽略。
- 当前 `PlcSyncEngine` 依赖接口 `IPlcMemoryMirror`（架构审查问题 #1、#2、#3 已修复）；`PlcServiceFactory` 用 `ActivatorUtilities` 取代了手工 new 对象图。
- **P1/P2 重构**（`CompiledTag` + `IPlcReadPlanner`）已落地，见 §18。旧文档中"引擎按地址算窗口""每次 Get 都 parse"的描述已作废。
- 破坏性变更（相对 P1/P2 之前）：`TagRegistry` 构造函数需要 `IPlcAddressParser`；`PlcMemoryMirror` 构造函数去掉 parser；`PlcMemoryMirror.Read<T>` 参数改为 `CompiledTag`；`PlcSyncEngine` / `PlcSession` 构造函数去掉 parser。

---

## 18. P1/P2 重构记录（职责下沉）

### 18.1 动机

原实现里 `PlcSyncEngine.ScanOnceAsync` 自己调用 `IPlcAddressParser.Parse` 算 `[minOff, maxOff)`，再用 `PlcByteSize` 算长度 —— 于是**"PLC 怎么寻址"这份协议知识被复制到了编排层**。后果：

- 引擎无法支持"不按字节窗口读"的客户端（OPC UA 批量 Read、按名寻址）；
- 对齐/分块/位打包这类协议规则散落在 Client 内部与引擎窗口算法之间（`start / 2` 的奇偏移错位就是这么来的）；
- 每个扫描周期对每个 Tag 重复 Parse（一次扫描 2N+1 次），`Get<T>` 每次也 Parse。

### 18.2 变更内容

| 层 | 变更 |
|---|---|
| 模型 | 新增 `CompiledTag`（`TagDefinition` + `ParsedAddress` + `ByteSize`，暴露 `RegionKey/Area/StartOffset/EndOffset/BitIndex`），Tag 在系统内部的唯一向下传递形态 |
| 注册 | `TagRegistry(IPlcAddressParser)`，`Register` 时 `CompiledTag.Compile` 一次；新增 `ResolveCompiled` / `GetCompiled`（原 `Resolve` / `GetAll` 保留） |
| 编排 | 新增 `IPlcReadPlanner` + `PlcRegionPlan` + `PlcReadBlock` + 默认实现 `BlockReadPlanner` |
| 协议 | `IPlcClient` 新增 `Planner`(DIM) 与 `WriteBytesAsync(ParsedAddress,...)`(DIM)；4 个内置 Client 各自给出 Planner 并实现 ParsedAddress 写重载 |
| 引擎 | `ScanOnceAsync` 改为"执行计划 + 分块拼接 + 每区域一次 ApplySnapshot + 差分"；计划缓存由 `TagRegistered/TagUnregistered` 失效；**删除 `_parser` 字段** |
| 镜像 | `PlcMemoryMirror(EndianFormat)`（去掉 parser），`Read<T>(CompiledTag)`；`MemoryRegion.StartOffset` 随快照更新 |
| 会话 | `PlcSession` 去掉 parser，`Get/SetAsync/AddTag` 全走 `CompiledTag`；写调用传 `ParsedAddress` |
| 装配 | `PlcServiceFactory` 只把 `client.Parser` 交给 `TagRegistry` |
| 死代码 | `IWriteCommandService.ExecuteAsync` 参数改为 `CompiledTag`（该类型后续已删除，见 §15 #13） |

### 18.3 变更后的依赖方向

```
                ┌──────────────────────────────┐
                │ TagRegistry(parser)          │  ← parse 只发生在注册时
                │  TagDefinition → CompiledTag │
                └──────────────┬───────────────┘
                               │ CompiledTag
        ┌──────────────────────┼───────────────────────┐
        ▼                      ▼                       ▼
  PlcSyncEngine          PlcMemoryMirror          PlcSession
  (无 parser)             (无 parser)              (无 parser)
        │
        │  _client.Planner.Plan(tags)
        ▼
  IPlcReadPlanner ────────► PlcRegionPlan{ Blocks, Tags }
        ▲                        │
        │ 由 Client 提供          │ ReadBytesAsync(block)
  IPlcClient ────────────────────┘   ★ 协议知识全部停在 Client + Planner
```

### 18.4 等价性验证（2026-08 临时工程）

用 fake `IPlcClient` 驱动真实 `PlcSyncEngine`，21 项断言全通过：

- planner：单区域分组、`align: 2` 对齐窗口（`D1..D3 → start=2 len=6`）、`maxBlockLength: 4` 拆成 `[0+4)[4+4)[8+3)`；
- scan：3 个 Tag（Float@0 / Int16@4 / Bool@10）分块读后拼接正确、首轮 3 条变化、`Version` 递增、无变化不通知、位翻转被检出、分块请求数 = 3；
- 动态：`Register` 新 Tag 后计划自动失效重建，窗口扩到 36 字节且 `GetRegionInfo().StartOffset` 正确；
- 写：`SetAsync` 读-改-写保留同字节其他位（`0x01 → 0x03`）、镜像不被改写、地址解析只在边界发生一次。

### 18.5 未纳入本次重构（仍需跟进）

1. `PlcCodec` 浮点字节序语义不一致（§15 #16）——**优先修**，会影响 Siemens REAL 的正确性。
2. Omron 客户端 `WrapFins` 越界（§15 #1）、MC 位写入点数为 0（§15 #2）、Siemens 非 DB 区（§15 #3）。
3. `MapRegion` 的 `Start/Length` 仍未参与窗口计算（可让 `BlockReadPlanner` 接受"最小窗口下界"）。
4. 无重连（§15 #4）、`StartAllAsync` 串行（§15 #5）、通知在锁内回调（§15 #7）。
5. Siemens 多 DB 已支持，但仍是"每 DB 一次请求"；可用 `MaxPDUSize` 动态定块 + `ReadMultipleVarsAsync` 跨 DB 合并（见 §11.1）。
