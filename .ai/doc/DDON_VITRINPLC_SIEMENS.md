# Ddon.VitrinPLC — 西门子（S7）场景专项问题分析

> 范围：`SiemensAddressParser` → `SiemensClient`（S7.Net 0.20.0）→ `BlockReadPlanner` → `PlcSyncEngine` → `PlcMemoryMirror` / `PlcCodec`
> 前提：已完成 **P1 编译期解析 + P2 读取规划下沉**，且西门子**只支持 DB 块**（M/I/Q/T/C 已移除）
> 证据约定：`文件:行号` 均可在当前代码中定位；**⚠️实测** 表示已用代码/反射验证过，不是推测
> 关联文档：`.ai/doc/DDON_VITRINPLC.md`（总体原理，§15 已知问题清单）

---

## 0. 结论摘要

> **修复状态（2026-08）**：**A1、A3、A4、B1、B2、B3 已修复**；**A2（`S7String`）按设计不实现**，**B4（区域健康状态）确认为非问题**。
> 位写入采用**可选能力接口 `IPlcBitWriter`（Client 按需实现）**，未实现的 Client 自动回退整字节 RMW。
> 详细落地见 §9「修复记录」；§10 记录了"写前现读 PLC 真值"方案的评估结论（**已否决**）；B/C/D 类仍待处理。

| 级别 | 问题 | 影响面 | 一句话 |
|---|---|---|---|
| 🔴 A1 | `PlcCodec` 浮点字节序与整型不一致 | 所有 `Real` / `LReal` | Siemens 全大端，但框架用 `ABCD` 读 `Real` 会得到 `5.7E-41` 级别的乱值（⚠️实测） | ✅ 已修 |
| 🔵 A2 | S7 `STRING` 结构未处理 | 字符串点位 | 框架字符串**只做 ASCII**，`S7String` 明确不实现 | ⛔ 设计如此 |
| 🔴 A3 | 一个 DB 读取失败会拖垮整轮扫描 | 多 DB 场景 | `foreach (var region in plan)` 无 region 级 try/catch，`DB300` 不存在 → `DB400/DB500` 本轮全部不刷新 | ✅ 已修 |
| 🔴 A4 | 位写入是"读镜像旧字节改位再整字节写" | 位控点位 | 同一字节多 bit 连写会丢更新 | ✅ 已修（可选 `IPlcBitWriter`） |
| 🟠 B1 | 无重连 + 无错误分类 | 掉线即冻结 | S7 链路断开后每周期只 `LogWarning`，永不 `ConnectAsync`；`PlcException.ErrorCode` 被丢弃 | ✅ 已修 |
| 🟠 B2 | 超时未配置 | 死机/拔网线 | S7.Net `ReadTimeout`/`WriteTimeout` 默认 **10000ms**（⚠️实测），框架未暴露；5 个 DB 全超时 = 单轮 50 秒 | ✅ 已修 |
| 🟠 B2b | 无单轮扫描预算 | 卡死连锁 | 一个 DB 卡住 → 整轮等待 N×timeout | ✅ 已修（`PlcHostOptions.ScanTimeout`） |
| 🟠 B3 | `ConnectAsync` 不可取消 | 启动/重连 | `_plc.OpenAsync()` 未传 `ct`，连接阶段无法中断 | ✅ 已修 |
| — | ~~B4 无区域级健康状态~~ | — | **不作为问题**：A3 的 `ScanCompleted.FailedRegions` + 区域失败/恢复日志 + `Mirror.Version/LastUpdateTime` 已满足运维需求，不再单独暴露 `PlcRegionState` | ⛔ 非问题 |
| 🟡 C1 | 固定 200 字节块 | 请求数 | S7.Net 默认 PDU 240（⚠️实测），S7-1500 可协商到 960 → 白拆 5 倍请求；`MaxPDUSize` 未用 |
| 🟡 C2 | 每个 DB 一次往返 | 请求数 | `ReadMultipleVarsAsync` 可把多个 DB 合并进 1 个 PDU，未用 |
| 🟡 C3 | 写路径无分块 | 长数据写入 | 写 256 字节字符串会触发 S7.Net `AssertPduSizeForWrite` 抛错；读路径有分块、写路径没有 |
| 🟡 C4 | 稀疏地址跨度过大 | 带宽 | 两个 Tag 分别在 `DBD0` 和 `DBD2000` → 单周期读 2004 字节 = 11 次请求 |
| 🔵 D1 | 字节序/CPU 型号/DB 长度未校验 | 配置错即静默错值 | `EndianFormat` 可被随意改成 `DCBA`；`CpuType` 由 `(CpuType)int.Parse("40")` 魔法数决定 |
| 🔵 D2 | 不支持"优化的块访问"DB | 上线即失败 | S7-1200/1500 默认勾选该选项 → DB 无公开/稳定字节偏移，纯字节寻址失效（详见 §5 D4，PLC 侧必须关闭） |

---

## 1. 当前西门子链路的真实全景

一次扫描（`ScanInterval`，默认 200ms）在西门子侧展开：

```
PlcSyncEngine.ScanOnceAsync()
 ├─ plan = _client.Planner.Plan(tags)                       // 按 RegionKey="DB{n}" 分组
 │     SiemensClient.Planner = BlockReadPlanner(maxBlockLength: 200)   // SiemensClient.cs:26
 └─ foreach (region in plan)                                // 每个 DB 一个 region
      ├─ ReadRegionAsync(region)  →  若干次
      │     SiemensClient.ReadBytesAsync("DB100", start, len, ct)      // SiemensClient.cs:51
      │        ↓ _semaphore.WaitAsync()                                 // 连接级串行
      │        ↓ ParseDbNumber("DB100") → 100                          // SiemensClient.cs:85
      │        ↓ _plc.ReadBytesAsync(DataType.DataBlock, 100, start, len, ct)
      │
      ├─ _mirror.ApplySnapshot("DB100", new BufferSlice(buffer, region.StartOffset))
      └─ foreach (tag in region.Tags) → PlcCodec.Read<T>(...) / Equals 差分
```

关键事实：

| 事实 | 值 | 依据 |
|---|---|---|
| 每个 Tag 的 `RegionKey` = `Area` = `"DB{n}"` | 如 `DB100` | `SiemensAddressParser.cs` |
| 每个 DB 每周期请求数 | `ceil(窗口字节 / 200)` | `BlockReadPlanner` + `SiemensClient.Planner` |
| 连接数 | 每台 PLC 1 条 TCP（102 端口） | `SiemensClient` 单 `_plc` |
| 并发模型 | 单连接 + `SemaphoreSlim(1,1)` 串行 | `SiemensClient.cs:19` |
| 写路径 | `WriteBytesAsync(DataType.DataBlock, db, offset, data)`，**不分块** | `SiemensClient.cs:66-80` |
| 错误处理 | 抛 → `RunLoopAsync` 捕获 → `LogWarning` → 下周期重试 | `PlcSyncEngine.cs:79-85` |
| 超时 | **未设置**，S7.Net 默认 10000ms | ⚠️实测 `new Plc(...).ReadTimeout == 10000` |
| PDU | **未读取** `MaxPDUSize`（默认 240，连接后由握手更新） | ⚠️实测 |

**请求数示例**（DB100/DB200/DB300，各 4~6 字节点位）：

```
DB100 窗口 6B → 1 次
DB200 窗口 4B → 1 次
DB300 窗口 337B → 2 次（200 + 137）
合计 4 次 / 200ms = 20 次/秒
```

---

## 2. 🔴 A 类：数据正确性

### A1. 浮点字节序与整型不一致（最严重）

**现象**（⚠️实测）：

```
输入字节 3F A0 00 00（Siemens Real 1.25 的正确大端表示）
  EndianFormat.ABCD + PlcDataType.Int32  →  0x3FA00000 = 1067450368   ✅ 大端
  EndianFormat.ABCD + PlcDataType.Float  →  5.7485E-41               ❌ 被当作小端
  EndianFormat.DCBA + PlcDataType.Float  →  1.25                    （要这样才能读对）
```

**根因**：`PlcCodec.ArrangeBytes`（`PlcCodec.cs:144`）对 `ABCD` 直接 `return src`，然后 `BitConverter.ToSingle/ToDouble` 在**小端宿主机**上解释这 4/8 字节；而 `ReadInt16/ReadInt32` 是**手写大端移位**。两条路径语义相反。

**影响**：Siemens 所有 `Real`/`LReal`（温度、压力、流量…上位机最常见的就是浮点）。整型对、浮点错，所以问题很隐蔽 —— 若现场"恰好能用"，说明点位被配成了 `DCBA`，那么同一台 PLC 的整型就全错了。

**修法**（建议一次做干净，附兼容策略）：

```csharp
// 语义统一为：EndianFormat 描述「PLC 存储顺序」，内部统一转换为宿主机顺序
private static byte[] ArrangeBytes(byte[] src, int count, EndianFormat endian)
{
    var host = BitConverter.IsLittleEndian;
    // ABCD = 大端存储；DCBA = 小端存储；BADC/CDAB = 字节/字交换
    ... // 结果必须满足：ABCD 与 ReadInt32 的大端语义一致
}
```

等价的最小改法（不动 Int 路径）：**让 `ABCD` 对 4/8 字节做"大端→小端反转"，让 `DCBA` 变恒等**，与 `ReadInt32` 对齐。风险：`DCBA` 用户（三菱/欧姆龙浮点）语义会翻转，需要一次性在 `PlcHostOptions`/`VitrinPlcBuilder` 里同步调整品牌默认值，并在版本说明中标注 **breaking change**。

**✅ 已实施的修复**（`PlcCodec.cs`）：

```csharp
private static float  ReadFloat (BufferSlice d, int off, EndianFormat e) => BitConverter.Int32BitsToSingle(ReadInt32(d, off, e));
private static double ReadDouble(BufferSlice d, int off, EndianFormat e) => BitConverter.Int64BitsToDouble(ReadInt64(d, off, e));
private static byte[] EncodeFloat (float v,  EndianFormat e) => EncodeInt32(BitConverter.SingleToInt32Bits(v), e);
private static byte[] EncodeDouble(double v, EndianFormat e) => EncodeInt64(BitConverter.DoubleToInt64Bits(v), e);
```

- 删除 `ArrangeBytes`（浮点专用的交换表）—— 浮点不再有独立的一套字节序逻辑；
- 新增 `ReadInt64` / `EncodeInt64`（`ABCD`=大端、`DCBA`=小端、`BADC`=相邻字节交换、`CDAB`=相邻 16 位字交换），与 `Int32` 规则一一对应；
- 验证：**全类型（Int16/UInt16/Int32/UInt32/Float/Double）× 4 种字节序的 Encode→Read 往返矩阵**全部一致，且 `Float` 与同宽 `Int32` 的编码字节完全相同（`3F-A0-00-00` 不再出现两套结果）；
- 迁移：只需按**整型**把 `Endian` 配对（Siemens=`ABCD`、三菱=`DCBA`、Omron=`CDAB`），浮点自动正确。以前"整型对、浮点错"是必然的，因为同一 `EndianFormat` 不可能同时成立。

**建议后续**：`SiemensClient` 连接成功后做一次自检（DB 里放已知 `Real 1.25`，读回校验），不一致直接 `LogError` 提示字节序配置错误。

### A2. S7 `STRING` 结构 —— **刻意不处理（设计决策）**

TIA 里 `String[20]` 在 DB 中占 22 字节：`[0]=最大长度(20)`、`[1]=当前长度`、`[2..21]=字符`。本框架**不**内置该结构的读写。

**设计理由**：

1. `PlcCodec` 的定位是"字节 ↔ 基础类型视图"，不是"品牌数据格式转换器"。字符串编码/结构（S7 `STRING` 头、`WString`、UTF-8、BCD、`Array of Char`）属于**应用协议层**；
2. 一旦为西门子开 `S7String`，接下来必然要开 `OmronString`/`BeckhoffString`，核心编解码会持续膨胀；
3. 业务侧完全有能力处理，且有两条现成路径（见下）。

**框架提供的路径**：

```csharp
// 路径 A：按 Byte 点位逐字节读写（适合短字符串）
h.MapTag("Code", "DB100.DBB20", PlcDataType.Byte);          // 每个字节一个 tag

// 路径 B：取区域原始字节自行解码（适合任意结构：S7 STRING / WString / BCD / 结构体）
var slice = session.Mirror.GetRegion("DB100");              // BufferSlice
var actLen = slice.ReadByte(20 + 1);                        // 自己按 S7 STRING 头解析
var text   = Encoding.ASCII.GetString(slice.ReadBytes(20 + 2, actLen));
```

> 约定：`PlcDataType.String` 恒为 **ASCII 定长**（写时按 `StringLength` 补 0、读时 `TrimEnd('\0')`）。要其它编码/结构请走上面的路径 B。

### A3. 类型映射与 `Get<T>` 陷阱

`PlcCodec.Read<T>` 末尾是 `(T)Convert.ChangeType(value, typeof(T))`（`PlcCodec.cs:25`）——**有符号/无符号不能互转**：

```csharp
// Tag: DB1.DBW4 = PlcDataType.UInt16
session.Get<short>("Spd");    // ❌ InvalidCastException: ushort → short
session.Get<ushort>("Spd");   // ✅
```

Siemens 的常见映射（`Int` vs `Word` 在 TIA 里是两个不同类型，但都是 2 字节）：

| TIA 类型 | 字节 | 应配 `PlcDataType` | 应调 `Get<T>` |
|---|---|---|---|
| Bool | 位 | `Bool` | `Get<bool>` |
| Byte / USInt | 1 | `Byte` | `Get<byte>` |
| Word / UInt | 2 | `UInt16` | `Get<ushort>` |
| Int | 2 | `Int16` | `Get<short>` |
| DWord / UDInt | 4 | `UInt32` | `Get<uint>` |
| DInt | 4 | `Int32` | `Get<int>` |
| Real | 4 | `Float` | `Get<float>`（⚠️ A1） |
| LReal | 8 | `Double` | `Get<double>`（⚠️ A1） |
| Char | 1 | `Byte` | `Get<byte>` |
| String[n] | 2+n | 缺（⚠️ A2） | — |
| Time（4B, ms）/ S5TIME（BCD）/ Date / TOD / DTL | — | **不支持** | — |
| WString / Array of Struct | — | **不支持** | — |

建议：`IPlcSession` 增加**强类型读取** `object Get(string tagName)`（按 Tag 的 `PlcDataType` 自动选类型），让业务层不再手写 `switch` 和 `Get<T>`（VitrinRuntime 的 `PlcDataService.ReadTagValue` 就是被迫写了 9 个分支的例证）。

### A4. 位写入 —— 可选能力接口 `IPlcBitWriter`（Client 按需实现）

`IPlcClient` 的写契约保持"按字节写"，因此默认情况下 `Bool` 写入是 RMW：

```
byte b = mirror.GetRegion(regionKey).ReadByte(ByteOffset);   // 取镜像快照中的该字节
bytes[0] = SetBit(b, BitIndex, value);                       // 只改目标位
await _client.WriteBytesAsync(addr, bytes);                  // 整字节写回（1 字节）
```

**修复方式**：不污染 `IPlcClient`，而是提供一个**可选能力接口**，由支持"按位写"的 Client 自行实现：

```csharp
public interface IPlcBitWriter
{
    Task WriteBitAsync(ParsedAddress address, bool value, CancellationToken ct = default);
}

// PlcSession.SetAsync
if (tag.Type == PlcDataType.Bool && _client is IPlcBitWriter bitWriter)
    await bitWriter.WriteBitAsync(addr, Convert.ToBoolean(value), ct);   // ★ PLC 侧保证原子性
else
    ... 原 RMW 路径（未实现的 Client 完全兼容）
```

**为什么用"可选能力"而不是改 `IPlcClient`**：

1. `IPlcClient` 保持单一写契约（`WriteBytesAsync`），第三方实现**零改动**即可继续工作；
2. 位语义各品牌差异大（S7 的 `DBX`、三菱位软元件、Modbus 线圈打包方式不同），抽象层不应统一，由各 Client 自决；
3. 与原则 2/3 自洽：不写镜像、不做额外往返（对比 §10 的"写前现读"方案，本方案**不增加** PLC 通讯量）。

**已实现**：`SiemensClient` 实现 `IPlcBitWriter`，内部用 `S7.Net` 的原子位写（⚠️反射实测存在）：

```csharp
Task WriteBitAsync(DataType dataType, int db, int startByteAdr, int bitAdr, bool value, CancellationToken ct)
```

**验证**：支持位写的 Client → `WriteBitAsync` ×1、整字节写 ×0、参数 `(DB100, byte 10, bit 3, true)` 正确、镜像不被修改；未实现的 Client → 回退 RMW（`0x01 | bit3 = 0x09`）。

**遗留影响**：同一字节上两个 bit 在一个扫描周期内先后写不再互相覆盖；但"上位机与 PLC 同时对同一字节写"仍需靠分区/命令字（§10.7 F 方案）在工程上规避。

## 3. 🟠 B 类：可用性 / 健壮性

### B1. 一个 DB 故障拖垮整轮扫描

```csharp
foreach (var region in plan)                     // PlcSyncEngine.cs:96
{
    var newData = await ReadRegionAsync(region, ct);   // ← 无 try/catch
    ...
}
```

`ReadRegionAsync` 抛异常（DB 未下载 → `PlcException{ErrorCode=WrongVarFormat}`、DB 长度不足、连接闪断）→ **整个 `ScanOnceAsync` 中断**：该 DB 之后的 DB 本轮全部不刷新，`ScanCompleted` 事件也不触发（订阅方会以为"没变化"）。

**✅ 已实施的修复**（`PlcSyncEngine.ScanOnceAsync`）：每区域独立 `try/catch`，`OperationCanceledException` 重新抛出（不影响正常停机），
失败区域记 `_faults`（连续失败计数）并加入 `ScanCompletedEventArgs.FailedRegions`；日志策略：首次 `Error` → 之后每 50 次一条 `Warning` → 恢复时 `Information`。
验证：3 个 DB 中 `DB200` 抛错 → `DB100/DB300` 照常刷新、`FailedRegions=["DB200"]`、`HasFailures=true`；`DB200` 恢复后自动回到正常路径；取消时异常不被吞。

**仍建议后续**：把 `_faults` 升级为对外可查询的区域状态（`PlcRegionState`），并按 `PlcException.ErrorCode` 分类做指数退避（配置类错误不应 5Hz 重试）。

```csharp
foreach (var region in plan)
{
    try { newData = await ReadRegionAsync(region, ct); }
    catch (Exception ex) when (IsRegionError(ex))
    {
        _regionState.Fail(region.RegionKey, ex);   // 计数 + 首次/每 N 次记一条 Warning/Error
        continue;                                   // 不影响其它 DB
    }
    _regionState.Success(region.RegionKey);
    ...
}
```

配套：按 `PlcException.ErrorCode` 分类处理

| ErrorCode | 含义 | 建议动作 |
|---|---|---|
| `WrongVarFormat`(10) | DB 不存在 / 地址越界 / DB 是"优化访问" | **标记 region 为配置错误**，指数退避（1s→2s→…→30s）重试，并上报配置问题 |
| `WrongNumberReceivedBytes`(11) | 返回长度不符 | 重试 1 次，再退避 |
| `ConnectionError`(2) / `IPAddressNotAvailable`(3) | 链路断 | 进入重连流程（见 B1b） |
| `SendData`(20)/`ReadData`(30)/`WriteData`(50) | S7 层错误 | 重连 1 次 |

### B1b. 重连 + 失败分类（✅ 已修复）

**问题**：`RunLoopAsync` 只 `LogWarning` 后继续，**没有任何地方再调 `ConnectAsync`**；S7 侧网线松动、PLC 重启、连接资源回收都会让数据永久冻结，直到人工 `RemovePlcAsync + AddPlcAsync` 或重启上位机。同时 `PlcException.ErrorCode` 被丢弃，无法区分"链路坏了"和"配置错了"。

**修复**：

1. 新增可选能力接口（协议层自决，不污染 `IPlcClient`）：

```csharp
public enum PlcFailureKind { Configuration, Connection, Unknown }

public interface IPlcFailureClassifier { PlcFailureKind Classify(Exception exception); }
```

`SiemensClient` 按 `PlcException.ErrorCode` 分类：`ConnectionError / IPAddressNotAvailable / SendData / ReadData / WriteData` → **Connection**；
其余 `PlcException`（如 `WrongVarFormat`）→ **Configuration**；`IOException / SocketException / TimeoutException / ObjectDisposedException` → **Connection**。
未实现该接口的客户端退回启发式：`_client.IsConnected == false` 视为 Connection。

2. 引擎新增**连接状态机**（`PlcSyncEngine.EnsureLinkAsync`）：

```
Connected ──(读到 Connection 类异常 / IsConnected==false)──▶ LinkDown
   ▲                                                            │
   └── ConnectAsync 成功（1s→2s→4s→8s→16s→30s 封顶）─────────────┘
```

- 进入 LinkDown 时：本轮立即中断（**不再对后续区域做无意义的超时等待**），`FailedRegions` 记录未刷新区域；
- 重连尝试按指数退避，**每轮最多一次**，退避期间的周期直接跳过（不占连接、不打日志风暴）；
- 重连成功：清理区域故障计数、`_faults.Clear()`、打 `Information`；
- **配置类错误不触发重连**（只做 A3 的区域隔离），避免"DB 不存在"导致无谓重连；
- `StopAsync` 立即取消（退避用的是可取消的 `Task.Delay`），断线退避期间关窗 <1s。
- `IPlcSyncEngine` 暴露 `IsLinkDown` 便于 UI 显示"重连中"。

**验证**：模拟链路异常 → `IsLinkDown=true`、`FailedRegions` 上报、~1s 后自动重连成功（`ConnectCount 1→2`）、扫描恢复（`Version` 继续增长）、`StopAsync` 0ms 返回；配置类错误 → 不重连（`ConnectCount` 保持 1）且其它区域正常。

> `StartAsync` 的首次连接失败仍按原语义**向上抛**（`PlcHub.AddPlcAsync` 回滚、UI 可提示），重连只负责"启动成功之后的掉线恢复"。

### B2. 超时配置 + 单轮扫描预算（✅ 已修复）

**问题**：S7.Net 默认 `ReadTimeout = WriteTimeout = 10000ms`（⚠️实测），框架从未设置 → PLC 断电但 TCP 未 RST 时，每个请求阻塞 10s，5 个 DB = 单轮 50 秒；期间业务写被 `SemaphoreSlim` 堵住，关窗卡顿。

**修复**：

1. `SiemensOptions` 暴露 `ReadTimeout` / `WriteTimeout`（默认 **2000ms**），`ConnectAsync` 里在 `OpenAsync` 前写入 `S7.Net.Plc`：
   ```csharp
   _plc = new S7.Net.Plc(...) { ReadTimeout = _options.ReadTimeout, WriteTimeout = _options.WriteTimeout };
   await _plc.OpenAsync(ct);
   ```
   VitrinRuntime 的 `PlcManager` 也从 `ConnectionOptions` 读取 `readTimeout` / `writeTimeout`。
2. `PlcHostOptions.ScanTimeout`（毫秒，默认 0=不限制）：引擎每轮创建带超时的链接 `CancellationTokenSource`，
   预算用尽 → 跳过本轮剩余区域（并计入 `FailedRegions`）、打一条 `Warning`，**下轮照常开始**。
   这样"首区域卡住 → 后面 4 个 DB 陪着等 50s"变成"≤预算就收工"。

**验证**：超时值确实写入 `S7.Net.Plc`（反射 321/654）；首区域延迟 400ms + 预算 150ms → 单轮 151ms 结束、未再发起后续请求、3 个区域全部计入 `FailedRegions`；`ScanTimeout=0` → 不限制、无失败。

### B3. 连接可取消（✅ 已修复）

```csharp
await _plc.OpenAsync(ct);        // 之前是 OpenAsync()（无 ct）
```

配合 B2 的超时，`RemovePlcAsync` / 宿主停机 / `AddPlcAsync(ct)` 都能在连接阶段立即中断（预取消令牌 0ms 返回 `OperationCanceledException`）。

### B4. 区域级健康状态 —— **不作为问题（已确认）**

`PlcRegionState`（每 DB 的 `LastSuccessUtc / ConsecutiveFailures / LastError / IsFaulted`）**不实现**，理由：

- A3 已提供**区域级失败上报**：`ScanCompletedEventArgs.FailedRegions`（每轮）+ `HasFailures`；
- 日志已给出**连续失败计数与恢复提示**：首次 `Error` → 每 50 次 `Warning` → 恢复 `Information`；
- 全局健康度由 `Mirror.Version` / `Mirror.LastUpdateTime`（VitrinRuntime 已用）+ `IPlcSyncEngine.IsLinkDown` 覆盖；
- 再引入一套区域状态对象会增加状态一致性负担（谁清理、何时重置），收益不足以抵消复杂度。

> 若将来确实需要"每个 DB 的最后成功时间"，优先在消费侧用 `ScanCompleted` 事件自行累计，而不是让框架维护第二份状态。

## 4. 🟡 C 类：性能 / 容量

### C1. 固定 200 字节块，浪费 3~4 倍请求

`SiemensClient.Planner = new BlockReadPlanner(maxBlockLength: 200)` 是**静态**值。S7.Net 在 `OpenAsync` 后会协商并把 `MaxPDUSize` 更新为实际值（⚠️实测：未连接时 240；S7-1500 常见 960）。

**修法**：规划器改为在运行时读取预算（`IPlcReadPlanner` 已经是实例，可持有 `Func<int>`）：

```csharp
public sealed class SiemensClient : IPlcClient
{
    private int _maxPdu = 240;
    private readonly BlockReadPlanner _planner = new();   // 需支持动态 maxBlockLength，或每次 Plan 传参

    public IPlcReadPlanner Planner => new PduPlanner(() => _maxPdu - 18, _planner);

    public async Task ConnectAsync(CancellationToken ct)
    {
        ...
        await _plc.OpenAsync(ct);
        _maxPdu = _plc.MaxPDUSize;                        // ★ 握手后的真实 PDU
    }
}
```

`-18` 是 S7 读作业的参数/数据头开销（S7.Net 内部有 `AssertPduSizeForRead` 校验，建议以实测校准，保守取 `MaxPDUSize - 25`）。

### C2. 每 DB 一次往返 → 可合并为 1 个 PDU

⚠️实测 S7.Net 提供 `Task ReadMultipleVarsAsync(List<DataItem>, CancellationToken)`：一个 PDU 里可放多个读项（可跨 DB）。PDU 预算（240）下：每读项参数 12B，3 个 DB 各 4 字节数据 → 参数 36B + 数据 12B + 头 ≈ 60B，**完全放得下**。

这正是 P2 预留的 P3 扩展点（`IPlcClient.ReadTagsAsync(tags)`）：

```csharp
// SiemensClient 内
var items = tags.GroupBy(t => t.RegionKey)
                .Select(g => new DataItem { DataType = DataType.DataBlock, DB = ..., StartByteAdr = g.Min(StartOffset), Count = ... });
await _plc.ReadMultipleVarsAsync(items, ct);
return items.Select(i => new PlcBlockData(regionKey, startOffset, i.Value));   // 每 region 仍只 ApplySnapshot 一次
```

收益：N 个 DB 从 N 次往返降到 1~2 次，200ms 周期下的抖动显著下降。

### C3. 写路径没有分块

读路径有 `BlockReadPlanner` 分块，写路径直接一次 `WriteBytesAsync`（`SiemensClient.cs:76`）。写 `String[200]`（202 字节）在 240 PDU 下会触发 S7.Net 的 `AssertPduSizeForWrite` 抛错。

**修法**：写按 `MaxPDUSize - 25` 分块顺序写；对多字节类型注意**不能拆在类型中间**（保持 `PlcByteSize` 边界，或干脆按类型宽度向下取整）。

### C4. 稀疏地址导致窗口过大

`BlockReadPlanner` 用 `[minStart, maxEnd)` 一个窗口。若点位在 `DB1.DBD0` 和 `DB1.DBD2000`：

```
窗口 = 2004 字节 → 2004/200 ≈ 11 次请求/周期/DB
```

**修法**：planner 增加 `maxGap`（如 64 或 128 字节）：窗口内相邻 Tag 间隔 > `maxGap` 时切成两个窗口（仍属同一 region，各块读回后拼进同一快照，不影响"每 region 一次 ApplySnapshot"）。上例降为 2 次请求。

### C5. 多 PLC 同相位扫描

`VitrinRuntime` 里每台 PLC 都是 `ScanInterval=200`，`Task.Delay` 从启动即对齐 → 多台 PLC 的 S7 请求会在同一时刻集中打到 CPU/交换机的通讯资源上。

**修法**：`PlcHostOptions` 增加 `ScanJitter`（如 0~50ms 随机初始偏移），或按 PLC 序号错峰。

---

## 5. 🔵 D 类：配置 / 契约

### D1. 字节序可被随意改，且不做品牌校验

`VitrinPlcBuilder.AddSiemens` 预设 `Endian = ABCD`（`VitrinPlcBuilder.cs:46`），但用户可以 `h => h.Endian = EndianFormat.DCBA` 覆盖，框架**不校验**。叠加 A1，几乎必然静默错值。

**建议**：`IPlcClient` 增加 `EndianFormat DefaultEndian => ...`，`PlcServiceFactory` 在用户未显式覆盖时使用它；若显式值与品牌不符，`LogWarning` 一次。

### D2. `CpuType` / `Rack` / `Slot` 无校验，且下游用魔法数

- `S7-1200/1500`：`Rack=0, Slot=0~1`；`S7-300`：常见 `0/2`；`S7-400`：`0/2~3`。当前 `SiemensClient` 直接 `(short)_options.Rack/Slot` 传入，错了只会在 `OpenAsync` 得到 `WrongCPU_Type`。
- VitrinRuntime 用 `(CpuType)int.Parse(opts.GetValueOrDefault("cpuType", "40"))`（`PlcManager.CreateClient`），`40 = S71500` 是写死的枚举值（⚠️实测 `CpuType`：10=S7300, 20=S7400, 30=S71200, 40=S71500）→ 换个版本/改枚举就静默错。

**建议**：`SiemensOptions.CpuType` 直接暴露枚举（已有），另加 `string` 名称映射（`"S7-1500" → CpuType.S71500`）；`Validate()` 在 `ConnectAsync` 前检查组合并给出明确错误。

### D3. DB 是否存在/长度够不够，只在扫描时才发现

现在错误要等到扫描才暴露（`WrongVarFormat`），且没有"启动自检"。建议在 `StartAsync` 后做一次**能力探测**：每个 region 读 1 字节（`ReadBytesAsync(db, 0, 1)`），得到三类结论：DB 存在/不存在/是优化访问（后者会返回特定错误），一次性把配置问题暴露在启动日志里。

### D4. "优化的块访问（Optimized block access）"DB 会让本框架整体失效（⚠️最常见的现场坑）

**是什么**：TIA Portal 里全局 DB（以及 FB/FC 块）有一个属性复选框 **`优化的块访问` / Optimized block access**。
S7-1200/1500 新建 DB **默认勾选**；S7-300/400 没有这个选项（DB 天然是标准布局）。

它决定 DB 在 CPU 内存里的**物理布局规则**：

| 对比项 | 优化的块访问（✅ 默认，紧凑） | 标准 / 与 S7-300/400 兼容（❌ 取消勾选） |
|---|---|---|
| 变量布局 | 编译器决定：按类型对齐重排、`Bool` 打包、`Array` 可能重排、`String` 变长 | 按声明顺序**顺序排布**，每个变量有**固定字节偏移** |
| 字节偏移可见性 | TIA **不显示偏移列**，偏移未公开 | DB 编辑器显示"偏移量"列（`0.0` / `2.0` / `4.0` …） |
| 寻址方式 | **只能符号访问**（变量名）；绝对地址不可靠、通常被 CPU 拒绝 | 符号 + **绝对地址**（`DB1.DBW4`）均可用 |
| 重编译后偏移 | 可能整体变化（改类型/增删/调顺序都会） | 只有"在前面插入变量"才会变 |
| 性能 / 体积 | 更好 | 略差（兼容模式） |
| 本框架可用性 | **❌ 不可用** | **✅ 可用** |

**为什么本框架会挂**：框架把一切建模成 **(DB 号, 字节偏移, 位号, 长度)** —— 这正是"标准访问"的地址模型
（`SiemensAddressParser` 产出 `RegionKey="DB100" + ByteOffset`，`SiemensClient` 发 `DataType.DataBlock` 作业）。
优化的 DB 里这个模型不成立，于是出现三种表现：

| 情况 | 现象 | 危险度 |
|---|---|---|
| ① CPU 直接拒绝绝对访问 | 每周期 `PlcException{ErrorCode=WrongVarFormat(10)}`（或 `ReadData/WriteData`）；A3 修复后该 DB 进 `FailedRegions`，日志 `区域 DBxxx 读取失败` | 高（但**看得见**） |
| ② 读"成功"但字节含义错位 | 读到的是物理内存里的字节，与 TIA 变量对不上 → 镜像里出现看似合理的乱值（温度 1234.5℃），**不报错** | 最高（**静默错值**） |
| ③ 上线时"碰巧"对上，改版后错 | PLC 程序重编译后偏移静默变化 → 值全错，系统无任何异常 | 最高（**延迟爆炸**） |

**怎么判断是否踩了**（按顺序查）：

1. TIA：打开该 DB → 属性 → 是否勾选"优化的块访问"；
2. TIA：DB 编辑器里是否存在"偏移量"列（有 = 标准访问，没有 = 优化访问）；
3. 注意**监控表能看值 ≠ 上位机能按地址读** —— 监控表用的是符号访问，所以很容易误判"PLC 里明明有值"；
4. 框架侧：日志出现 `WrongVarFormat` / `区域 DBxxx 读取失败`，或某 DB 的值明显离谱；
5. 快速实测：用任意 S7 客户端读 `DB100.DBB0`（长度 1）。报错 → 命中本坑（也可能是 DB 不存在 / 未下载 / 有访问保护）。

**怎么改**（按推荐度）：

1. **专用"通信 DB" + 标准访问（推荐）**：新建一个 DB（如 `DB900`），**取消**勾选优化的块访问，只放给上位机交换的数据；
   PLC 程序里用赋值/`MOVE` 把业务数据同步进去。收益：不动业务块结构、偏移永远稳定、可显式预留 `Reserve` 字节做版本兼容。
2. **把现有 DB 改成标准访问**：DB 属性取消勾选 → 重新编译下载。注意之后**只能在末尾追加变量**，不要在中间插入（否则偏移后移）。
3. **实例 DB（背景 DB）**：其布局跟随所属 FB；要改需把 FB 改成标准访问（牺牲优化特性），一般不推荐，通常走方案 1。

**顺带注意事项**：

- 取消勾选后 `String` 回到经典格式（2 字节 MaxLen/ActLen 头），框架仍按**裸 ASCII** 读（§2 A2），需要时自行跳头；
- 优化访问下 `Bool` 会被打包、`Array of` 可能重排 —— 即使当前"看起来对"也不稳定；
- 若 CPU/块还开了 **"仅符号访问"**（symbolic-only）之类的限制，绝对访问会被更彻底地拒绝；
- 建议配合 **D3 启动自检**：连接后对每个 DB 读 1 字节（甚至校验一个"已知常量"点位），把配置问题在启动日志里暴露，而不是等运行期静默错值。

### D5. 写成功语义可以更强

现在只有 `WriteResult{Success, NeedConfirmByScan=true}`，写失败/被 PLC 拒绝只能在下一周期通过"值没变"间接发现。可在引擎侧加"写后确认"：记录待确认写（tag + 期望值 + 超时 N 个周期），下一周期差分到期望值 → `WriteConfirmed`；超时 → `WriteRejected`，并通过事件/日志上报。这对西门子尤其有价值（S7 写失败可能返回成功但被 PLC 程序立刻覆盖）。

---

## 6. 整改路线（建议顺序）

| 阶段 | 内容 | 涉及文件 | 验证方式 | 工作量 |
|---|---|---|---|---|
| ~~**R1**~~ ✅ | ~~A1 浮点字节序统一~~ | `PlcCodec.cs` | 全类型 × 4 字节序往返矩阵 + `3F A0 00 00 → 1.25` | 已完成 |
| ~~**R1**~~ ✅ | ~~A3 region 级隔离~~ | `PlcSyncEngine`、`ScanCompletedEventArgs.FailedRegions` | 造一个不存在的 DB，其余 DB 仍持续刷新 | 已完成 |
| ⛔ | A2 `S7String` / A4 原子位写 | — | **经确认属有意设计，不实施**（见 §2.5 说明：A2、A4 小节） | 不实施 |
| ~~**R2**~~ ✅ | ~~B1 重连状态机 + 失败分类、B2 超时 + 单轮预算、B3 可取消连接~~ | `SyncEngine/PlcSyncEngine.cs`、`Abstractions/IPlcFailureClassifier.cs`、`Clients/SiemensClient.cs`、`PlcHostOptions.cs` | 断线自动恢复、配置错误不重连、超时落地、预算截断、连接可取消 | 已完成 |
| ⛔ | B4 区域健康状态 | — | **确认不作为问题**（`FailedRegions` + 日志 + `IsLinkDown` 足够） | 不实施 |
| **R2** | B1b 重连状态机（指数退避）+ B2 超时配置 + B3 可取消连接 | `PlcSyncEngine`、`SiemensClient`、`SiemensOptions` | 拔网线 30s 后自动恢复；关窗 2s 内退出 | 1 天 |
| **R2** | A2 `S7String` 类型 + `PlcByteSize` 适配 | `PlcDataType`、`PlcCodec`、`PlcByteSize` | 读写 `String[20]` 与 TIA 监视值一致 | 0.5 天 |
| **R3** | C1 按 `MaxPDUSize` 动态定块 + C3 写分块 | `SiemensClient`、`BlockReadPlanner`（支持动态上限） | 960 PDU 下请求数从 5 降到 1（用日志计数验证） | 1 天 |
| **R3** | C2 `ReadMultipleVarsAsync` 跨 DB 合并（P3 `ReadTagsAsync`） | `IPlcClient`、`SiemensClient`、`PlcSyncEngine` | 3 DB → 1 次往返，镜像值不变 | 1.5 天 |
| **R3** | C4 `maxGap` 切窗、C5 扫描抖动、D1/D2 配置校验、D3 启动自检、D5 写确认 | 多处 | 稀疏点位请求数下降；错配启动即报错 | 1.5 天 |

---

## 7. 附：S7.Net 0.20.0 关键 API 速查（本次反射实测）

```csharp
// 连接
Task OpenAsync(CancellationToken cancellationToken)
bool IsConnected { get; }
int  MaxPDUSize  { get; set; }        // 未连接时 240；握手后为协商值
int  ReadTimeout { get; set; }        // 默认 10000 ms
int  WriteTimeout{ get; set; }        // 默认 10000 ms

// 读
Task<byte[]> ReadBytesAsync(DataType dataType, int db, int startByteAdr, int count, CancellationToken ct)
Task         ReadBytesAsync(Memory<byte> buffer, DataType dataType, int db, int startByteAdr, CancellationToken ct)
Task         ReadMultipleVarsAsync(List<DataItem> dataItems, CancellationToken ct)   // 跨 DB 单 PDU

// 写
Task WriteBytesAsync(DataType dataType, int db, int startByteAdr, byte[] value, CancellationToken ct)
Task WriteBitAsync  (DataType dataType, int db, int startByteAdr, int bitAdr, bool value, CancellationToken ct)

// 结构化/字符串（当前未使用）
T    ReadClass<T>(int db, int startByteAdr)
void WriteClass(object classValue, int db, int startByteAdr)

enum DataType  { Counter=28, Timer=29, Input=129, Output=130, Memory=131, DataBlock=132 }
enum CpuType   { S7200=0, Logo0BA8=1, S7200Smart=2, S7300=10, S7400=20, S71200=30, S71500=40 }
enum VarType   { Bit=0, Byte=1, Word=2, DWord=3, Int=4, DInt=5, Real=6, LReal=7,
                 String=8, S7String=9, S7WString=10, Timer=11, Counter=12, DateTime=13, DateTimeLong=14 }
enum ErrorCode { NoError=0, WrongCPU_Type=1, ConnectionError=2, IPAddressNotAvailable=3,
                 WrongVarFormat=10, WrongNumberReceivedBytes=11, SendData=20, ReadData=30, WriteData=50 }
```

---

## 8. 西门子接入检查单（给现场/组态用）

- [ ] 通信 DB 已**取消** *Optimized block access*（属性里能看到"偏移量"列），且未勾选"仅符号访问"（D4）
- [ ] 业务数据走**专用通信 DB**（PLC 侧赋值同步），业务 DB 保持优化访问不受影响（D4 方案 1）
- [ ] 点位地址均以 `DB{n}.DB[DWBX]` 形式书写，**不含 M/I/Q/T/C**（当前版本已移除）
- [ ] DB 号 ≠ 0；`DBX` 带位号且位号 0~7；`DBW/DBD` 建议按 2/4 字节对齐
- [ ] 浮点点位在修完 A1 前，务必用 TIA 监视值与上位机显示值比对（尤其 `Real`）
- [ ] 字符串点位确认是 `String[n]`（需 A2 修复）还是 `Array[n] of Char`（当前可用）
- [ ] `EndianFormat` = `ABCD`（西门子全大端），不要手工改成 `DCBA`
- [ ] `CpuType`/`Rack`/`Slot` 与实际 CPU 匹配（S7-1200/1500 通常 `0/0` 或 `0/1`）
- [ ] 单 DB 窗口跨度不要过大（大跨度点位建议分区到不同 DB 或用 `maxGap` 切窗）
- [ ] PLC 侧对同一字节区**不要与上位机同时写**（上位机写整字/整字节，PLC 写位会竞争）

---

## 9. 修复记录（2026-08）

### 9.1 已修复

| # | 修复内容 | 涉及文件 | 验证 |
|---|---|---|---|
| A1 | 浮点/双精度字节序改为**复用整型路径**（`Int32BitsToSingle` / `Int64BitsToDouble`），删除 `ArrangeBytes` 交换表，新增 `ReadInt64/EncodeInt64` | `PlcCodec.cs` | 全类型（6 种数值类型）× 4 字节序 `Encode→Read` 往返矩阵；`Float` 与同宽 `Int32` 编码字节完全一致；`3F A0 00 00 → 1.25`（ABCD） |
| A3 | 引擎区域级故障隔离：每区域独立 `try/catch`（取消异常上抛）+ 连续失败计数 + 日志降噪 + 恢复日志；`ScanCompletedEventArgs.FailedRegions` 上报 | `SyncEngine/PlcSyncEngine.cs`、`Models/ScanCompletedEventArgs.cs` | 3 DB 中 1 个抛错 → 其余照常刷新、`FailedRegions` 正确、`HasFailures` 正确、恢复后自动回归、取消异常不被吞 |
| A4 | 新增**可选能力** `IPlcBitWriter`；`SiemensClient` 用 `S7.Net.WriteBitAsync` 原子写位；`PlcSession` 优先位写、否则回退整字节 RMW | `Abstractions/IPlcBitWriter.cs`、`Clients/SiemensClient.cs`、`TagEngine/PlcSession.cs` | 位写 Client：`WriteBitAsync` ×1 / 整字节写 ×0 / 参数正确 / 镜像不变；非位写 Client：回退 RMW `0x01\|bit3=0x09` |

### 9.1b 已修复（B 组：可用性）

| # | 修复内容 | 涉及文件 | 验证 |
|---|---|---|---|
| B1 | 新增 `IPlcFailureClassifier`（协议层自决链路/配置错误）+ 引擎连接状态机（1s→30s 指数退避重连、断线即中断本轮、配置错误不重连、`IsLinkDown` 暴露） | `Abstractions/IPlcFailureClassifier.cs`、`SyncEngine/PlcSyncEngine.cs`、`Clients/SiemensClient.cs` | 模拟断线 → `IsLinkDown`、自动重连（1→2）、扫描恢复、`StopAsync` 0ms；配置错误 → 不重连 |
| B2 | `SiemensOptions.ReadTimeout/WriteTimeout`（默认 2000ms）写入 `S7.Net.Plc`；新增 `PlcHostOptions.ScanTimeout` 单轮预算（超额跳过剩余区域） | `Clients/SiemensClient.cs`、`PlcHostOptions.cs`、`PlcServiceFactory.cs`、`SyncEngine/PlcSyncEngine.cs` | 反射校验超时落地；首区域 400ms + 预算 150ms → 151ms 收工、后续请求为 0 |
| B3 | `_plc.OpenAsync(ct)` | `Clients/SiemensClient.cs` | 预取消令牌 → 0ms 抛 `OperationCanceledException` |

### 9.2 按设计保留（不修复）

| # | 事项 | 设计依据 | 业务侧替代方案 |
|---|---|---|---|
| A2 | 不实现 `PlcDataType.S7String` | 编码/结构属于应用协议层；避免核心编解码变成品牌格式转换器 | ① 按 `Byte` 点位逐字节读写 ② `session.Mirror.GetRegion(regionKey)` 取原始 `BufferSlice` 自行解码（S7 STRING 头 / WString / BCD / 结构体均可） |

**回归结果**：`Ddon.VitrinPLC` 构建 0 警告 0 错误；33 项断言 ALL PASS（含 A1 矩阵、A3 隔离、A4 位写/回退，以及"String 为裸 ASCII"设计确认）。

> 现场约定仍需保留：**上位机只写下发区、PLC 只写采集区，同一字节不双向写**（§10.7 F 方案）。位写只解决"上位机内部同字节多 bit 连写"，不解决 PLC 侧竞争。

### 9.3 迁移须知（A1 的 breaking change）

- `Float` / `Double` 的字节序语义**变更为与整型一致**：`ABCD` = 大端、`DCBA` = 小端、`BADC` = 相邻字节交换、`CDAB` = 相邻字交换。
- 修复前"整型对、浮点错"是必然现象（同一 `EndianFormat` 不可能同时正确）。**只需按整型把 `Endian` 配对**：
  Siemens = `ABCD`、三菱 = `DCBA`、Omron = `CDAB`，浮点自动跟随。
- 若现场曾为"浮点看起来对"而把西门子改成 `DCBA`（或三菱改成 `ABCD`），请改回上述配对，并核对整型点位。

### 9.4 仍未处理（下一阶段）

C1 按 `MaxPDUSize` 动态定块、C2 `ReadMultipleVarsAsync` 跨 DB 合并、C3 写分块、C4 `maxGap` 切窗、C5 扫描抖动、D1~D5 配置校验与"优化的块访问"接入检查。

---

## 10. 位写入改造评估：写前读 PLC 真值（待决策）

> 状态：**已评估并否决**。最终采用 §2 A4 的「可选能力接口 `IPlcBitWriter`，Client 按需实现位写」（等价下表的 E 方案）。
> 否决理由：本方案每次 Bool 写要多 1 次 PLC 往返（写延迟翻倍）、新增"写依赖读成功"的失败模式，而收益可被 E 方案以零额外开销达成。
> 下列分析保留作为决策记录，若将来出现"协议不支持位写、又必须消除同字节竞争"的客户端（如某些网关），可作为兜底方案。

### 10.1 提案

`PlcSession.SetAsync` 处理 `Bool` 时，把 RMW 的"旧字节"来源从**内存镜像**改为**写前现读 PLC**：

```csharp
// 现在（A4，按字节写是有意设计，但旧字节来自镜像，最旧可达一个扫描周期）
var region = _mirror.GetRegion(addr.RegionKey);
bytes[0] = SetBit(region.ReadByte(addr.ByteOffset), addr.BitIndex, value);

// 提案：写前读一次 PLC 真值
var current = await ReadByteFromPlcAsync(tag, ct);       // 现读，非镜像
bytes[0] = SetBit(current, addr.BitIndex, value);
```

### 10.2 两类失效模式，方案分别能修到什么程度

| 失效模式 | 现状（读镜像） | 提案（写前现读） | 提案 + 串行化 |
|---|---|---|---|
| **① 上位机内**：同一字节 2 个 bit 在一个扫描周期内先后 `SetAsync` | ❌ 必丢：两次都读到同一份旧镜像 | ⚠️ 仍可能丢（两个线程的 read/write 会交错） | ✅ 不丢（读+写作为临界区） |
| **② 上位机 ↔ PLC**：PLC 在本周期内改了同字节其它位 | ❌ 必丢（镜像最旧 200ms） | 🟡 窗口从 **≤200ms 缩到 1 个 PLC 扫描周期（1~10ms）** | 🟡 同左，无法根治 |
| **③ 两个 `PlcSession`/进程同时写同一 PLC** | ❌ | ⚠️ 窄窗口 | ❌（进程内锁无效，需 PLC 侧协调） |

**结论**：提案能显著改善②，**但不能单独修复①**——read 和 write 是两次独立调用，`SiemensClient` 的 `SemaphoreSlim` 只保护单次调用，不保护"读-改-写"这一对。必须同时把 RMW 变成临界区。

③ 只能靠工程约定/polling 分区解决，见 10.8 的 F 方案。

### 10.3 协议对齐陷阱（必须先解决，否则会踩坑）

`IPlcClient.ReadBytesAsync(area, start, length)` 的 `length` 是**字节**，但字寻址协议内部会做 `length / 2`：

```csharp
// Clients/Mitsubishi/McProtocolClient.cs:50-53
var wordAddress = start / 2;
var wordCount  = length / 2;      // ← length = 1 时为 0，读到空数组
// Clients/MitsubishiClient.cs:57
Build3EReadFrame(area, start, length / 2);   // 旧实现同样问题
```

所以**不能简单读 1 字节**。正确做法是复用 `IPlcClient.Planner` 对单个 Tag 做规划（`SiemensClient` align=1 → 读 1 字节；`McProtocolClient` align=2 → 读对齐的 2 字节），再从返回的块里按偏移取目标字节：

```csharp
var region = _client.Planner.Plan(new[] { tag })[0];
var block  = region.Blocks[0];
var raw    = await _client.ReadBytesAsync(block.Area, block.StartOffset, block.Length, ct);
var slice  = new BufferSlice(raw, block.StartOffset);
var current = slice.ReadByte(tag.StartOffset);           // 区域绝对偏移，越界返回 0
```

### 10.4 影响范围

| 维度 | 影响 | 说明 |
|---|---|---|
| **接口** | **零改动** | `IPlcClient` 已同时具备 `ReadBytesAsync` + `WriteBytesAsync`；`PlcSession` 已持有 `_client` |
| **协议客户端** | **零改动**（前提：按 10.3 用 `Planner` 取对齐块） | Siemens/Mitsubishi/Omron/自定义全部复用现有读路径 |
| **引擎/镜像/Registry/Hub/DI** | 零影响 | 扫描循环、`ApplySnapshot`、计划缓存均不涉及写路径 |
| **VitrinRuntime** | 零影响 | 仍走 `session.SetAsync`（`PlcDataService.WriteTag`） |
| **代码量** | `PlcSession.cs` 约 +25~35 行（含锁与回退） | 可选：`PlcHostOptions` 加一个开关 |
| **PLC 通讯量** | 每次 Bool 写 **+1 次读作业** | 写从 1 job → 2 job；S7 单 job 约 1~5ms，**写延迟约翻倍（2~10ms）**；批量 20 个位控 ≈ 40 job（比现在多 20 次往返） |
| **扫描周期** | 轻微影响 | 读写共用同一连接 + `SemaphoreSlim`，额外 job 会占用扫描时间片；200ms 周期、位写不频繁时可忽略 |
| **失败模式** | **新增一条**：读失败 → 写失败 | 以前写不依赖读，现在依赖。建议"读失败回退镜像值 + 打 `Warning`"或"直接失败"（可配置） |
| **超时风险** | 放大 | 1 次写变 2 次作业，S7.Net 默认 10s 超时（B2）下，卡死概率翻倍 → 建议与本项一起做 B2 |
| **语义** | 与原则 2/3 仍自洽 | 不写镜像；但**写路径从"只写"变成"读+写"**，需在文档/契约里显式说明 |
| **测试** | 需更新 | 现有单测的 fake client 需能从 `ReadBytesAsync` 返回真实字节；否则 RMW 会读到 0 |
| **风险等级** | 低（前提 10.3 对齐 + 10.5 串行化） | 改动集中在一个方法内，可灰度（配置开关） |

### 10.5 必须配套：把 RMW 变成临界区

```csharp
private readonly SemaphoreSlim _bitWriteLock = new(1, 1);   // 每 PLC 一个 Session，粒度足够

if (tag.Type == PlcDataType.Bool)
{
    await _bitWriteLock.WaitAsync(ct);
    try
    {
        var current = await ReadByteForBitWriteAsync(tag, ct);
        bytes[0] = SetBit(current, addr.BitIndex, Convert.ToBoolean(value));
        await _client.WriteBytesAsync(addr, bytes, ct);
    }
    finally { _bitWriteLock.Release(); }
}
```

粒度选择：**per-session（每 PLC 一把锁）最简单**；若要高并发可退化为 per-byte 锁（`ConcurrentDictionary<int, SemaphoreSlim>`，key = hash(regionKey, byteOffset)），但收益有限（位写本身不是热点）。

### 10.6 推荐实现（若决定做）

```csharp
private async Task<byte> ReadByteForBitWriteAsync(CompiledTag tag, CancellationToken ct)
{
    try
    {
        var block = _client.Planner.Plan(new[] { tag })[0].Blocks[0];
        var raw = await _client.ReadBytesAsync(block.Area, block.StartOffset, block.Length, ct);
        if (raw.Length > 0)
            return new BufferSlice(raw, block.StartOffset).ReadByte(tag.StartOffset);
    }
    catch (OperationCanceledException) { throw; }
    catch (Exception ex)
    {
        _logger.LogWarning(ex, "位写入前读取 PLC 真值失败，回退镜像值: {Tag}", tag.Name);
    }

    return _mirror.GetRegion(tag.RegionKey).ReadByte(tag.StartOffset);   // 回退：旧行为
}
```

配置建议（`PlcHostOptions`）：`BitWriteReadBack` 三态 —— `ReadBack`（默认，推荐）/ `MirrorOnly`（旧行为）/ `ReadBackStrict`（读失败即写失败）。

### 10.7 备选方案对比

| 方案 | 修①上位机内 | 修②上位机↔PLC | 额外请求 | 改动面 | 评价 |
|---|---|---|---|---|---|
| **A** 现读 PLC 真值（本提案，不串行化） | ⚠️ 仍可能 | 🟡 窗口缩到 1 PLC 扫描 | +1 job/写 | `PlcSession` | 半程方案，不建议单独上 |
| B 现读 + 串行化 | ✅ | 🟡 | +1 job/写 | `PlcSession` | 与原方案等价，仍多 1 次往返 → 未采用 |
| C 写影子（记录"本会话刚写过的字节+位"合并，减少读） | ✅（配合锁） | 🟡 | 0（多数情况） | `PlcSession` + 状态管理 | 复杂、状态难收敛，非必要不引入 |
| D 位写合并队列（10~20ms 窗口内同字节合并成 1 次写） | ✅ | 🟡 | 0~少量 | `PlcSession` + 后台队列 | 写入语义变"异步/合并"，`WriteResult` 需重定义，慎用 |
| E 协议级原子位写（`S7.Net.WriteBitAsync`） | ✅ | ✅（PLC 内部原子） | 0 | 需扩 `IPlcClient` | 西门子最优，但已按设计否决（接口品牌化） |
| **F** PLC 侧独占"命令字/命令字节"（上位机只写自己的区，PLC 负责置位） | ✅ | ✅ | 0 | **PLC 程序** | 工业界根治做法，与框架无关，建议作为现场规范 |

### 10.8 结论

1. **技术上可行，改动小（仅 `PlcSession.cs`）、接口零改动** —— 但**必须**配合"读-改-写串行化"（10.5）与"按 Planner 对齐读"（10.3），否则等于没修还把延迟翻倍。
2. 收益：把"上位机写抹掉 PLC 同字节修改"的时间窗从 **≤1 个扫描周期（200ms）缩到 ≤1 个 PLC 扫描周期（1~10ms）**；彻底消除**上位机内同字节多 bit 连写**的丢更新。
3. 代价：Bool 写延迟翻倍（+1 次 PLC 往返）、写路径新增"读失败"分支、PLC 通讯量随位写次数线性增加。
4. **无法根治**"上位机与 PLC 对同一字节双向写"——这只能靠 F 方案（分区/命令字）在工程上解决。
5. 若要落地，建议与 **B2（超时配置）** 一起做，并在 `PlcHostOptions` 暴露 `BitWriteReadBack` 开关以灰度回退。

