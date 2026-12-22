<div align="center">
  <img src="assets/brand/icon-128.png" width="88" height="88" alt="TenonReport 图标">
  <h1>TenonReport</h1>
  <p><strong>嵌入现有 .NET + Vue 3 系统的 Web 报表设计器与矢量 PDF 引擎</strong></p>
  <p>
    <a href="https://github.com/Tenon-Net/TenonReport/actions/workflows/ci.yml"><img src="https://github.com/Tenon-Net/TenonReport/actions/workflows/ci.yml/badge.svg" alt="CI"></a>
    <a href="LICENSE"><img src="https://img.shields.io/badge/License-Apache_2.0-blue.svg" alt="Apache-2.0 License"></a>
    <img src="https://img.shields.io/badge/.NET-10.0-512bd4" alt=".NET 10">
    <img src="https://img.shields.io/badge/Vue-3.5+-42b883" alt="Vue 3">
  </p>
</div>

做后台系统迟早会撞上打单子和导 PDF 的活儿：采购单、出入库单、巡检报告。直接调浏览器的 `window.print()`，分页位置和页眉页脚全看运气；在后端手写代码画 PDF 坐标，业务方改个列宽、加个签字栏又得重新发版。

TenonReport 想把这件事收干净。前端提供 `<TenonDesigner />` 和 `<TenonViewer />` 两个 Vue 3 组件，在浏览器里拖出版面、核对分页；后端是一个 `.NET 10` 排版引擎，吃进模板 JSON 和业务数据，直接渲染出带动态字体子集的矢量 PDF。

名字里的 Tenon 是“榫头”的意思。它只做卡进你现有系统的那块报表组件，不接管登录鉴权，不直连数据库，公共代码里也不掺任何特定行业的业务规则。模板画一次，换一批数据就能接着预览、打印、归档。

## 先跑起来看看

仓库自带一套完整的前后端示例应用，预置了两份虚构业务样板：

- **采购订单**：可以从空白 A4 页拖出单号、主表字段和明细表，把 5 条明细一键切成 91 条，看跨页表头、金额精度和底部签字区怎么排。
- **设施安全巡检报告**：用来试深水区场景，包含多级分组、嵌套明细表、矢量复选框、图片、60 行以上的长中文跨页续排，以及多人复核签字栏。

本地需要安装 `.NET 10 SDK` 和 `Node.js 22+`。渲染中文需要静态中文字体（`.ttf` / `.otf` / `.ttc`），示例程序会自动去系统字体目录里找，也可以设环境变量 `TENON_REPORT_FONT_PATH` 手动指定（仓库内不随附字体文件）。

```powershell
# 1. 安装前端依赖
npm install

# 2. Windows 一键拉起前后端并打开浏览器（也可直接双击根目录的 start-demo.cmd）
.\scripts\demo.ps1 start -OpenBrowser

# 查看状态或停止服务
.\scripts\demo.ps1 status
.\scripts\demo.ps1 stop
```

Linux 或 macOS 下用对应的 Shell 脚本：

```bash
npm install
./scripts/demo.sh start   # 同样支持 status / stop，或运行 ./start-demo.sh
```

<details>
<summary>更习惯分两个终端手动跑？点此展开</summary>

先后启动后端宿主与前端开发服务，浏览器打开 `http://127.0.0.1:5173` 即可：

```powershell
dotnet run --project samples/TenonReport.Sample.Host/TenonReport.Sample.Host.csproj --urls http://127.0.0.1:5189
npm run dev --workspace=tenon-report-sample-web
```

</details>

## 几个下过功夫的地方

### 预览、打印、下载拿的是同一份 PDF

不少方案拿 HTML 凑合做网页预览，点导出再去后端重拼一份 PDF，两边字距和折行总有出入。TenonReport 的 `<TenonViewer />` 直接用 PDF.js 渲染后端生成的 `pdfBytes`，打印和下载复用的就是眼前这份字节流，SHA-256 指纹完全一致。

如果你改了模板草稿或者换了查询条件但还没点重新生成，查看器会标出“结果已过期”并锁死打印和下载按钮；新一次生成报错时也会立刻清掉旧预览，防止忙中出错拿旧单子去打。

### 长文本跨页怎么排，自己定

表格里有一条 60 行的中文说明在当前页塞不下，该整行挪去下一页，还是接着当页往下排？下面这张图是用同一份虚构数据跑出来的两种 A4 分页结果：

![同一条 60 行中文说明的两种分页结果对比](docs/research/reporting-pagination.png)

整行换页要占 3 页，首页下半截全空着；允许跨页续排能省成 2 页，翻页后引擎会自动在单元格顶部补上 `（续 R0003Z）`，让人看清这半截文字归哪条记录管。续页重复表头、标题防孤行（`keepWithNext`）、签字栏整块不拆分也都内置在分页器里；万一某个不可拆区块连一整张空白页都塞不下，引擎会直接报 `BLOCK_OVERFLOW_PAGE` 停下来，不会卡进无限换页的死循环。

### 中文字体不虚胖，条码全矢量，缺字不装死

`SkiaSharp` 默认写 PDF 时如果不做子集裁剪，塞一个近 10 MB 的中文字体进去，打出来的每份单子都要膨胀到 5 MB 以上。我们在渲染前调用了 `libHarfBuzzSharp` 原生的 `hb_subset` 按当次实际用到的字符裁出动态子集，实测 5 条和 91 条明细的采购单 PDF 只有 **16 KB ~ 24 KB**，文字可搜索、可复制，没有一处退化成模糊的 `Type3` 轮廓。

一维码（`Code 128`）和二维码（`QR Code`）同样以 100% 纯矢量矩形写进 PDF，不走位图，203 DPI 热敏或激光打出来照样清晰好扫；要是条码被缩得太窄导致物理模块低于可读下限，或是往 `Code 128` 里塞了中文字符，引擎会直接拦截并提示改用 `qrCode`。遇到当前字体缺生僻字也一样，直接报错指明区块和字段，绝不悄悄留白。

### 9 类常用区块与不和稀泥的数据校验

目前开箱可用的区块有：标题（`title`）、段落（`paragraph`）、主表字段网格（`fieldGrid`）、明细表（`table`）、分组（`group`，支持嵌套与 `@root` / `@parent` 作用域取值）、签字复核区（`signatureGrid`，支持左右分栏与多人集合）、图片（`image`）、矢量复选框（`checkGroup`）以及条码/二维码（`barcode`）。纸张除 A4 / A5 / B5 / 卡片预设外，支持 `20 ~ 2000 mm` 自定义宽高、三栏动态页眉页脚，以及不影响正文分页的逐页文字水印。

在数据绑定上，所有金额和数字统一按 `decimal` 解析，避开浮点误差与区域千分位歧义；严格区分数值 `0`、布尔 `false`、空数组 `[]` 和真正的空值/纯空白字符。平时调模板可以用兼容模式（`Compatible`）边改边看，正式单据出件建议在服务端固定切到严格模式（`Strict`）兜底。

## 嵌进你自己的项目

> 目前项目处于 `v0.1.0` 早期联调阶段，暂时还没有往 `nuget.org` 和 `npmjs.org` 推送公共包，主要是想等它在更多真实业务系统里跑顺之后，再发到不可撤回的公共源上。现阶段推荐直接通过源码引用或本地打包（`dotnet pack` / `npm pack`）接入。

### 1. 后端渲染（.NET 10）

引用 `TenonReport.Engine` 后，启动时注册静态字体，渲染时传入模板 JSON 对象与业务数据：

```csharp
using TenonReport.Contracts;
using TenonReport.Engine;
using TenonReport.Engine.Fonts;

// 应用启动时注册一次受控字体（若多线程共享同一字体实例，渲染处请加锁或信号量保护 HarfBuzz 实例）
var fontRegistry = new ReportFontRegistry();
fontRegistry.RegisterFontFromFiles("default-cjk", fontPath);
var renderer = new ReportRenderer(fontRegistry);

// 按权限查出单据数据后执行渲染
RenderResult result = renderer.Render(new RenderRequest
{
    Template = template,
    Data = documentJsonElement,
    Catalog = catalog,
    Resources = authorizedImages,
    Binding = new BindingOptions { Mode = BindingMode.Strict }
});

if (result.Success && result.PdfBytes is not null)
{
    // result.PdfBytes 即生成的矢量 PDF，可返回前端预览或落盘归档
}
```

### 2. 前端挂载（Vue 3）

`@tenon-report/vue` 基于 Vue 3 与 Naive UI 构建（需在宿主安装对等依赖 `vue`、`naive-ui`、`@vicons/ionicons5`）。为了不把 1 MB 多的 PDF.js Worker 硬塞进组件包，使用时由宿主显式传入 `workerSrc`：

```vue
<script setup lang="ts">
import '@tenon-report/vue/style.css';
import pdfWorkerSrc from 'pdfjs-dist/build/pdf.worker.min.mjs?url';
import { TenonViewer } from '@tenon-report/vue';
</script>

<template>
  <TenonViewer
    :artifact="artifact"
    :pdf-bytes="pdfBytes"
    :pending-criteria="pendingCriteria"
    :diagnostics="diagnostics"
    :loading="rendering"
    :worker-src="pdfWorkerSrc"
  />
</template>
```

### 3. 职责边界

- **TenonReport 管的事**：模板 Schema 校验、字段绑定与格式化、流式分页、缺字/越界结构化诊断、矢量 PDF 输出，以及前端设计器 `<TenonDesigner />` 与查看器 `<TenonViewer />` 的交互。
- **你的系统管的事**：用户登录与单据权限（示例宿主里的 `X-Demo-Role` 请求头仅作本地演示，生产切勿照搬）、数据查询与金额舍入规则、模板草稿/发布版本存储、图片资源白名单，以及历史归档 PDF 的持久化。

完整的本地打包步骤与 Vite 源码直连配置，请看 [接入既有 Vue 3 与 .NET 应用](docs/host-integration.md)。

## 目录结构与测试

```text
TenonReport/
├── src/
│   ├── dotnet/
│   │   ├── TenonReport.Contracts/      # 零第三方依赖的模板 Schema、字段目录与诊断契约
│   │   └── TenonReport.Engine/         # 数据绑定 → 流式分页 → Skia + HarfBuzz 矢量 PDF 引擎
│   └── web/packages/
│       └── tenon-report-vue/           # @tenon-report/vue（<TenonDesigner /> 与 <TenonViewer />）
├── samples/
│   ├── TenonReport.Sample.Host/        # .NET 10 示例后端（角色模拟、草稿/发布并发控制、不可变归档）
│   └── tenon-report-sample-web/        # Vue 3 + Vite 示例前端
├── tests/
│   ├── TenonReport.Engine.Tests/       # xUnit + PdfPig 引擎、契约与宿主 API 测试
│   └── e2e/                            # Playwright 浏览器端到端测试
└── docs/                               # 架构契约、接入指南与前期报表调研笔记
```

本地跑全套测试与打包检查：

```powershell
# .NET 引擎、架构边界与宿主接口测试
dotnet test TenonReport.sln -v normal

# 前端类型检查、单元测试与构建
npm run typecheck
npm run test
npm run build

# Playwright 端到端测试（Windows 默认复用本机 Microsoft Edge，也可设 PLAYWRIGHT_CHANNEL=chromium）
npx playwright test

# 生成本地测试用的 NuGet 包与 npm tarball（输出至 TestResults/）
dotnet pack TenonReport.sln -c Release -o TestResults/nupkg -p:Version=0.1.0-local.1
npm pack --workspace=@tenon-report/vue --pack-destination TestResults/npm
```

### 目前测了什么，还有哪些没测

我们不想把“能跑通单测”吹成“生产零缺陷”，这里实话实说目前的验证水位：

- **网页预览与交互（已自动化验证）**：通过 Playwright 在真实浏览器里跑通了从空白 A4 搭采购单、切换纸张尺寸与页眉页脚、拖入条码与多人签字区、5 条切 91 条明细预览翻页、撤销重做、改模板后旧结果拦截、缺字段或拼错变量时点击诊断自动跳到对应控件，以及草稿乐观并发（`409`）和角色权限隔离。
- **PDF 文件字节层（已自动化验证）**：用 `PdfPig`、`PyMuPDF` 和 `ZXing` 校验过中文与标点提取、前导缩进保留、HarfBuzz 动态字体子集嵌入（零 `Type3` 降级）、矢量条码与中文二维码在 203 DPI 光栅化下的回扫解码、跨页重复表头及超长文本续排。
- **还没覆盖到的地方**：调起浏览器系统打印弹窗之后的选页、缩放、硬件边距以及实体打印机的物理走纸效果；Linux 物理机实测（目前在 GitHub Actions 的 `ubuntu-latest` 容器内跑通 CI，`linux-x64` 产物已含 `libSkiaSharp.so` 与 `libHarfBuzzSharp.so`）；以及本仓库之外更多真实业务项目的独立接入与跨版本升级。如果你在真机打印或接入时踩到了坑，非常欢迎提 Issue 告诉我们。

## 文档与前期调研

动手写第一行引擎代码之前，我们先整理了业务边界，也把市面上主流的开源和商业报表方案摸了一遍，相关笔记都在 `docs/` 下：

- [产品定义与首版验收路径](docs/product.md)：为什么要做这个项目，以及两条最核心的用户操作路径。
- [架构与核心契约设计](docs/architecture.md)：模板 JSON 结构、五态数据语义、分页单步前进不变量与字体子集方案。
- [接入既有 Vue 3 与 .NET 应用](docs/host-integration.md)：源码联调、本地包引入与宿主职责清单。
- [本地打包与发版说明](docs/releasing.md)：本地生成 `.nupkg` / `.tgz` 的方式与后续发版计划。
- [11 个报表项目的横向调研](docs/research/comparison.md)：对比了常见报表工具的设计器形态、自动分页策略、输出质量与开源协议限制。
- [Stimulsoft 专项拆解](docs/research/stimulsoft/README.md)（另有 [PDF 版](docs/research/stimulsoft/Stimulsoft-Reports-WEB.pdf)）：实测了 5 个在线样例和 95 份模板，专门记录了它的跨页处理、中文字体表现与 Vue 集成路径。

## 参与贡献与协议

- 本项目基于 [Apache License 2.0](LICENSE) 协议开源。
- 欢迎提 Issue 反馈问题或提交 Pull Request，动手前可以先翻一下 [CONTRIBUTING.md](CONTRIBUTING.md)；近期演进记录见 [CHANGELOG.md](CHANGELOG.md)。
- **一点小提醒**：提 Issue 复现问题或补充测试用例时，请一律使用虚构脱敏数据，千万别把贵司的真实业务单据、数据库连接串、本机私密路径，或者未经授权的商用字体/图片传上来。
