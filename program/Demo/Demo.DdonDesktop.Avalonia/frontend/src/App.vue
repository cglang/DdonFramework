<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref } from 'vue'
import { useRoute } from 'vue-router'
import {
  Bell,
  Clock,
  Connection,
  Cpu,
  Monitor,
  Promotion,
  Refresh,
  DataLine,
} from '@element-plus/icons-vue'
import { ui, type TrafficRecord } from './bridge'
import { demoApi } from './api/demo'
import { stringify } from './utils/format'
import type { HostInfo } from './types'

const route = useRoute()

const menus = [
  { path: '/', title: '概览', icon: Monitor },
  { path: '/invoke', title: 'Invoke 调用', icon: Promotion },
  { path: '/events', title: '事件通道', icon: Bell },
  { path: '/bridge', title: 'Bridge 能力', icon: Connection },
  { path: '/platform', title: '平台能力', icon: Cpu },
]

const now = ref(new Date())
const hostInfo = ref<HostInfo | null>(null)

const traffic = ref<TrafficRecord[]>([])
const monitorVisible = ref(false)
const monitorFilter = ref<'all' | 'invoke' | 'event'>('all')

let offTraffic: (() => void) | undefined
let clockTimer: number | undefined

const activeMenu = computed(() => route.path)
const pageTitle = computed(() => (route.meta.title as string | undefined) ?? '概览')

const environment = computed(() => hostInfo.value?.environment ?? '-')
const isDevelopment = computed(() => environment.value === 'Development')
const environmentLabel = computed(() =>
  isDevelopment.value ? '开发环境 · Vite Dev Server' : '正式环境 · wwwroot 发布版',
)

const filteredTraffic = computed(() => {
  const list = [...traffic.value].reverse()
  if (monitorFilter.value === 'all') return list
  if (monitorFilter.value === 'invoke') {
    return list.filter((item) => item.kind === 'invoke' || item.kind === 'response' || item.kind === 'error')
  }
  return list.filter((item) => item.kind === 'publish' || item.kind === 'event')
})

const invokeCount = computed(
  () => traffic.value.filter((item) => item.kind === 'invoke').length,
)
const eventCount = computed(
  () => traffic.value.filter((item) => item.kind === 'event').length,
)

onMounted(async () => {
  clockTimer = window.setInterval(() => (now.value = new Date()), 1000)

  traffic.value = [...ui.history]
  offTraffic = ui.onTraffic((record) => {
    const next = [...traffic.value, record]
    traffic.value = next.length > 200 ? next.slice(next.length - 200) : next
  })

  try {
    hostInfo.value = await demoApi.hostInfo()
  } catch (error) {
    console.warn('获取宿主信息失败', error)
  }
})

onUnmounted(() => {
  if (clockTimer) window.clearInterval(clockTimer)
  offTraffic?.()
})

function kindType(kind: TrafficRecord['kind']): 'primary' | 'success' | 'danger' | 'warning' | 'info' {
  switch (kind) {
    case 'invoke':
      return 'primary'
    case 'response':
      return 'success'
    case 'error':
      return 'danger'
    case 'publish':
      return 'warning'
    default:
      return 'info'
  }
}

function detailText(record: TrafficRecord): string {
  const text = stringify(record.detail)
  return text.length > 500 ? `${text.slice(0, 500)}…` : text
}

async function refreshHostInfo(): Promise<void> {
  try {
    hostInfo.value = await demoApi.hostInfo()
  } catch (error) {
    console.warn('获取宿主信息失败', error)
  }
}

function reloadPage(): void {
  window.location.reload()
}

function clearTraffic(): void {
  ui.clearHistory()
  traffic.value = []
}
</script>

<template>
  <div class="app-shell">
    <aside class="app-sider">
      <div class="app-brand">
        <div class="app-brand-mark">DD</div>
        <div class="app-brand-text">
          <strong>Ddon Desktop</strong>
          <span>BRIDGE DEMO · AVALONIA</span>
        </div>
      </div>

      <el-menu class="app-menu" :default-active="activeMenu" router>
        <el-menu-item v-for="item in menus" :key="item.path" :index="item.path">
          <el-icon><component :is="item.icon" /></el-icon>
          <span>{{ item.title }}</span>
        </el-menu-item>
      </el-menu>

      <div class="app-sider-footer">
        <div>传输层：<b>{{ ui.platform === 'webview' ? 'Avalonia WebView 原生通道' : 'HTTP /api/bridge' }}</b></div>
        <div>框架版本：<b>Ddon.Desktop.Avalonia</b></div>
      </div>
    </aside>

    <div class="app-main">
      <header class="app-header">
        <div class="app-header-title">
          <h1>{{ pageTitle }}</h1>
          <p>Vue 3 + Element Plus · Avalonia WebView 桌面宿主 · Bridge 双向通信</p>
        </div>

        <div class="app-header-actions">
          <el-tag :type="isDevelopment ? 'warning' : 'success'" effect="light" round>
            {{ environmentLabel }}
          </el-tag>
          <el-tag type="info" effect="plain" round>
            {{ ui.platform === 'webview' ? 'WebView' : '浏览器' }}
          </el-tag>
          <div class="app-clock">
            <el-icon><Clock /></el-icon>
            <span>{{ now.toLocaleTimeString('zh-CN', { hour12: false }) }}</span>
          </div>
          <el-button circle title="刷新宿主信息" @click="refreshHostInfo">
            <el-icon><Refresh /></el-icon>
          </el-button>
          <el-button circle title="重新加载页面" @click="reloadPage">
            <el-icon><DataLine /></el-icon>
          </el-button>
        </div>
      </header>

      <main class="app-content">
        <router-view />
      </main>
    </div>

    <!-- Bridge 监视器：展示全部 invoke / event 流量 -->
    <el-badge :value="traffic.length" :max="99" type="primary" class="monitor-trigger" :hidden="traffic.length === 0">
      <el-button type="primary" round @click="monitorVisible = true">
        <el-icon style="margin-right: 4px"><Connection /></el-icon>
        Bridge 监视器
      </el-button>
    </el-badge>

    <el-drawer v-model="monitorVisible" title="Bridge 监视器" size="460px">
      <template #header>
        <div style="display: flex; align-items: center; gap: 8px">
          <strong>Bridge 监视器</strong>
          <el-tag size="small" type="info">invoke {{ invokeCount }}</el-tag>
          <el-tag size="small" type="warning">event {{ eventCount }}</el-tag>
        </div>
      </template>

      <div style="display: flex; align-items: center; gap: 8px; margin-bottom: 12px">
        <el-radio-group v-model="monitorFilter" size="small">
          <el-radio-button value="all">全部</el-radio-button>
          <el-radio-button value="invoke">调用</el-radio-button>
          <el-radio-button value="event">事件</el-radio-button>
        </el-radio-group>
        <el-button size="small" text :disabled="traffic.length === 0" @click="clearTraffic">
          清空
        </el-button>
      </div>

      <div v-if="filteredTraffic.length === 0" class="hint">
        暂无流量：在其它页面执行一次 invoke 或事件发布后，这里会实时显示。
      </div>

      <div v-else class="monitor-list">
        <div v-for="item in filteredTraffic" :key="item.id" class="monitor-row">
          <div class="monitor-row-head">
            <el-tag size="small" :type="kindType(item.kind)" effect="light">{{ item.kind }}</el-tag>
            <span class="label" :title="item.label">{{ item.label }}</span>
            <span class="log-time">{{ item.time }}</span>
            <el-tag v-if="item.durationMs !== undefined" size="small" type="info" effect="plain">
              {{ item.durationMs }}ms
            </el-tag>
          </div>
          <p v-if="item.detail !== undefined" class="detail">{{ detailText(item) }}</p>
        </div>
      </div>
    </el-drawer>
  </div>
</template>
