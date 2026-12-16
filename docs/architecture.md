# TenonReport 架构与核心契约设计

2026-12-16 · 阶段 0 定稿基线（已吸收独立交叉评审意见）

本文档定义 TenonReport 首版面向 `.NET 10 + Vue 3` 随宿主应用部署模式的分层架构、核心契约、排版不变量及安全隔离边界。产品验收目标见 [产品定义](product.md) 与 [宿主接入指南](host-integration.md)。

---

## 1. 工程分层与职责边界

公共模块与示例宿主在目录与依赖上严格物理隔离：公共层**严禁**包含任何具体业务（如采购单、巡检报告）的专有分支、硬编码品牌或本机绝对路径。

```text
TenonReport/
├── NuGet.Config                           # 仅指向官方 nuget.org，避免私有源依赖
├── global.json                            # 锁定 .NET 10 SDK 基线
├── TenonReport.sln                        # .NET 10 解决方案
├── package.json                           # npm workspaces 根配置
├── docs/                                  # 产品定义、宿主接入、架构与调研资料
├── tasks/                                 # 实施计划 (plan.md) 与检查清单 (todo.md)
├── src/
│   ├── dotnet/
│   │   ├── TenonReport.Contracts/         # net10.0 零第三方依赖公共契约层
│   │   └── TenonReport.Engine/            # net10.0 核心引擎（数据绑定 → 流式分页 → Skia PDF 写出）
│   └── web/
│       └── packages/
│           └── tenon-report-vue/          # @tenon-report/vue（Vue 3 + TS，零第三方 UI 库依赖，CSS 变量隔离）
├── samples/
│   ├── TenonReport.Sample.Host/           # net10.0 示例宿主后端（鉴权、草稿/发布版本、单据快照、不可变归档）
│   └── tenon-report-sample-web/           # Vue 3 + Vite 示例宿主前端（统一通过 from "@/api" 调用接口）
└── tests/
    ├── TenonReport.Engine.Tests/          # xUnit + PdfPig：序列化往返、中文提取、分页与预检回归
    └── e2e/                               # Playwright：端到端验收（阶段 1 补齐）
```

### 引擎内部解耦边界
* 对外冻结 `RenderRequest → RenderResult` 契约，**不公开**引擎内部的逐页布局模型（`LayoutDocument` / `LayoutPage`），确保后续可独立演进或替换底层 PDF 写出实现。
* 引擎内部拆分为三段流水线：`DataBinder（校验、绑定、格式化）` → `DocumentPaginator（测量、断行、流式分页）` → `SkiaPdfRenderer（Skia 矢量 PDF 写出）`。

---

## 2. 模板契约与稳定身份体系（`ReportTemplate`）

所有模板采用 JSON（`camelCase` + 多态判别器 `kind`）表达，明确区分：
* **格式版本 `schemaVersion`**（首版 `"1.0"`）：由公共引擎解析与兼容；遇未知区块类型阻断报错。
* **宿主版本字段**：`templateId`、草稿乐观并发版本 `revision`、发布版本 `publishedVersion` 由宿主持久化与并发控制，发布后不可覆盖，回滚产生新版本。

### 稳定身份规则
1. **区块稳定标识 `blockId`**：重排顺序或修改标题文字后，诊断定位与编辑器焦点仍通过 `blockId` 稳定绑定。
2. **表格列稳定标识 `columnId`**：脱离易变的 `columnIndex`，列顺序调整或增删列不影响既有绑定与报错定位。
3. **字段目录解耦（`DataCatalog`）**：每个 `FieldDescriptor` 以稳定 `fieldKey` 绑定模板，中文 `label` 仅用于展示；更改显示名不破坏模板绑定。明细集合声明 `datasetKey` 及稳定记录键 `rowKeyField`，系统行号 `@rowNumber` 固定从 `1` 开始连续递增。

### 首版区块清单
* `PageSettings`：纸张宽/高（mm，默认 A4 `210 × 297`）、方向（Portrait / Landscape）、四周边距（mm）、默认受控字体键 `fontKey`、页眉/页脚配置（支持 `{page}` 与 `{totalPages}` 页码占位）。
* 阶段 0 / 阶段 1 核心区块：
  * `title`（标题，支持字段插值、`keepWithNext` 防孤行）
  * `paragraph`（段落，支持字段插值、多行折行、`keepWithNext`）
  * `fieldGrid`（主表键值网格，绑定单值字段与精度格式）
  * `table`（重复明细表：列宽权重/毫米、对齐、格式精度、`@rowNumber`、`repeatHeaderOnPages`、`keepHeaderWithFirstRow`、空表提示 `emptyText`、`allowRowSplit` 及续页前缀模板 `（续 {rowKey}）`、表尾显式汇总单元格）
  * `signatureGrid`（签字复核区：列数、`keepTogether` 默认 `Required`、签字格集合含角色标题、姓名/日期字段与最小高度）
* 阶段 2 扩展区块（已实现）：
  * `image`（受控图片：仅通过宿主在 `RenderRequest.Resources` 中显式授权的资源键加载位图，未授权报 `RESOURCE_NOT_AUTHORIZED`，损坏位图报 `INVALID_SCHEMA`，宽/高越界报 `BLOCK_OVERFLOW_PAGE`）
  * `checkGroup`（矢量勾选组：支持单选字符串/布尔与多选字符串/数组，以双矩形矢量绘制复选框避免字形缺失，未声明选项值报 `FIELD_TYPE_MISMATCH`）
  * `group`（分组区块：绑定集合并建立嵌套词法作用域，支持分组头/尾、`@groupNumber`、防孤立分组头 `keepHeaderWithFirstChild`、续页重复分组头 `repeatHeaderOnPages` + `continuationSuffix` 与嵌套明细表跨页续排）

---

## 3. 五态数据语义与十进制金额约定

引擎在 `DataBinder` 阶段对传入 `JsonElement` 严格区分 5 种状态：

| 数据状态 | 必填字段行为 | 非必填字段行为 |
| --- | --- | --- |
| **缺属性（Undefined）** | 报 `MISSING_REQUIRED_FIELD` (`Error`)，阻断出件 | 输出空文本 |
| **显式 `null`** | 报 `MISSING_REQUIRED_FIELD` (`Error`)，阻断出件 | 输出空文本 |
| **空字符串 `""`** | 报 `MISSING_REQUIRED_FIELD` (`Error`)，阻断出件 | 输出空文本 |
| **空集合 `[]`** | 表格按约定渲染表头 + `emptyText` 提示行（不静默消失） | 同左 |
| **数值 `0`** | **合法有效值**，按 `decimals` 格式渲染（如 `0.00`），绝不判空 | 同左 |

* **十进制金额原则**：所有数值和金额在引擎内以 `decimal` 解析与格式化（支持 `decimals`、千分位 `useGrouping`、前缀/单位 `prefix` / `unit`），避免 IEEE-754 浮点误差。正式业务金额、舍入与合计结论均由宿主计算好传入，引擎仅负责展示精度控制，首版不提供通用表达式脚本引擎。

---

## 4. 文字塑形、缺字拦截与 PDF 保真策略

1. **受控字体注册（`ReportFontRegistry`）**：
   * 引擎不直接扫描或硬编码本机绝对路径；宿主注入静态 `.ttf` 字体字节流并声明逻辑 `fontKey` 与回退链（`fallbackFonts`），引擎记录字体的 SHA-256 哈希。
2. **塑形后缺字检查（`TextShaper`）**：
   * 显式拆分 `\r\n` / `\n` 段落，过滤 `\t` 与 Unicode 默认可忽略控制符（避免误报）。
   * 按回退链将文本切分为连续同字体 Run，由 `HarfBuzzSharp` 执行真实塑形（`Font.Shape`）。若回退链穷尽后可见字符簇仍返回 `GlyphId == 0`（`.notdef`），生成 `MISSING_FONT_GLYPH` (`Error`)，指明 `blockId`、`columnId`、`fieldKey` 与缺字片段并阻断正式 PDF 输出。
3. **可检索矢量 PDF 写出（`SkiaPdfRenderer` + `HarfBuzzFontSubsetter`）**：
   * **禁止使用**会丢弃原文与 cluster 的 `SkiaSharp.HarfBuzz` `DrawShapedText` 扩展。
   * **动态字体子集化（阶段 0 实测加固）**：`SkiaSharp 4.159.0` 预编译二进制默认未开启 PDF 字体子集化，直接绘制会导致 9.75 MB 静态中文字体整库压缩嵌入（~5.15 MB/份）。引擎在 `SkiaPdfRenderer` 写出前，通过 `HarfBuzzFontSubsetter` 调用 `libHarfBuzzSharp`（Windows 与 Linux 全平台均已导出）的原生 `hb_subset` C API，按本次文档实际使用的 Unicode 码点集动态裁剪出文档级子集 `SKTypeface` 再交付 Skia PDF 后端，实测 5 条 / 91 条采购单 PDF 体积分别降至 **16.4 KB / 24.2 KB**。
   * **杜绝 `Type3` 降级**：禁用会触发 Skia PDF 将伪粗体降级为 `Type3` 轮廓字体的 `SKFont.Embolden = true`；所有页面文本统一按同字体 Run 保留完整原始 UTF-8 字符串调用 `SKCanvas.DrawText` 写出标准 `Type0 (Identity-H)` + `/ToUnicode` 子集字体（`Type3` 数量为 0）。
   * 阶段 0 已通过 `PdfPig`（.NET）与 `PyMuPDF`（Python）双独立提取器验证中文、标点、币种、1..91 行号与 60 行跨页续标顺序提取及字体子集体积增长。

---

## 5. 流式分页与单步前进不变量

* **有效内容区**：`effectiveHeight = pageHeight - marginTop - marginBottom - headerHeight - footerHeight`（统一以 `1 mm = 72 / 25.4 pt` 换算）。
* **单步前进不变量（Termination Invariant）**：
  * 每次分页推进**必须至少消费 1 行明细或 1 个有效文本片段**。
  * 若当前页剩余高度不足，则换至新页；若新页在扣除重复表头（以及续排单元格顶部 `（续 {rowKey}）` 标识高度）后仍无法容纳 1 条不可拆行、1 行正文片段或单个 `keepTogether = Required` 的签字区，**立即终止分页并返回 `BLOCK_OVERFLOW_PAGE` (`Error`)**，杜绝无限换页与空白页死循环。
* **防孤表头与防孤标题**：
  * `keepWithNext = true` 的标题或段落会自后向前递归测量后继区块的实际起排所需高度；当前页剩余空间不足时移至下一页（段落可将末行带到下一页），若即使在空白页上标题与后继首段（或段落末行与后继首段）之和仍超出单页有效内容区，直接报 `BLOCK_OVERFLOW_PAGE` 阻断，不静默丢弃 `keepWithNext`。
  * `repeatHeaderOnPages = true` 的明细表仅在续页仍有未排明细行或续段时重复输出表头，绝不输出仅有孤立表头的页面；表尾汇总行若换页后仍超出单页有效内容区，同样报 `BLOCK_OVERFLOW_PAGE` 阻断而不静默截断。

---

## 6. 结构化诊断、不可变制品与前端查看器约定

### 结构化诊断（`RenderDiagnostic`）
* 字段：`severity`（`Error` | `Warning`）、`code`（`INVALID_SCHEMA` | `MISSING_REQUIRED_FIELD` | `FIELD_TYPE_MISMATCH` | `MISSING_FONT_GLYPH` | `BLOCK_OVERFLOW_PAGE` | `RESOURCE_NOT_AUTHORIZED` | `FONT_NOT_REGISTERED`）、`stage`（`Schema` | `Binding` | `Shaping` | `Pagination` | `Rendering`）、`blockId`、`columnId`、`fieldKey`、`recordKey`、`pageNumber`、`message`。
* **阻断规则**：只要存在任意 `Error`，`RenderResult.Success` 必须为 `false` 且 `PdfBytes` 必须为 `null`，不回传敏感业务原值或内部堆栈。

### 宿主防旧提交与 `TenonViewer` 同源 PDF
* 前端每次渲染/预览请求携带单调递增 `requestSeq`，丢弃晚到的过期响应。
* 宿主后端产出不可变 `artifactId`，关联用途（`PreviewSample` / `FormalArchive`）、模板版本、单据快照版次、条件哈希与 PDF `SHA-256`；正式确认与历史下载在服务端二次鉴权并核验版次一致性。
* `@tenon-report/vue` 中的 `<TenonViewer />` 使用 **`pdfjs-dist`（PDF.js）** 渲染受控分页画布、缩放与诊断页跳转；当条件或模板草稿变化导致当前视图过期时，工具栏直接禁用正式导出与打印入口；下载与系统打印严格复用同一份已授权原始 PDF 字节流（不使用 Vue 页面 `window.print()`，也不重新生成或裁切 PDF）。
* **示例宿主鉴权边界**：示例宿主 `TenonReport.Sample.Host` 使用客户端传入的 `X-Demo-Role` 请求头模拟多角色切换（缺失默认按 `guest` 拒绝，`/api/orders` 列表按 `CanAccessOrder` 过滤受限单据元数据，文件领取每次请求重新核权）。该请求头**仅可用于虚构数据的本地演示**；真实宿主接入必须使用服务端校验的会话/令牌身份，绝不可信任客户端自报角色头。
