<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useRouter } from 'vue-router'
import {
  Bell,
  Connection,
  Cpu,
  Promotion,
  Refresh,
  SetUp,
} from '@element-plus/icons-vue'
import { demoApi } from '../api/demo'
import { ui } from '../bridge'
import type { HostInfo } from '../types'
import { formatTime, shortPath } from '../utils/format'

const router = useRouter()

const info = ref<HostInfo | null>(null)
const loading = ref(false)
const error = ref('')

const features = [
  {
    title: 'Invoke 调用',
    icon: Promotion,
    path: '/invoke',
    description: '同步 / 异步 / 多参数 / 复杂对象 / 异常处理，以及任意方法的动态调用。',
    points: ['void / Task / Task<T> 返回值', '参数按名称从 JSON 对象绑定', '异常以 error 回传给 Promise'],
  },
  {
    title: '事件通道',
    icon: Bell,
    path: '/events',
    description: '原生端主动推送事件、前端发布事件给原生端（事件双向闭环）。',
    points: ['[BridgeEvent] 事件名约定', 'ui.on / ui.off 订阅与退订', '定时推送 + 事件回执'],
  },
  {
    title: 'Bridge 能力',
    icon: Connection,
    path: '/bridge',
    description: '桥接自省、传输层信息、原生端二次调用与动态订阅。',
    points: ['列出全部 [BridgeService]', 'dispatcher 内可复用', '服务端动态订阅前端事件'],
  },
  {
    title: '平台能力',
    icon: Cpu,
    path: '/platform',
    description: '窗口、剪贴板、文件对话框、通知、Shell、进程等原生能力。',
    points: ['window.* 框架内置窗口服务', 'IClipboard / IFileDialog', 'IShell / IProcess / IOpenFolder'],
  },
]

const development = computed(() => info.value?.environment !== 'Production')

async function load(): Promise<void> {
  loading.value = true
  error.value = ''
  try {
    info.value = await demoApi.hostInfo()
  } catch (e) {
    error.value = e instanceof Error ? e.message : String(e)
  } finally {
    loading.value = false
  }
}

onMounted(load)
</script>

<template>
  <div class="page">
    <section class="hero">
      <h1>Ddon Desktop Bridge Demo</h1>
      <p>
        使用 <b>Ddon.Desktop.Avalonia</b> 承载 Kestrel + Avalonia WebView，前端为 Vue 3 + Element Plus。
        开发环境直接加载 <code style="color: #bfdbfe">npm run dev</code> 的 Vite 实例，
        正式环境切换到 Kestrel 托管的 <code style="color: #bfdbfe">wwwroot</code> 发布版。
        页面所有能力都通过同一个 Bridge（invoke / publish / on）访问原生端。
      </p>

      <div class="hero-tags">
        <el-tag effect="dark" type="primary">{{ ui.platform === 'webview' ? 'Avalonia WebView 原生通道' : 'HTTP Bridge' }}</el-tag>
        <el-tag :type="development ? 'warning' : 'success'" effect="plain">
          {{ development ? '开发环境 · Vite Dev Server' : '正式环境 · wwwroot' }}
        </el-tag>
        <el-tag v-if="info" effect="plain">{{ info.bridgeServiceCount }} 个桥接服务 / {{ info.bridgeMethodCount }} 个方法</el-tag>
        <el-tag v-if="info" effect="plain">进程 {{ info.processId }} · {{ info.processArchitecture }}</el-tag>
      </div>
    </section>

    <div class="feature-grid">
      <div v-for="feature in features" :key="feature.path" class="feature-card" @click="router.push(feature.path)">
        <div class="feature-icon">
          <el-icon><component :is="feature.icon" /></el-icon>
        </div>
        <h3>{{ feature.title }}</h3>
        <p>{{ feature.description }}</p>
        <ul>
          <li v-for="point in feature.points" :key="point">{{ point }}</li>
        </ul>
      </div>
    </div>

    <el-row :gutter="16">
      <el-col :xs="24" :lg="15">
        <el-card class="fill-height">
          <template #header>
            <div class="card-title" style="justify-content: space-between">
              <span>
                <el-icon><SetUp /></el-icon>
                宿主 / 运行环境
              </span>
              <el-button size="small" text :loading="loading" @click="load">
                <el-icon><Refresh /></el-icon>
                刷新
              </el-button>
            </div>
          </template>

          <el-alert v-if="error" :title="error" type="error" :closable="false" show-icon style="margin-bottom: 12px" />

          <el-skeleton v-if="!info && loading" :rows="6" animated />

          <el-descriptions v-else-if="info" :column="2" border size="small">
            <el-descriptions-item label="应用名称">{{ info.appName }}</el-descriptions-item>
            <el-descriptions-item label="程序版本">{{ info.version }}</el-descriptions-item>
            <el-descriptions-item label="运行环境">
              <el-tag size="small" :type="development ? 'warning' : 'success'">{{ info.environment }}</el-tag>
            </el-descriptions-item>
            <el-descriptions-item label="前端地址">
              <span class="mono">{{ info.frontendUrl }}</span>
            </el-descriptions-item>
            <el-descriptions-item label="后端地址">
              <span class="mono">{{ info.backendUrl }}</span>
            </el-descriptions-item>
            <el-descriptions-item label="传输层">
              <el-tag size="small" effect="plain">{{ ui.platform === 'webview' ? 'WebViewTransport' : 'BrowserTransport' }}</el-tag>
            </el-descriptions-item>
            <el-descriptions-item label="操作系统">{{ info.osDescription }}</el-descriptions-item>
            <el-descriptions-item label="运行时">{{ info.frameworkDescription }}</el-descriptions-item>
            <el-descriptions-item label="计算机 / 用户">{{ info.machineName }} / {{ info.userName }}</el-descriptions-item>
            <el-descriptions-item label="CPU / 内存">
              {{ info.processorCount }} 核 · {{ info.workingSetMb }} MB
            </el-descriptions-item>
            <el-descriptions-item label="启动时间">{{ formatTime(info.startedAt) }}</el-descriptions-item>
            <el-descriptions-item label="已运行">{{ info.uptimeSeconds }} 秒</el-descriptions-item>
            <el-descriptions-item label="程序目录" :span="2">
              <span class="mono">{{ shortPath(info.baseDirectory, 76) }}</span>
            </el-descriptions-item>
          </el-descriptions>
        </el-card>
      </el-col>

      <el-col :xs="24" :lg="9">
        <el-card class="fill-height">
          <template #header>
            <div class="card-title">
              <el-icon><Connection /></el-icon>
              环境切换方式
            </div>
          </template>

          <p class="card-sub">
            前后端同源：开发环境由 Vite 提供页面并代理 <code>/api</code>；正式环境由 Kestrel 直接托管
            <code>wwwroot</code>。环境由启动参数 / 环境变量 / 编译配置决定。
          </p>

          <div class="hint" style="margin-bottom: 8px"><b>开发环境（默认 Debug）</b></div>
          <pre class="code-block light">dotnet run
# 自动执行 npm install / npm run dev（5173）
# WebView 导航到 http://localhost:5173/</pre>

          <div class="hint" style="margin: 12px 0 8px"><b>正式环境</b></div>
          <pre class="code-block light">npm run build          # 输出到 wwwroot
dotnet run --env=prod   # 或 -c Release / DDON_DEMO_ENV=Production
# WebView 导航到 http://127.0.0.1:5180/</pre>

          <div class="hint" style="margin-top: 12px">
            浏览器调试：直接打开 <span class="mono">http://localhost:5173/</span>，
            前端会自动使用 HTTP Bridge（<span class="mono">/api/bridge/invoke</span>）。
          </div>
        </el-card>
      </el-col>
    </el-row>
  </div>
</template>
