## 变更说明

<!-- 简述本次改动的目的与实现方式，关联对应 Issue（如有） -->

## 模块边界检查

- [ ] 本次改动未向 `TenonReport.Contracts`、`TenonReport.Engine` 或 `@tenon-report/vue` 引入具体业务字段或行业专用分支
- [ ] 测试与示例均使用虚构或脱敏数据，不含真实单据、凭证或未授权第三方素材

## 本地验证记录

请如实勾选本次修改后实际跑通的验证项（未运行项请留空或注明原因）：

- [ ] `dotnet test TenonReport.sln -v normal`
- [ ] `npm run typecheck`
- [ ] `npm run test`
- [ ] `npm run build`
- [ ] `npx playwright test`
- [ ] 如改动公共包配置，已运行 `dotnet pack` / `npm pack` 检查产物体积与导出内容
- [ ] 如涉及纸面打印或外部独立宿主集成，已补充实测说明
