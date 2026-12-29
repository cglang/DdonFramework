import { bindStateSync } from './state';

declare global {
  interface Window {
    ui: UiBridge,
    platform?: string
  }
}

interface Request {
  id: string;
  method: string;
  payload?: unknown;
}

interface Response {
  id: string;
  success: boolean;
  data?: unknown;
  error?: string;
}

interface Transport {
  invoke<T>(method: string, payload?: unknown): Promise<T>;
  publish(eventName: string, data?: unknown): Promise<void>;
  on<T>(eventName: string, handler: (data: T) => void): void;
  off(eventName: string): void;
  onMessage(message: string): void;
}

class BrowserTransport implements Transport {
  private baseUrl: string;
  private handlers = new Map<string, (d: unknown) => void>();
  private socket: WebSocket | null = null;
  private reconnectTimer: ReturnType<typeof setTimeout> | null = null;

  constructor(baseUrl = '') {
    this.baseUrl = baseUrl;
    this.connectWebSocket();
  }

  private connectWebSocket(): void {
    if (typeof WebSocket === 'undefined') return;

    const base = this.baseUrl || window.location.origin;
    const wsUrl = `${base.replace(/^http/, 'ws')}/api/bridge/ws`;
    const socket = new WebSocket(wsUrl);
    this.socket = socket;

    socket.onmessage = (event) => {
      if (typeof event.data === 'string') this.onMessage(event.data);
    };

    socket.onopen = () => {
      // 连接建立/重连后通知状态层重新拉快照，补齐断开期间可能错过的变更
      window.dispatchEvent(new CustomEvent('bridge:reconnected'));
    };

    socket.onclose = () => {
      if (this.socket === socket) this.socket = null;
      if (this.reconnectTimer === null) {
        this.reconnectTimer = setTimeout(() => {
          this.reconnectTimer = null;
          this.connectWebSocket();
        }, 1000);
      }
    };

    socket.onerror = () => socket.close();
  }

  async invoke<T>(method: string, payload?: unknown): Promise<T> {
    const req: Request = { id: crypto.randomUUID(), method, payload };
    const r = await fetch(`${this.baseUrl}/api/bridge/invoke`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(req) });
    const res: Response = await r.json();
    if (!res.success) throw new Error(res.error ?? 'Bridge invoke failed');
    return res.data as T;
  }

  async publish(eventName: string, data?: unknown): Promise<void> {
    await fetch(`${this.baseUrl}/api/bridge/event`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ name: eventName, data }) });
  }

  on<T>(eventName: string, handler: (data: T) => void): void {
    this.handlers.set(eventName, handler as (d: unknown) => void);
  }

  off(eventName: string): void {
    this.handlers.delete(eventName);
  }

  onMessage(message: string): void {
    try {
      const msg = JSON.parse(message);
      if (msg.type === 'event') {
        const handler = this.handlers.get(msg.data.name);
        if (handler) handler(msg.data.data);
      }
    } catch {
      // 忽略非桥接协议消息
    }
  }
}

class WebViewTransport implements Transport {
  private pending = new Map<string, (r: Response) => void>();
  private handlers = new Map<string, (d: unknown) => void>();

  onMessage(_message: string): void {
    const msg = JSON.parse(_message);
    if (msg.type === 'response') {
      const resolve = this.pending.get(msg.data.id);
      if (resolve) {
        resolve(msg.data);
        this.pending.delete(msg.data.id);
      }
    } else if (msg.type === 'event') {
      const h = this.handlers.get(msg.data.name);
      if (h) h(msg.data.data);
    }
  }

  invoke<T>(method: string, payload?: unknown): Promise<T> {
    return new Promise((resolve, reject) => {
      const req: Request = { id: crypto.randomUUID(), method, payload };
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

  on<T>(eventName: string, handler: (data: T) => void): void {
    this.handlers.set(eventName, handler as (d: unknown) => void);
  }
  off(eventName: string): void {
    this.handlers.delete(eventName);
  }
}

export interface UiBridge {
  invoke<T>(method: string, payload?: unknown): Promise<T>;
  publish(eventName: string, data?: unknown): Promise<void>;
  on<T>(eventName: string, handler: (data: T) => void): void;
  off(eventName: string): void;
  onMessage(message: string): void;
}

export function createBridge(): UiBridge {
  const isWebView = window.platform == "webview";
  const transport = isWebView ? new WebViewTransport() : new BrowserTransport("http://localhost:5000");
  return {
    invoke: <T>(m: string, p?: unknown) => transport.invoke<T>(m, p),
    publish: (e: string, d?: unknown) => transport.publish(e, d),
    on: <T>(e: string, h: (d: T) => void) => transport.on(e, h),
    off: (e: string) => transport.off(e),
    onMessage: (e: string) => transport.onMessage(e),
  };
}

declare global {
  function invokeCSharpAction(data: unknown): void;
  function injectBridge(): void;
  // function onNativeMessage(message: string): void;
}

globalThis.injectBridge = () => {
  window.platform = "webview"
  init();
};

// globalThis.onNativeMessage = (message: string) => {
//   window.ui.onMessage(message);
// };

export function init() {
  window.ui = createBridge()
  bindStateSync();
}
