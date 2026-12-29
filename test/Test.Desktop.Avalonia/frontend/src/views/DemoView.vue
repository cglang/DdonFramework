<script setup lang="ts">
import { ref } from 'vue';
import { useState } from '../state';

/** 自动同步演示状态：与后端 DemoState 字段一一对应 */
interface DemoState {
  running: boolean;
  speed: number;
  counter: number;
  message: string;
}

// 页面只声明状态名，初始快照和后续变化均由框架自动处理
const demo = useState<DemoState>('demo');
const speedInput = ref(15);

function invoke(method: string, payload?: unknown) {
  window.ui.invoke(method, payload).catch((err: unknown) => console.error(err));
}

function start() {
  invoke('Demo.Start');
}

function stop() {
  invoke('Demo.Stop');
}

function setSpeed() {
  invoke('Demo.SetSpeed', { speed: speedInput.value });
}
</script>

<template>
  <div style="max-width: 720px; margin: 0 auto; padding: 20px">
    <el-card>
      <template #header>
        <span style="font-weight: 600">自动状态同步演示</span>
      </template>

      <p>后端定时修改 DemoState，页面无需订阅或刷新，数值自动更新。</p>

      <el-descriptions :column="2" border>
        <el-descriptions-item label="运行状态">
          <el-tag :type="demo.running ? 'success' : 'info'">
            {{ demo.running ? '运行中' : '已停止' }}
          </el-tag>
        </el-descriptions-item>
        <el-descriptions-item label="累计计数">{{ demo.counter }}</el-descriptions-item>
        <el-descriptions-item label="当前速度">{{ demo.speed }}</el-descriptions-item>
        <el-descriptions-item label="说明">{{ demo.message }}</el-descriptions-item>
      </el-descriptions>

      <div style="margin-top: 16px; display: flex; gap: 8px; flex-wrap: wrap">
        <el-button type="primary" @click="start">启动</el-button>
        <el-button @click="stop">停止</el-button>
        <el-input-number v-model="speedInput" :min="0" :max="100" :step="1" />
        <el-button @click="setSpeed">设置速度</el-button>
      </div>
    </el-card>
  </div>
</template>
