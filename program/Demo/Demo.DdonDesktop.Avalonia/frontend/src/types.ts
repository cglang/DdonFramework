/** 与后端 Demo.DdonDesktop.Avalonia 的 DTO 一一对应（Web/HTTP 两种模式均为 camelCase） */

export interface CalcRequest {
  left: number
  right: number
  op: string
}

export interface CalcResult {
  value: number
  expression: string
  computedAt: string
}

export interface TickerOptions {
  intervalMs: number
}

export interface TickerStatus {
  running: boolean
  intervalMs: number
  sequence: number
  subscriberCount: number
  startedAt?: string | null
  eventName: string
}

export interface HostInfo {
  appName: string
  version: string
  environment: string
  machineName: string
  userName: string
  osDescription: string
  processArchitecture: string
  is64BitProcess: boolean
  frameworkDescription: string
  clrVersion: string
  processId: number
  processorCount: number
  workingSetMb: number
  baseDirectory: string
  currentDirectory: string
  backendUrl: string
  frontendUrl: string
  startedAt: string
  uptimeSeconds: number
  bridgeServiceCount: number
  bridgeMethodCount: number
}

export interface ClientMessageRecord {
  text: string
  sender: string
  receivedAt: string
}

export interface ServerSubscriptionInfo {
  eventName: string
  count: number
  lastPayload?: string | null
  lastTime?: string | null
}

export interface TransportInfo {
  kind: string
  type: string
  supportsPush: boolean
  /** 本次调用方：WebView / Http */
  caller: string
  subscribedEvents: string[]
}

export interface PlatformCapability {
  key: string
  name: string
  description: string
  supported: boolean
  scope: string
  endpoint: string
}

export interface PlatformCapabilities {
  host: string
  items: PlatformCapability[]
}

export interface BridgeParameterDescriptor {
  name: string
  type: string
  optional: boolean
  defaultValue?: string | null
}

export interface BridgeMethodDescriptor {
  name: string
  fullName: string
  returnType: string
  isAsync: boolean
  parameters: BridgeParameterDescriptor[]
}

export interface BridgeServiceDescriptor {
  name: string
  typeName: string
  methods: BridgeMethodDescriptor[]
}

/** 事件负载（后端 [BridgeEvent(Name = "...")]) */
export interface DemoTickEvent {
  sequence: number
  time: string
  intervalMs: number
  uptimeSeconds: number
}

export interface DemoNoticeEvent {
  level: string
  title: string
  message: string
  time: string
}

export interface ClientEchoEvent {
  text: string
  sender: string
  receivedAt: string
  total: number
}

export const TICK_EVENT = 'demo.tick'
export const NOTICE_EVENT = 'demo.notice'
export const CLIENT_MESSAGE_EVENT = 'client.message'
export const CLIENT_ECHO_EVENT = 'demo.clientEcho'
