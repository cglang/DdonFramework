/**
 * Ddon Desktop Bridge 客户端
 * ---------------------------------------------------------------------------
 * 能力一览：
 *   invoke(method, payload)  前端 → 原生端 调用（同步/异步/多参数/复杂对象/异常）
 *   publish(name, data)      前端 → 原生端 事件
 *   on(name, handler)        订阅原生端事件（后端 IUiBridge.PublishAsync 推送）
 *   off(name)                退订
 *   onTraffic(handler)       监听全部桥接流量（用于内置的 Bridge 监视器）
 *
 * 传输层自动选择：
 *   - Avalonia WebView 宿主：invokeCSharpAction 发送 / window.ui.onMessage 接收
 *   - WPF WebView2 宿主：chrome.webview.postMessage / message 事件
 *   - 普通浏览器：POST /api/bridge/*（HTTP 桥接）
 */

export type PlatformKind = 'webview' | 'http'

interface WebViewBridge {
  postMessage(message: string): void
  addEventListener(type: 'message', handler: (event: { data: string }) => void): void
}

interface NativeChannel {
  postMessage(message: string): void
}

interface BridgeRequest {
  id: string
  method: string
  payload?: unknown
}

interface BridgeResponse {
  id: string
  success: boolean
  data?: unknown
  error?: string
}

interface BridgeEventEnvelope {
  name: string
  data?: unknown
}

export type TrafficKind = 'invoke' | 'response' | 'publish' | 'event' | 'error'

export interface TrafficRecord {
  id: number
  kind: TrafficKind
  label: string
  detail?: unknown
  durationMs?: number
  ok: boolean
  time: string
}

type EventHandler = (data: unknown) => void

interface PendingRequest {
  resolve: (value: unknown) => void
  reject: (reason: Error) => void
  timer?: number
}

const MAX_HISTORY = 200

function createId(): string {
  const cryptoApi = window.crypto as Crypto | undefined
  if (cryptoApi && typeof cryptoApi.randomUUID === 'function') {
    return cryptoApi.randomUUID()
  }
  return `${Date.now().toString(16)}-${Math.random().toString(16).slice(2)}`
}

function nowText(): string {
  return new Date().toLocaleTimeString('zh-CN', { hour12: false })
}

function stringify(value: unknown): string {
  if (value === undefined || value === null) return ''
  if (typeof value === 'string') return value
  try {
    return JSON.stringify(value)
  } catch {
    return String(value)
  }
}

export class BridgeClient {
  private readonly pending = new Map<string, PendingRequest>()
  private readonly handlers = new Map<string, Set<EventHandler>>()
  private readonly trafficListeners = new Set<(record: TrafficRecord) => void>()
  private readonly historyList: TrafficRecord[] = []
  private trafficSequence = 0

  constructor() {
    const host = window as unknown as NativeHostWindow
    // WPF WebView2 模式（Avalonia 下原生消息由 window.ui.onMessage 注入）
    host.chrome?.webview?.addEventListener('message', (event) => this.handleNativeMessage(event.data))
  }

  /** 当前运行平台：webview（桌面宿主）/ http（普通浏览器） */
  get platform(): PlatformKind {
    return this.detectNativeChannel() ? 'webview' : 'http'
  }

  /** 是否运行在桌面宿主内（决定原生端 → 前端 推送是否可用） */
  get isDesktop(): boolean {
    return this.detectNativeChannel() !== undefined
  }

  /** 最近的桥接流量（最多 200 条） */
  get history(): readonly TrafficRecord[] {
    return this.historyList
  }

  /** 已订阅的事件名 */
  get subscriptions(): string[] {
    return [...this.handlers.keys()]
  }

  /** 订阅桥接流量（用于监视器） */
  onTraffic(listener: (record: TrafficRecord) => void): () => void {
    this.trafficListeners.add(listener)
    return () => {
      this.trafficListeners.delete(listener)
    }
  }

  clearHistory(): void {
    this.historyList.length = 0
  }

  // ------------------------------------------------------------------ invoke

  async invoke<T>(method: string, payload?: unknown, timeoutMs = 60_000): Promise<T> {
    const startedAt = performance.now()
    this.record('invoke', method, payload, true)

    try {
      const data = await this.dispatchInvoke<T>(method, payload, timeoutMs)
      this.record('response', method, data, true, performance.now() - startedAt)
      return data
    } catch (error) {
      const message = error instanceof Error ? error.message : String(error)
      this.record('error', method, message, false, performance.now() - startedAt)
      throw error instanceof Error ? error : new Error(message)
    }
  }

  private dispatchInvoke<T>(method: string, payload: unknown, timeoutMs: number): Promise<T> {
    const native = this.detectNativeChannel()
    if (!native) {
      return this.httpInvoke<T>(method, payload)
    }

    const id = createId()

    return new Promise<T>((resolve, reject) => {
      const timer = window.setTimeout(() => {
        this.pending.delete(id)
        reject(new Error(`调用超时（${timeoutMs}ms）：${method}`))
      }, timeoutMs)

      this.pending.set(id, {
        resolve: (value) => resolve(value as T),
        reject,
        timer,
      })

      const request: BridgeRequest = { id, method, payload }
      native.postMessage(JSON.stringify({ type: 'invoke', data: request }))
    })
  }

  private async httpInvoke<T>(method: string, payload: unknown): Promise<T> {
    const request: BridgeRequest = { id: createId(), method, payload }
    const response = await fetch('/api/bridge/invoke', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(request),
    })

    if (!response.ok) {
      throw new Error(`HTTP ${response.status} ${response.statusText}`)
    }

    const result = (await response.json()) as BridgeResponse
    if (!result.success) {
      throw new Error(result.error ?? 'Bridge invoke failed')
    }

    return result.data as T
  }

  // ----------------------------------------------------------------- publish

  async publish(eventName: string, data?: unknown): Promise<void> {
    this.record('publish', eventName, data, true)

    const native = this.detectNativeChannel()
    if (native) {
      native.postMessage(JSON.stringify({ type: 'event', data: { name: eventName, data } }))
      return
    }

    const response = await fetch('/api/bridge/event', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ name: eventName, data }),
    })

    if (!response.ok) {
      throw new Error(`事件发布失败：HTTP ${response.status}`)
    }
  }

  // --------------------------------------------------------------- on / off

  on<T>(eventName: string, handler: (data: T) => void): () => void {
    let set = this.handlers.get(eventName)
    if (!set) {
      set = new Set<EventHandler>()
      this.handlers.set(eventName, set)
    }

    const wrapped = handler as unknown as EventHandler
    set.add(wrapped)

    return () => {
      set!.delete(wrapped)
      if (set!.size === 0) this.handlers.delete(eventName)
    }
  }

  off(eventName: string): void {
    this.handlers.delete(eventName)
  }

  // ------------------------------------------------------------ 内部消息处理

  /** 供原生端（Avalonia WebView.InvokeScript）注入消息 */
  onMessage(raw: string | unknown): void {
    this.handleNativeMessage(raw)
  }

  private detectNativeChannel(): NativeChannel | undefined {
    const host = window as unknown as NativeHostWindow
    if (typeof host.invokeCSharpAction === 'function') {
      return {
        postMessage: (message: string) => host.invokeCSharpAction!(message),
      }
    }

    const webview = host.chrome?.webview
    if (webview) {
      return {
        postMessage: (message: string) => webview.postMessage(message),
      }
    }

    return undefined
  }

  private handleNativeMessage(raw: string | unknown): void {
    let message: { type?: string; data?: unknown }
    try {
      message = typeof raw === 'string' ? JSON.parse(raw) : (raw as { type?: string; data?: unknown })
    } catch {
      return
    }

    if (message.type === 'response') {
      const response = message.data as BridgeResponse
      const pending = this.pending.get(response.id)
      if (!pending) return

      this.pending.delete(response.id)
      if (pending.timer) window.clearTimeout(pending.timer)

      if (response.success) {
        pending.resolve(response.data)
      } else {
        pending.reject(new Error(response.error ?? 'Bridge invoke failed'))
      }
      return
    }

    if (message.type === 'event') {
      const event = message.data as BridgeEventEnvelope
      this.record('event', event.name, event.data, true)

      const set = this.handlers.get(event.name)
      if (!set) return

      for (const handler of [...set]) {
        try {
          handler(event.data)
        } catch (error) {
          console.error(`[bridge] 事件处理器异常：${event.name}`, error)
        }
      }
    }
  }

  private record(
    kind: TrafficKind,
    label: string,
    detail: unknown,
    ok: boolean,
    durationMs?: number,
  ): void {
    const item: TrafficRecord = {
      id: ++this.trafficSequence,
      kind,
      label,
      detail: typeof detail === 'string' ? detail : detail,
      durationMs: durationMs === undefined ? undefined : Math.round(durationMs),
      ok,
      time: nowText(),
    }

    this.historyList.push(item)
    if (this.historyList.length > MAX_HISTORY) {
      this.historyList.splice(0, this.historyList.length - MAX_HISTORY)
    }

    for (const listener of [...this.trafficListeners]) {
      try {
        listener(item)
      } catch {
        /* ignore */
      }
    }
  }

  /** 调试用：把最近一次负载转成文本 */
  static describe(payload: unknown): string {
    return stringify(payload)
  }
}

interface NativeHostWindow extends Window {
  chrome?: { webview?: WebViewBridge }
  invokeCSharpAction?: (data: unknown) => void
  platform?: string
  ui: BridgeClient
}

export const ui = new BridgeClient()

declare global {
  interface Window {
    ui: BridgeClient
    platform?: string
    invokeCSharpAction?: (data: unknown) => void
  }
}

window.ui = ui

// 由 Avalonia WebView.InvokeScript 在页面导航完成时调用
;(globalThis as unknown as { injectBridge?: () => void }).injectBridge = () => {
  window.platform = 'webview'
  window.ui = ui
}
