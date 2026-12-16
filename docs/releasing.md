# TenonReport 本地打包与发版说明

当前项目处于**先在其他项目中本地引用联调、暂不启用自动公开发包**阶段（未配置触发 `nuget.org` 自动推送的工作流，避免未充分验证的早期版本进入不可撤回的公共包源）。

## 一、生成本地测试包

需要验证打包形态而非直接项目引用时，可在仓库根目录生成本地包产物：

```powershell
# 生成 NuGet 包与符号包（输出至 TestResults/nupkg，默认版本号 0.1.0）
dotnet pack TenonReport.sln -c Release -o TestResults/nupkg -p:Version=0.1.0-local.1

# 构建并打包 @tenon-report/vue（输出至 TestResults/npm）
npm run build --workspace=@tenon-report/vue
npm pack --workspace=@tenon-report/vue --pack-destination TestResults/npm
```

在另一个项目中的本地引用方式见 [接入既有 Vue 3 与 .NET 应用](host-integration.md)。

## 二、后续正式发版规划（暂缓启用）

待至少一个外部真实业务项目完成本地集成、实际业务单据排版与实机打印验证后，可恢复以下正式发布流程：

1. 将 [CHANGELOG.md](../CHANGELOG.md) 中 `## Unreleased` 的条目整理为具体版本节（如 `0.1.0`）。
2. 将 `dev` 快进合入 `main`。
3. 补回基于 `main` 分支 `v*` 标签触发、且接入 `NuGet/login@v1` Trusted Publishing（OIDC）的发布工作流，并在 `nuget.org` 完成对应策略绑定后再推标签发布。
