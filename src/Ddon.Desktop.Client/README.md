# @ddon/desktop-sdk

Ddon Desktop 前端桥接与自动状态同步 SDK。

## 作用

- 自动识别 WebView / 浏览器运行环境并创建对应传输通道。
- 提供 `invoke` 调用后端桥接方法，业务无需关心消息协议。
- 提供 `useState` 获取自动同步的响应式状态对象，后端 `BridgeState` 通过 `Mutate(...)` 更新后页面自动刷新，并按版本号丢弃过期快照。
- 自动安装宿主约定的 `window.ui` 与 `window.injectBridge`，并处理 WebView 通道切换与 WebSocket 重连后的快照补齐。

## 使用

```ts
import { invoke, useState } from '@ddon/desktop-sdk';

const plc = useState<{ speed: number }>('plc');
await invoke('Plc.WriteSpeed', { value: 12.5 });
```

入口文件引入一次即可：

```ts
import '@ddon/desktop-sdk';
```

## 本地示例引用

当前仓库示例项目通过 Vite alias 和 tsconfig paths 指向本目录源码：

```ts
// vite.config.ts
resolve: { alias: { '@ddon/desktop-sdk': resolve(__dirname, '../../../src/Ddon.Desktop.Client/src/index.ts') } }
```

后续发布为 npm 包后，直接添加依赖即可。

## 浏览器模式地址

默认后端地址为 `http://localhost:5000`。如需修改，可在页面加载前设置：

```ts
window.__DDON_BRIDGE_URL__ = 'http://127.0.0.1:5000';
```
