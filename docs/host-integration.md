# 接入既有 Vue 3 与 .NET 应用

## 一、在其他项目中本地引用测试（推荐先行）

在公开发布到 NuGet / npm 前，建议直接在目标业务项目中通过本地源码引用或本地包产物联调验证。

### 1. `.NET` 后端集成（需 `.NET 10 SDK`）

- **方式 A：直接引用工程源码（推荐联调期使用，便于单步调试与同步修改）**

  在目标项目的宿主 `.csproj` 中加入相对路径引用（按实际目录深度调整，不要将本机绝对路径提交到仓库）：

  ```xml
  <ItemGroup>
    <ProjectReference Include="..\..\TenonReport\src\dotnet\TenonReport.Engine\TenonReport.Engine.csproj" />
  </ItemGroup>
  ```

  引用 `TenonReport.Engine` 会自动传递引入 `TenonReport.Contracts` 及 `SkiaSharp`、`HarfBuzzSharp` 依赖。

- **方式 B：使用本地 NuGet 目录源（贴近正式发包效果）**

  在 TenonReport 根目录打本地包（修改代码重新打包时建议递增后缀版本号，避开 NuGet 本地全局缓存）：

  ```powershell
  dotnet pack TenonReport.sln -c Release -o TestResults/nupkg -p:Version=0.1.0-local.1
  ```

  然后在目标项目中将本地目录添为 NuGet 源并引用 `TenonReport.Engine`（`0.1.0-local.1`）。

- **后端初始化要点**：
  1. 启动时通过 `ReportFontRegistry` 注册至少一套受控静态中文字体（`.ttf` / `.otf`），并注册全局单例 `ReportRenderer`。
  2. 如果多个并发请求共享同一组字体实例，渲染调用建议做好并发门控（示例宿主 `samples/TenonReport.Sample.Host/HostApi.cs` 使用信号量串行保护 HarfBuzz 字体对象）。
  3. 从 `RenderRequest.Resources` 注入允许当前单据读取的受控图片资源，模板权限、数据读取、修订号并发检查与历史 PDF 归档由宿主自己控制。
  4. **绑定校验策略与水印控制（由服务端宿主决定）**：
     - `RenderRequest.Binding` 支持 `BindingMode.Compatible`（默认兼容模式：设计态草稿预览可对未知单花括号变量给出 `Warning` 提示，无目录时允许可选字段缺省）与 `BindingMode.Strict`（严格模式：正式单据出件与归档推荐在服务端固定开启，强制检查无目录时的字段存在性、`DataCatalog` 的 `Nullable = false` 非空约束，并将未知系统变量升级为阻断 `Error`）。请勿由前端请求参数直接决定正式出件的校验等级。
     - `RenderRequest.Watermark` 可按单据状态（如草稿/受控预览）注入 `PageWatermarkOptions`，开启或关闭水印不改变正文分页与总页数。

#### 旧模板切换到严格模式

用一份有长行的样例检查续页编号。若希望使用行号或组号，清空对应的 `rowKeyField` 或 `groupKeyField`。若指定了记录键，确保每条元素都提供有效值。

检查无字段目录的分组模板。假设订单和明细都有 `code`，在分组文本中用 `{{code}}` 取当前记录，用 `{{@root.code}}` 取订单编号，用 `{{@parent.code}}` 取直接上级编号。保存前用宿主实际的绑定模式执行 `ValidateTemplate` 和样例渲染，同时核对诊断与 PDF 内容。

### 2. `Vue 3` 前端集成

- **方式 A：通过 `npm pack` 生成的本地 `.tgz` 安装**

  ```powershell
  # 在 TenonReport 根目录执行
  npm run build --workspace=@tenon-report/vue
  npm pack --workspace=@tenon-report/vue --pack-destination TestResults/npm
  ```

  在目标前端项目确认已安装对等依赖 `vue`、`naive-ui`、`@vicons/ionicons5`，再安装生成的 `tenon-report-vue-0.1.0.tgz`（并在入口引入样式 `import '@tenon-report/vue/style.css';`）。

- **方式 B：通过 Vite `resolve.alias` 直连源码（推荐实时联调）**

  在目标项目的 `vite.config.ts` 中把 `@tenon-report/vue` 指向 TenonReport 的 `src/web/packages/tenon-report-vue/src/index.ts`，同时在 `tsconfig.json` 配置对应 `paths`（参考 [示例前端配置](../samples/tenon-report-sample-web/vite.config.ts)）。

- **前端必配项提示**：
  1. **PDF.js Worker 地址**：`<TenonViewer />`（及 `<TenonDesigner />` 预览区）不会把 1 MB+ 的 worker 打进组件包。目标项目需安装/保留 `pdfjs-dist`，导入 worker 地址并传入 `:workerSrc="pdfWorkerSrc"`：
     ```ts
     import pdfWorkerSrc from 'pdfjs-dist/build/pdf.worker.min.mjs?url';
     ```
     在 Vite 中建议将 `'pdfjs-dist'` 加入 `optimizeDeps.include`。
  2. **样式导入**：使用构建后包（方式 A）时，请在应用入口引入 `@tenon-report/vue/style.css`；组件内部样式已使用 `scoped` 隔离。

---

## 二、嵌入宿主的职责边界

1. 宿主在打印设置页挂载 `<TenonDesigner />`，传入字段目录与脱敏样例；设计器通过宿主回调完成模板加载、草稿保存与样张渲染。
2. 宿主后端校验模板编辑权限，保存草稿版本（`expectedRevision`）与不可变发布版本。
3. 在业务详情页挂载 `<TenonViewer />`。用户发起预览或归档时，宿主后端按权限读取业务快照、选用已发布模板调用 `ReportRenderer` 并落盘文件。
4. 历史归档只读取当时生成的不可变 PDF 与指纹校验，并每次重新核对访问权限；更新或发布新版模板不能改动历史已归档文件。

## 三、集成验收检查项

- 保存并重开后，版面布局、字段绑定与精度配置保持一致。
- 同一份模板切换短明细与多页长明细，检查行号连续性、续页表头重复、中文断行和签字区完整性。
- 同一次生成的预览、打印与下载使用同一份 `pdfBytes`。
- 缺必填字段或未授权图片能定位到具体控件；无权限用户访问详情、渲染或下载均被宿主拒绝。
- 目标业务项目接入时，TenonReport 公共模块（`Contracts`、`Engine`、`@tenon-report/vue`）不新增任何具体业务分支。

相关范围见[产品定义](product.md)。
