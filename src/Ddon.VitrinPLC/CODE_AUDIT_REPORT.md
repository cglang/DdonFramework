# Ddon.VitrinPLC 代码审查报告

- **审查对象**：`src/Ddon.VitrinPLC`（仅此项目，54 个源文件 / 约 2.9k 行，含 7 个 `Clients/Mitsubishi/*` 子文件）
- **审查日期**：2026-10-29
- **审查方式**：全量源码阅读 + 协议帧手工推演（按字节核对 MC 3E / FINS-TCP 报文长度与偏移）+ 构建验证（`dotnet build`：0 warning / 0 error，见 §5 说明）
- **结论**：架构分层清晰、接口切分合理，但**协议层与一致性语义存在多处"静默错误"**——不抛异常、不报错，直接给出错误数据或错误地址。当前状态适合做 Demo，**不适合直接用于生产**。

---

## 0. 结论速览

| 级别 | 编号 | 问题 | 位置 | 后果 |
|---|---|---|---|---|
| 🔴 P0 | 1 | Siemens 客户端丢弃区域码，所有非 DB 区读写都落到 `DB0` | `Clients/SiemensClient.cs:57,76` | M/I/Q 区标签必然读错/写错 |
| 🔴 P0 | 2 | Mitsubishi 写帧缓冲区少 1 字节 | `Clients/MitsubishiClient.cs:111,124` | 任何写入抛 `ArgumentException` |
| 🔴 P0 | 3 | Mitsubishi/Omron 把"字节偏移"当"字偏移"用 | `MitsubishiClient.cs:56,70`、`OmronClient.cs:64,80` | 地址整体 ×2（D100 变成 D200） |
| 🔴 P0 | 4 | Omron FINS 封装/握手/响应偏移三处错误 | `OmronClient.cs:161-167,112-113,177-180` | 握手节点错、帧长度错、响应解析错位 |
| 🔴 P0 | 5 | 奇数长度读取导致流错位或永久挂起 | `MitsubishiClient.cs:56,136`、`OmronClient.cs:63,182` | 一次奇数窗口读 → 后续全部数据错乱/卡死 |
| 🔴 P0 | 6 | Bool 写入在 Mitsubishi/Omron 上载荷不足（1 字节 → 0 字） | `MitsubishiClient.cs:108`、`OmronClient.cs:143` | 布尔写必失败或流错位 |
| 🔴 P0 | 7 | 首个扫描周期产生"全量变化"误报（无基线） | `SyncEngine/PlcSyncEngine.cs:115-136` | 业务侧收到虚假"报警上升沿" |
| 🔴 P0 | 8 | 断线后镜像静默冻结，无重连、无健康度 | `PlcSyncEngine.cs:69-89`、`PlcMemoryMirror.cs:17` | 业务持续读到"看起来合法"的陈旧值 |
| 🟠 P1 | 9 | 首次扫描前 `Get<T>()` 返回 0/false 而不报错 | `PlcMemoryMirror.cs:28`、`BufferSlice.cs:19-23` | 静默默认值，无法区分"没读到"与"就是 0" |
| 🟠 P1 | 10 | Bool 写入是"陈旧镜像 read-modify-write" | `TagEngine/PlcSession.cs:57-62` | 同字节其它位被清零 |
| 🟠 P1 | 11 | `MapRegion(start,length)` 参数被丢弃 | `PlcServiceFactory.cs:22-23` | 配置无效但无提示；镜像区域大小由标签窗口反推 |
| 🟠 P1 | 12 | `BufferSlice.Length` 语义错误 + 越界读取错位 | `BufferSlice.cs:10,26-34` | `GetRegionInfo()` 返回值不可信 |
| 🟠 P1 | 13 | 字节序预设与 PLC 真实字节序可能整体颠倒 | `PlcCodec.cs:144-148`、`VitrinPlcBuilder.cs:46,61,76` | Float/Double/Int32 全错 |
| 🟠 P1 | 14 | 变化通知持锁调用用户回调（可重入崩溃） | `TagEngine/ChangeNotifier.cs:74-85` | `Collection was modified` / 扫描被慢回调拖死 |
| 🟠 P1 | 15 | 订阅强引用 + 空列表不回收 + 异常静默吞掉 | `ChangeNotifier.cs:28,51,89-96` | 内存泄漏、订阅失效无感知 |
| 🟠 P1 | 16 | 引擎/客户端生命周期无人 Dispose | `PlcServiceFactory.cs:33-45`、`PlcHub.cs:37-67` | 连接与 `SemaphoreSlim` 泄漏 |
| 🟠 P1 | 17 | 任一 PLC 连接失败即中断 Host 启动，且不回滚 | `PlcHub.cs:69-73` | 一台 PLC 掉线 → 整个服务起不来 |
| 🟠 P1 | 18 | 全链路无超时（连接/读/写） | `Clients/*.cs` | 单次写可无限挂起（UI 卡死） |
| 🟠 P1 | 19 | 无 PDU 分块，单个远程标签把读窗口撑爆 | `PlcSyncEngine.cs:110-113` | S7 报错 / MC 超点数限制 |
| 🟡 P2 | 20 | 每周期反复 `Parse` + 双重装箱 + 字典复制 | `PlcSyncEngine.cs:95-113,151-180` | GC/CPU 随标签数线性放大 |
| 🟡 P2 | 21 | `IPlcSession.Mirror` 暴露 `ApplySnapshot` | `Abstractions/IPlcSession.cs:11` | 破坏"镜像只读"原则 |
| 🟡 P2 | 22 | `WriteCommandService` 是死代码，且与 `PlcSession.SetAsync` 逻辑重复 | `SyncEngine/WriteCommandService.cs` | 两套写路径，修一处漏一处 |
| 🟡 P2 | 23 | `ScanCompleted` / `IPlcSyncEngine` 对外不可达 | `PlcSyncEngine.cs:27,142` | 公开能力形同虚设 |
| 🟡 P2 | 24 | 两套 Mitsubishi 实现，且公共 API 接的是坏的那套 | `VitrinPlcBuilder.cs:55-68` | `AddMitsubishi()` 必挂 |
| 🟡 P2 | 25 | README 宣称支持 Modbus / 寄存器区域，实际无实现 | `AddressParsers/ModbusAddressParser.cs` | 文档误导 |
| 🟡 P2 | 26 | DI 只能拿到 `IPlcHub`；重复注册静默丢弃；无 `AddLogging` 时解析失败 | `PlcMirrorServiceCollectionExtensions.cs:10-37` | 接入体验坑 |
| 🟡 P2 | 27 | 无 `Nullable`、无分析器、`0 warning` 是"关出来的" | `Ddon.VitrinPLC.csproj` | bug 不会被编译器拦 |
| 🟡 P2 | 28 | 文档/旧审查记录已漂移（引用不存在的文件与行号） | `ARCHITECTURE_REVIEW.md`、`.ai/doc/DDON_VITRINPLC.md` | 维护者被误导 |
| 🟡 P2 | 29 | 零自动化测试（`Test.VitrinPLC` 只是 Console 演示） | `test/Test.VitrinPLC/Program.cs` | 上述 P0 全部逃过回归 |

---

## 1. 协议层：实现与协议规范不符（P0 集中区）

### 1.1 Siemens：区域码被计算后丢弃 —— 非 DB 区读写全部落到 DB0

```csharp
// Clients/SiemensClient.cs:57
var (_, dbNumber) = ParseArea(area);                                    // areaCode 被丢掉
return await _plc.ReadBytesAsync(DataType.DataBlock, dbNumber, start, length, ct);

// Clients/SiemensClient.cs:74-76
var (_, dbNum, offset) = ParseWriteAddress(address);
await _plc.WriteBytesAsync(DataType.DataBlock, dbNum, offset, data);    // 永远 DataBlock
```

`ParseArea` 精心做了映射（`M→0x83`、`I→0x81`、`Q→0x82`），结果调用点用 `_` 丢弃，`DataType` 恒为 `DataBlock`。

**影响**：`MapTag("Run", "MW10", ...)`、`M0.0` 这类地址会被当成 `DB0.10` 去读。DB0 通常不存在 → S7 返回错误（每次扫描刷 warning），或更糟：某些 CPU/配置下 DB0 存在 → **读到完全不相关的数据且毫无报错**。
**修复**：把 `areaCode` 映射为 `S7.Net.DataType`（`Memory/Inputs/Outputs/Timer/Counter`）并传给读/写 API；`ParseWriteAddress` 同样返回 `DataType`。

### 1.2 Mitsubishi：写帧少分配 1 字节，`BlockCopy` 必抛异常

```csharp
// Clients/MitsubishiClient.cs:105-126
int dataLen = 10 + data.Length;          // 实际应为 11 + data.Length
var frame = new byte[7 + 2 + dataLen];   // 长度 = 19 + data.Length
...
frame[19] = (byte)(wordCount >> 8);
Buffer.BlockCopy(data, 0, frame, 20, data.Length);   // 需要 20 + data.Length → 越界
```

写数据起点是偏移 20，缓冲区只到 `19 + data.Length`，**恒定差 1 字节** → `ArgumentException: Offset and length were out of bounds`。
同时 `dataLen` 少算 1（漏了子命令字节的计数），`wordCount = data.Length / 2` 对奇数长度向下取整。

**影响**：`SetAsync` 对 Mitsubishi **100% 失败**（返回 `WriteResult.Fail`，业务层若不看 `Success` 会以为写成功）。
**修复**：`dataLen = 11 + data.Length`；缓冲区 `9 + dataLen`；统一用 `BinaryPrimitives.WriteUInt16LittleEndian` 写长度/点数，避免手算偏移。

### 1.3 Mitsubishi / Omron：字节偏移被当作字偏移

引擎传的是**字节偏移**：

```csharp
// SyncEngine/PlcSyncEngine.cs:106-113
minOff = Math.Min(minOff, addr.ByteOffset);   // ByteOffset：字节
byte[] rawSegment = await _client.ReadBytesAsync(area, minOff, length, ct);
```

而客户端直接当字用：

```csharp
// MitsubishiClient.cs:56
var request = Build3EReadFrame(area, start, length / 2);   // start 未 /2
// MitsubishiClient.cs:70
var request = Build3EWriteFrame(addr.Area, addr.ByteOffset / 2, data);  // 这个对了，读错

// OmronClient.cs:64,80
var finsCmd = BuildFinsRead(areaCode, start, wordCount);          // start 未 /2
var finsCmd = BuildFinsWrite(code, addr.ByteOffset / 2, data);    // 这个对了，读错
```

**影响**：`D100`（`ByteOffset=200`）被作为起始字 200 发送 → **实际读的是 D200**。读/写偏移不一致还导致"写进去的值在下一个周期读不回来"，只能靠肉眼比对 PLC 才能发现。
**佐证**：同项目的 `Clients/Mitsubishi/McProtocolClient.cs:50` 写的是 `start / 2`（正确），说明这是 `MitsubishiClient` 的笔误而非有意设计。

### 1.4 Omron FINS/TCP：三处偏移错误

```csharp
// ① 封装长度：FINS/TCP 的 Length = 8 + FINS帧长（Command 4 + Error 4 + FINS）
frame[7] = (byte)(finsCmd.Length + 4);      // OmronClient.cs:166 —— 应为 +8
// ② 握手应答：节点地址在 [16..19]/[20..23]（各 4 字节大端），没有"server node"这一项
_options.ClientNode = ack[19];              // OmronClient.cs:112
_options.ServerNode = ack[23];              // OmronClient.cs:113 —— 该字段在协议中不存在
// ③ 响应头：MRES/SRES 在 FINS 帧头 offset 10..11 → 绝对 26..27
int mres = header[28];                      // OmronClient.cs:177 —— 应为 26
int sres = header[29];                      // OmronClient.cs:178 —— 应为 27
```

另外握手应答的错误码字段（`[12..15]`）完全没检查，握手失败会被当成成功。

**影响**：Length 少 4 → PLC 认为报文不完整（网关侧可能直接断链）；`ServerNode` 取到垃圾值 → 目的节点地址非法；MRES/SRES 读到的是数据区前 2 字节 → 错误码判定完全随机，**正常响应也可能被判为错误，或错误响应被当成正常数据**。
**修复**：按 FINS/TCP 规范重写 `WrapFins`/`ReceiveFinsHandshakeAck`/`ReceiveFinsReadResponse`，并对 `SID` 做请求应答配对校验（当前只靠 `SemaphoreSlim` 串行保证，一旦流错位就永久错位）。

### 1.5 奇数长度读取：流错位 / 永久挂起

MC 与 FINS 都是"字"协议，一次读必须给整字；但引擎的窗口长度可能为奇数（例如 `Byte` 标签在奇地址，或 `String` 长度奇数）。

- Mitsubishi：`length / 2` 向下取整 → PLC 只回 `length-1` 字节，而 `ReceiveReadResponse(length)` 坚持读 `length` 字节 → **`ReadAsync` 一直等第 N 字节，直到扫描被取消**（表现为该 PLC 从此不再更新，日志无异常）。
- Omron：`(length + 1) / 2` 向上取整 → PLC 回 `length+1` 字节，而代码只读 `length` 字节 → 多出 1 字节留在缓冲区 → **之后每一次响应都错位 1 字节**，且 `MRES/SRES` 检查会开始随机失败。
- 两个客户端都没有"按 `dataLen` 字段读取剩余字节再丢弃"的重同步逻辑。

**修复**：读请求一律 `wordCount = (length + 1) / 2`，收到响应后按帧头 `dataLen` 精确读取、取前 `length` 字节返回；对残留字节显式丢弃。

### 1.6 Bool 写入在非 Siemens PLC 上不成立

`PlcCodec.Encode(Bool)` 只产出 1 字节，`WriteBytesAsync` 里 `wordCount = data.Length / 2 = 0`：

```csharp
// MitsubishiClient.cs:107-108
var (devCode, _) = GetDeviceCode(area);
int wordCount = data.Length / 2;      // = 0
// OmronClient.cs:143
int wordCount = data.Length / 2;      // = 0
```

**影响**：Bool 写入 = 0 点 + 1 字节非法载荷（Mitsubishi 还会先在 §1.2 崩掉）。正确的 MC 位写要 `subCommand=0x0001`，FINS 位写要 `areaCode|0x01` 子命令并在第 4 字节给 bit 位号——两者当前都不支持。
**修复**：位设备读写走独立位路径（`GetDeviceCode(area).isBit == true` → `subCommand=1`，点数按位计；FINS 位写 `area|0x01` + bit 偏移）。或者文档中明确"位设备只读"。

### 1.7 写字符串会破坏 S7 STRING 头 / 不支持非 ASCII

```csharp
// PlcCodec.cs:193-199
var enc = Encoding.ASCII.GetBytes(s ?? string.Empty);   // ASCII only
```

S7 `STRING` 在 DB 里带 2 字节头（max_len / actual_len），直接写裸 ASCII 会覆盖头部；`WSTRING`/中文更是完全丢失（变 `?`）。
**修复**：为 Siemens 增加 `STRING` 类型（写头 + 填充），或明确限制为"仅 Byte 数组/ASCII 且由用户自行预留头"。

### 1.8 无分块：一个远端标签能把单次请求撑爆

引擎按 region 取 `min..max` 窗口一次性读（`PlcSyncEngine.cs:110-113`）。若同一 DB/区域内有两个相距很远的标签（offset 0 与 offset 5000），单次请求就是 5000 字节：

- Siemens：超过 S7 PDU（典型 240/480 字节） → 每次扫描报错，该区域**永远同步失败**；
- Mitsubishi：超过 960 words 限制 → 报错；`McProtocolClient` 里有 `MaxWords=900` 分块，`MitsubishiClient` 没有。

**修复**：引擎层按 `MaxReadBytes`（客户端能力声明，如 `IPlcClient.MaxReadSize`）切块合并；或按"连续段"聚类而不是简单 min..max。

---

## 2. 一致性语义：比协议错误更隐蔽的"静默错误"

### 2.1 首个扫描周期产生全量"变化"

```csharp
// PlcSyncEngine.cs:115-136
var newData = new BufferSlice(rawSegment, minOff);
var oldData = _mirror.ApplySnapshot(regionKey, newData);   // 第一次是 new BufferSlice([],0)
...
if (!Equals(oldV, newV)) changes.Add(...);
```

第一次扫描时 `oldData` 是空切片 → 所有 `ReadByte` 返回 0 → 任何非零初值都会触发一次"变化"。

**影响**：`Subscribe<bool>("Alarm", ...)` 在启动瞬间就会收到一次 `false→true`，业务侧"报警计数 +1"、"开机写日志"、"下游 MES 上报"全部被污染。
**修复**：镜像增加 `IsInitialized`/`FirstSnapshotCompleted`，首帧只建基线（`NotifyChanges` 跳过），或给 `TagChange` 加 `IsBaseline` 标记。

### 2.2 断线后镜像静默冻结

- 引擎断线后每周期只 `LogWarning`（`PlcSyncEngine.cs:79-82`），**永不尝试重连**（`_client.IsConnected` 也没被使用）。
- `TcpClient.Connected` 本身不可靠（对端关闭后仍为 `true` 直到一次读写出错），即使将来加基于 `IsConnected` 的重连也会失灵。
- 镜像没有对外暴露"数据年龄"：`LastUpdateTime`（`PlcMemoryMirror.cs:17`）**从未被任何消费方读取**，`IPlcSession` 也没有 `IsHealthy`/`DataAge`。

**影响**：PLC 掉线后业务层继续 `Get<T>()`，读到的是最后一帧的"合法值"，**无任何手段察觉**。这是工业场景最危险的一类缺陷（比抛异常危险得多）。
**修复**：`IPlcSession` 暴露 `IsConnected` / `LastSuccessfulScanUtc` / `DataAge`；`Get<T>()` 提供 `GetOrDefault` 与"陈旧即抛/降级"策略；引擎内置指数退避重连 + 心跳。

### 2.3 首次扫描前返回 0/false

`RegisterRegion` 用 `new BufferSlice([], 0)`（`PlcMemoryMirror.cs:28`），`BufferSlice.ReadByte` 越界返回 0。所以 `session.Get<float>("Temp")` 在首帧前**返回 0.0f 且不抛异常**。

**修复**：切片为空时抛 `InvalidOperationException("镜像尚未完成首次同步")`，与 §2.1 一并解决。

### 2.4 Bool 写入的 read-modify-write 使用陈旧镜像

```csharp
// PlcSession.cs:57-62
bytes = PlcCodec.Encode(value, tag.Type, _endian, addr.ByteOffset, addr.BitIndex, tag.StringLength);
var region = _mirror.GetRegion(addr.RegionKey);
bytes[0] = SetBit(region.ReadByte(addr.ByteOffset), addr.BitIndex, Convert.ToBoolean(value));
```

写单个位必须先读回整字节，但"整字节"取自**可能已经过期、或根本不在当前读窗口内**的镜像：
- 该字节不在窗口内（新 `AddTag` 后尚未扫描）→ `ReadByte` 返回 0 → **写入的字节把同字节其它 7 个位全部清零**；
- 该字节在窗口内但上一个周期之后 PLC 已改变 → 同样把它们回退到旧值。

`Test.VitrinPLC/Program.cs` 里的 `AddTag` → 立即 `SetAsync` 正是这条路径。
**修复**：写位前向 PLC **现场读 1 字节**（或改写成 PLC 支持的位写指令，见 §1.6），不要复用镜像；同时把"读-改-写"过程纳入客户端的原子操作/序号保护。

### 2.5 `MapRegion` 的 start/length 被丢弃

```csharp
// PlcServiceFactory.cs:22-23
foreach (var r in options.Regions)
    mirror.RegisterRegion(r.Key, r.Area);     // r.Start / r.Length 未使用
```

`RegionConfig(Key, Area, Start, Length)` 的后两个字段在全项目**没有任何读取点**。用户按文档写 `h.MapRegion("DB1","DB1",0,512)` 期待 512 字节镜像，实际镜像永远只是"当前标签窗口"的长度（示例里是 11 字节），且起点随标签分布漂移。
`MemoryRegionInfo.StartOffset`（`Models/MemoryRegionInfo.cs:7`）也从未被赋值，恒为 0。

**修复**：要么真正实现"固定区域镜像"（按 `Start/Length` 分配缓冲区、按窗口回填，未读区间保留旧值），要么从 API 删除这两个参数并在文档里说明"镜像 = 标签窗口"。

### 2.6 `BufferSlice` 语义与越界行为

```csharp
// BufferSlice.cs:10
public int Length => _data.Length;      // 返回"窗口字节数"，与 _offset 无关
// BufferSlice.cs:26-34
var srcStart = index - _offset;
var srcLen = Math.Max(0, Math.Min(count, _data.Length - Math.Max(0, srcStart)));
if (srcLen > 0) Buffer.BlockCopy(_data, Math.Max(0, srcStart), result, 0, srcLen);
```

- `Length` 混淆了"底层数组长度"与"区域总长度"；`MemoryRegionInfo.Length` 因此在上首帧前是 0、之后是窗口长度，**语义都不对**。
- 当 `index < _offset`（读窗口之前的位置）时，`srcStart` 为负，`BlockCopy` 从数组**第 0 字节**搬到结果**第 0 字节**——不是按 `offset-index` 右移补齐，而是**整体错位**，静默返回错误字节。
- `ApplySnapshot` 用"窗口切片"整块替换 Region，窗口外的旧数据被丢弃；`RemoveTag` 收缩窗口后同样丢数据。

**修复**：`BufferSlice` 增加 `Length = dataLength - offset`（或显式 `WindowLength`）；`ReadBytes` 对 `index < offset` 的部分做零/旧值填充而非错位拷贝；镜像应"按偏移合并进固定大小区域"，而不是整体替换。

### 2.7 字节序预设可能整体颠倒

```csharp
// PlcCodec.cs:144-148
private static byte[] ArrangeBytes(byte[] src, int count, EndianFormat endian)
{
    if (endian == EndianFormat.ABCD) return src;   // "ABCD" = 原样返回
```

`src` 来自 `BitConverter.GetBytes`（x86/ARM 上为**小端**），所以在本实现里：

| Endian | 实际含义 |
|---|---|
| `ABCD` | 原样（= 小端字节序 `DCBA`） |
| `DCBA` | 反转（= 大端 `ABCD`） |
| `BADC` | 字内字节交换 |
| `CDAB` | 字序交换 |

而品牌预设是 `Siemens=ABCD`（S7 是**大端**，应为反转！）、`Mitsubishi=DCBA`（D 寄存器为**小端**，应原样！）、`Omron=CDAB`（应为字序交换，这里对）。
读与写走同一函数，所以**框架内部自测"往返一致"会通过，但和真实 PLC 交换就是错的**——这也是为什么这类 bug 极难自查。
另外完全没有判断 `BitConverter.IsLittleEndian`，代码在大端主机上行为不同。

**修复**：以"线上字节序"语义重写（`ABCD` 表示高字节在前，读取时按需反转并 `BinaryPrimitives.ReadSingleBigEndian` 等）；补 4 种字节序 × 9 种类型的往返单测；用真实/仿真 PLC 校准三家品牌的默认值。

---

## 3. 并发、生命周期与健壮性

### 3.1 `ChangeNotifier` 持锁调用用户回调

```csharp
// ChangeNotifier.cs:74-85
lock (_listLock)
{
    foreach (var sub in list)
    {
        if (sub.IsAlive) sub.Invoke(change.OldValue, change.NewValue);   // 用户代码在锁内执行
        ...
    }
}
```

- 回调里 `Dispose()`（取消订阅）或再 `Subscribe()` → 修改**正在被 foreach 的 `List`** → `InvalidOperationException: Collection was modified`，异常冒到 `ScanOnceAsync` → 被 `RunLoop` 当"扫描异常"记个 warning，**本轮剩余变化全部丢弃**。
- 一个慢回调（写数据库、`SetAsync(...).Wait()`）会阻塞**所有**标签的通知，并把扫描周期整体拖长。
- `Convert.ChangeType` 的异常被 `catch { }` 静默吞掉（`ChangeNotifier.cs:28,51`）：`Subscribe<float>` 名字打错/类型不符时，**订阅永远不触发，也没有任何日志**。
- 注释"订阅者通过 Dispose 自动移除，无内存泄漏"不成立：未 Dispose 的订阅强引用 `handler`（进而引用其 Target）→ 真正的内存泄漏。`IsAlive` 死代码分支永远不会命中（Dead 的已被 `Unsubscribe` 移除）。
- `NotificationChanges` 结束后不清理空列表 → 标签频繁订阅/退订时字典无界增长。

**修复**：锁内只做快照（`list.ToArray()`），锁外调用；用 `CopyOnWrite` 或 `ImmutableArray`；回调异常走 `ILogger` 并可选"熔断自动退订"；用 `WeakReference` 或至少在文档中明确"必须 Dispose"并提供 `CompositeDisposable`。

### 3.2 引擎并发与生命周期

- `StartAsync` 无锁 + `IsRunning` 判定（`PlcSyncEngine.cs:49`）：并发/重复调用会重复 `ConnectAsync`。
- `_cts` 从不 `Dispose`；`StopAsync` 后不置空 `_runTask`，重复 Start/Stop 会累积未释放的 `CancellationTokenSource`。
- `StopAsync` 把外部 `ct` 透传给 `DisconnectAsync`；Host 关闭时 `ct` 已取消 → **断连被跳过**，连接泄漏。
- `ScanOnceAsync` 是 public：业务线程调用它会与后台 loop 同时读同一 client、并交叉 `ApplySnapshot`（窗口长度可能不同）→ 镜像瞬时错乱。应加 `SemaphoreSlim(1,1)` 串行化或在接口上标注"仅引擎内部"。
- `PlcSyncEngine : IAsyncDisposable` 但**从未被 Dispose**（`PlcServiceFactory` 用 `ActivatorUtilities.CreateInstance`，容器不追踪）；`IPlcClient.Dispose()` 全项目**零调用**（`grep` 确认）→ `SemaphoreSlim`、`TcpClient`、`MemoryStream` 全泄漏。`PlcHub.RemovePlcAsync` 移除 PLC 后 client 也不释放。
- `SiemensClient.ConnectAsync` 每次 `new S7.Net.Plc(...)` 而不关闭旧的 → 重连泄漏 socket。
- `ActivatorUtilities.CreateInstance<PlcSyncEngine>(sp, client, mirror, registry, notifier, options.ScanInterval, parser)`（`PlcServiceFactory.cs:33-35`）依赖"按类型名贪心匹配"来绑定 7 个参数，构造函数一改签名就可能**静默错绑**（尤其 `EndianFormat` 这种单一值类型）。建议直接用 new 或改为 options 对象注入。

### 3.3 Host 启动的整体失败语义

```csharp
// PlcHub.cs:69-73
internal async Task StartAllAsync(CancellationToken ct)
{
    foreach (var engine in _engines.Values)
        await engine.StartAsync(ct);      // 任一失败 → 抛出 → 已启动的不回滚
}
```

- 一台 PLC 不可达 → `IHostedService.StartAsync` 抛异常 → **整个宿主启动失败**（Aspire/Worker/桌面托盘一并退出）。
- 顺序 await 且无超时：N 台离线 PLC 的 TCP 连接超时串行累加（`S7.Net.OpenAsync` 还没有 `ct`）。
- 与项目"多 PLC、互不干扰"的设计目标直接冲突。

**修复**：`Task.WhenAll` + 每台独立 try/catch + 失败降级为"该 PLC 不健康"，后台按退避持续重连；`StartAsync` 永不因单点失败抛出。

### 3.4 全链路无超时

连接（`S7.Net.OpenAsync()` 无 ct）、读、写都没有独立超时：`SetAsync` 的 `ct` 默认 `default` → 一次 PLC 无响应（或 §1.5 的奇数长度挂起）就会让调用方线程**无限期等待**；桌面端（`VitrinRuntime.Desktop` 就在本仓库）表现为 UI 卡死。
**修复**：给 `IPlcClient` 的操作加 `OperationTimeout`（`CancellationTokenSource.CancelAfter` 链式合并），并在 `SetAsync` 暴露 `timeout` 参数。

### 3.5 扫描循环的耗时账

`RunLoopAsync` 本身没有忙等问题（`delay > 0` 才 `Task.Delay`，符合预期），但扫描耗时超预算时会**连续背靠背执行**且没有任何"超时/降级/告警"，`ScanInterval` 也允许配置为 0 或负数（`PlcHostOptions.ScanInterval` 无校验）。

---

## 4. 性能与分配

| 位置 | 问题 |
|---|---|
| `PlcSyncEngine.cs:95` | 每周期 `_registry.GetAll()` 复制整个标签列表（`TagRegistry.cs:38-39` `new List<>(values)`） |
| `PlcSyncEngine.cs:104,111,157` | 每个标签每周期被 `_parser.Parse` **3 次**（分组 1 次 + 窗口 1 次 + 变化检测 1 次），每次都做正则匹配 + `new ParsedAddress()` |
| `PlcSyncEngine.cs:101-108` | 窗口计算与变化检测重复解析，`PlcByteSize.Get` 再算一遍 |
| `PlcSyncEngine.cs:123-124` | 每个标签 2 次装箱（`object oldV/newV`）+ `Equals(object,object)` |
| `PlcCodec.cs:25` | `(T)Convert.ChangeType(value, typeof(T))`：即便 `T` 与内部类型一致，也必然装箱 + 反射式转换 |
| `PlcMemoryMirror.cs:58-71` | `GetRegionInfo()` 每周期新建字典（旧审查已提，仍未修） |

以 500 标签 / 200ms 周期估算：约 1500 次正则解析 + 1000 次装箱 + 若干次 List/Dictionary 分配 —— 每秒 **~1.5 万次无效分配**，GC 压力与 CPU 在容器/低配工控机上会直接体现为扫描抖动。

**修复**：`TagDefinition` 在注册时**预解析并缓存** `ParsedAddress`（`TagDefinition.Parsed` 或 `TagRegistry` 内的 `ConcurrentDictionary<string, ParsedAddress>`）；变化检测改为强类型分支比较（现在 `ReadFromData` 已有 switch，只需返回 `ReadOnlySpan` 比较而非 `object`）。

---

## 5. 架构与 API 设计

1. **镜像"只读"原则被接口破坏**：`IPlcSession.Mirror` 返回 `IPlcMemoryMirror`，其中含 `ApplySnapshot` / `RegisterRegion`（`Abstractions/IPlcMemoryMirror.cs:14,16`）。业务层一次误调用即可污染镜像。建议拆成 `IPlcMirrorReader`（只读）+ 内部 `IPlcMirrorWriter`。
2. **写路径双实现**：`SyncEngine/WriteCommandService.cs` 与 `PlcSession.SetAsync` 逻辑几乎重复，但 `WriteCommandService` **从未被构造**（`PlcServiceFactory` 不建、DI 不注册）→ 纯死代码；同时它没有 §2.4 的位处理，也没有 §1.6 的协议适配。两条路径必须合并成一条。
3. **`ScanCompleted` / `IPlcSyncEngine` 对使用者不可达**：`PlcHub` 把 `_engines` 全私有（`PlcHub.cs:13`），`IPlcSession` 不暴露引擎 → 用户无法 `ScanOnceAsync`、无法拿 `Version`/`Elapsed`、无法订阅 `ScanCompleted`。要么暴露 `hub.Engine(name)`，要么删掉这些 API 降低表面。
4. **两套 Mitsubishi 实现并存**：`Clients/MitsubishiClient.cs`（公共 API `AddMitsubishi` 用，§1.2/§1.3 全错）与 `Clients/Mitsubishi/McProtocol*`（7 文件，偏移算对、有分块，本仓库 Desktop 端 `PlcManager.cs:281` 直接 `new McProtocolClient(...)` 绕过 Builder）。同一件事两套代码 + 两套质量 → 必然继续分叉。建议保留一套（推荐 `McProtocol*` 重构版）并让 `AddMitsubishi` 指向它。
5. **Modbus 是"文档特性"而非代码特性**：`ModbusAddressParser` 存在但无任何 client 使用，也没有 `AddModbus`；README 却把 `400001/000001` 列为支持格式。
6. **DI 体验坑**：
   - 只能注入 `IPlcHub`；不能注入"名为 main 的 `IPlcSession`"，业务代码到处 `hub.For("main")` 字符串魔法值。
   - `AddVitrinPlc` 内 `AddSingleton(sp => ...)`：**调用两次会静默丢弃第一批**（后注册的工厂覆盖前者，但两个 HostedService 都跑）。
   - 依赖 `ILoggerFactory`：宿主若未 `AddLogging()`，`sp.GetRequiredService<ILoggerFactory>()` 在解析 `IPlcHub` 时才炸，报错信息与真实原因相距甚远。
   - `PlcServiceFactory.Build` 里两处 `catch { }`（`PlcServiceFactory.cs:28`、`PlcSession.cs:121`）静默吞掉区域注册冲突，配置写错完全无感。
7. **`0 warning` 是"关出来的"**：`csproj` 未启用 `<Nullable>enable</Nullable>`，`common.props` 也没被 import；`AnalysisLevel=none`。当前代码里 `EventHandler ScanCompleted` 未初始化、`WriteResult.Fail(..., Exception ex = null)`、`Response = null!` 等若开启 nullable 会直接报出来。建议开 `<Nullable>enable</Nullable>` + `<AnalysisLevel>latest-recommended</AnalysisLevel>` + `<TreatWarningsAsErrors>`（至少 CI 上）。
8. **csproj 卫生**：`AllowUnsafeBlocks=true` 但无 unsafe 代码；`System.Text.Json`、`Microsoft.Extensions.Options.ConfigurationExtensions` 未被使用；`TargetFrameworks`（复数）用于单目标；`GeneratePackageOnBuild=true` 每次构建都打包（拖慢 dev loop）；NuGet 包缺 `<Description>`/`<PackageReadmeFile>`（`Readme.md` 没进包）。
9. **文档已漂移**：
   - `ARCHITECTURE_REVIEW.md` 引用 `PlcMirrorOptions.cs` / `PlcClientType.cs` / `AddressParser.cs` / `AddPlcMirror`（均已不存在）、行号全部对不上，且其"高优先级 1/2/3"实际已被修复 → 现状被误判。
   - `.ai/doc/DDON_VITRINPLC.md` 声称"监听 `TagRegistered` 自动扩展区域"（引擎并未订阅该事件，只是每周期全量读注册表）、"34 源文件"（实际 54）。
10. **零自动化测试**：`test/Test.VitrinPLC` 只有 `Program.cs` 一个连真实 PLC 的演示程序 → §1 的 6 个 P0 全部无法在 CI 中暴露。协议层完全可以用"帧字节断言 + 本地 `TcpListener` 假 PLC"覆盖，成本很低。
11. **工程集成**：`DdonFramework.sln`（默认 sln）**不含**本项目，只在 `DdonFramework.01.sln` 里；`publish-projects.txt` 却包含它 → 本地/CI 构建与发布范围不一致，容易出现"改了但没编"。

---

## 6. 经推演**不成立**的疑点（避免误伤）

- **扫描循环忙等**：`delay > 0` 才 `Task.Delay`，扫描耗时超预算时背靠背执行属于预期行为，不是 spin。
- **`PlcSyncEngine` 依赖具体类**：已修正为 `IPlcMemoryMirror` / `ITagRegistry` / `IChangeNotifier`（旧审查第 1 条已过期）。
- **`PlcHub` 依赖具体类**：已改为 `IPlcSession` / `IPlcSyncEngine`（旧审查第 2 条已过期）。
- **Mitsubishi MC 3E 读请求帧**：`Build3EReadFrame` 的 subheader / 数据长度 / 命令 / 软元件代码排列均符合 3E 二进制规范（问题只在 §1.3 的偏移语义和 §1.5 的奇数长度）。
- **`MemoryRegion` 的 `ReaderWriterLockSlim`**：`Data` 属性读取引用的原子性是有保障的（引用赋值原子），因此"无锁读取"实际安全；但反过来说明这把锁**基本没用**（`Data`/`Length` 都绕过锁），属于"看起来线程安全"的误导性代码，建议要么用 `Volatile.Read` 明确表达，要么删锁。

---

## 7. 建议的修复路线

**第 0 步（半天，先止损）**
- 在 `ReadMe`/包描述顶部标注：*Siemens 仅支持 DB 区；Mitsubishi/Omron 客户端未经真实 PLC 验证，请勿用于生产*。
- 把 `AddMitsubishi` 改为使用 `McProtocolClient`（或直接标记 `[Obsolete]`），避免用户踩 §1.2/§1.3。

**第 1 步（协议层，1~2 周）**
1. Siemens：引入 `DataType` 映射（§1.1）；读请求按 PDU 上限分块（§1.8）。
2. Mitsubishi：修写帧长度/偏移（§1.2）、读起始字 `/2`（§1.3）、奇数长度按 `dataLen` 精确读（§1.5）、位设备走位命令（§1.6）。
3. Omron：修 FINS 封装长度、握手节点、MRES/SRES 偏移（§1.4）、位写子命令、SID 配对。
4. 字节序：按"线上字节序"重写 `PlcCodec`，用 `BinaryPrimitives.*BigEndian/LittleEndian`，并针对 4×9 组合写单测（§2.7）。
5. 用 `TcpListener` 搭"假 PLC"回环测试：请求帧逐字节断言、异常帧（错误码/错位/断链）注入。

**第 2 步（一致性语义，1 周）**
6. 镜像：固定区域 + 按偏移合并 + `IsInitialized` + `LastSuccessfulScanUtc`（§2.1/2.3/2.5/2.6）。
7. 会话：`IsHealthy`/`DataAge`/`GetOrDefault`，陈旧策略可配（§2.2）。
8. 写入：位写改为"现场读 1 字节"或原生位指令（§2.4）；合并 `WriteCommandService` 与 `PlcSession.SetAsync`（§5.2）。
9. 引擎：指数退避重连 + 心跳 + 扫描互斥 + 超时（§2.2/§3.2/§3.4）。

**第 3 步（健壮性与体验）**
10. `ChangeNotifier`：锁外回调 + 异常日志 + 空表回收（§3.1）。
11. 生命周期：`PlcHub` 实现 `IAsyncDisposable`，统一 `Dispose` client/engine；`StartAllAsync` 改为并行 + 单点失败降级（§3.2/§3.3）。
12. 引擎/镜像的 `DisposeAsync` 交由 DI 容器追踪。
13. DI：支持 `AddVitrinPlc` 多次调用合并、命名 `IPlcSession` 注入、未注册 Logging 时给明确异常（§5.6）。
14. 性能：Tag 预解析缓存 + 强类型比较（§4）。
15. 工程：`Nullable` + 分析器 + CI 测试；把项目加进默认 `DdonFramework.sln`；删无用包引用。

**第 4 步（文档）**
16. 重写 `ARCHITECTURE_REVIEW.md` / `.ai/doc/DDON_VITRINPLC.md`，删除"Modbus 支持""MemRegion length"等不存在的承诺（§5.9/§5.5）。

---

## 8. 附录：最小回归测试清单（建议先写这些）

| # | 用例 | 断言 |
|---|---|---|
| 1 | Siemens `M0.0` 读 | 请求里 `DataType.Memory`、db=0、offset=0 |
| 2 | Siemens `DB1.DBD0` Float=1.0 | 读回 1.0f（字节序 ABCD/BADC/CDAB/DCBA 全测） |
| 3 | Mitsubishi `D100` Int16 读 | 请求起始字 = 100（不是 200） |
| 4 | Mitsubishi `D100` Int16 写 | 不抛异常，帧长 = 11 + payload |
| 5 | Mitsubishi 奇数长度窗口读（3 字节） | 返回 3 字节，后续请求仍能正确解析（流不错位） |
| 6 | Omron FINS 读 D100 | 封装 Length = 8+18；MRES/SRES 从 26/27 取 |
| 7 | Bool 写（三家） | 位指令正确 / 同字节其它位不变 |
| 8 | 首帧扫描 | `changes` 为空（基线） |
| 9 | 首次扫描前 `Get` | 抛"未初始化" |
| 10 | 断链后 3 个周期 | `IsHealthy == false`，且第 N 秒重连成功 |
| 11 | 回调里 `Dispose()` 自己 | 不抛 `Collection was modified` |
| 12 | 一台 PLC 不可达 | Host 启动成功，其余 PLC 正常扫描 |
| 13 | `MapRegion` 或删除该 API | 行为与文档一致 |
