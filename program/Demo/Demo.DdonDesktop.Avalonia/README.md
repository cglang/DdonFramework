# Demo.DdonDesktop.Avalonia — Ddon Desktop Bridge 全能力演示（Avalonia）

基于 **Ddon.Desktop.Avalonia** 的桌面程序：后端是 Kestrel + DI + Bridge，前端是
**Vue 3 + Element Plus + Vite**。页面里的所有能力（包括窗口、剪贴板、文件对话框）
都通过同一个 Bridge 访问原生端。

## 1. 运行方式

> 需要 .NET SDK 10（Avalonia 12 的 XAML 编译器要求 Roslyn 4.14+，SDK 8 无法编译）。

| 环境 | 前端来源 | 启动方式 |
| --- | --- | --- |
| 开发环境 | `npm run dev` 启动的 Vite 实例（默认 `http://127.0.0.1:5173/`） | `dotnet run`（Debug 默认开发环境，会自动 `npm install` + `npm run dev`） |
| 正式环境 | Kestrel 托管的 `wwwroot` 发布版（`http://127.0.0.1:5180/`） | `npm run build` 后 `dotnet run --env=prod`（或 `-c Release`） |

环境解析优先级：

```
命令行 --env=dev|prod / --dev / --prod
  → 环境变量 DDON_DEMO_ENV
  → appsettings.json 的 Demo:Environment
  → 编译配置（Debug = Development，Release = Production）
```

配置项（`appsettings.json`）：

```jsonc
{
  "HostUrls": { "BackendUrl": "http://127.0.0.1:5180" },
  "Frontend": {
    "DevServerUrl": "http://127.0.0.1:5173/",
    "ProductionPath": "/",       // 正式环境相对后端地址的路径
    "ProjectPath": ""            // 可选：手动指定 frontend 目录
  },
  "Window": {
    "Title": "Ddon Desktop Bridge Demo (Avalonia)",
    "WindowState": "Normal",
    "Width": 1400,
    "Height": 860
  }
}
```

开发环境下 `DevServerLauncher`（实现 `IHostedService`，在 WebView 导航前完成）会：

1. 先探测 `DevServerUrl` 是否已有实例，有则直接复用；
2. 从程序目录向上查找 `frontend/package.json`（`dotnet run` 时程序在 `bin/Debug/...`）；
3. `node_modules` 不存在时先 `npm install`；
4. 启动 `npm run dev -- --port 5173 --strictPort`，轮询到页面可访问后再导航 WebView；
5. 日志写入 `bin/.../logs/dev-server.log`，退出应用时结束该进程树。

浏览器调试：直接打开 `http://127.0.0.1:5173/`，前端自动切换为 HTTP Bridge
（`POST /api/bridge/invoke`，Vite 已代理 `/api` → `http://127.0.0.1:5180`）。

## 2. 目录结构

```
Demo.DdonDesktop.Avalonia/
├── Program.cs                      Avalonia 入口（固定工作目录到程序目录）
├── App.axaml / App.axaml.cs        宿主：环境选择、DI 注册、启动 Vite
├── appsettings.json
├── Bridge/
│   ├── DemoBridgeService.cs        [BridgeService("demo")] invoke 全能力 + 定时推送
│   ├── PlatformBridgeService.cs    [BridgeService("platform")] 平台能力
│   └── DemoModels.cs               DTO
├── Services/
│   ├── BridgeShowcaseService.cs    [BridgeService("bridge")] 自省 / 二次调用 / 动态订阅
│   ├── ClientEventBridgeService.cs 前端 → 原生端事件订阅（client.message）
│   └── DevServerLauncher.cs        开发环境启动 / 停止 Vite（IHostedService）
├── Platform/                       Avalonia 平台能力实现
├── Events/DemoEvents.cs            [BridgeEvent] 事件模型
└── frontend/                       Vue 3 + Element Plus + Vite
    └── src/
        ├── bridge.ts               invoke / publish / on / off / onTraffic
        ├── api/demo.ts             类型化调用封装
        ├── App.vue                 侧边导航 + 环境标识 + Bridge 监视器
        └── views/                  Home / Invoke / Events / Bridge / Platform
```

## 3. Bridge 能力清单

### 3.1 前端 → 原生端（invoke）

```ts
await ui.invoke<string>('demo.echo', 'hello')                 // 单参数：直接传值
await ui.invoke<number>('demo.add', { a: 1, b: 2 })           // 多参数：JSON 对象
await ui.invoke<CalcResult>('demo.calc', { left: 9, right: 3, op: 'divide' })
```

- 支持同步方法、`Task`、`Task<T>`（自动 await 并取 `Result`）；
- 多参数按参数名绑定（兼容 camelCase / PascalCase，缺失参数使用默认值）；
- 单参数简单类型允许 `{ text: "..." }` 或原始值两种写法；
- 异常会以 `error` 回传，前端 `Promise` 被 reject；
- 返回值统一使用 camelCase（WebView 与 HTTP 两种模式一致）。

### 3.2 原生端 → 前端（push）

```csharp
[BridgeEvent(Name = "demo.tick")]
public sealed class DemoTickEvent { public long Sequence { get; set; } }

await bridge.PublishAsync(new DemoTickEvent { Sequence = 1 });
```

```ts
const off = ui.on<DemoTickEvent>('demo.tick', (e) => console.log(e.sequence))
off()          // 或 ui.off('demo.tick')，支持多个订阅者
```

### 3.3 前端 → 原生端（事件）

```ts
await ui.publish('client.message', { text: 'hello', sender: 'ui' })
```

```csharp
_bridge.On<ClientMessage>("client.message", message => { ... });  // IHostedService 中注册
```

Avalonia WebView 模式下前端通过 `invokeCSharpAction` 发送、原生端通过
`WebView.InvokeScript("window.ui.onMessage(...)")` 推送；浏览器模式走
`POST /api/bridge/event`，两者最终都进入同一个 `ITransport` 事件总线。

### 3.4 自省与运行时能力

```ts
const services = await ui.invoke<BridgeServiceDescriptor[]>('bridge.describe')
const info = await ui.invoke<TransportInfo>('bridge.getTransportInfo')
await ui.invoke('bridge.invoke', { method: 'demo.echo', payload: 'nested' }) // 原生端内部再分发
await ui.invoke('bridge.subscribe', 'demo.customEvent')                    // 原生端动态订阅
const subs = await ui.invoke<ServerSubscriptionInfo[]>('bridge.subscriptions')
```

HTTP 模式下也可以直接访问 `GET /api/bridge/describe`。

### 3.5 平台能力

| 能力 | 调用 | 实现 |
| --- | --- | --- |
| 窗口 | `window.minimize / maximize / restore / close / setTitle / drag` | 框架 `WindowBridgeService` + `AvaloniaWindow` |
| 剪贴板 | `platform.readClipboard / writeClipboard` | 框架 `AvaloniaClipboard` |
| 文件对话框 | `platform.openFile / saveFile / openFolder` | 框架 `AvaloniaFileDialog`、`AvaloniaOpenFolder` |
| 通知 | `platform.notify` | `AvaloniaMessageBoxNotification` |
| Shell | `platform.openUrl / openPath` | `AvaloniaShell` |
| 进程 | `platform.startProcess` | `AvaloniaProcess` |
| 能力矩阵 | `platform.getCapabilities` | `PlatformBridgeService` |

## 4. 页面说明

| 页面 | 内容 |
| --- | --- |
| 概览 | 环境/宿主信息、能力入口、环境切换说明 |
| Invoke 调用 | 同步/异步/多参数/复杂对象/void/异常、动态调用面板、调用结果 |
| 事件通道 | 定时推送（demo.tick / demo.notice）、前端发布事件（client.message → demo.clientEcho） |
| Bridge 能力 | 服务自省、传输层信息、原生端二次调用、动态订阅/退订、服务端 Emit |
| 平台能力 | 窗口控制、剪贴板、文件对话框、通知、Shell、进程、能力矩阵 |

右下角 **Bridge 监视器** 会实时记录所有 invoke / response / publish / event 流量与耗时。

## 5. 常见问题

- **5173 端口被占用**：先结束残留的 node 进程；或修改 `Frontend:DevServerUrl` 与
  `vite.config.ts` 的 `server.port`。
- **未找到 frontend 目录**：用 `dotnet run` 从项目目录启动，或显式配置 `Frontend:ProjectPath`。
- **正式环境页面空白**：先执行 `npm run build`（产物输出到 `wwwroot/`），再以 `--env=prod` 启动。
- **窗口/对话框无效**：浏览器模式下没有原生窗口，请使用桌面宿主。
- **Linux WebView 无法显示**：Avalonia WebView 在 Linux 下依赖 WebKitGTK（框架已配置优先使用 WebKitGTK）。
