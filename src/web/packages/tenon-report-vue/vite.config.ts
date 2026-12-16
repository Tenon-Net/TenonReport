import { resolve } from 'node:path';
import { defineConfig } from 'vitest/config';
import vue from '@vitejs/plugin-vue';

export default defineConfig({
  plugins: [vue()],
  build: {
    lib: {
      entry: resolve(import.meta.dirname, 'src/index.ts'),
      name: 'TenonReportVue',
      formats: ['es'],
      fileName: () => 'tenon-report-vue.es.js',
    },
    rollupOptions: {
      external: ['vue', 'pdfjs-dist', 'naive-ui', '@vicons/ionicons5'],
    },
  },
  test: {
    environment: 'node',
  },
});
