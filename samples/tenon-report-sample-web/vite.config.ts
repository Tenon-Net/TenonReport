import { resolve } from 'node:path';
import { defineConfig } from 'vite';
import vue from '@vitejs/plugin-vue';

const hostUrl = process.env.TENON_HOST_URL ?? 'http://127.0.0.1:5189';

export default defineConfig({
  plugins: [vue()],
  resolve: {
    alias: {
      '@': resolve(import.meta.dirname, 'src'),
      // 示例直接引用组件包源码，开发与 E2E 不依赖先构建 dist
      '@tenon-report/vue': resolve(import.meta.dirname, '../../src/web/packages/tenon-report-vue/src/index.ts'),
    },
  },
  optimizeDeps: {
    include: ['pdfjs-dist'],
  },
  server: {
    port: 5173,
    proxy: {
      '/api': hostUrl,
    },
  },
});
