<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { Connection, Promotion, Refresh, Share, VideoPlay } from '@element-plus/icons-vue'
import { bridgeApi } from '../api/demo'
import { ui } from '../bridge'
import type {
  BridgeMethodDescriptor,
  BridgeServiceDescriptor,
  ServerSubscriptionInfo,
  TransportInfo,
} from '../types'
import { formatTime, stringify } from '../utils/format'

const services = ref<BridgeServiceDescriptor[]>([])
const describeError = ref('')
const loading = ref(false)
const transport = ref<TransportInfo | null>(null)

// 服务端二次调用
const methods = computed<BridgeMethodDescriptor[]>(() =>
  services.value.flatMap((service) => service.methods).sort((a, b) => a.fullName.localeCompare(b.fullName)),
)
const invokeMethod = ref('demo.echo')
const invokePayload = ref('hello from dispatcher')
const invokeBusy = ref(false)
const invokeResult = ref('')
const invokeOk = ref<boolean | null>(null)

// 服务端动态订阅
const eventName = ref('demo.customEvent')
const subscribeBusy = ref(false)
const subscriptions = ref<ServerSubscriptionInfo[]>([])

// 服务端 Emit
const emitPayload = ref('{ "source": "bridge.emit" }')
const emitResult = ref('')

const methodCount = computed(() => services.value.reduce((sum, service) => sum + service.methods.length, 0))

async function load(): Promise<void> {
  loading.value = true
  describeError.value = ''
  try {
    const [describe, info, subs] = await Promise.all([
      bridgeApi.describe(),
      bridgeApi.transportInfo(),
      bridgeApi.subscriptions(),
    ])
    services.value = describe
    transport.value = info
    subscriptions.value = subs
  } catch (error) {
    describeError.value = error instanceof Error ? error.message : String(error)
  } finally {
    loading.value = false
  }
}

async function invokeFromServer(): Promise<void> {
  invokeBusy.value = true
  const startedAt = performance.now()

  try {
    let payload: unknown = invokePayload.value
    if (invokePayload.value.trim()) {
      try {
        payload = JSON.parse(invokePayload.value)
      } catch {
        /* 保持原始字符串 */
      }
    } else {
      payload = undefined
    }

    const data = await bridgeApi.invoke(invokeMethod.value, payload)
    invokeOk.value = true
    invokeResult.value = `${stringify(data)}\n\n耗时 ${Math.round(performance.now() - startedAt)}ms（服务端内部执行）`
  } catch (error) {
    invokeOk.value = false
    invokeResult.value = `✗ ${error instanceof Error ? error.message : String(error)}`
  } finally {
    invokeBusy.value = false
  }
}

async function subscribe(): Promise<void> {
  if (!eventName.value.trim()) {
    ElMessage.warning('请输入事件名')
    return
  }

  subscribeBusy.value = true
  try {
    await bridgeApi.subscribe(eventName.value.trim())
    await refreshSubscriptions()
    ElMessage.success(`原生端已订阅 ${eventName.value.trim()}`)
  } catch (error) {
    ElMessage.error(error instanceof Error ? error.message : String(error))
  } finally {
    subscribeBusy.value = false
  }
}

async function unsubscribe(name?: string): Promise<void> {
  const target = name ?? eventName.value.trim()
  if (!target) return

  subscribeBusy.value = true
  try {
    await bridgeApi.unsubscribe(target)
    await refreshSubscriptions()
    ElMessage.info(`原生端已退订 ${target}`)
  } catch (error) {
    ElMessage.error(error instanceof Error ? error.message : String(error))
  } finally {
    subscribeBusy.value = false
  }
}

async function refreshSubscriptions(): Promise<void> {
  try {
    subscriptions.value = await bridgeApi.subscriptions()
    if (transport.value) {
      transport.value = await bridgeApi.transportInfo()
    }
  } catch (error) {
    console.warn('刷新服务端订阅失败', error)
  }
}

async function emitEvent(): Promise<void> {
  let payload: unknown = emitPayload.value
  try {
    payload = JSON.parse(emitPayload.value)
  } catch {
    /* 原始字符串 */
  }

  try {
    await bridgeApi.emit(eventName.value.trim(), payload)
    emitResult.value = `已在原生端内部触发 ${eventName.value.trim()}（仅本地订阅者）`
    await refreshSubscriptions()
    ElMessage.success('原生端事件已触发')
  } catch (error) {
    ElMessage.error(error instanceof Error ? error.message : String(error))
  }
}

function parametersText(method: BridgeMethodDescriptor): string {
  return method.parameters.map((parameter) => `${parameter.name}: ${parameter.type}`).join(', ')
}

function methodLabel(method: BridgeMethodDescriptor): string {
  const parameters = method.parameters.map((parameter) => `${parameter.name}: ${parameter.type}`).join(', ')
  return `${method.fullName}(${parameters}) → ${method.returnType}${method.isAsync ? ' async' : ''}`
}

onMounted(load)
</script>

<template>
  <div class="page">
    <div class="page-lead">
      <h2>Bridge · 自省与运行时能力</h2>
      <el-tag type="info" effect="plain">{{ services.length }} 个服务 / {{ methodCount }} 个方法</el-tag>
      <el-tag type="info" effect="plain">{{ ui.platform === 'webview' ? '调用方 WebView' : '调用方 HTTP' }}</el-tag>
      <el-tag v-if="transport" type="info" effect="plain">{{ transport.type }}</el-tag>
      <p>
        <b>IBridgeDispatcher.Describe()</b> 会把程序集里全部 [BridgeService] / [BridgeMethod] 反射出来，
        前端可以据此自动生成调用面板与文档；原生端也可以复用同一个 dispatcher 做内部调用。
      </p>
    </div>

    <el-alert v-if="describeError" :title="describeError" type="error" :closable="false" show-icon />

    <el-row :gutter="16">
      <el-col :xs="24" :xl="15">
        <el-card>
          <template #header>
            <div class="card-title" style="justify-content: space-between">
              <span>
                <el-icon><Connection /></el-icon>
                桥接服务清单（自省）
              </span>
              <el-button size="small" text :loading="loading" @click="load">
                <el-icon><Refresh /></el-icon>
                刷新
              </el-button>
            </div>
          </template>

          <el-skeleton v-if="loading && services.length === 0" :rows="6" animated />

          <el-collapse v-else>
            <el-collapse-item v-for="service in services" :key="service.name" :name="service.name">
              <template #title>
                <div style="display: flex; align-items: center; gap: 8px">
                  <el-tag size="small" type="primary" effect="dark">{{ service.name }}</el-tag>
                  <span class="hint">{{ service.methods.length }} 个方法</span>
                  <span class="mono" style="color: #94a3b8">{{ service.typeName }}</span>
                </div>
              </template>

              <el-table :data="service.methods" size="small" border>
                <el-table-column label="方法" width="150">
                  <template #default="{ row }">
                    <span class="mono">{{ service.name }}.{{ row.name }}</span>
                  </template>
                </el-table-column>
                <el-table-column label="参数">
                  <template #default="{ row }">
                    <span v-if="row.parameters.length === 0" class="hint">无</span>
                    <span v-else class="mono">{{ parametersText(row) }}</span>
                  </template>
                </el-table-column>
                <el-table-column label="返回" width="150">
                  <template #default="{ row }">
                    <el-tag size="small" effect="plain">{{ row.returnType }}</el-tag>
                    <el-tag v-if="row.isAsync" size="small" type="success" effect="plain" style="margin-left: 4px">async</el-tag>
                  </template>
                </el-table-column>
              </el-table>
            </el-collapse-item>
          </el-collapse>

          <div class="hint" style="margin-top: 10px">
            新增服务只需在后端标注 <span class="mono">[BridgeService(Name = "xxx")]</span> 和
            <span class="mono">[BridgeMethod]</span>，注册到 DI 后立即出现在这里，无需改动前端。
          </div>
        </el-card>
      </el-col>

      <el-col :xs="24" :xl="9">
        <el-card>
          <template #header>
            <div class="card-title">
              <el-icon><Share /></el-icon>
              传输层信息
            </div>
          </template>

          <el-descriptions v-if="transport" :column="1" border size="small">
            <el-descriptions-item label="调用方">
              <el-tag size="small" :type="transport.caller === 'WebView' ? 'primary' : 'warning'">{{ transport.caller }}</el-tag>
            </el-descriptions-item>
            <el-descriptions-item label="传输层类型">{{ transport.type }}</el-descriptions-item>
            <el-descriptions-item label="原生推送">
              <el-tag size="small" :type="transport.supportsPush ? 'success' : 'warning'">
                {{ transport.supportsPush ? '支持（WebView 消息）' : '不支持（浏览器 HTTP）' }}
              </el-tag>
            </el-descriptions-item>
            <el-descriptions-item label="前端已订阅">
              {{ ui.subscriptions.length ? ui.subscriptions.join('、') : '无' }}
            </el-descriptions-item>
            <el-descriptions-item label="原生端订阅">
              {{ transport.subscribedEvents.length ? transport.subscribedEvents.join('、') : '无' }}
            </el-descriptions-item>
          </el-descriptions>

          <el-divider content-position="left">事件通道对比</el-divider>
          <div class="hint">
            <b>WebView</b>：<span class="mono">chrome.webview.postMessage</span>，支持原生主动推送。<br />
            <b>浏览器</b>：<span class="mono">POST /api/bridge/invoke|event</span>，适合调试前端逻辑。
          </div>
        </el-card>

        <el-card style="margin-top: 16px">
          <template #header>
            <div class="card-title">
              <el-icon><Promotion /></el-icon>
              原生端二次调用
              <small>bridge.invoke</small>
            </div>
          </template>

          <p class="card-sub">
            请求先进入 <span class="mono">BridgeShowcaseService.Invoke</span>，
            再交给同一个 <span class="mono">IBridgeDispatcher</span> 分发，验证调用链可组合。
          </p>

          <el-select v-model="invokeMethod" filterable style="width: 100%">
            <el-option v-for="method in methods" :key="method.fullName" :label="methodLabel(method)" :value="method.fullName" />
          </el-select>

          <el-input v-model="invokePayload" type="textarea" :rows="3" class="mono" style="margin-top: 10px" placeholder="Payload（JSON 或单参数原始值）" />

          <div class="actions">
            <el-button type="primary" :loading="invokeBusy" :icon="VideoPlay" @click="invokeFromServer">
              通过 dispatcher 调用
            </el-button>
          </div>

          <pre v-if="invokeResult" class="code-block inline" style="margin-top: 10px" :style="invokeOk === false ? 'background:#3b1220;color:#ffc9d6' : ''">{{ invokeResult }}</pre>
        </el-card>
      </el-col>
    </el-row>

    <el-card>
      <template #header>
        <div class="card-title" style="justify-content: space-between">
          <span>
            <el-icon><Connection /></el-icon>
            原生端动态订阅前端事件
            <small>bridge.subscribe / unsubscribe / emit</small>
          </span>
          <el-button size="small" text @click="refreshSubscriptions">
            <el-icon><Refresh /></el-icon>
            刷新
          </el-button>
        </div>
      </template>

      <p class="card-sub">
        订阅后，前端在「事件通道」页或本页发布同名事件（例如
        <span class="mono">demo.customEvent</span>）时，原生端会记录接收次数与最后一次负载；
        <span class="mono">bridge.emit</span> 则在原生端内部触发一次事件（不推送到前端）。
      </p>

      <el-row :gutter="16">
        <el-col :xs="24" :lg="9">
          <el-form label-position="top" size="default">
            <el-form-item label="事件名">
              <el-input v-model="eventName" class="mono" />
            </el-form-item>
            <div class="actions" style="margin-top: 0">
              <el-button type="primary" :loading="subscribeBusy" @click="subscribe">订阅</el-button>
              <el-button :loading="subscribeBusy" @click="unsubscribe()">退订</el-button>
            </div>

            <el-form-item label="Emit 负载（仅原生端）" style="margin-top: 16px">
              <el-input v-model="emitPayload" type="textarea" :rows="3" class="mono" />
            </el-form-item>
            <el-button @click="emitEvent">原生端内部触发</el-button>
            <div v-if="emitResult" class="hint" style="margin-top: 8px">{{ emitResult }}</div>
          </el-form>
        </el-col>

        <el-col :xs="24" :lg="15">
          <el-table :data="subscriptions" size="small" border empty-text="原生端还没有订阅任何事件">
            <el-table-column prop="eventName" label="事件名" width="200">
              <template #default="{ row }"><span class="mono">{{ row.eventName }}</span></template>
            </el-table-column>
            <el-table-column prop="count" label="接收次数" width="100" />
            <el-table-column label="最后接收" width="150">
              <template #default="{ row }">{{ formatTime(row.lastTime) }}</template>
            </el-table-column>
            <el-table-column label="最后负载">
              <template #default="{ row }">
                <span class="mono">{{ row.lastPayload ?? '-' }}</span>
              </template>
            </el-table-column>
            <el-table-column label="操作" width="80">
              <template #default="{ row }">
                <el-button size="small" text type="danger" @click="unsubscribe(row.eventName)">退订</el-button>
              </template>
            </el-table-column>
          </el-table>
        </el-col>
      </el-row>
    </el-card>
  </div>
</template>
