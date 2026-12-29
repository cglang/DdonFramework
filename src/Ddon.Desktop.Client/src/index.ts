import { reactive } from 'vue';
import { createTransport, type Transport, type UiBridge } from './transport';

export type { BridgeRequest, BridgeResponse, Transport, UiBridge } from './transport';
export { BrowserTransport, WebViewTransport } from './transport';

/** 状态快照响应（__state.get 返回值） */
interface StateSnapshot {
  /** 状态版本号，单调递增 */
  version: number;
  /** 状态对象快照 */
  data?: unknown;
}

/** 状态快照推送消息（__state.patch 事件负载） */
interface StatePatch extends StateSnapshot {
  /** 状态名称 */
  name: string;
}

const stores = new Map<string, Record<string, any>>();
const versions = new Map<string, number>();
const userHandlers = new Map<string, (d: unknown) => void>();
let activeTransport: Transport | null = null;
let globalsInstalled = false;

/** 获取当前传输通道，尚未初始化时自动初始化 */
function requireTransport(): Transport {
  if (!activeTransport) initBridge();
  return activeTransport!;
}

/**
 * 应用状态快照：只有版本号比本地更新时才覆盖，避免旧的 HTTP 快照覆盖新的 WebSocket patch。
 */
function applyState(name: string, version: number, data: unknown): void {
  const state = stores.get(name);
  if (!state) return;

  const currentVersion = versions.get(name);
  if (currentVersion !== undefined && version <= currentVersion) return;

  if (data && typeof data === 'object') Object.assign(state, data);
  versions.set(name, version);
}

/** 重新拉取全部已创建状态的快照，用于通道重建或 WebSocket 重连后补齐变化 */
function resyncStates(transport: Transport): void {
  for (const name of stores.keys()) {
    transport.invoke<StateSnapshot | null>('__state.get', { name })
      .then(snapshot => {
        if (snapshot) applyState(name, snapshot.version, snapshot.data);
      })
      .catch(() => { /* 通道未就绪时忽略，下次连接或页面挂载会重新拉取 */ });
  }
}

/**
 * 初始化或重新初始化桥接通道：释放旧通道、创建新通道，并恢复状态与事件监听。
 */
export function initBridge(): void {
  if (typeof window === 'undefined') return;

  activeTransport?.dispose?.();
  const transport = createTransport();
  activeTransport = transport;

  transport.on<StatePatch>('__state.patch', ({ name, version, data }) => {
    applyState(name, version, data);
  });

  for (const [eventName, handler] of userHandlers) {
    transport.on(eventName, handler);
  }

  transport.onReconnected = () => resyncStates(transport);
  resyncStates(transport);
}

/** 安装 window.ui 与 window.injectBridge 等宿主约定的全局入口 */
function installGlobals(): void {
  if (globalsInstalled || typeof window === 'undefined') return;
  globalsInstalled = true;

  const bridge: UiBridge = {
    invoke: <T>(m: string, p?: unknown) => requireTransport().invoke<T>(m, p),
    publish: (e: string, d?: unknown) => requireTransport().publish(e, d),
    on: <T>(e: string, h: (d: T) => void) => on(e, h),
    off: (e: string) => off(e),
    onMessage: (m: string) => activeTransport?.onMessage(m),
  };

  window.ui = bridge;
  window.injectBridge = () => {
    window.platform = 'webview';
    initBridge();
  };
}

/**
 * 调用后端桥接方法。
 */
export async function invoke<T>(method: string, payload?: unknown): Promise<T> {
  installGlobals();
  return requireTransport().invoke<T>(method, payload);
}

/**
 * 向后端发布事件（低频扩展能力，普通业务优先使用 invoke / useState）。
 */
export async function publish(eventName: string, data?: unknown): Promise<void> {
  installGlobals();
  return requireTransport().publish(eventName, data);
}

/**
 * 订阅后端推送事件。
 */
export function on<T>(eventName: string, handler: (data: T) => void): void {
  installGlobals();
  userHandlers.set(eventName, handler as (d: unknown) => void);
  const transport = requireTransport();
  transport.off(eventName);
  transport.on(eventName, handler);
}

/**
 * 取消指定事件名的订阅。
 */
export function off(eventName: string): void {
  installGlobals();
  userHandlers.delete(eventName);
  activeTransport?.off(eventName);
}

/**
 * 获取按名称自动同步的响应式状态对象；
 * 后端状态对象更新后，页面绑定的字段自动刷新。
 */
export function useState<T extends object>(name: string): T {
  installGlobals();

  let state = stores.get(name);
  if (!state) {
    state = reactive({} as Record<string, any>);
    stores.set(name, state);
    requireTransport().invoke<StateSnapshot | null>('__state.get', { name })
      .then(snapshot => {
        if (snapshot) applyState(name, snapshot.version, snapshot.data);
      })
      .catch(() => {});
  }

  return state as T;
}

// 模块加载时自动安装全局桥接并初始化通道
installGlobals();
initBridge();
