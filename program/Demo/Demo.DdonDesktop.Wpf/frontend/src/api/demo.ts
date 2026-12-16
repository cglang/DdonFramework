import { ui } from '../bridge'
import type {
  BridgeServiceDescriptor,
  CalcRequest,
  CalcResult,
  ClientMessageRecord,
  HostInfo,
  PlatformCapabilities,
  ServerSubscriptionInfo,
  TickerOptions,
  TickerStatus,
  TransportInfo,
} from '../types'

/**
 * 类型化的 Bridge 调用封装。
 * 单参数方法：payload 直接传值（例如字符串）；
 * 多参数方法：payload 传 JSON 对象（键名与方法参数名一致）。
 */
export const demoApi = {
  echo: (text: string) => ui.invoke<string>('demo.echo', text),

  add: (a: number, b: number) => ui.invoke<number>('demo.add', { a, b }),

  serverTime: () => ui.invoke<string>('demo.getServerTime'),

  serverTimeAsync: () => ui.invoke<string>('demo.getServerTimeAsync'),

  delayEcho: (text: string, delayMs: number) =>
    ui.invoke<string>('demo.delayEcho', { text, delayMs }),

  calc: (request: CalcRequest) => ui.invoke<CalcResult>('demo.calc', request),

  noop: (note = '来自前端的空调用') => ui.invoke<null>('demo.noop', note),

  throwError: (message: string) => ui.invoke<void>('demo.throwError', message),

  hostInfo: () => ui.invoke<HostInfo>('demo.getHostInfo'),

  notice: (level: string, title: string, message: string) =>
    ui.invoke<void>('demo.publishNotice', { level, title, message }),

  startTicker: (options: TickerOptions) => ui.invoke<TickerStatus>('demo.startTicker', options),

  stopTicker: () => ui.invoke<TickerStatus>('demo.stopTicker'),

  tickerStatus: () => ui.invoke<TickerStatus>('demo.getTickerStatus'),

  clientMessages: () => ui.invoke<ClientMessageRecord[]>('demo.getClientMessages'),

  clearClientMessages: () => ui.invoke<number>('demo.clearClientMessages'),
}

export const bridgeApi = {
  describe: () => ui.invoke<BridgeServiceDescriptor[]>('bridge.describe'),

  invoke: (method: string, payload?: unknown) =>
    ui.invoke<unknown>('bridge.invoke', { method, payload }),

  transportInfo: () => ui.invoke<TransportInfo>('bridge.getTransportInfo'),

  subscribe: (eventName: string) => ui.invoke<void>('bridge.subscribe', eventName),

  unsubscribe: (eventName: string) => ui.invoke<void>('bridge.unsubscribe', eventName),

  subscriptions: () => ui.invoke<ServerSubscriptionInfo[]>('bridge.subscriptions'),

  emit: (eventName: string, payload?: unknown) =>
    ui.invoke<void>('bridge.emit', { eventName, payload }),
}

export const platformApi = {
  readClipboard: () => ui.invoke<string>('platform.readClipboard'),

  writeClipboard: (text: string) => ui.invoke<string>('platform.writeClipboard', text),

  openFile: (filter?: string) => ui.invoke<string | null>('platform.openFile', filter ?? ''),

  saveFile: (filter: string, defaultName: string) =>
    ui.invoke<string | null>('platform.saveFile', { filter, defaultName }),

  openFolder: () => ui.invoke<string | null>('platform.openFolder'),

  notify: (title: string, message: string) =>
    ui.invoke<void>('platform.notify', { title, message }),

  openUrl: (url: string) => ui.invoke<void>('platform.openUrl', url),

  openPath: (path: string) => ui.invoke<void>('platform.openPath', path),

  startProcess: (fileName: string, args?: string) =>
    ui.invoke<number>('platform.startProcess', { fileName, arguments: args ?? '' }),

  capabilities: () => ui.invoke<PlatformCapabilities>('platform.getCapabilities'),

  minimize: () => ui.invoke<void>('platform.minimize'),

  maximize: () => ui.invoke<void>('platform.maximize'),

  restore: () => ui.invoke<void>('platform.restore'),

  setTitle: (title: string) => ui.invoke<void>('platform.setTitle', title),
}

/** 框架内置的窗口服务（ui.invoke('window.xxx')） */
export const windowApi = {
  minimize: () => ui.invoke<void>('window.minimize'),
  maximize: () => ui.invoke<void>('window.maximize'),
  restore: () => ui.invoke<void>('window.restore'),
  close: () => ui.invoke<void>('window.close'),
  setTitle: (title: string) => ui.invoke<void>('window.setTitle', title),
}
