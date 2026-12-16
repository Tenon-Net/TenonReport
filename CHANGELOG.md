# Changelog

本项目遵循 [Semantic Versioning](https://semver.org/)，变更记录格式参考 [Keep a Changelog](https://keepachangelog.com/en/1.1.0/)。

当前项目处于**外部项目本地引用验证阶段**，尚未向 nuget.org / npmjs.org 正式发包。待多业务宿主实际集成验证通过后，再开启正式版本号与自动发布流程。

## Unreleased

### Added

- `.NET 10` 契约与引擎（`TenonReport.Contracts`、`TenonReport.Engine`）：支持受控静态字体注册、HarfBuzz 缺字拦截与动态子集嵌入、流式分页与 8 类通用区块（`title`、`paragraph`、`fieldGrid`、`table`、`signatureGrid`、`image`、`checkGroup`、`group`）。
- Vue 3 组件包（`@tenon-report/vue`）：提供可视化设计器 `<TenonDesigner />` 与预览查看器 `<TenonViewer />`，支持字段别名展示、撤销/重做、诊断错误定位与同源 PDF 打印下载。
- 示例应用（`samples/TenonReport.Sample.Host` + `samples/tenon-report-sample-web`）：完整跑通标准采购订单与设施安全巡检报告两套业务样板及跨目录隔离。
- 开源工程与本地打包基线：`Apache-2.0` 协议、协作与 Issue/PR 模板、NuGet 本地打包配置（含 SourceLink 与 `.snupkg` 符号包）、GitHub Actions 质量门禁 CI。
