# TenonReport 任务清单

对应实施计划：[tasks/plan.md](plan.md)

## Phase 0: 规划落盘、工程脚手架与 Skia 排雷门槛验证

- [x] **Task 0.1**: 更新 `README.md` 与 `.gitignore`，落盘 `docs/architecture.md`、`tasks/plan.md` 与 `tasks/todo.md`
  - 验收：`README.md` 链入 `docs/host-integration.md` 与 `docs/architecture.md`，架构与任务文档完整落盘
- [x] **Task 0.2**: 搭建 `.NET 10` 解决方案与前端 npm workspaces 基线
  - 验收：`NuGet.Config`、`global.json`、`TenonReport.sln`（4 项目）及根 `package.json`、`@tenon-report/vue`、`tenon-report-sample-web` 均就位
- [x] **Task 0.3**: 实现 `TenonReport.Contracts` 与 `TenonReport.Engine` 核心三阶段排版管线
  - 验收：支持受控字体注册、HarfBuzz 塑形后缺字检查、HarfBuzz 原生 `hb_subset` 动态字体子集化、五态数据绑定与十进制精度、单步前进分页不变量及 Skia UTF-8 PDF 写出
- [x] **Task 0.4**: 编写并跑通阶段 0 五项排雷测试、PyMuPDF 双提取器核验、Linux 发布原生资产检查与前端构建测试
  - 验收：`dotnet test TenonReport.sln`（6/6）、`PyMuPDF` 提取检查、`dotnet publish -r linux-x64`、`npm run typecheck / test / build` 全部通过

### Checkpoint 0: 阶段 0 排雷门槛
- [x] `PdfPig` + `PyMuPDF` 双独立提取器确认中文、标点、币种、1..91 行号与 60 行跨页续标完整保真
- [x] 5 条（16.4 KB）与 91 条（24.2 KB）PDF 均验证为 `Type0 (Identity-H)` 子集 TrueType 字体嵌入（无整库重复嵌入，Type3 数量为 0）
- [x] 纯西文字体中文缺字精准报 `MISSING_FONT_GLYPH` 阻断；320mm 必不拆签字格秒级报 `BLOCK_OVERFLOW_PAGE` 阻断
- [x] `linux-x64` 发布目录包含 `libSkiaSharp.so` 与 `libHarfBuzzSharp.so`

---

## Phase 1: 采购单端到端闭环

- [x] **Task 1.1**: 完善 `TenonReport.Engine` 采购单细节（表尾汇总、空表与数值 0、缺必填列精确定位）
- [x] **Task 1.2**: 在 `TenonReport.Sample.Host` 实现模板草稿/发布版本库、revision 并发检查、虚构采购单 5/91 条数据、不可变 `artifactId` 归档与鉴权拦截
- [x] **Task 1.3**: 在 `@tenon-report/vue` 实现 `<TenonViewer />`（`pdfjs-dist` 预览、缩放跳页、过期拦截、同源原 PDF 打印与下载）
- [x] **Task 1.4**: 在 `@tenon-report/vue` 实现 `<TenonDesigner />`（三栏联动、撤销/重做、5/91 条试排、错误定位）并接入 `tenon-report-sample-web`（统一 `from "@/api"`）

### Checkpoint 1: 采购单验收
- [x] 空白 A4 创建采购单 → 保存关闭重开 → 5/91 条切换 → 预览与下载实测 SHA-256 指纹一致（打印按钮状态经 E2E 验证、打印入口共用同源 `pdfBytes` 经源码核对，浏览器打印对话框与实机打印未自动化覆盖） → 缺字段定位修复 → 越权与受限元数据过滤 → 历史归档不变（Playwright + Edge 4/4 通过）
- [x] Codex 独立复核给出 `VERDICT: PASS`（第五轮终审通过，报告 `TenonReport-phase1-reaudit-r5.md`）

---

## Phase 2: 巡检报告接入与零侵入复用

- [x] **Task 2.1**: 引擎扩展 `group`、`image`、`checkGroup` 及多级长文续排与边界回归测试
- [x] **Task 2.2**: 示例宿主接入巡检报告样板（多层巡检项、长中文说明、签字超高/缺字/未授权图片负向用例），核验公共代码零业务分支
- [x] **Task 2.3**: 补齐 `README.md` 启动/测试命令及网页预览/PDF 提取/实机打印验证边界说明

### Checkpoint 2: 首版全量验收
- [x] 双样板全量后端、前端与 E2E 测试通过，核对 `docs/host-integration.md` 单仓内可验证验收条件（浏览器打印对话框、实机物理打印、Linux 实机运行及第二个真实宿主工程独立升级记为未覆盖边界）
- [x] Codex 阶段 2 独立复核给出 `VERDICT: PASS`（第四轮终审通过，报告 `TenonReport-phase2-reaudit-r4.md`）
