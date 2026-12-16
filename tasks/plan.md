# TenonReport 首版实施计划

Source spec: [docs/product.md](../docs/product.md), [docs/host-integration.md](../docs/host-integration.md), [docs/architecture.md](../docs/architecture.md)

## Overview
面向 `.NET 10 + Vue 3` 随宿主部署场景，采用「阶段 0 排雷验证 → 阶段 1 采购单端到端闭环 → 阶段 2 巡检报告零侵入复用」的垂直切片路线，交付可嵌入业务应用的通用报表引擎与设计器/查看器组件包。

## Architecture Decisions
- **PDF 渲染底座**：选用 `SkiaSharp 4.159.0` + `HarfBuzzSharp 15.0.0.100`（全 MIT 协议）构建内部三阶段管线（绑定 → 自有流式分页 → Skia PDF 写出），禁用丢弃源文本的 `DrawShapedText` 扩展；使用 `PdfPig` 与 `PyMuPDF` 双独立提取器做文本保真与子集化验证。
- **目标框架与隔离**：后端锁定 `net10.0`，前端 `@tenon-report/vue` 采用 Vue 3 + TypeScript + 零第三方 UI 库依赖，查看器基于 `pdfjs-dist` 预览并复用同一份原始 PDF 进行打印和下载。
- **契约加固**：区块与列使用稳定 `blockId` / `columnId`；明确五态数据语义与 `decimal` 金额；分页器严格执行单步前进不变量；服务端以不可变 `artifactId` + 请求序号防止旧结果提交。

## Dependency Graph
```text
Stage 0 (Docs + .NET 10/Vue 3 Scaffold + Skia Spike Gate)
  └── Stage 1.1 (Contracts & Purchase Order Engine Polish + Validation)
        └── Stage 1.2 (Sample.Host Persistence, Revision, ArtifactId & Auth)
              ├── Stage 1.3 (@tenon-report/vue TenonViewer + PDF.js + Stale Guard)
              └── Stage 1.4 (@tenon-report/vue TenonDesigner + Sample Web Integration)
                    └── Checkpoint 1 (Purchase Order E2E Acceptance)
                          └── Stage 2.1 (Engine Group Block, Image/CheckGroup & Long-Text Stress)
                                └── Stage 2.2 (Inspection Report Host Integration — Zero Common Branch)
                                      └── Checkpoint 2 (Full V1 Acceptance & Docs Finalization)
```

## Task List

### Phase 0: 规划落盘、工程脚手架与 Skia 排雷门槛验证（Spike Gate）
- Task 0.1: 更新 `README.md`、`.gitignore`，落盘 `docs/architecture.md`、`tasks/plan.md` 与 `tasks/todo.md`
- Task 0.2: 搭建根目录 `NuGet.Config`、`global.json`、`TenonReport.sln`（4 个 `net10.0` 项目）及前端 npm workspaces（`@tenon-report/vue` + `tenon-report-sample-web`）
- Task 0.3: 实现 `TenonReport.Contracts` 与 `TenonReport.Engine`（受控字体注册、HarfBuzz 塑形与缺字拦截、五态绑定与十进制格式化、流式分页与单步前进不变量、Skia 原生 UTF-8 PDF 写出）
- Task 0.4: 编写并运行 5 项阶段 0 排雷测试 + `PyMuPDF` 双提取器交叉核验 + `linux-x64` 发布原生资产检查 + 前端 typecheck/test/build

### Checkpoint 0: 阶段 0 排雷门槛
- `dotnet test TenonReport.sln` 全绿；`PdfPig` 与 `PyMuPDF` 均确认中文、标点、币种与 1..91 行号 100% 保真提取且字体为子集嵌入。
- 60 行长中文说明跨页含 `（续 ITEM-003）` 标识；320mm 必不拆签字格秒级报 `BLOCK_OVERFLOW_PAGE` 阻断无死循环。
- `linux-x64` 发布目录存在 `libSkiaSharp.so` 与 `libHarfBuzzSharp.so`；前端 `typecheck / test / build` 全部通过。

### Phase 1: 采购单端到端闭环（第一个可运行版本）
- Task 1.1: 补齐 `TenonReport.Engine` 完整采购单渲染细节（页眉页脚、主表键值、明细表表尾汇总、空表与数值 0 回归、必填缺字段精确定位到 `columnId`）
- Task 1.2: 在 `TenonReport.Sample.Host` 实现模板草稿与 revision 并发检查、发布版本不可变库、虚构采购单 5/91 条数据目录、预览样张与正式归档不可变 `artifactId` + SHA-256 指纹 + 权限拦截测试
- Task 1.3: 在 `@tenon-report/vue` 实现 `<TenonViewer />`（`pdfjs-dist` 分页画布、缩放、跳页、诊断定位、过期状态栏禁用、同源 PDF Blob 下载与系统打印入口）
- Task 1.4: 在 `@tenon-report/vue` 实现 `<TenonDesigner />`（左栏字段目录/文档结构树、中栏 A4 区块与列宽编排、右栏上下文属性、撤销/重做、5/91 条切换试排、点击错误定位）并接入 `tenon-report-sample-web`（接口统一 `from "@/api"`）

### Checkpoint 1: 采购单端到端验收
- 覆盖空白 A4 创建采购单 → 保存关闭重开 → 5 条切 91 条明细 → 同源预览/打印/下载指纹一致 → 缺必填字段定位修复 → 越权拦截 → 发布新版后历史归档哈希不变（含 Playwright E2E）。

### Phase 2: 巡检报告接入与跨模板零侵入复用
- Task 2.1: 引擎扩展 `group`（分组头/尾与嵌套作用域）、`image`（受控资源键）、`checkGroup` 控件及多级长文续排/边界回归测试
- Task 2.2: 在示例宿主接入「巡检报告」样板（虚构多层巡检项、长中文说明、复核签字超高与缺字负向用例），断言公共模块零业务专用分支
- Task 2.3: 补齐 `README.md` 启动/测试命令与验证边界声明（网页预览 / PDF 提取 / 实机打印待核验项）

### Checkpoint 2: 首版全量验收
- 双样板所有后端/前端/E2E 自动化测试通过，满足 [docs/host-integration.md](../docs/host-integration.md) 全部 5 项验收条件。

## Risks and Mitigations
| Risk | Impact | Mitigation |
| --- | --- | --- |
| Skia PDF 中文提取丢 `ToUnicode` 或降级 Type 3 | High | 禁用 `DrawShapedText`，按同字体 Run 保留 UTF-8 原文绘制，阶段 0 以 `PdfPig` + `PyMuPDF` 双提取器验证 |
| 单元格超长或签字格超高导致无限换页 | High | 强制分页单步前进不变量，新页放不下首段/整块立即返回 `BLOCK_OVERFLOW_PAGE` 阻断 |
| 前端旧请求晚到或参数已改仍打印旧 PDF | High | 单调 `requestSeq` 丢弃旧响应 + `PDF.js` 受控工具栏禁用 + 服务端 `artifactId` 与版次二次校验 |
| Linux 容器缺本机库或系统字体 | Med | 显式引入 `NativeAssets.Linux` 包并在阶段 0 核验 `linux-x64` 发布目录；引擎通过 `ReportFontRegistry` 注入受控字体 |
