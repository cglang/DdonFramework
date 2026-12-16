<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { Delete, Promotion, Refresh, VideoPlay } from '@element-plus/icons-vue'
import { bridgeApi, demoApi } from '../api/demo'
import { ui } from '../bridge'
import type { BridgeMethodDescriptor, BridgeServiceDescriptor, CalcResult } from '../types'
import { stringify } from '../utils/format'

interface InvokeLog {
  id: number
  time: string
  method: string
  ok: boolean
  durationMs: number
  output: string
}

const logs = ref<InvokeLog[]>([])
const running = ref('')
const total = ref(0)

// ---------------- 基础调用表单 ----------------

const echoText = ref('hello ddon bridge')
const addA = ref(12)
const addB = ref(30)
const delayText = ref('async bridge')
const delayMs = ref(800)

// ---------------- 复杂对象 ----------------

const calcLeft = ref(24)
const calcRight = ref(4)
const calcOp = ref('divide')
const calcResult = ref<CalcResult | null>(null)
const calcPreview = computed(() => stringify({ left: calcLeft.value, right: calcRight.value, op: calcOp.value }))

// ---------------- 动态调用 ----------------

const services = ref<BridgeServiceDescriptor[]>([])
const describeError = ref('')
const selectedMethod = ref('')
const payloadText = ref('')
const dynamicResult = ref('')
const dynamicOk = ref<boolean | null>(null)
const dynamicDuration = ref(0)
const dynamicBusy = ref(false)

const methods = computed<BridgeMethodDescriptor[]>(() =>
  services.value
    .flatMap((service) => service.methods)
    .sort((a, b) => a.fullName.localeCompare(b.fullName)),
)

const currentMethod = computed(() => methods.value.find((method) => method.fullName === selectedMethod.value))

const samples: Record<string, unknown> = {
  CalcRequest: { left: 10, right: 5, op: 'add' },
  TickerOptions: { intervalMs: 1000 },
  ClientMessage: { text: '来自动态调用', sender: 'inspector' },
}

function sampleValue(type: string, name: string): unknown {
  if (samples[type] !== undefined) return samples[type]
  if (type.endsWith('[]') || type.startsWith('List<')) return []
  switch (type) {
    case 'int':
    case 'long':
    case 'double':
    case 'decimal':
    case 'float':
      return 0
    case 'bool':
      return false
    case 'DateTime':
      return new Date().toISOString()
    case 'string':
      return name === 'text' || name === 'message' ? 'hello' : ''
    case 'JsonElement':
      return { hello: 'world' }
    default:
      return type.includes('?') ? null : {}
  }
}

function onMethodChange(): void {
  dynamicResult.value = ''
  dynamicOk.value = null

  const method = currentMethod.value
  if (!method || method.parameters.length === 0) {
    payloadText.value = ''
    return
  }

  if (method.parameters.length === 1) {
    const value = sampleValue(method.parameters[0].type, method.parameters[0].name)
    payloadText.value = typeof value === 'string' ? value : stringify(value)
    return
  }

  const payload: Record<string, unknown> = {}
  for (const parameter of method.parameters) {
    payload[parameter.name] = sampleValue(parameter.type, parameter.name)
  }
  payloadText.value = stringify(payload)
}

function parsePayload(): unknown {
  const text = payloadText.value.trim()
  if (!text) return undefined

  try {
    return JSON.parse(text)
  } catch {
    return text
  }
}

// ---------------- 通用执行 ----------------

async function run(method: string, action: () => Promise<unknown>): Promise<void> {
  running.value = method
  const startedAt = performance.now()

  try {
    const data = await action()
    push(true, method, data, performance.now() - startedAt)
  } catch (error) {
    const message = error instanceof Error ? error.message : String(error)
    push(false, method, `✗ ${message}`, performance.now() - startedAt)
    ElMessage.error(`${method} 调用失败：${message}`)
  } finally {
    running.value = ''
  }
}

function push(ok: boolean, method: string, data: unknown, duration: number): void {
  total.value += 1
  const output =
    data === undefined || data === null
      ? '(void) 无返回值'
      : typeof data === 'string'
        ? data
        : stringify(data)

  const item: InvokeLog = {
    id: total.value,
    time: new Date().toLocaleTimeString('zh-CN', { hour12: false }),
    method,
    ok,
    durationMs: Math.round(duration),
    output,
  }

  logs.value = [item, ...logs.value].slice(0, 30)
}

async function invokeDynamic(): Promise<void> {
  const method = selectedMethod.value
  if (!method) {
    ElMessage.warning('请先选择要调用的方法')
    return
  }

  const payload = parsePayload()
  const startedAt = performance.now()
  dynamicBusy.value = true

  try {
    const data = await ui.invoke(method, payload)
    dynamicResult.value = data === null || data === undefined ? '(void) 无返回值' : stringify(data)
    dynamicOk.value = true
    dynamicDuration.value = Math.round(performance.now() - startedAt)
    push(true, method, data, performance.now() - startedAt)
  } catch (error) {
    const message = error instanceof Error ? error.message : String(error)
    dynamicResult.value = `✗ ${message}`
    dynamicOk.value = false
    dynamicDuration.value = Math.round(performance.now() - startedAt)
    push(false, method, message, performance.now() - startedAt)
  }
}

async function loadDescribe(): Promise<void> {
  try {
    services.value = await bridgeApi.describe()
    describeError.value = ''

    if (!selectedMethod.value && methods.value.length > 0) {
      const preferred = methods.value.find((method) => method.fullName === 'demo.echo')
      selectedMethod.value = preferred?.fullName ?? methods.value[0].fullName
      onMethodChange()
    }
  } catch (error) {
    describeError.value = error instanceof Error ? error.message : String(error)
  }
}

async function runCalc(): Promise<void> {
  await run('demo.calc', async () => {
    calcResult.value = await demoApi.calc({
      left: calcLeft.value,
      right: calcRight.value,
      op: calcOp.value,
    })
    return calcResult.value
  })
}

onMounted(loadDescribe)
</script>

<template>
  <div class="page">
    <div class="page-lead">
      <h2>Invoke · 前端调用原生端</h2>
      <el-tag type="info" effect="plain">ui.invoke(method, payload)</el-tag>
      <el-tag type="info" effect="plain">返回 Promise&lt;T&gt;</el-tag>
      <p>
        方法名格式为 <b>service.method</b>（对应后端 [BridgeService(Name)] + [BridgeMethod(Name)]）。
        单参数方法 payload 直接传值，多参数方法 payload 传 JSON 对象，键名与方法参数名一致。
      </p>
    </div>

    <el-row :gutter="16">
      <el-col :xs="24" :xl="13">
        <el-card>
          <template #header>
            <div class="card-title">
              <el-icon><Promotion /></el-icon>
              基础能力演示
              <small>同步 / 异步 / 多参数 / void / 异常</small>
            </div>
          </template>

          <div class="form-grid">
            <el-input v-model="echoText" placeholder="demo.echo 的文本参数">
              <template #prepend>echo</template>
            </el-input>
            <el-button type="primary" :loading="running === 'demo.echo'" @click="run('demo.echo', () => demoApi.echo(echoText))">
              调用 echo
            </el-button>
          </div>

          <div class="form-grid" style="margin-top: 12px">
            <el-input-number v-model="addA" :min="-9999" :max="9999" controls-position="right" style="width: 100%" />
            <el-input-number v-model="addB" :min="-9999" :max="9999" controls-position="right" style="width: 100%" />
            <el-button :loading="running === 'demo.add'" @click="run('demo.add', () => demoApi.add(addA, addB))">
              add(a, b) 多参数
            </el-button>
          </div>

          <div class="form-grid" style="margin-top: 12px">
            <el-input v-model="delayText" placeholder="延迟返回的文本">
              <template #prepend>delay</template>
            </el-input>
            <el-input-number v-model="delayMs" :min="0" :max="10000" :step="100" controls-position="right" style="width: 100%" />
            <el-button :loading="running === 'demo.delayEcho'" @click="run('demo.delayEcho', () => demoApi.delayEcho(delayText, delayMs))">
              Task&lt;T&gt; 异步
            </el-button>
          </div>

          <div class="actions">
            <el-button :loading="running === 'demo.getServerTime'" @click="run('demo.getServerTime', demoApi.serverTime)">
              同步 DateTime
            </el-button>
            <el-button :loading="running === 'demo.getServerTimeAsync'" @click="run('demo.getServerTimeAsync', demoApi.serverTimeAsync)">
              async Task&lt;DateTime&gt;
            </el-button>
            <el-button :loading="running === 'demo.noop'" @click="run('demo.noop', () => demoApi.noop())">
              void 方法
            </el-button>
            <el-button type="danger" plain :loading="running === 'demo.throwError'" @click="run('demo.throwError', () => demoApi.throwError('这是服务端异常'))">
              抛出异常
            </el-button>
          </div>
        </el-card>

        <el-card style="margin-top: 16px">
          <template #header>
            <div class="card-title">
              <el-icon><VideoPlay /></el-icon>
              复杂对象：CalcRequest → CalcResult
            </div>
          </template>

          <div class="form-grid">
            <el-input-number v-model="calcLeft" :controls="false" style="width: 100%" placeholder="left" />
            <el-select v-model="calcOp" style="width: 100%">
              <el-option label="add（加）" value="add" />
              <el-option label="subtract（减）" value="subtract" />
              <el-option label="multiply（乘）" value="multiply" />
              <el-option label="divide（除）" value="divide" />
            </el-select>
            <el-input-number v-model="calcRight" :controls="false" style="width: 100%" placeholder="right" />
            <el-button type="primary" :loading="running === 'demo.calc'" @click="runCalc">调用 demo.calc</el-button>
          </div>

          <div class="hint" style="margin-top: 10px">请求 JSON：</div>
          <pre class="code-block inline light">{{ calcPreview }}</pre>

          <template v-if="calcResult">
            <div class="hint" style="margin-top: 10px">返回结果：</div>
            <pre class="code-block inline">{{ stringify(calcResult) }}</pre>
          </template>
        </el-card>
      </el-col>

      <el-col :xs="24" :xl="11">
        <el-card class="fill-height">
          <template #header>
            <div class="card-title" style="justify-content: space-between">
              <span>
                <el-icon><Promotion /></el-icon>
                调用结果
              </span>
              <el-button size="small" text :disabled="logs.length === 0" @click="logs = []">
                <el-icon><Delete /></el-icon>
                清空
              </el-button>
            </div>
          </template>

          <div v-if="logs.length === 0" class="hint">
            点击左侧按钮后，这里会显示每次调用的返回值、异常与耗时。
            <br />所有流量同时会记录到右下角的 <b>Bridge 监视器</b>。
          </div>

          <div v-else class="log-list">
            <div v-for="item in logs" :key="item.id" class="log-item" :style="{ borderColor: item.ok ? '#d7efc4' : '#fbd6d6', background: item.ok ? '#f7fdf3' : '#fff6f6' }">
              <el-tag size="small" :type="item.ok ? 'success' : 'danger'" effect="light">
                {{ item.ok ? 'OK' : 'ERR' }}
              </el-tag>
              <div class="log-body">
                <div>
                  <b class="mono">{{ item.method }}</b>
                  <span class="log-time" style="margin-left: 8px">{{ item.time }} · {{ item.durationMs }}ms</span>
                </div>
                <pre class="code-block inline light" style="margin-top: 6px">{{ item.output }}</pre>
              </div>
            </div>
          </div>
        </el-card>
      </el-col>
    </el-row>

    <el-card>
      <template #header>
        <div class="card-title" style="justify-content: space-between">
          <span>
            <el-icon><VideoPlay /></el-icon>
            动态调用（利用 Bridge 自省 + 原始 dispatcher）
            <small>任何 [BridgeMethod] 都可以在这里直接调用</small>
          </span>
          <el-button size="small" text @click="loadDescribe">
            <el-icon><Refresh /></el-icon>
            重新自省
          </el-button>
        </div>
      </template>

      <el-alert v-if="describeError" :title="describeError" type="error" :closable="false" show-icon style="margin-bottom: 12px" />

      <el-row :gutter="16">
        <el-col :xs="24" :lg="11">
          <el-form label-position="top" size="default">
            <el-form-item label="桥接方法">
              <el-select v-model="selectedMethod" filterable style="width: 100%" placeholder="选择方法" @change="onMethodChange">
                <el-option
                  v-for="method in methods"
                  :key="method.fullName"
                  :label="`${method.fullName} → ${method.returnType}${method.isAsync ? ' (async)' : ''}`"
                  :value="method.fullName"
                />
              </el-select>
            </el-form-item>

            <el-form-item label="Payload（JSON 或单参数原始值）">
              <el-input v-model="payloadText" type="textarea" :rows="6" class="mono" placeholder="留空表示无参数" />
            </el-form-item>

            <el-alert
              v-if="currentMethod"
              type="info"
              :closable="false"
              show-icon
              style="margin-bottom: 12px"
              :title="`${currentMethod.parameters.length} 个参数：${currentMethod.parameters.map((p) => `${p.name}: ${p.type}`).join(', ') || '无'}`"
            />

            <el-button type="primary" :icon="Promotion" :loading="dynamicBusy" @click="invokeDynamic">
              调用 {{ selectedMethod || '…' }}
            </el-button>
          </el-form>
        </el-col>

        <el-col :xs="24" :lg="13">
          <div class="hint">返回结果 <span v-if="dynamicDuration">· {{ dynamicDuration }}ms</span></div>
          <pre
            class="code-block"
            :style="dynamicOk === false ? 'background:#3b1220;color:#ffc9d6' : ''"
            style="min-height: 220px"
          >{{ dynamicResult || '（尚未调用）' }}</pre>
          <div class="hint" style="margin-top: 8px">
            提示：也可用 <span class="mono">bridge.invoke</span> 让原生端内部再分发一次，见「Bridge 能力」页。
          </div>
        </el-col>
      </el-row>
    </el-card>
  </div>
</template>
