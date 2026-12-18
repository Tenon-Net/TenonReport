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
* `PageSettings`：纸张宽/高（mm，默认 A4 `210 × 297`，静态校验受控范围 `20 ~ 2000 mm` 并核验扣除边距及页眉页脚后的最小有效内容区）、方向（Portrait / Landscape）、四周边距（mm，非负有限值）、默认受控字体键 `fontKey`、页眉/页脚配置（支持业务字段插值、`{page}` 与 `{totalPages}` 页码占位）。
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
  * `barcode`（受控矢量条码/二维码：支持 `code128` 与 `qrCode` 及 `L/M/Q/H` 容错级别，通过 `fieldKey` 单字符串字段或 `valueTemplate` 占位符模板二选一绑定，输出纯矢量矩形路径至 PDF；内置 ASCII/长度校验、静区控制与最小物理模块尺寸可读下限阻断 `BLOCK_OVERFLOW_PAGE`）

---

## 3. 五态数据语义、类型兼容矩阵与严格绑定策略

### 五态与纯空白必填语义
引擎在 `DataBinder` 阶段对传入 `JsonElement` 统一按 `effectiveRequired = templateRequired || (catalogDescriptor?.Required ?? false)` 执行必填判定（模板中的可选设置不能绕过 `DataCatalog` 声明的必填约束）：

| 数据状态 | 必填字段（`effectiveRequired = true`） | 非必填字段（`Compatible` 模式） | 非必填字段（`Strict` 模式） |
| --- | --- | --- | --- |
| **缺属性（Undefined）** | 报 `MISSING_REQUIRED_FIELD` (`Error`)，阻断出件 | 输出空文本 | 无 `Catalog` 时报 `UNDEFINED_FIELD` (`Error`) 阻断；有 `Catalog` 且已声明可选时输出空文本 |
| **显式 `null`** | 报 `MISSING_REQUIRED_FIELD` (`Error`)，阻断出件 | 输出空文本 | 若目录声明 `Nullable = false` 报 `FIELD_TYPE_MISMATCH` (`Error`)；否则输出空文本 |
| **空字符串 `""` 或纯空白（半角/全角空格、`\t`、`\r\n`）** | 报 `MISSING_REQUIRED_FIELD` (`Error`)，阻断出件 | 输出空文本 / 留白提示 | 输出空文本 / 留白提示 |
| **空集合 `[]`** | 明细表与分组渲染 `emptyText` 提示，多人签署格渲染 `blankHint`（不误报子字段缺失） | 同左 | 同左 |
| **数值 `0` / 布尔 `false`** | **合法有效值**（按 `decimals` 渲染 `0.00` 或输出 `否`），绝不判空 | 同左 | 同左 |

* **原始文本保留原则**：对非纯空白的有效字符串，引擎绝不无条件执行 `Trim()`，完整保留有意义的前导空格、段落缩进与多行换行。
* **十进制金额原则**：所有数值和金额在引擎内以 `decimal`（`InvariantCulture`）解析与格式化，仅接受 JSON `Number` 或无千分位歧义的纯十进制字符串（拒绝 `"1,23"` 等易失真的区域千分位输入），避免 IEEE-754 浮点误差与隐式转换。

### 运行时数据类型兼容矩阵（`FieldDataType`）
* **`String`**：仅接受 JSON `String`；传入 `Boolean`、`Number`、`Object`、`Array` 报 `FIELD_TYPE_MISMATCH`（禁止将 `true` 隐式渲染为“是”）。
* **`Number`**：接受 JSON `Number`（在 `decimal` 范围内）或标准不变区域十进制数字字符串（`^[+-]?(?:\d+(?:\.\d+)?|\.\d+)$`）；拒绝 `Boolean`、`Object`、`Array` 及含逗号/单位的非法字符串。
* **`Boolean`**：仅接受 JSON `true` / `false`（显示为“是”/“否”）；拒绝数字或任意字符串隐式转换。
* **`Date`**：与操作系统区域和服务器本地时区完全解耦（`InvariantCulture`），严格校验真实日历日期（拒绝 `2026-02-30`、平年 `2025-02-29` 及 `MM/dd/yyyy` 歧义格式）。支持 `yyyy-MM-dd`、`yyyy/MM/dd`、`yyyy-MM-dd HH:mm(:ss)` 及 ISO-8601（`yyyy-MM-ddTHH:mm(:ss)(Z|±HH:mm)`，按输入自身偏移量格式化，不转换至服务器本地时区）。
* **`Collection`**：仅接受 JSON `Array`，且每个集合元素必须为 JSON `Object`；作用域按词法栈严格隔离，禁止同名字段跨层级串读。

### 记录键与分组作用域

* 明细表的 `rowKeyField` 和分组的 `groupKeyField` 只取当前元素。即使没有展示该字段，仍按子目录校验必填、类型和可空性。未指定记录键时使用从 1 开始的行号或组号。
* 显式指定记录键后，`Strict` 要求每条记录提供有效值。无目录且缺少该属性时返回 `UNDEFINED_FIELD`，必填值缺失或只含空白时返回 `MISSING_REQUIRED_FIELD`。`Compatible` 允许未声明为必填的空键回退到序号。诊断用序号定位出错的元素。
* 无目录时，`Strict` 只在当前分组读取未限定的字段。`Compatible` 保留从内到外的查找。有目录时，按最近声明该字段的层级读取，缺值时遵循该层级的约束。
* 分组内的文本占位符可用 `{{@root.key}}` 读取根对象，或用 `{{@parent.key}}` 读取直接上级。显式引用只查指定层，支持点分路径。最外层分组的上级即根对象。

### 模板占位符与字面花括号转义
* **业务字段**：双花括号 `{{fieldKey}}`（分组内支持 `{{@groupNumber}}`），在 `DataBinder` 阶段一次性解析为字面文本，业务数据中携带的 `{page}`、`{{...}}` 绝不二次解析。
* **系统变量**：页眉页脚支持 `{page}` 与 `{totalPages}`；可拆行明细列续行前缀支持 `{rowKey}` 与 `{rowNumber}`。对 `{totalPage}` 等疑似系统变量拼写错误或跨区域误用，在 `Compatible` 模式下返回 `Warning` 及 `Suggestion` 修正建议，在 `Strict` 模式下返回 `Error` 阻断；JSON 示例（`{"id": 1}`）、数学集合（`{1, 2, 3}`、`{x | x > 0}`）与中文括注不误判。
* **字面转义**：使用 `\{` 与 `\}` 可在任意模板区域无警告输出字面 `{`、`}` 及占位符示例（如 `\{page\}`、`\{\{companyName\}\}`）。

* 已知系统变量少写结束括号（如 `{totalPages`）和字段多写结束括号（如 `{{rev}}}`）在兼容模式下给出修正建议，在严格模式下阻止出件。完整 JSON 对象（含嵌套对象）按示例原文输出，其中的变量形文字保留原样。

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
* 字段：`severity`（`Error` | `Warning`）、`code`（`INVALID_SCHEMA` | `MISSING_REQUIRED_FIELD` | `FIELD_TYPE_MISMATCH` | `MISSING_FONT_GLYPH` | `BLOCK_OVERFLOW_PAGE` | `RESOURCE_NOT_AUTHORIZED` | `FONT_NOT_REGISTERED` | `UNDEFINED_FIELD`）、`stage`（`Schema` | `Binding` | `Shaping` | `Pagination` | `Rendering`）、`blockId`、`columnId`、`fieldKey`、`recordKey`、`pageNumber`、`expression`（可选出错表达式）、`suggestion`（可选修正建议）、`message`。
* **阻断规则**：只要存在任意 `Error`，`RenderResult.Success` 必须为 `false` 且 `PdfBytes` 必须为 `null`，不回传敏感业务原值或内部堆栈。

### 宿主防旧提交与 `TenonViewer` 同源 PDF
* 前端每次渲染/预览请求携带单调递增 `requestSeq`，丢弃晚到的过期响应。
* 宿主后端产出不可变 `artifactId`，关联用途（`PreviewSample` / `FormalArchive`）、模板版本、单据快照版次、条件哈希与 PDF `SHA-256`；正式确认与历史下载在服务端二次鉴权并核验版次一致性。
* `@tenon-report/vue` 中的 `<TenonViewer />` 使用 **`pdfjs-dist`（PDF.js）** 渲染受控分页画布、缩放与诊断页跳转；当条件或模板草稿变化导致当前视图过期时，工具栏直接禁用正式导出与打印入口；下载与系统打印严格复用同一份已授权原始 PDF 字节流（不使用 Vue 页面 `window.print()`，也不重新生成或裁切 PDF）。
* **示例宿主鉴权边界**：示例宿主 `TenonReport.Sample.Host` 使用客户端传入的 `X-Demo-Role` 请求头模拟多角色切换（缺失默认按 `guest` 拒绝，`/api/orders` 列表按 `CanAccessOrder` 过滤受限单据元数据，文件领取每次请求重新核权）。该请求头**仅可用于虚构数据的本地演示**；真实宿主接入必须使用服务端校验的会话/令牌身份，绝不可信任客户端自报角色头。
