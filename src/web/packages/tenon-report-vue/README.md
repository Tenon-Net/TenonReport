# @tenon-report/vue

TenonReport Vue 3 报表设计器 `<TenonDesigner />` 与预览查看器 `<TenonViewer />` 组件包。

## 安装

该组件包将 `vue`、`naive-ui` 与 `@vicons/ionicons5` 声明为 `peerDependencies`，`pdfjs-dist` 作为内置依赖随包安装：

```bash
npm install @tenon-report/vue vue naive-ui @vicons/ionicons5
```

## 引入样式与组件

在宿主应用入口或使用页引入组件样式，并传入 `pdfjs-dist` worker 地址后挂载 `<TenonDesigner />` 或 `<TenonViewer />`：

```ts
import '@tenon-report/vue/style.css';
import pdfWorkerSrc from 'pdfjs-dist/build/pdf.worker.min.mjs?url';
import { TenonDesigner, TenonViewer } from '@tenon-report/vue';
```

> 若在开发期通过 Vite `resolve.alias` 直接指向源码，建议在 `vite.config.ts` 中加入 `optimizeDeps: { include: ['pdfjs-dist'] }`。

具体本地引用步骤、前后端接口契约与宿主职责边界，请参阅 [TenonReport 仓库主页](https://github.com/Tenon-Net/TenonReport#readme) 与 [接入既有 Vue 3 与 .NET 应用](https://github.com/Tenon-Net/TenonReport/blob/main/docs/host-integration.md)。
