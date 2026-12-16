# TenonReport 发布手册

仓库采用与 `TenonAdmin` 一致的发版流程：**日常开发在 `dev`，正式发布走 `main`**。

## 前置一次性配置（nuget.org Trusted Publishing）

[`release.yml`](../.github/workflows/release.yml) 通过 `NuGet/login@v1`（GitHub OIDC 短效令牌）自动向 `nuget.org` 推包，不在仓库 Secrets 中保存长期 `NUGET_API_KEY`。首次发布前需在 `nuget.org` 登录账号 `hu53135580`，配置一条 Trusted Publishing 策略：

- **Repository Owner**: `Tenon-Net`
- **Repository**: `TenonReport`
- **Workflow File**: `release.yml`

## 一、发版前准备（在 `dev` 分支）

1. **更新版本与变更日志**：
   - 将 [CHANGELOG.md](../CHANGELOG.md) 中 `## Unreleased` 下的条目整理到 `## X.Y.Z - YYYY-MM-DD`。
   - 同步更新 `@tenon-report/vue` 版本号（[src/web/packages/tenon-report-vue/package.json](../src/web/packages/tenon-report-vue/package.json) 与根 `package-lock.json`），`release.yml` 会校验 `@tenon-report/vue` 版本必须与 `vX.Y.Z` 标签一致；`.NET` 包版本由 `-p:Version=X.Y.Z` 从标签自动注入。
2. **本地串行验收**：

```powershell
dotnet test TenonReport.sln -c Release -v normal
dotnet pack TenonReport.sln -c Release -o TestResults/nupkg
npm ci
npm run typecheck
npm run test
npm run build
npm pack --workspace=@tenon-report/vue --pack-destination TestResults/npm
npx playwright test
```

## 二、合入 `main` 并打标签发布（推 tag 后不可撤销）

`release.yml` 的 `verify` 作业强制校验标签所在提交必须在 `origin/main` 历史中：

```powershell
# 1. 推送 dev
git push origin dev

# 2. 快进合入 main 并推送
git switch main
git merge --ff-only origin/dev
git push origin main

# 3. 在 main 上打标签并推送，触发 NuGet 自动发布与 GitHub Release 创建
git tag v0.1.0
git push origin v0.1.0
```

> 说明：`@tenon-report/vue` 的 `.tgz` 安装包会随同 `.nupkg` / `.snupkg` 一并挂载在对应的 GitHub Release 资产中；若后续需直接推送到 `npmjs.org`，可在确认 npm Trusted Publishing 或 `NPM_TOKEN` 后在 `release.yml` 增加发布步骤。
