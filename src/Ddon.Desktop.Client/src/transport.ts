/** 桥接协议请求结构 */
export interface BridgeRequest {
  /** 请求唯一标识 */
  id: string;
  /** 桥接方法名（service.method 或 method） */
  method: string;
  /** 调用参数 */
  payload?: unknown;
}

/** 桥接协议响应结构 */
export interface BridgeResponse {
  /** 对应的请求标识 */
  id: string;
  /** 调用是否成功 */
  success: boolean;
  /** 成功时的返回数据 */
  data?: unknown;
  /** 失败时的错误信息 */
  error?: string;
}

/** 挂在 window.ui 上的桥接门面接口 */
export interface UiBridge {
  invoke<T>(method: string, payload?: unknown): Promise<T>;
  publish(eventName: string, data?: unknown): Promise<void>;
  on<T>(eventName: string, handler: (data: T) => void): void;
  off(eventName: string): void;
  onMessage(message: string): void;
}

/** 底层传输通道接口 */
export interface Transport {
  invoke<T>(method: string, payload?: unknown): Promise<T>;
  publish(eventName: string, data?: unknown): Promise<void>;
  on<T>(eventName: string, handler: (data: T) => void): void;
  off(eventName: string): void;
  onMessage(message: string): void;
  /** 连接建立/重连成功后的回调，用于重新同步状态快照 */
  onReconnected?: () => void;
  /** 释放连接资源 */
  dispose?(): void;
}

declare global {
  /** 由 WebView 宿主注入的向原生端发送消息的全局函数 */
  function invokeCSharpAction(data: string): void;

  interface Window {
    ui?: UiBridge;
    platform?: string;
    injectBridge?: () => void;
    __DDON_BRIDGE_URL__?: string;
  }
}

/**
 * 传输基类：统一事件处理器注册与事件分发，子类只负责底层消息收发。
 */
export abstract class BaseTransport implements Transport {
  protected handlers = new Map<string, (d: unknown) => void>();
  onReconnected?: () => void;

  abstract invoke<T>(method: string, payload?: unknown): Promise<T>;
  abstract publish(eventName: string, data?: unknown): Promise<void>;
  abstract onMessage(message: string): void;

  on<T>(eventName: string, handler: (data: T) => void): void {
    this.handlers.set(eventName, handler as (d: unknown) => void);
  }

  off(eventName: string): void {
    this.handlers.delete(eventName);
  }

  /** 把事件分发给对应订阅者 */
  protected dispatchEvent(eventName: string, data: unknown): void {
    const handler = this.handlers.get(eventName);
    if (handler) handler(data);
  }
}

/**
 * 浏览器模式传输：HTTP 负责 invoke/publish，WebSocket 负责接收后端事件。
 */
export class BrowserTransport extends BaseTransport {
  private baseUrl: string;
  private socket: WebSocket | null = null;
  private reconnectTimer: ReturnType<typeof setTimeout> | null = null;
  private stopped = false;

  constructor(baseUrl = '') {
    super();
    this.baseUrl = baseUrl;
    this.connectWebSocket();
  }

  /** 建立或重连 WebSocket */
  private connectWebSocket(): void {
    if (this.stopped || typeof WebSocket === 'undefined') return;

    const base = this.baseUrl || window.location.origin;
    const wsUrl = `${base.replace(/^http/, 'ws')}/api/bridge/ws`;
    const socket = new WebSocket(wsUrl);
    this.socket = socket;

    socket.onmessage = (event) => {
      if (typeof event.data === 'string') this.onMessage(event.data);
    };

    socket.onopen = () => {
      // 连接建立/重连后通知上层重新拉取状态快照
      this.onReconnected?.();
    };

    socket.onclose = () => {
      if (this.socket === socket) this.socket = null;
      if (this.stopped || this.reconnectTimer !== null) return;

      this.reconnectTimer = setTimeout(() => {
        this.reconnectTimer = null;
        this.connectWebSocket();
      }, 1000);
    };

    socket.onerror = () => socket.close();
  }

  dispose(): void {
    this.stopped = true;
    if (this.reconnectTimer !== null) {
      clearTimeout(this.reconnectTimer);
      this.reconnectTimer = null;
    }
    this.socket?.close();
    this.socket = null;
    this.handlers.clear();
  }

  async invoke<T>(method: string, payload?: unknown): Promise<T> {
    const req: BridgeRequest = { id: crypto.randomUUID(), method, payload };
    const r = await fetch(`${this.baseUrl}/api/bridge/invoke`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(req)
    });
    const res: BridgeResponse = await r.json();
    if (!res.success) throw new Error(res.error ?? 'Bridge invoke failed');
    return res.data as T;
  }

  async publish(eventName: string, data?: unknown): Promise<void> {
    await fetch(`${this.baseUrl}/api/bridge/event`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ name: eventName, data })
    });
  }

  onMessage(message: string): void {
    try {
      const msg = JSON.parse(message);
      if (msg.type === 'event') {
        this.dispatchEvent(msg.data.name, msg.data.data);
      }
    } catch {
      // 忽略非桥接协议消息
    }
  }
}

/**
 * WebView 模式传输：通过原生注入的 invokeCSharpAction 发送、window.ui.onMessage 接收。
 */
export class WebViewTransport extends BaseTransport {
  private pending = new Map<string, (r: BridgeResponse) => void>();

  onMessage(message: string): void {
    try {
      const msg = JSON.parse(message);
      if (msg.type === 'response') {
        const resolve = this.pending.get(msg.data.id);
        if (resolve) {
          resolve(msg.data);
          this.pending.delete(msg.data.id);
        }
      } else if (msg.type === 'event') {
        this.dispatchEvent(msg.data.name, msg.data.data);
      }
    } catch {
      // 忽略非桥接协议消息
    }
  }

  invoke<T>(method: string, payload?: unknown): Promise<T> {
    return new Promise((resolve, reject) => {
      const req: BridgeRequest = { id: crypto.randomUUID(), method, payload };
      this.pending.set(req.id, (r) => {
        if (!r.success) reject(new Error(r.error ?? 'Bridge invoke failed'));
        else resolve(r.data as T);
      });
      invokeCSharpAction(JSON.stringify({ type: 'invoke', data: req }));
    });
  }

  async publish(eventName: string, data?: unknown): Promise<void> {
    invokeCSharpAction(JSON.stringify({ type: 'event', data: { name: eventName, data } }));
  }
}

/**
 * 按当前运行环境创建传输通道：WebView 用原生消息，浏览器用 HTTP + WebSocket。
 */
export function createTransport(): Transport {
  const isWebView = typeof window !== 'undefined' && window.platform === 'webview';
  if (isWebView) return new WebViewTransport();

  const baseUrl = (typeof window !== 'undefined' && window.__DDON_BRIDGE_URL__) || 'http://localhost:5000';
  return new BrowserTransport(baseUrl);
}
