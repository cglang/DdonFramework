<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { Bell, Delete, Promotion, Refresh, VideoPause, VideoPlay } from '@element-plus/icons-vue'
import { demoApi } from '../api/demo'
import { ui } from '../bridge'
import {
  CLIENT_ECHO_EVENT,
  CLIENT_MESSAGE_EVENT,
  NOTICE_EVENT,
  TICK_EVENT,
} from '../types'
import type {
  ClientEchoEvent,
  ClientMessageRecord,
  DemoNoticeEvent,
  DemoTickEvent,
  TickerStatus,
} from '../types'
import { formatClock, formatTime } from '../utils/format'

const ticks = ref<DemoTickEvent[]>([])
const notices = ref<DemoNoticeEvent[]>([])
const echoes = ref<ClientEchoEvent[]>([])
const messages = ref<ClientMessageRecord[]>([])
const status = ref<TickerStatus | null>(null)

const subscribed = ref(false)
const intervalMs = ref(1000)
const busy = ref('')

const clientSender = ref('UI 客户端')
const clientText = ref('你好，原生端！')

const customEventName = ref('demo.customEvent')
const customPayload = ref('{ "hello": "ddon", "from": "vue" }')

let offTick: (() => void) | undefined
let offNotice: (() => void) | undefined
let offEcho: (() => void) | undefined
let statusTimer: number | undefined

const isRunning = computed(() => status.value?.running === true)
const subscriberCount = computed(() => status.value?.subscriberCount ?? ui.subscriptions.length)

function noticeType(level: string): 'success' | 'warning' | 'error' | 'info' {
  switch (level) {
    case 'success':
      return 'success'
    case 'warning':
      return 'warning'
    case 'error':
      return 'error'
    default:
      return 'info'
  }
}

function subscribe(): void {
  if (subscribed.value) return

  offTick = ui.on<DemoTickEvent>(TICK_EVENT, (event) => {
    ticks.value = [event, ...ticks.value].slice(0, 50)
  })

  offNotice = ui.on<DemoNoticeEvent>(NOTICE_EVENT, (event) => {
    notices.value = [event, ...notices.value].slice(0, 20)
    ElMessage({ message: `${event.title}：${event.message}`, type: noticeType(event.level), duration: 2500 })
  })

  offEcho = ui.on<ClientEchoEvent>(CLIENT_ECHO_EVENT, (event) => {
    echoes.value = [event, ...echoes.value].slice(0, 20)
    void loadMessages()
  })

  subscribed.value = true
}

function unsubscribe(): void {
  offTick?.()
  offNotice?.()
  offEcho?.()
  offTick = offNotice = offEcho = undefined
  subscribed.value = false
}

function onSubscribeChange(value: string | number | boolean): void {
  if (value) subscribe()
  else unsubscribe()
}

async function refreshStatus(): Promise<void> {
  try {
    status.value = await demoApi.tickerStatus()
  } catch (error) {
    console.warn('获取推送状态失败', error)
  }
}

async function startTicker(): Promise<void> {
  busy.value = 'start'
  try {
    status.value = await demoApi.startTicker({ intervalMs: intervalMs.value })
    ElMessage.success(`已启动推送（${status.value.intervalMs}ms）`)
  } catch (error) {
    ElMessage.error(error instanceof Error ? error.message : String(error))
  } finally {
    busy.value = ''
  }
}

async function stopTicker(): Promise<void> {
  busy.value = 'stop'
  try {
    status.value = await demoApi.stopTicker()
    ElMessage.info('已停止推送')
  } catch (error) {
    ElMessage.error(error instanceof Error ? error.message : String(error))
  } finally {
    busy.value = ''
  }
}

async function publishNotice(): Promise<void> {
  try {
    await demoApi.notice('info', '手动通知', `来自前端的一次主动通知（${new Date().toLocaleTimeString('zh-CN', { hour12: false })}）`)
  } catch (error) {
    ElMessage.error(error instanceof Error ? error.message : String(error))
  }
}

async function publishClientMessage(): Promise<void> {
  if (!clientText.value.trim()) {
    ElMessage.warning('请输入要发送的内容')
    return
  }

  try {
    await ui.publish(CLIENT_MESSAGE_EVENT, {
      text: clientText.value,
      sender: clientSender.value,
      time: new Date().toISOString(),
    })
    ElMessage.success(`已发布事件 ${CLIENT_MESSAGE_EVENT}`)
    window.setTimeout(loadMessages, 200)
  } catch (error) {
    ElMessage.error(error instanceof Error ? error.message : String(error))
  }
}

async function publishCustom(): Promise<void> {
  let payload: unknown = customPayload.value
  try {
    payload = JSON.parse(customPayload.value)
  } catch {
    /* 不是 JSON 就按字符串发送 */
  }

  try {
    await ui.publish(customEventName.value, payload)
    ElMessage.success(`已发布事件 ${customEventName.value}`)
  } catch (error) {
    ElMessage.error(error instanceof Error ? error.message : String(error))
  }
}

async function loadMessages(): Promise<void> {
  try {
    messages.value = await demoApi.clientMessages()
  } catch (error) {
    console.warn('获取原生端已接收事件失败', error)
  }
}

async function clearMessages(): Promise<void> {
  try {
    const count = await demoApi.clearClientMessages()
    messages.value = []
    ElMessage.success(`已清空 ${count} 条记录`)
  } catch (error) {
    ElMessage.error(error instanceof Error ? error.message : String(error))
  }
}

onMounted(async () => {
  subscribe()
  await Promise.all([refreshStatus(), loadMessages()])
  statusTimer = window.setInterval(refreshStatus, 3000)
})

onUnmounted(() => {
  unsubscribe()
  if (statusTimer) window.clearInterval(statusTimer)
})
</script>

<template>
  <div class="page">
    <div class="page-lead">
      <h2>事件通道 · 双向事件</h2>
      <el-tag type="info" effect="plain">原生端 → 前端：ui.on</el-tag>
      <el-tag type="info" effect="plain">前端 → 原生端：ui.publish</el-tag>
      <p>
        事件名由后端 <b>[BridgeEvent(Name = "...")]</b> 决定（未标注时使用类型名）。
        原生端通过 <b>IUiBridge.PublishAsync</b> 推送；前端通过 <b>ui.publish</b> 发布，
        原生端用 <b>IUiBridge.On&lt;T&gt;</b> 订阅。
      </p>
    </div>

    <el-alert
      v-if="!ui.isDesktop"
      type="warning"
      :closable="false"
      show-icon
      title="当前运行在浏览器（HTTP Bridge）模式：原生端 → 前端 的实时推送不可用，请在桌面宿主中查看"
    />

    <el-row :gutter="16">
      <el-col :xs="24" :xl="13">
        <el-card>
          <template #header>
            <div class="card-title" style="justify-content: space-between">
              <span>
                <el-icon><Bell /></el-icon>
                原生端 → 前端（定时推送）
                <small>{{ TICK_EVENT }} / {{ NOTICE_EVENT }}</small>
              </span>
              <div style="display: flex; align-items: center; gap: 8px">
                <el-tag size="small" :type="subscribed ? 'success' : 'info'">
                  {{ subscribed ? '已订阅' : '未订阅' }}
                </el-tag>
                <el-switch :model-value="subscribed" @change="onSubscribeChange" />
              </div>
            </div>
          </template>

          <div class="stat-grid">
            <div class="stat">
              <span>推送状态</span>
              <b>
                <el-tag size="small" :type="isRunning ? 'success' : 'info'">{{ isRunning ? '运行中' : '已停止' }}</el-tag>
              </b>
            </div>
            <div class="stat">
              <span>已推送序号</span>
              <b>{{ status?.sequence ?? 0 }}</b>
            </div>
            <div class="stat">
              <span>原生端订阅者</span>
              <b>{{ subscriberCount }}</b>
            </div>
            <div class="stat">
              <span>前端已接收</span>
              <b>{{ ticks.length }} 条</b>
            </div>
          </div>

          <div class="form-grid" style="margin-top: 14px">
            <el-input-number v-model="intervalMs" :min="100" :max="60000" :step="100" controls-position="right" style="width: 100%" />
            <el-button type="primary" :icon="VideoPlay" :loading="busy === 'start'" @click="startTicker">启动推送</el-button>
            <el-button :icon="VideoPause" :loading="busy === 'stop'" :disabled="!isRunning" @click="stopTicker">停止推送</el-button>
          </div>

          <div class="actions">
            <el-button size="small" @click="publishNotice">发布一条通知事件</el-button>
            <el-button size="small" text :disabled="ticks.length === 0" @click="ticks = []">清空列表</el-button>
          </div>

          <el-table v-if="ticks.length" :data="ticks" size="small" max-height="260" style="margin-top: 12px">
            <el-table-column prop="sequence" label="#" width="70" />
            <el-table-column label="触发时间" width="120">
              <template #default="{ row }">{{ formatClock(row.time) }}</template>
            </el-table-column>
            <el-table-column prop="intervalMs" label="间隔(ms)" width="100" />
            <el-table-column prop="uptimeSeconds" label="运行(s)" width="100" />
            <el-table-column label="负载">
              <template #default="{ row }">
                <span class="mono">uptimeSeconds={{ row.uptimeSeconds }}</span>
              </template>
            </el-table-column>
          </el-table>

          <el-empty v-if="!ticks.length" description="还没有收到 demoTick 事件，点击「启动推送」" :image-size="60" />

          <el-divider content-position="left">通知事件（{{ NOTICE_EVENT }}）</el-divider>

          <div v-if="notices.length === 0" class="hint">暂无通知事件。</div>
          <div v-else class="log-list">
            <div v-for="(item, index) in notices" :key="index" class="log-item">
              <el-tag size="small" :type="noticeType(item.level)">{{ item.level }}</el-tag>
              <div class="log-body">
                <b>{{ item.title }}</b>
                <span class="log-time" style="margin-left: 8px">{{ formatTime(item.time) }}</span>
                <div>{{ item.message }}</div>
              </div>
            </div>
          </div>
        </el-card>
      </el-col>

      <el-col :xs="24" :xl="11">
        <el-card>
          <template #header>
            <div class="card-title">
              <el-icon><Promotion /></el-icon>
              前端 → 原生端（事件发布）
              <small>{{ CLIENT_MESSAGE_EVENT }}</small>
            </div>
          </template>

          <p class="card-sub">
            原生端 <b>ClientEventBridgeService</b> 订阅了 <span class="mono">client.message</span>，
            收到后回推 <span class="mono">{{ CLIENT_ECHO_EVENT }}</span>，形成事件闭环。
          </p>

          <div class="form-grid">
            <el-input v-model="clientSender" placeholder="发送者">
              <template #prepend>sender</template>
            </el-input>
            <el-input v-model="clientText" placeholder="消息内容">
              <template #prepend>text</template>
            </el-input>
          </div>

          <div class="actions">
            <el-button type="primary" :icon="Promotion" @click="publishClientMessage">ui.publish 发布</el-button>
            <el-button text :icon="Refresh" @click="loadMessages">刷新原生端记录</el-button>
          </div>

          <el-divider content-position="left">原生端收到的消息（{{ messages.length }}）</el-divider>

          <el-table :data="messages" size="small" max-height="220" empty-text="原生端尚未收到消息">
            <el-table-column prop="sender" label="发送者" width="110" />
            <el-table-column prop="text" label="内容" show-overflow-tooltip />
            <el-table-column label="时间" width="100">
              <template #default="{ row }">{{ formatClock(row.receivedAt) }}</template>
            </el-table-column>
          </el-table>

          <div class="actions">
            <el-button size="small" text type="danger" :icon="Delete" :disabled="messages.length === 0" @click="clearMessages">
              清空原生端记录
            </el-button>
          </div>

          <el-divider content-position="left">回推事件（{{ CLIENT_ECHO_EVENT }}）</el-divider>

          <div v-if="echoes.length === 0" class="hint">发布一次事件后，这里会收到原生端的回执事件。</div>
          <div v-else class="log-list">
            <div v-for="(item, index) in echoes" :key="index" class="log-item">
              <el-tag size="small" type="success">echo</el-tag>
              <div class="log-body">
                <b>{{ item.sender }}</b>
                <span class="log-time" style="margin-left: 8px">{{ formatTime(item.receivedAt) }} · 累计 {{ item.total }}</span>
                <div>{{ item.text }}</div>
              </div>
            </div>
          </div>
        </el-card>

        <el-card style="margin-top: 16px">
          <template #header>
            <div class="card-title">
              <el-icon><Promotion /></el-icon>
              任意事件发布
              <small>自定义事件名 + 负载</small>
            </div>
          </template>

          <el-form label-position="top" size="small">
            <el-form-item label="事件名">
              <el-input v-model="customEventName" class="mono" />
            </el-form-item>
            <el-form-item label="负载（JSON / 字符串）">
              <el-input v-model="customPayload" type="textarea" :rows="4" class="mono" />
            </el-form-item>
            <el-button size="small" type="primary" @click="publishCustom">发布事件</el-button>
          </el-form>

          <div class="hint" style="margin-top: 10px">
            未被原生端订阅的事件名不会产生副作用，可在「Bridge 能力」页动态订阅后观察接收计数。
          </div>
        </el-card>
      </el-col>
    </el-row>

    <el-alert type="info" :closable="false" show-icon>
      <template #title>为什么开发环境和正式环境表现一致？</template>
      <div class="hint">
        WebView 模式走 <span class="mono">chrome.webview.postMessage</span> 原生消息通道；
        浏览器模式走 <span class="mono">POST /api/bridge/event</span>，由 <span class="mono">BridgeController</span>
        转交给同一个 <span class="mono">ITransport</span> 事件总线。前端代码无需区分环境。
      </div>
    </el-alert>
  </div>
</template>
