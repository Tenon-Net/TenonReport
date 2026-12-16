# 参与 TenonReport 开发

感谢你关注并参与 TenonReport。提交 Issue 或 Pull Request 前，请先阅读以下约定。

## 目录结构与模块边界

- `src/dotnet/TenonReport.Contracts`：通用模板 Schema、字段目录与诊断契约（不引入第三方包）。
- `src/dotnet/TenonReport.Engine`：基于 `SkiaSharp` 与 `HarfBuzzSharp` 的流式排版和 PDF 渲染引擎。
- `src/web/packages/tenon-report-vue`：Vue 3 设计器 `<TenonDesigner />` 与查看器 `<TenonViewer />` 组件包。
- `samples/TenonReport.Sample.Host` 与 `samples/tenon-report-sample-web`：可运行的宿主示例前后端。
- `tests/`：`.NET` 单元/集成测试与 Playwright 浏览器端到端测试。

**边界原则**：`TenonReport.Contracts`、`TenonReport.Engine` 与 `@tenon-report/vue` 是通用公共模块，**禁止**写入特定行业的业务字段、硬编码单据分支或演示认证逻辑（仓库测试 `ZeroBusinessBranchingInCommonModules` 会校验这一点）。业务权限、数据查询、审批与归档策略应放在接入宿主中。

## 本地环境与验证步骤

需要 `.NET 10 SDK`、`Node.js 22+` 以及本机静态中文字体（可通过 `TENON_REPORT_FONT_PATH` 指定字体路径，或使用系统字体）。

提交代码前，请按顺序运行以下检查（避免并发占用构建或端口）：

```powershell
# 1. 后端编译与测试
dotnet test TenonReport.sln -v normal

# 2. 前端类型检查、单测与构建
npm ci
npm run typecheck
npm run test
npm run build

# 3. 浏览器端到端测试（Windows 默认复用 Microsoft Edge）
npx playwright test
```

若改动涉及打包配置，请额外核验：

```powershell
dotnet pack TenonReport.sln -c Release -o TestResults/nupkg
npm pack --workspace=@tenon-report/vue --pack-destination TestResults/npm
```

## 数据安全与提交规范

- 所有 Issue 复现、测试用例与示例模板必须使用虚构或脱敏数据。**严禁提交真实业务单据、数据库凭证、个人敏感信息、本机绝对路径或未经授权的字体/图片文件**。
- Pull Request 请清楚说明：改动目标、涉及的模块、实测命令与结果，以及哪些场景（例如实机物理打印）未在本次验证范围内。
- 引用外部项目或文档时，请注明来源和观察日期，遵循原有开源协议要求。
