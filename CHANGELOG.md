# Changelog

本项目遵循 [Semantic Versioning](https://semver.org/)，变更记录格式参考 [Keep a Changelog](https://keepachangelog.com/en/1.1.0/)。

发版节奏与 `TenonAdmin` 一致：**日常在 `dev` 开发，发版走 `main`**：合入 `main` 并在 `main` 打 `v*` 标签后，[`.github/workflows/release.yml`](.github/workflows/release.yml) 会执行测试闸门并通过 NuGet Trusted Publishing（OIDC）自动推送 `TenonReport.Contracts` 与 `TenonReport.Engine` 到 nuget.org。详见 [docs/releasing.md](docs/releasing.md)。

## Unreleased

## 0.1.0 - 2026-12-16

### Added

- `.NET 10` 契约与引擎（`TenonReport.Contracts`、`TenonReport.Engine`）：支持受控静态字体注册、HarfBuzz 缺字拦截与动态子集嵌入、流式分页与 8 类通用区块（`title`、`paragraph`、`fieldGrid`、`table`、`signatureGrid`、`image`、`checkGroup`、`group`）。
- Vue 3 组件包（`@tenon-report/vue`）：提供可视化设计器 `<TenonDesigner />` 与预览查看器 `<TenonViewer />`，支持字段别名展示、撤销/重做、诊断错误定位与同源 PDF 打印下载。
- 示例应用（`samples/TenonReport.Sample.Host` + `samples/tenon-report-sample-web`）：完整跑通标准采购订单与设施安全巡检报告两套业务样板及跨目录隔离。
- 开源工程基线：`Apache-2.0` 协议、协作与 Issue/PR 模板、NuGet 打包（含 SourceLink 与 `.snupkg` 符号包）、GitHub Actions CI 与 Tag 自动发版工作流。
