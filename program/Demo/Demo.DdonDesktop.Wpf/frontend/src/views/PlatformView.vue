<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import {
  Close,
  CopyDocument,
  Document,
  FolderOpened,
  FullScreen,
  Link,
  Monitor,
  Promotion,
  Refresh,
  VideoPlay,
} from '@element-plus/icons-vue'
import { platformApi, windowApi } from '../api/demo'
import { ui } from '../bridge'
import type { PlatformCapabilities } from '../types'

const busy = ref('')
const capabilities = ref<PlatformCapabilities | null>(null)

const title = ref('Ddon Desktop · Bridge Demo')
const clipboardText = ref('')
const clipboardRead = ref('')
const fileFilter = ref('文本文件|*.txt;*.json;*.log|所有文件|*.*')
const saveName = ref('ddon-demo.txt')
const pickedPath = ref('')
const notifyTitle = ref('Ddon Desktop')
const notifyMessage = ref('这是一条来自原生端的消息框通知')
const openUrlValue = ref('https://learn.microsoft.com/dotnet/desktop/wpf/')
const openPathValue = ref('')
const processName = ref('notepad.exe')
const processArgs = ref('')
const processId = ref<number | null>(null)

async function execute(key: string, action: () => Promise<unknown>, successMessage?: string): Promise<void> {
  busy.value = key
  try {
    const data = await action()
    if (successMessage) {
      ElMessage.success(typeof data === 'string' && data ? `${successMessage}：${data}` : successMessage)
    }
    return
  } catch (error) {
    ElMessage.error(error instanceof Error ? error.message : String(error))
  } finally {
    busy.value = ''
  }
}

// ---------------- 窗口 ----------------

async function closeWindow(): Promise<void> {
  try {
    await ElMessageBox.confirm('关闭窗口会同时退出本地 Kestrel 与开发服务器，确定继续？', '关闭窗口', {
      type: 'warning',
      confirmButtonText: '关闭',
      cancelButtonText: '取消',
    })
  } catch {
    return
  }

  await execute('window.close', windowApi.close)
}

// ---------------- 剪贴板 / 文件 ----------------

async function readClipboard(): Promise<void> {
  await execute(
    'clipboard.read',
    async () => {
      clipboardRead.value = await platformApi.readClipboard()
      return clipboardRead.value
    },
    '已读取剪贴板',
  )
}

async function writeClipboard(): Promise<void> {
  await execute(
    'clipboard.write',
    async () => {
      const text = clipboardText.value
      await platformApi.writeClipboard(text)
      return text
    },
    '已写入剪贴板',
  )
}

async function openFile(): Promise<void> {
  await execute('dialog.open', async () => {
    const path = await platformApi.openFile(fileFilter.value)
    pickedPath.value = path ?? ''
    if (path) ElMessage.success(`已选择文件：${path}`)
    else ElMessage.info('已取消选择')
    return path
  })
}

async function saveFile(): Promise<void> {
  await execute('dialog.save', async () => {
    const path = await platformApi.saveFile(fileFilter.value, saveName.value)
    pickedPath.value = path ?? ''
    if (path) ElMessage.success(`已选择保存路径：${path}`)
    else ElMessage.info('已取消保存')
    return path
  })
}

async function openFolder(): Promise<void> {
  await execute('dialog.folder', async () => {
    const path = await platformApi.openFolder()
    pickedPath.value = path ?? ''
    if (path) ElMessage.success(`已选择文件夹：${path}`)
    else ElMessage.info('已取消选择')
    return path
  })
}

// ---------------- 通知 / Shell / 进程 ----------------

async function notify(): Promise<void> {
  await execute('notify', () => platformApi.notify(notifyTitle.value, notifyMessage.value), '已弹出原生通知')
}

async function openUrl(): Promise<void> {
  await execute('shell.url', () => platformApi.openUrl(openUrlValue.value), '已用系统浏览器打开')
}

async function openPath(): Promise<void> {
  await execute('shell.path', () => platformApi.openPath(openPathValue.value), '已用系统默认程序打开')
}

async function startProcess(): Promise<void> {
  await execute(
    'process.start',
    async () => {
      processId.value = await platformApi.startProcess(processName.value, processArgs.value)
      return processId.value
    },
    '已启动进程',
  )
}

async function loadCapabilities(): Promise<void> {
  try {
    capabilities.value = await platformApi.capabilities()
  } catch (error) {
    ElMessage.error(error instanceof Error ? error.message : String(error))
  }
}

onMounted(async () => {
  await loadCapabilities()
  try {
    clipboardText.value = await platformApi.readClipboard()
  } catch {
    /* 浏览器模式可能不支持 */
  }
})
</script>

<template>
  <div class="page">
    <div class="page-lead">
      <h2>平台能力 · 原生 API</h2>
      <el-tag type="info" effect="plain">Ddon.Desktop.Core.Platform</el-tag>
      <el-tag :type="ui.isDesktop ? 'success' : 'warning'" effect="plain">
        {{ ui.isDesktop ? 'WebView 宿主可用' : '浏览器模式：窗口/对话框不可用' }}
      </el-tag>
      <p>
        平台能力通过接口抽象（IWindow / IClipboard / IFileDialog / INotification / IShell / IOpenFolder / IProcess），
        宿主负责实现，业务只依赖接口。窗口服务是框架内置的 <b>window</b> 桥接服务。
      </p>
    </div>

    <el-row :gutter="16">
      <el-col :xs="24" :lg="12">
        <el-card>
          <template #header>
            <div class="card-title">
              <el-icon><Monitor /></el-icon>
              窗口控制
              <small>window.*（框架内置 WindowBridgeService）</small>
            </div>
          </template>

          <div class="actions" style="margin-top: 0">
            <el-button :icon="FullScreen" @click="execute('window.min', windowApi.minimize, '窗口已最小化')">最小化</el-button>
            <el-button :icon="FullScreen" @click="execute('window.max', windowApi.maximize, '窗口已最大化')">最大化</el-button>
            <el-button @click="execute('window.restore', windowApi.restore, '窗口已还原')">还原</el-button>
            <el-button :icon="Close" type="danger" plain @click="closeWindow">关闭窗口</el-button>
          </div>

          <div class="form-grid" style="margin-top: 14px">
            <el-input v-model="title" placeholder="新的窗口标题">
              <template #prepend>标题</template>
            </el-input>
            <el-button :loading="busy === 'window.title'" @click="execute('window.title', () => windowApi.setTitle(title), '标题已更新')">
              设置标题
            </el-button>
          </div>

          <div class="hint" style="margin-top: 10px">
            <b>window.drag</b> 用于无边框窗口拖动（需在鼠标按下时调用），当前演示窗口使用系统标题栏，因此未放置按钮。
          </div>
        </el-card>

        <el-card style="margin-top: 16px">
          <template #header>
            <div class="card-title">
              <el-icon><CopyDocument /></el-icon>
              剪贴板
              <small>IClipboard</small>
            </div>
          </template>

          <el-input v-model="clipboardText" type="textarea" :rows="3" placeholder="要写入剪贴板的文本" />
          <div class="actions">
            <el-button type="primary" :loading="busy === 'clipboard.write'" @click="writeClipboard">写入剪贴板</el-button>
            <el-button :loading="busy === 'clipboard.read'" @click="readClipboard">读取剪贴板</el-button>
          </div>

          <div class="result-line" :class="clipboardRead ? 'ok' : ''">
            <el-tag size="small" type="info">读取结果</el-tag>
            <span class="mono">{{ clipboardRead || '（空）' }}</span>
          </div>
        </el-card>

        <el-card style="margin-top: 16px">
          <template #header>
            <div class="card-title">
              <el-icon><Document /></el-icon>
              文件与目录
              <small>IFileDialog / IOpenFolder</small>
            </div>
          </template>

          <el-form label-position="top" size="default">
            <el-form-item label="过滤器（Windows 对话框格式）">
              <el-input v-model="fileFilter" class="mono" />
            </el-form-item>
            <el-form-item label="默认文件名">
              <el-input v-model="saveName" />
            </el-form-item>
          </el-form>

          <div class="actions" style="margin-top: 0">
            <el-button :icon="Document" :loading="busy === 'dialog.open'" @click="openFile">打开文件</el-button>
            <el-button :loading="busy === 'dialog.save'" @click="saveFile">保存文件</el-button>
            <el-button :icon="FolderOpened" :loading="busy === 'dialog.folder'" @click="openFolder">选择文件夹</el-button>
          </div>

          <div class="result-line" :class="pickedPath ? 'ok' : ''">
            <el-tag size="small" type="info">返回路径</el-tag>
            <span class="mono">{{ pickedPath || '（尚未选择）' }}</span>
          </div>

          <div class="actions">
            <el-button size="small" text :disabled="!pickedPath" @click="openPathValue = pickedPath">填入下方「打开路径」</el-button>
          </div>
        </el-card>
      </el-col>

      <el-col :xs="24" :lg="12">
        <el-card>
          <template #header>
            <div class="card-title">
              <el-icon><Promotion /></el-icon>
              通知 / Shell / 进程
              <small>INotification / IShell / IProcess</small>
            </div>
          </template>

          <div class="form-grid">
            <el-input v-model="notifyTitle" placeholder="通知标题">
              <template #prepend>标题</template>
            </el-input>
            <el-input v-model="notifyMessage" placeholder="通知内容">
              <template #prepend>内容</template>
            </el-input>
          </div>
          <div class="actions">
            <el-button :loading="busy === 'notify'" @click="notify">弹出原生消息框</el-button>
          </div>

          <el-divider content-position="left">Shell</el-divider>

          <div class="form-grid">
            <el-input v-model="openUrlValue" placeholder="https://...">
              <template #prepend>URL</template>
            </el-input>
            <el-button :icon="Link" :loading="busy === 'shell.url'" @click="openUrl">打开网址</el-button>
          </div>

          <div class="form-grid" style="margin-top: 10px">
            <el-input v-model="openPathValue" placeholder="文件或目录的绝对路径">
              <template #prepend>路径</template>
            </el-input>
            <el-button :icon="FolderOpened" :loading="busy === 'shell.path'" @click="openPath">打开路径</el-button>
          </div>

          <el-divider content-position="left">进程</el-divider>

          <div class="form-grid">
            <el-input v-model="processName" placeholder="notepad.exe">
              <template #prepend>程序</template>
            </el-input>
            <el-input v-model="processArgs" placeholder="可选参数">
              <template #prepend>参数</template>
            </el-input>
          </div>
          <div class="actions">
            <el-button :icon="VideoPlay" :loading="busy === 'process.start'" @click="startProcess">启动进程</el-button>
            <el-tag v-if="processId !== null" type="success" effect="plain">PID {{ processId }}</el-tag>
          </div>
        </el-card>

        <el-card style="margin-top: 16px">
          <template #header>
            <div class="card-title" style="justify-content: space-between">
              <span>
                <el-icon><Monitor /></el-icon>
                能力矩阵
                <small>{{ capabilities?.host ?? 'WPF' }}</small>
              </span>
              <el-button size="small" text :icon="Refresh" @click="loadCapabilities">刷新</el-button>
            </div>
          </template>

          <el-table :data="capabilities?.items ?? []" size="small" border>
            <el-table-column label="能力" width="130">
              <template #default="{ row }">
                <div>{{ row.name }}</div>
                <span class="mono" style="color: #94a3b8">{{ row.key }}</span>
              </template>
            </el-table-column>
            <el-table-column prop="description" label="说明" show-overflow-tooltip />
            <el-table-column label="范围" width="86">
              <template #default="{ row }">
                <el-tag size="small" effect="plain">{{ row.scope }}</el-tag>
              </template>
            </el-table-column>
            <el-table-column label="状态" width="76">
              <template #default="{ row }">
                <el-tag size="small" :type="row.supported ? 'success' : 'info'">
                  {{ row.supported ? '可用' : '未实现' }}
                </el-tag>
              </template>
            </el-table-column>
          </el-table>

          <div class="hint" style="margin-top: 10px">
            未实现的 <span class="mono">ITray</span> / <span class="mono">IStartup</span> 仅需在宿主内补一个实现并注册到 DI，
            桥接层与前端无需改动。
          </div>
        </el-card>
      </el-col>
    </el-row>
  </div>
</template>
