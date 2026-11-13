import { createRouter, createWebHashHistory } from 'vue-router'
import HomeView from '../views/HomeView.vue'
import InvokeView from '../views/InvokeView.vue'
import EventsView from '../views/EventsView.vue'
import BridgeView from '../views/BridgeView.vue'
import PlatformView from '../views/PlatformView.vue'

const router = createRouter({
  // 桌面宿主与静态托管都用 hash 路由，刷新不会 404
  history: createWebHashHistory(),
  routes: [
    { path: '/', name: 'home', component: HomeView, meta: { title: '概览' } },
    { path: '/invoke', name: 'invoke', component: InvokeView, meta: { title: 'Invoke 调用' } },
    { path: '/events', name: 'events', component: EventsView, meta: { title: '事件通道' } },
    { path: '/bridge', name: 'bridge', component: BridgeView, meta: { title: 'Bridge 能力' } },
    { path: '/platform', name: 'platform', component: PlatformView, meta: { title: '平台能力' } },
    { path: '/:pathMatch(.*)*', redirect: '/' },
  ],
})

router.afterEach((to) => {
  const title = typeof to.meta.title === 'string' ? to.meta.title : '概览'
  document.title = `${title} · Ddon Desktop Bridge Demo`
})

export default router
