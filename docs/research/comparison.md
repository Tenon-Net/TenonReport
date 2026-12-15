# Web 报表设计与 PDF 排版调研

2026-12-14 · 公开项目比较与探索性实验

**能否只更换模板和已授权数据，就让另一种单据复用同一套排版、质量检查和打印流程？** 调研选取了 11 个项目，比较模板、布局、预览和输出检查。以下实验来自产品立项前的独立排版试验，不代表 TenonReport 已实现或通过验收。

首版以[产品定义](../product.md)为准。有关设计器操作、数据绑定和查看器的实测另见 [Stimulsoft 专项研究](stimulsoft/README.md)。

## 1. 长表格为什么会留下大块空白

用虚构中文数据生成 A4 文档，逐页提取 PDF 文本并比对行号。下图由同一份样例在两种分页规则下的实际页面缩小拼成。

![第 3 条说明有 60 行，尽量整行换页生成 3 页，允许该行续排生成 2 页](reporting-pagination.png)

两版都有 6 条明细和 6 个签字栏。A 沿用表格行的 `break-inside: avoid`。B 把第 3 条明细的 `break-inside` 和 `page-break-inside` 改成 `auto`。两组数据、列宽和页边距相同，但 B 的页顶还显示时间和标题。下表记录观测值，不能把全部页数差异归因于单个 CSS 属性。复测应固定页眉、页脚与字体。

| 第 3 条内的说明行数 | A 总页数 | B 总页数 | A 各页说明行数 | B 各页说明行数 |
| ---: | ---: | ---: | --- | --- |
| 45 | 2 | 2 | 45、0 | 45、0 |
| 60 | 3 | 2 | 0、58、2 | 47、13 |
| 75 | 3 | 2 | 0、58、17 | 47、28 |
| 85 | 3 | 3 | 0、58、27 | 47、38、0 |
| 120 | 4 | 3 | 0、58、58、4 | 47、58、15 |
| 150 | 4 | 4 | 0、58、58、34 | 47、58、45、0 |

六组对照均提取到预期数量、无重复且顺序正确的说明行标记。60 行样张还逐项核对了完整编号序列、页码、逐页表头、末页 6 个签字栏编号和 6 处日期。**允许续排有时节省一页，有时只改变签字区所在位置。** 续页只有说明文字时，纸质读者可能不知道它属于哪条记录。应结合记录编号和“续”标记评估可读性，不能把页数最少当作唯一目标。

另外两组只使用原始样式。

| 场景 | 观察结果 | 对设计的影响 |
| --- | --- | --- |
| 75 条普通明细 | 共 3 页，依次为 30、35、10 条，75 个编号各出现一次，3 页都有表头 | 保留逐页比较与行号检查 |
| 12 条普通明细，第 2 个签字格含 90 行虚构人员文字 | 第 2 页出现前两个角色标题及 51 行，第 3 页出现余下 39 行和全部 6 处日期 | 一条“尽量不分页”的样式无法保证角色、姓名和日期同页。需要预检和明确的超高处理方式 |

**复核条件。** 试验采用 HTML/CSS 和 Edge 159.0.4402.55，使用 PyMuPDF 1.27.2.3 读取输出。A4 纵向，页边距上、右、下、左为 14、14、20、14 mm，表格列宽 16%、22%、62%。行号形如 `R0001Z`，第 3 条说明用 `X0001Z 测试跨页连续文字。` 逐行编号并显式换行，末尾用两列排 6 个模拟签字格。

这些结果只说明特定环境下的分页现象。90 行是压力样例。更换字体、纸张、页边距或浏览器版本后，应按实际内容复核。下文的项目对比来自官方文档、源码及测试用例阅读，未在相同环境下运行这 11 个项目做性能评测。

## 2. 11 个公开项目分别解决了什么

### 2.1 模板、数据和最终文件

| 项目与原始证据 | 项目怎样处理 | 本方案的取舍 |
| --- | --- | --- |
| FastReport Open Source [生成示例](https://github.com/FastReports/FastReport/blob/108b42876f1dc9ccd89ebc9302474644f41ab289/Demos/OpenSource/Console%20apps/PdfExport/Program.cs#L17-L29) · [导出取页](https://github.com/FastReports/FastReport/blob/108b42876f1dc9ccd89ebc9302474644f41ab289/FastReport.Base/Export/ExportBase.cs#L367-L373) | 加载模板、注册数据、准备页面，导出器读取已排好的页 | 借鉴一次排版、多处使用。当只需输出 PDF 时，可以直接保存该次输出供查看、打印、下载 |
| JasperReports [JasperPrint](https://github.com/Jaspersoft/jasperreports/blob/0c7f82313cfcdb6ec5418a932cf18f1b7171bfa3/core/src/main/java/net/sf/jasperreports/engine/JasperPrint.java#L56-L65) · [分段规则](https://github.com/Jaspersoft/jasperreports/blob/0c7f82313cfcdb6ec5418a932cf18f1b7171bfa3/core/src/main/java/net/sf/jasperreports/engine/type/SplitTypeEnum.java#L30-L50) | 分页后的文档可以查看、打印和导出。Prevent 在首次换页时保护整块，后续允许拆分，避免无限换页 | 区分“尽量同页”和“必须同页”。只在将来有多个输出端需要精确共享页面时考虑自建逐页对象 |
| jsreport [核心说明](https://github.com/jsreport/jsreport/blob/151b108d89328ceff51b5f388535becd84c7191d/packages/jsreport-core/README.md#L13-L16) · [渲染接口](https://jsreport.net/learn/api) | 模板引擎填充内容，输出步骤处理 HTML 转 PDF 等任务，设计环境和业务调用可共用渲染接口 | 将数据绑定与输出隔开。前端预览和后台出件使用同一条服务端路径，用同一份样本验证一致性 |

### 2.2 设计器的几条路线

| 项目与原始证据 | 项目怎样处理 | 本方案的取舍 |
| --- | --- | --- |
| pdfme [动态布局限制](https://github.com/pdfme/pdfme/blob/d72cbeea92ce31ad6bdf61bdddb7b376139dfa0d/website/docs/supported-features.md#L15-L21) · [表格插件](https://github.com/pdfme/pdfme/blob/d72cbeea92ce31ad6bdf61bdddb7b376139dfa0d/website/docs/tables.md#L9-L30) | 设计器和生成器可以注册同种控件。该项目的自定义 PDF 底图固定原有页，空白页面定义才支持动态续页 | 把长文档和固定底图套打分开。当前先支持章节向下续排，标签或套打另选样本验证 |
| ReportBro [设计器预览](https://github.com/jobsta/reportbro-designer/blob/7db3a6b5e0dfaadf4459d32bc6d58d8a5aa3fb10/src/ReportBro.js#L1495-L1541) · [表格处理](https://github.com/jobsta/reportbro-lib/blob/8d11d870f337715289b71e27506dca7fbc57b502/reportbro/elements.py#L1529-L1580) | 浏览器提交模板和测试数据，服务端生成 PDF。要求同页的表格内容如果整页都放不下，能定位到控件和字段 | 让实施人员清楚哪一块超高。样张只用脱敏数据，预览地址固定在自有系统，正式入口独立授权 |
| vue-plugin-hiprint [设计器示例](https://github.com/CcSimple/vue-plugin-hiprint/blob/66195d3721ebbf8c2a4dea381d4d5f12d3384f98/src/demo/design/index.vue#L525-L577) · [表格测量](https://github.com/CcSimple/vue-plugin-hiprint/blob/66195d3721ebbf8c2a4dea381d4d5f12d3384f98/src/hiprint/hiprint.bundle.js#L5738-L5758) · [浏览器 toPdf](https://github.com/CcSimple/vue-plugin-hiprint/blob/66195d3721ebbf8c2a4dea381d4d5f12d3384f98/src/hiprint/hiprint.bundle.js#L10912-L10945) | 控件拖放和字段绑定直观，排表时预留表脚。此处浏览器导出路径将画布转为 JPEG 再分页写入 PDF | 借用字段拖入、列宽调整和即时反馈。正式文档保留可搜索的中文文字，避免整页截图 |
| UReport2 [单元格示例](https://github.com/youseries/ureport/blob/07f9c32593274c1f23e403ffddcb86ffb9964799/ureport2-core/src/test/resources/com/bstek/ureport/test/test.xml#L4-L23) · [分页选择](https://github.com/youseries/ureport/blob/07f9c32593274c1f23e403ffddcb86ffb9964799/ureport2-core/src/main/java/com/bstek/ureport/build/paging/PagingBuilder.java#L33-L46) | 以格子表达分组、合并和向下扩展，可按纸高或固定行数分页 | 明细表适合网格编辑，长段落和签字区保留独立区块。现阶段不需要整张工作表的公式计算 |

### 2.3 出错时如何发现和解释

| 项目与原始证据 | 项目怎样处理 | 本方案的取舍 |
| --- | --- | --- |
| Foliq [编排测试](https://github.com/ROYIANS/foliq-print-template-designer/blob/3d563b2d023a44a0ed551ebe00b5d5e0d2fb12c9/packages/export/src/__tests__/compiler.test.ts#L106-L176) · [输出预检](https://github.com/ROYIANS/foliq-print-template-designer/blob/3d563b2d023a44a0ed551ebe00b5d5e0d2fb12c9/packages/export/src/preflight.ts#L15-L55) · [已知范围](https://github.com/ROYIANS/foliq-print-template-designer/blob/3d563b2d023a44a0ed551ebe00b5d5e0d2fb12c9/README.md#L184-L188) | 将设计稿和自动生成的页面分开。检查文字溢出、页面异常，区分警告和错误。长文和复杂表格能力仍在建设中 | 不把自动续页写回模板，发布样稿时呈现问题清单。不能据此认定该项目能直接承载完整长文档 |
| Open Reports [拆行测试](https://github.com/varaprasadreddy9676/open-reports/blob/aae40c723b270ee30ff43a3f877a9f2bafdea10d/packages/layout/tests/table-row-split.test.ts#L36-L57) · [逐行覆盖测试](https://github.com/varaprasadreddy9676/open-reports/blob/aae40c723b270ee30ff43a3f877a9f2bafdea10d/apps/designer/tests/unit/pdf-row-coverage.test.ts#L11-L31) · [分页原因](https://github.com/varaprasadreddy9676/open-reports/blob/aae40c723b270ee30ff43a3f877a9f2bafdea10d/apps/designer/src/components/PageBreakDetails.tsx#L24-L36) | 对可拆和不可拆的高行分别断言。给测试数据逐行加标记，核对 PDF 缺行，界面展示换页原因 | 采用唯一编号的回归数据。模板作者应能看到哪个区块触发续排或无法放下。合并、过滤后的明细另设用例 |
| QuestPDF [表格测量](https://github.com/QuestPDF/QuestPDF/blob/3a7fb34d3a032ff848c019370a1cef0397ff1f29/src/dotnet/library/QuestPDF/Elements/Table/Table.cs#L151-L186) · [跨行单元格回归](https://github.com/QuestPDF/QuestPDF/blob/3a7fb34d3a032ff848c019370a1cef0397ff1f29/src/dotnet/library/QuestPDF.LayoutTests/TableTests.cs#L103-L167) · [空白页回归](https://github.com/QuestPDF/QuestPDF/blob/3a7fb34d3a032ff848c019370a1cef0397ff1f29/src/dotnet/library/QuestPDF.LayoutTests/TableTests.cs#L293-L325) | 测量后区分能全部放下、只能放下一部分和需要换页。用具体测试防止漏行和无限空白页 | 保留每个失败样本。设置页数、时间和输出体积上限，失败不得把文件标成可用 |
| WeasyPrint [表头与表尾取舍](https://github.com/Kozea/WeasyPrint/blob/327ec9567dda6258a8aa4bf84b543d2cbb602a41/weasyprint/layout/table.py#L431-L449) · [逐页断言](https://github.com/Kozea/WeasyPrint/blob/327ec9567dda6258a8aa4bf84b543d2cbb602a41/tests/layout/test_table.py#L2348-L2401) | 表头、表尾和数据行无法共存时有舍弃规则。测试逐页列出预期内容 | 不能只检查模板是否写了重复表头。实际 PDF 每个明细续页都要核对表头和正文，区分仅含签字的页面 |

### 2.4 源码可读与产品使用许可

本次只借鉴设计，没有引入上述代码。以下是直接集成前的核对点，不构成法律结论。

- [FastReport 的许可说明](https://github.com/FastReports/FastReport/blob/108b42876f1dc9ccd89ebc9302474644f41ab289/README.md#L134-L138) 将社区设计器排除在核心 MIT 许可之外。[hiprint 的上游声明](https://github.com/CcSimple/vue-plugin-hiprint/blob/66195d3721ebbf8c2a4dea381d4d5f12d3384f98/README.md#L635-L649) 也需要单独核实。
- ReportBro 的[设计器](https://github.com/jobsta/reportbro-designer/blob/7db3a6b5e0dfaadf4459d32bc6d58d8a5aa3fb10/README.md#L88-L99)与[引擎](https://github.com/jobsta/reportbro-lib/blob/8d11d870f337715289b71e27506dca7fbc57b502/README.rst#L50-L60)均列出 AGPLv3 与商业许可。[jsreport 完整产品](https://github.com/jsreport/jsreport/blob/151b108d89328ceff51b5f388535becd84c7191d/README.md#L78-L87) 对商业项目免费使用设有最多 5 个存储模板的条件，独立包应逐项确认。
- QuestPDF 这份[社区许可](https://github.com/QuestPDF/QuestPDF/blob/3a7fb34d3a032ff848c019370a1cef0397ff1f29/LICENSE.md#L239-L243)及[商业许可](https://github.com/QuestPDF/QuestPDF/blob/3a7fb34d3a032ff848c019370a1cef0397ff1f29/LICENSE.md#L389-L393)均对以通用 PDF 生成为主要目的且与其竞争的开发者产品设有限制。业务系统自用、公司内部共享库、可对外分发的报表 SDK 需要分别评估。

## 3. 对 TenonReport 的设计建议

### 3.1 区分三种输出需求

1. **动态单据**以中文长文、变长明细和页尾复核区为重点，先验证流式分页。
2. **数据分析**侧重授权筛选和数据导出。需要纸质版时，从同一份已授权的结果生成打印模型，避免在模板里重复计算业务结果。
3. **底图套打**需要验证毫米位置、缩放和打印机误差，单独准备标签或票据样本。

### 3.2 两种入口共用一条生成路径

| 入口 | 使用的模板与数据 | 输出用途 |
| --- | --- | --- |
| 设计器 | 编辑中的模板和虚构数据 | 带有明确样张标记的试排结果 |
| 业务应用 | 已发布的模板版本与授权数据快照 | 按业务用途生成正式文件 |

两条路径共用字段校验、布局、渲染和输出检查。查看、打印和下载同一次生成的文件。修改模板或输入后，先重新生成，防止新参数和旧结果混用。读取文件时再次核对权限。

| 归属 | 负责的内容 | 判断拆分是否合理 |
| --- | --- | --- |
| 业务模块 | 权限、数据筛选、业务计算、归档与重试 | 切换业务系统无需在公共模块增加客户名称、业务编号或特定角色 |
| 模板与打印配置 | 区块顺序、字段绑定、中文标签、单位、列宽、品牌、预留签字位置、分页意图 | 调列宽、页脚或品牌时无需修改业务取数代码。受控文案调整必须审阅并产生新版本 |
| 通用文档模块 | 校验输入、生成排版、管理渲染资源、输出 PDF 和可定位的问题清单 | 输入只需模板版本、打印数据和受控资源。输出成功时给文件，失败时给区块、字段和原因，不直连业务库 |

首轮可以对比 HTML/CSS 浏览器排版和原生文档排版。优先比较中文文本提取、超高内容、签字区完整性与部署成本，再确定采用哪种技术。

### 3.3 模板和设计器的最小范围

**以章节顺序为主，局部表格用网格编辑。** 左侧展示可用字段与章节，中间展示当前区块，右侧编辑列宽、对齐、换行和分页，预览区打开实际 PDF。字段树由业务模块提供，包含稳定字段名、中文说明、类型、是否可空和脱敏样例。

- 第一版应能从空白页面创建模板，支持标题、段落、字段、图片、勾选组、明细表和签字区。页眉、页脚、水印可作为文档配置。
- 模板可以采用带版本的 JSON。模板格式版本、发布版本和业务单据版本分别记录。只接受已声明的数据字段和受控资源。
- 初次使用可以验证“修改列宽、替换 Logo、调整页脚、预览、保存并重新打开”。业务系统可以锁定必备章节与签字来源。
- 预览时指出具体问题，如“明细第 3 行需要续排”或“复核区第 2 个签字格超过一页”。仅在能可靠定位时显示精确页码。

### 3.4 分页和失败处理

| 内容 | 默认意图 | 超出一页时的候选处理 |
| --- | --- | --- |
| 章节标题和首段 | 标题至少带一段正文或首行 | 当前剩余空间不足就一起移页，后续长文自然续排 |
| 普通明细 | 优先整行，续页重复列头 | 超长说明允许拆分，续页标识所属行，核验续排前后数据顺序 |
| 签字格 | 角色、姓名、日期共同显示 | 先整体换页。仍放不下时定位到具体签字格，给出明确错误。若现场允许签字续页，另行确认规则和样稿 |
| 受控文案及附件说明 | 不静默裁切、缩小至不可读或漏掉 | 有异常时阻止该次正式出件，保留可重试的技术状态，不改变审批结论 |

采用浏览器排版时，可用 CSS 处理正常续排。对于必须同页的区块，应验证字体加载后的实际高度与最终落页。必要时做局部测量与显式分页，避免按固定行数推算高度。

### 3.5 文件与数据隔离

- 记录模板版本、打印配置、渲染环境和文件指纹。区分输入数据是否相同与生成文件字节是否相同。
- 生成失败时保留可重试的状态。历史下载读取已归档的文件。
- 不向外部预览服务发送业务资料。限制资源、并发、页数和时长，日志只保留定位信息。

## 4. 选择实现路线

| 方案 | 最适合的情况 | 当前判断 |
| --- | --- | --- |
| 先做单个可嵌入模块 | 接入需求还在明确 | 用两种样板验证模块职责和跨项目复用 |
| 独立组件，随应用部署 | 第二个系统能复用同一套文档和渲染能力 | **优先验证的目标**。用同一套测试决定是否分包，按应用控制升级，暂不增加跨服务权限和可用性问题 |
| 接入已有开源设计器和对应引擎 | 可视化编辑是明确交付项，现有产品能满足关键样表且许可适用 | 可选 ReportBro 做流式表单对照、pdfme 做套打对照。先用虚构数据本地试样，验证运行依赖、许可及内网隔离 |
| 独立报表服务与通用设计平台 | 多系统要求共享模板、集中发布、跨语言调用，或渲染资源必须独立扩容 | 需要增加服务鉴权、数据隔离、队列、运维和兼容成本，尚无充分证据立项 |

### 第一轮优先验证两张样板

- **虚构采购订单**。验证主表与明细、金额精度、多页合计、品牌及列宽。换数据后不用改模板。
- **长篇巡检报告**。验证多级明细、合规段落和复核区。覆盖空表、无换行长段落、标题贴页底，以及签字区刚好放下和多出一行等边界。

记录每份样板需要修改的代码、实施人员能否独立调整、每页明细范围、中文提取结果、渲染耗时及峰值内存。在目标环境核对物理打印比例、历史文件、权限变更和失败恢复。具体操作见[首版验收建议](../product.md)。
