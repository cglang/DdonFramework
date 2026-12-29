import { reactive } from 'vue';

/** 自动同步状态前端 SDK：业务页面只使用 useState，不再手写订阅与推送。 */

interface StatePatch {
  name: string;
  data?: unknown;
}

const stores = new Map<string, Record<string, any>>();
let boundUi: object | null = null;

/**
 * 绑定当前 window.ui 的内部状态同步监听；
 * 桥接对象重建时会重新绑定并重新拉取已有状态快照。
 */
export function bindStateSync() {
  if (!window.ui || boundUi === window.ui) return;
  boundUi = window.ui;

  window.ui.on<StatePatch>('__state.patch', ({ name, data }) => {
    const state = stores.get(name);
    if (state && data) Object.assign(state, data);
  });

  // 桥接 transport 可能被重新创建，重新拉一次快照，避免丢失初始化期间的状态
  for (const [name, state] of stores) {
    window.ui.invoke<Record<string, unknown>>('__state.get', { name })
      .then(data => { if (data) Object.assign(state, data); })
      .catch(() => { /* WebView 未就绪时忽略，后续页面挂载会重新拉取 */ });
  }
}

/**
 * 获取按名称自动同步的响应式状态对象；
 * 后端修改状态对象属性后，页面绑定该对象的字段会自动刷新。
 */
export function useState<T extends object>(name: string): T {
  bindStateSync();

  let state = stores.get(name);
  if (!state) {
    state = reactive({} as Record<string, any>);
    stores.set(name, state);

    window.ui.invoke<Record<string, unknown>>('__state.get', { name })
      .then(data => { if (data) Object.assign(state!, data); })
      .catch(() => {});
  }

  return state as T;
}
