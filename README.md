# TenonReport

<img src="assets/brand/icon-128.png" width="96" height="96" alt="TenonReport 图标">

**设计一次模板，换一批数据，预览、打印并导出报表。**

TenonReport 是一个面向 `.NET 10 + Vue 3` 的通用 Web 报表设计器与矢量 PDF 引擎，适合以组件方式嵌入既有业务系统。模板作者在浏览器中编排版面，接入方系统负责身份鉴权与已授权数据供给，业务人员在打印或导出前核对同一份分页结果。

> **当前版本范围（`v0.1.0`）**  
> 仓库包含 `.NET 10` 契约与流式排版引擎（`title`、`paragraph`、`fieldGrid`、`table`、`signatureGrid`、`image`、`checkGroup`、`group`、`barcode`）、Vue 3 组件包（`<TenonDesigner />` 与 `<TenonViewer />`）以及一套完整可运行的示例应用（含采购单与巡检报告两套样板）。公共模块经自动化架构测试确认不含具体业务分支；浏览器打印对话框调起后的物理出纸、Linux 实机运行及外部独立工程的接入升级仍需在真实环境中核验。

## 核心能力与样板场景

以采购单为例，用户可以从空白 A4 页面开始，拖入单号、日期和一行明细，调整列宽与金额精度，保存后重新打开。把 5 条明细换成 91 条，模板无需重画，预览即可核对续页表头、合计和签字区，导出的 PDF 保留可检索文字与动态字体子集。

巡检报告样板用来验证跨业务复用能力：更换字段目录与模板后，即可支持多级分组、嵌套明细表、矢量复选框、受控图片资源、60 行以上长中文跨页续标与多栏不可拆复核签字区，而通用引擎与前端公共组件无需添加任何行业专用分支。

## 设计资料

| 从哪里开始 | 可以了解什么 |
| --- | --- |
| [产品定义与首版验收建议](docs/product.md) | 模板设计、数据加载、预览、打印、导出，以及跨系统接入边界 |
| [接入既有 Vue 3 与 .NET 应用](docs/host-integration.md) | 宿主挂载边界、权限与归档职责、首版验收项 |
| [架构与核心契约设计](docs/architecture.md) | 分层边界、模板 Schema、五态数据语义、分页不变量与预检诊断协议 |
| [11 个项目的横向调研](docs/research/comparison.md) | 设计器、报表模板、自动分页、输出检查和许可注意事项 |
| [Stimulsoft 专项研究](docs/research/stimulsoft/README.md) · [PDF 版](docs/research/stimulsoft/Stimulsoft-Reports-WEB.pdf) | 5 个在线样例、95 份模板、分页与中文字体实验、Web 和 Vue 集成路径 |

## 一个分页问题

一条 60 行的说明放不进当前页时，应该整行移到下一页，还是接着在本页排？下面的 A4 样例使用同一份虚构数据，展示两种分页效果。

![同样的长说明，优先整行换页共 3 页，允许续排共 2 页](docs/research/reporting-pagination.png)

这组数据来自独立的浏览器排版实验。紧凑排版节省了一页，但跨页后还需要让读者看出该段文字属于哪条记录。更多边界情况见[完整实验和观测结果](docs/research/comparison.md)。

## 构建、运行与验证

环境要求：`.NET 10 SDK`、`Node.js 22+`、本机已安装 Microsoft Edge（或通过 `PLAYWRIGHT_CHANNEL=chromium` 使用内置 Chromium）。运行与测试需要静态中文字体：设置环境变量 `TENON_REPORT_FONT_PATH`，或使用系统字体目录（`FontBootstrap` / `TestFontFixture` 会自动探测，仓库不随附字体文件）。

```powershell
# .NET 10：引擎、目录校验与宿主 API 集成测试
dotnet test TenonReport.sln -v normal

# 前端：安装、类型检查、单测、构建
npm install
npm run typecheck
npm run test
npm run build

# 浏览器端到端验收（Windows 默认复用 Microsoft Edge）
npx playwright test

# 打包检查（生成本地测试用 NuGet 包与 @tenon-report/vue npm tarball，暂不自动推送远端包源）
dotnet pack TenonReport.sln -c Release -o TestResults/nupkg -p:Version=0.1.0-local.1
npm pack --workspace=@tenon-report/vue --pack-destination TestResults/npm

# Windows 一键启动 / 查看状态 / 停止（也可直接双击 start-demo.cmd / stop-demo.cmd）
.\scripts\demo.ps1 start -OpenBrowser
.\scripts\demo.ps1 status
.\scripts\demo.ps1 stop

# Linux / macOS 一键启动 / 查看状态 / 停止（也可用 ./start-demo.sh 与 ./stop-demo.sh）
./scripts/demo.sh start
./scripts/demo.sh status
./scripts/demo.sh stop

# 手动分终端启动：先启动后端，再启动前端，浏览器打开 http://127.0.0.1:5173
dotnet run --project samples/TenonReport.Sample.Host/TenonReport.Sample.Host.csproj --urls http://127.0.0.1:5189
npm run dev --workspace=tenon-report-sample-web
```

### 验证范围说明

- **网页预览与交互（Playwright + Edge 已验证）**：从空白 A4 创建采购单、通用纸张规格预设（A4/A5/B5/卡片）与自定义宽高（`20 ~ 2000 mm`）切换、页眉页脚三栏动态业务字段与页码光标插入、受控矢量条码与二维码（`Code 128` / `QR Code`）编排、左右组合签署区与多人集合绑定、字段与明细表编排、列宽与小数位编辑、撤销/重做、保存并刷新重开；PDF.js 预览 5 条与 91 条、翻页；改模板后旧结果横幅并阻断下载/打印/归档，新一次生成失败时立即清空历史预览防止误用旧 PDF；下载字节实测 SHA-256 与展示指纹一致；打印按钮在有效/过期状态下的启用与禁用已由 E2E 覆盖，隐藏 iframe 打印与下载在源码中共用同一份 `pdfBytes`；缺必填字段、纯空白、非法日期、Code 128 非 ASCII 字符（含 `qrCode` 切换建议）及未知系统变量点击诊断定位到具体页眉页脚区域或区块控件；宿主受控兼容/严格模式切换、正式出件严格拦截、模板发布、不可变归档与角色权限隔离。
- **PDF 文件验证（PdfPig + PyMuPDF + ZXing 已验证）**：A4 与自定义纸张（A5/B5/100×100mm 等）中文/标点/币种/前导缩进保真提取、HarfBuzz 动态字体子集嵌入（Type0 / Identity-H，0 个 Type3 降级）、纯矢量矩形条码与 UTF-8 中文二维码输出（0 光栅位图，203 DPI 光栅化回扫解码一致，物理模块过窄自动阻断）、五态与纯空白必填拦截、`FieldDataType` 运行时类型兼容矩阵、字面花括号转义（`\{` / `\}`）与防二次解析、逐页文字水印分页一致性、91 条续页重复表头、26 章节跨整页长措施续排及末页组合多人签署区、纯西文字体中文缺字阻断、320mm 超高签字格秒级阻断；`linux-x64` 发布包含 `libSkiaSharp.so` 与 `libHarfBuzzSharp.so`。
- **宿主接口集成（xUnit 已验证）**：草稿与发布乐观并发 `409`、发布版本不可覆盖、归档 `Idempotency-Key` 幂等与异常补齐、请求内容冲突 `422`、预览文件 24 小时有效期、列表元数据按角色过滤、逐次下载鉴权及路径穿越防护。
- **尚未覆盖的场景**：浏览器打印对话框实际弹出后的选页/缩放/硬件边距与实体打印机物理出纸效果；Linux 实体机实测运行（`ubuntu-latest` CI 已配置流水线）；仓外第二个真实生产宿主工程的独立集成与跨版本升级回归。

## 接入真实业务系统

公共能力与示例应用已按目录隔离，迁移到实际业务项目时按以下方式接入：

1. **后端引用**：目前建议在目标项目中通过本地 `<ProjectReference>`（直接引用 `TenonReport.Engine.csproj`）或本地 `dotnet pack` 目录源引用 `TenonReport.Contracts` 与 `TenonReport.Engine`。在应用启动时通过 `ReportFontRegistry` 注册受控静态字体，并实例化 `ReportRenderer` 执行 `Render(RenderRequest)`。
2. **前端挂载**：通过本地 `.tgz` 或 Vite `resolve.alias` 引入 `@tenon-report/vue`（及 `peerDependencies`：`vue`、`naive-ui`、`@vicons/ionicons5`），显式引入样式 `import '@tenon-report/vue/style.css'` 并向组件传入 `pdfjs-dist/build/pdf.worker.min.mjs?url`。详情与代码示例见 [接入既有 Vue 3 与 .NET 应用](docs/host-integration.md)。
3. **替换示例宿主中的演示实现**：
   - **身份与权限**：`samples/TenonReport.Sample.Host/HostApi.cs` 中的 `Roles` 通过请求头 `X-Demo-Role` 模拟角色，仅作本地演示；真实项目必须替换为服务端登录鉴权与单据权限校验。
   - **存储与归档**：`samples/TenonReport.Sample.Host/HostStorageService.cs` 使用本地目录 `App_Data` 存放 JSON 与 PDF；生产环境应替换为数据库及对象存储，并保留修订号并发控制与归档幂等校验。
   - **资源与并发渲染**：由宿主向 `RenderRequest.Resources` 注入允许访问的图片资源映射；如共享同一 `ReportFontRegistry` 实例，建议做好并发控制（示例宿主通过信号量串行保护 HarfBuzz 字体对象）。

## 参与开发与开源协议

- 本项目采用 [Apache License 2.0](LICENSE) 开源协议。
- 欢迎通过 Issue 和 Pull Request 参与贡献，提交前请先阅读 [CONTRIBUTING.md](CONTRIBUTING.md)。
- 变更日志见 [CHANGELOG.md](CHANGELOG.md)，本地打包及后续发版规划见 [本地打包与发版说明](docs/releasing.md)（当前阶段未启用自动推送至 NuGet/npm）。
- 请勿在 Issue、测试或示例中添加真实业务单据、连接凭证、个人敏感信息或未经授权的字体/图片素材。
