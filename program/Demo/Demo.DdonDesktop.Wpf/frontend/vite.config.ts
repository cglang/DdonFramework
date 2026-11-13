import { defineConfig } from 'vite'
import vue from '@vitejs/plugin-vue'

// 后端地址：开发环境由 Ddon.Desktop 的 Kestrel 提供（appsettings.json: HostUrls:BackendUrl）
const backend = process.env.DEMO_BACKEND ?? 'http://127.0.0.1:5180'

export default defineConfig({
  base: '/',
  plugins: [vue()],
  server: {
    host: '127.0.0.1',
    port: 5173,
    strictPort: true,
    // 浏览器直接访问开发服务器时，/api 走 HTTP Bridge（桌面 WebView 模式下不需要）
    proxy: {
      '/api': {
        target: backend,
        changeOrigin: true,
      },
    },
  },
  build: {
    // 正式环境发布产物 → Kestrel 的 wwwroot
    outDir: '../wwwroot',
    emptyOutDir: true,
    chunkSizeWarningLimit: 2000,
  },
})
