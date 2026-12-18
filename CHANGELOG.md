# Changelog

本项目遵循 [Semantic Versioning](https://semver.org/)，变更记录格式参考 [Keep a Changelog](https://keepachangelog.com/en/1.1.0/)。

当前项目处于**外部项目本地引用验证阶段**，尚未向 nuget.org / npmjs.org 正式发包。待多业务宿主实际集成验证通过后，再开启正式版本号与自动发布流程。

## Unreleased

### Added

- `.NET 10` 契约与引擎（`TenonReport.Contracts`、`TenonReport.Engine`）：支持受控静态字体注册、HarfBuzz 缺字拦截与动态子集嵌入、流式分页与 9 类通用区块（`title`、`paragraph`、`fieldGrid`、`table`、`signatureGrid`、`image`、`checkGroup`、`group`、`barcode`）。
- 受控原生矢量条码与二维码区块（`BarcodeBlock`：`code128` / `qrCode`）：支持单字符串字段（`fieldKey`）或占位符模板（`valueTemplate`）绑定、静区与 QR 容错级别（`L/M/Q/H`）配置、人眼可读编码原文与图注输出、Code 128 非 ASCII 字符阻断（附 `qrCode` 切换建议）及最小物理模块可读尺寸阻断，以 100% 纯矢量矩形写出 PDF。
- 页面尺寸与页边距静态 Schema 校验（`PageSettings`）：拦截越界页面宽高（`20 ~ 2000 mm`）、非法边距及扣除边距与页眉页脚后有效内容区不足的模板配置；`<TenonDesigner />` 新增通用纸张规格预设（A4/A5/B5/卡片）与自定义宽高编辑。
- 页眉页脚三栏动态业务字段与系统页码变量混排（`{{fieldKey}}`、`{page}`、`{totalPages}`）、多行换行、中文自动折行与左/中/右三区防重叠及高度边界检查。
- 可选逐页文字水印（`PageWatermarkOptions`），开启或关闭水印保持正文分页与总页数一致。
- 左右组合签署区（`SignatureLayoutMode.SplitColumns`）与多人签署集合绑定（`EntriesFieldKey`、姓名/部门/日期按人成对展示及空节点留白提示）。
- 宿主受控绑定校验策略（`RenderRequest.Binding`：`BindingMode.Compatible` / `BindingMode.Strict`）、新增诊断码 `UNDEFINED_FIELD`，以及诊断元数据 `Expression` / `Suggestion` 修复建议。
- 模板字面花括号转义（`\{` / `\}`）及分组内显式上级/根级作用域引用（`{{@root.key}}`、`{{@parent.key}}`）。
- Vue 3 组件包（`@tenon-report/vue`）：提供可视化设计器 `<TenonDesigner />` 与预览查看器 `<TenonViewer />`，支持字段别名展示、撤销/重做、诊断错误定位与同源 PDF 打印下载。
- 示例应用（`samples/TenonReport.Sample.Host` + `samples/tenon-report-sample-web`）：完整跑通标准采购订单与设施安全巡检报告两套业务样板及跨目录隔离。
- 开源工程与本地打包基线：`Apache-2.0` 协议、协作与 Issue/PR 模板、NuGet 本地打包配置（含 SourceLink 与 `.snupkg` 符号包）、GitHub Actions 质量门禁 CI。

### Changed

- `<TenonDesigner />` 补充页眉页脚三栏编辑器、光标处根级字段与页码变量插入、组合/多人签署配置、校验策略状态展示与错误表达式自动选中定位；`<TenonViewer />` 支持展示 `Warning` 修正建议。
- 示例宿主在正式单据出件与归档渲染路径默认固定启用 `BindingMode.Strict`，并在生成请求发起与失败时立即清空历史预览 PDF，避免误用旧结果。

### Fixed

- 统一按 `string.IsNullOrWhiteSpace` 拦截必填文本字段的空串及各类空白字符（半角/全角空格、制表符、换行符），同时保留有意义的前导缩进、换行、数值 `0` 与布尔 `false`。
- 严格执行 `FieldDataType` 运行时类型兼容矩阵（拦截布尔隐式转文字、千分位/区域数字格式误解析、`2026-02-30` 等非法日历日期及非对象集合元素）并按词法作用域严格隔离同名字段与记录键。
- 识别 `{totalPage}` 等未知或未闭合变量并给出拼写建议（严格模式下阻断），同时保证业务数据内包含的占位符文字不被二次解析。
