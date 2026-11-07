# AI 上下文记录

本文档记录 AI 助手在与该代码库交互过程中了解和操作的上下文信息。

## 当前会话上下文

### 最近操作
- **Ddon.Pipeline 修复**: 修复 6 个问题（2025-06）
  1. `MoveNext()` 反向迭代 → 前向迭代（符合 IEnumerator 契约）
  2. `Reset()` 设 `_curIndex = -1`（原为 `Count`，越界）
  3. `AddMiddleware` 设 `_curIndex = Count - 1`（原为 `Count`）
  4. `Dispose()` 移除 `GC.SuppressFinalize`（无终结器）
  5. `ContainerPipelineInstanceProvider` 变量名 `feneralMiddleware` → `generalMiddleware`
  6. `Build()` 新增 `IPipelineInstanceProvider` 参数重载（原硬编码 DefaultPipelineInstanceProvider）
  7. `DecisionPipeline.Build<TContext>` 移除 `where TContext : new()` 约束
  - Ddon.Pipeline + Ddon.Serial + Ddon.Socket 全部构建通过（0 警告 0 错误）

- **实现 Ddon.Serial 框架**: 根据 Ddon.Serial/设计文档.md，完整实现了 24 个源文件
  - Abstractions 9 接口、Builder 3 类、Configuration 2 类
  - Core 6 实现、Models 2 类、Hosted 1 类、Extensions 1 类
  - 构建成功（netstandard2.0 + net8.0，0 警告 0 错误）

- **实现 Ddon.Socket 框架**: 按照 Ddon.Serial 同构架构重新实现
  - 22 源文件，与 Serial 架构一一对应
  - Server 模式：新增 `SocketServer`（TcpListener + accept 循环）
  - Client 模式：`SocketWorker(TcpClient)` 构造支持已接受的连接
  - SocketEndpointBuilder：`Build(TcpClient)` 重载用于 Server 模式创建 Endpoint
  - 构建成功（netstandard2.0 + net8.0，0 警告 0 错误）

- **Ddon.Socket 断线自动重连**: 实现 Client 模式断线自动重连
  - 新增 `DefaultReconnectStrategy` — 指数退避（1s→2s→4s→8s→15s→封顶 30s）
  - `SocketEndpoint.OnDisconnected` — 触发 `ReconnectLoopAsync` 后台重连
  - `SocketWorker.ConnectAsync` — 修复 `_receiveCts` 不可复用的 bug（dispose 旧对象，创建新的）
  - `SocketEndpointBuilder.Build(TcpClient)` — Server 端接受连接的 Endpoint 不重连
  - `StopAsync` — 先 cancel 再 await 重连任务，确保干净退出
  - 构建成功（0 警告 0 错误）

- **重构 Ddon.OpenProtocol**: 完全重写 Open Protocol TCP Client（2026-06）
  - 删除旧 DdonOPClient 目录（6 个旧文件）
  - 按 Ddon.Socket 同构七层结构重构（25 个新文件）
  - TCP 传输复用 Ddon.Socket 的 `ISocketWorker`
  - 5 个核心问题修复：
    1. NUL 终止符写死 → `MessageTerminator` 枚举（None/Nul/CrLf/Custom）
    2. Mid0004 无法处理 → `RequestResponseMatcher` 自动路由 + `OpenProtocolException`
    3. 订阅结果不可等待 → `SubscribeAsync<T>` 首个响应 Task
    4. 命名空间/结构混乱 → `Ddon.OpenProtocol.*` 统一 + 七层结构
    5. 自定义 MID 不便捷 → `RegisterCustomMid<T>()` 类型驱动
  - 构建成功（netstandard2.0 + net8.0，0 警告 0 错误）

- **生成 Ddon.VitrinPLC 上下文文档**: 读取全部 34 源文件，生成 `.ai/doc/DDON_VITRINPLC.md`（2026-07）
  - 四层架构、数据流、使用示例、地址格式、已知问题

- **Ddon.VitrinPLC 依赖解耦**: PlcSyncEngine 改为依赖接口（2026-07）
  - `IPlcMemoryMirror` 接口新增 `ApplySnapshot` / `GetRegionInfo` 方法
  - `PlcSyncEngine` 字段和构造函数参数 `PlcMemoryMirror` → `IPlcMemoryMirror`
  - 构建成功（0 警告 0 错误）

- **Ddon.VitrinPLC 运行时 Tag/PLC 动态管理**: 提升 Tag 和 PLC 为运行时对象（2026-07）
  - Tag 运行时化：`ITagRegistry` 新增 `Unregister` / `TagRegistered` / `TagUnregistered`；`IPlcSession` 新增 `AddTag` / `RemoveTag` / `Tags`
  - PLC 运行时化：`IPlcHub` 新增 `AddPlcAsync` / `RemovePlcAsync`；`PlcHub` 改为 `ConcurrentDictionary`
  - `PlcSyncEngine` 监听 `TagRegistered` 事件动态扩展区域
  - 提取 `PlcServiceFactory`（`ActivatorUtilities.CreateInstance`），解决 DI 手动构造问题
  - 修复 `PlcHub.AddPlcAsync` 连接失败时回滚注册
  - 构建成功（0 警告 0 错误），测试项目运行验证通过

- **重写 Ddon.VitrinPLC 工作原理文档**: 按当前源码全量重写 `.ai/doc/DDON_VITRINPLC.md`
  - 补齐 `BufferSlice.Offset` 语义、扫描窗口(minOff/maxOff)算法、启动/装配链路
  - 记录两套三菱实现（`Clients/MitsubishiClient` vs `Clients/Mitsubishi/McProtocolClient`）
  - 新增实测缺陷清单：OmronClient `WrapFins` 数组越界（不可用）、MC 位写入点数为 0、
    Siemens 强制走 DB 区、无重连、Bool 写入 RMW 丢更新、通知在锁内回调、奇偏移错位等

- **Ddon.VitrinPLC P1/P2 重构：职责下沉**（2026-08）
  - **P1 编译期解析**：新增 `Models/CompiledTag.cs`；`TagRegistry(IPlcAddressParser)` 在 `Register` 时 parse 一次；
    `PlcMemoryMirror` / `PlcSyncEngine` / `PlcSession` **全部去掉了 `IPlcAddressParser` 依赖**，热路径零解析
  - **P2 读取规划下沉**：新增 `Abstractions/IPlcReadPlanner.cs`（`PlcRegionPlan` / `PlcReadBlock`）+ `BlockReadPlanner`；
    `IPlcClient` 新增 `Planner`（DIM）与 `WriteBytesAsync(ParsedAddress,...)`（DIM）；4 个内置 Client 各自给 Planner：
    Siemens(200B 拆块)、Mitsubishi/MC(align 2, 900 字)、Omron(align 2)
  - `ScanOnceAsync` 重写为“执行计划 + 分块拼接 + 每区域一次 ApplySnapshot + CompiledTag 差分”；
    计划缓存由 `TagRegistered/TagUnregistered` 失效（消除每周期 GetAll/分组字典分配）
  - 顺带修复：MC 协议奇偏移错位（planner align 2）、`MemoryRegionInfo.StartOffset` 但有值、写路径不再二次 parse
  - 忠实性验证：临时工程用 fake `IPlcClient` 驱动真实引擎，21 项断言全通（planner 对齐/拆块、分块拼接、差分、
    Version 递增、动态 AddTag 计划重建、Bool 写 读-改-写、镜像不变）
  - 库构建 0 警告 0 错误；VitrinRuntime 仅用公共 API，签名均兼容
  - 遗留（优先）：`PlcCodec` 浮点/整数字节序语义不一致（`Int32 ABCD`=大端，`Float ABCD`=原样小端，
    Siemens REAL 需 DCBA 才对）；Omron `WrapFins` 越界、MC 位写入点数为 0、Siemens 非 DB 区

- **Ddon.VitrinPLC 西门子收窄为仅 DB 块**（2026-08）
  - `SiemensAddressParser` 删除 M 区正则，只保留 `DB<n>.DB[DWBX]<off>[.<bit>]`；新增校验：`DB 块号 > 0`、
    `位号 0~7`、`DBX` 必须带位号；非 DB 地址抛 `NotSupportedException` 并在消息里说明“M/I/Q/T/C 区域已移除”
  - `SiemensClient.ParseArea` → `ParseDbNumber`（仅接受 `DB<n>`，读写固定 `DataType.DataBlock`），
    彻底消除“区域码被丢弃导致 M 区落到 DB0”的歧义
  - 验证：12 个非 DB 地址全部拒绝、DB 地址/非法 DB 地址边界用例全通过（46 项断言 ALL PASS）；库 0 警告 0 错误
  - 已同步 `.ai/doc/DDON_VITRINPLC.md` §10/§15#3 与 `src/Ddon.VitrinPLC/Readme.md` 地址表
  - 注意：`test/Test.UniPLC` 是引用已不存在的 `Ddon.UniPLC` 命名空间的孤儿项目（未入 sln），其中有 M/I/Q 断言，未动

- **新增西门子专项分析文档**：`.ai/doc/DDON_VITRINPLC_SIEMENS.md`（2026-08）
  - 通读西门子全链路（Parser→Client→Planner→Engine→Codec）并反射验证 S7.Net 0.20.0 API 与默认值
  - 13 项问题分级：A1 浮点字节序与整型不一致（实测 3F A0 00 00 用 ABCD 读出 5.7485E-41）、
    A2 S7 STRING 2 字节头未处理、A3 一个 DB 失败拖垮整轮扫描、A4 位写 RMW 丢更新、
    B1 无重连、B2 S7.Net 默认超时 10s 未配置、B3 连接不可取消、B4 无区域健康状态、
    C1 固定 200B 块 vs MaxPDUSize(默认240/可协商960)、C2 未用 ReadMultipleVars、C3 写无分块、
    C4 稀疏窗口跨度过大、C5 多 PLC 同相位、D1~D5 配置/契约（含“优化的块访问”DB 必须关闭）
  - 附 R1/R2/R3 整改路线（文件清单+验证方式+工作量）、S7.Net API 速查表、现场接入检查单
  - `ai.md` 索引与 `DDON_VITRINPLC.md` §11 已加交叉引用

- **修复 Ddon.VitrinPLC 西门子 A 类缺陷（A1/A3）**（2026-08，31 项断言 ALL PASS，库 0 警告 0 错误）
  - A1 字节序：`PlcCodec` 浮点/双精度改为复用整型路径（`Int32BitsToSingle`/`Int64BitsToDouble`），删除 `ArrangeBytes`，
    新增 `ReadInt64/EncodeInt64`；`ABCD` 对全类型统一大端（**breaking**：只需按整型配对 Endian）
  - A3 引擎区域级隔离：每区域 try/catch（取消异常仍上抛）+ 连续失败计数 + 日志降噪 + `ScanCompletedEventArgs.FailedRegions`
  - A4 最终采用**可选能力接口 `IPlcBitWriter`（Client 按需实现）**：`IPlcClient` 写契约不变，
    `SiemensClient` 实现 `WriteBitAsync`（S7.Net 原子位写），未实现的 Client 自动回退整字节 RMW
  - 备选方案「写前现读 PLC 真值 + RMW 串行化」已评估**否决**（+1 次往返/写、写依赖读成功），分析留档于西门子文档 §10
  - **A2（S7String）按设计不实施**：字符串恒为 ASCII，其它编码由业务按 Byte / `Mirror.GetRegion()` 取原始字节处理
  - 文档：`DDON_VITRINPLC.md` §7（字节序表 + 字符串设计说明）、§8.2（Bool 写设计说明与规避约定）、§15 #6/#17；
    `DDON_VITRINPLC_SIEMENS.md`（摘要状态列、A2/A4 改为设计决策小节、§9 修复记录拆成「已修复/按设计保留/迁移须知/待办」）

- **修复 Ddon.VitrinPLC 西门子 B 组（B1/B2/B3），B4 判定为非问题**（2026-08，49 项断言 ALL PASS）
  - B1：新增可选接口 `IPlcFailureClassifier`（`PlcFailureKind.Connection/Configuration/Unknown`），`SiemensClient` 按 `PlcException.ErrorCode` 分类；
    引擎加连接状态机 `EnsureLinkAsync`（1s→30s 指数退避、断线即中断本轮、配置错误不重连、`IPlcSyncEngine.IsLinkDown`）
  - B2：`SiemensOptions.ReadTimeout/WriteTimeout`（默认 2000ms，S7.Net 默认 10000ms）在 `OpenAsync` 前写入 `Plc`；
    新增 `PlcHostOptions.ScanTimeout` 单轮预算（超额跳过剩余区域并计入 `FailedRegions`）；VitrinRuntime 从 ConnectionOptions 读取
  - B3：`_plc.OpenAsync(ct)` 连接可取消
  - **B4（区域级健康状态 PlcRegionState）确认不作为问题**：`ScanCompleted.FailedRegions` + 区域失败/恢复日志 + `IsLinkDown` + `Mirror.Version/LastUpdateTime` 已足够
  - 文档：`DDON_VITRINPLC_SIEMENS.md` §0 状态列、§3（B1b/B2/B3 已实施、B4 非问题）、§6 路线表、§9.1b/9.4；`DDON_VITRINPLC.md` §6/§15；`Readme.md` 新增「断线与超时」

- **删除 Ddon.VitrinPLC 死代码 `WriteCommandService` / `IWriteCommandService`**（2026-08）
  - 删除前核查：源码 0 处 `new WriteCommandService`、0 处 DI 注册、0 处注入/`GetRequiredService`；
    不在 sln/csproj 中显式列出（SDK 通配）；无程序集扫描机制（Module/EventBus/Bridge）会捕获
  - 二者与 `PlcSession.SetAsync` 写逻辑重复，写入能力现只保留一条路径
  - 库构建 0 警告 0 错误；文档 `DDON_VITRINPLC.md` 的目录表/§8.2/§15 #13/§17/§18.2 已同步

### Ddon.Serial 关键设计决策
1. Pipeline 使用 Ddon.Pipeline（设计文档明确要求）
2. 每个 Endpoint 完全独立（Worker/Pipeline/Dispatcher/Protocol/Handler）
3. Worker 使用 `SerialPort.BaseStream.ReadAsync` 实现真正异步 IO
4. 协议解码支持内部缓冲（`_receiveBuffer`），处理不完整帧
5. Manager 仅管理 Endpoint 生命周期，不参与数据处理
6. Dispatcher 是 Pipeline 之后的独立步骤（非终端 Middleware）
7. Factory 优先从 DI 容器解析，回退到 Activator.CreateInstance
8. DI 注册采用 Singleton SerialManager + 可选 HostedService

### 已知问题/待办
- Ddon.OpenProtocol 已重构完成（0 警告 0 错误），无待办
- Ddon.VitrinPLC 架构审查问题 #1、#2、#3 已修复；当前遗留缺陷见 `.ai/doc/DDON_VITRINPLC.md` §15（Omron 不可用、MC 位写入、Siemens 非 DB 区、无重连等）

## 代码库约定速查
| 约定 | 说明 |
|------|------|
| 代码无注释 | 项目中代码文件不写注释 |
| 文件名大小写 | PascalCase |
| 命名空间 | 与文件夹路径一致 |
| DI 扩展命名空间 | Microsoft.Extensions.DependencyInjection |
| 属性文件 | common.props + version.props 分离 |
