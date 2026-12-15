# Stimulsoft Reports.WEB 产品研究

2026-12-14 · TenonReport 产品调研 · 基于公开演示和示例

## 01　从一张采购订单看通用报表组件

**最值得复用的是从业务数据生成可核对文件的全过程。** 首先让开发者定义字段和数据范围，实施人员调整模板并检查排版，业务人员拿到经过授权的最终文件。是否建设自由画布和独立平台，可以分开决定。

### 从一个订单到五条明细

| 输入 | 模板定义 | 运行结果 |
| --- | --- | --- |
| 订单 | 单号和日期放入页眉 | 显示本次单据标识 |
| Products 集合 | 明细带中只设计一行 | 五条记录生成五行 |
| 单价和数量 | 逐行相乘，表尾汇总 | 行金额和总计各自按指定精度显示 |

通过官方 Purchase Order 复核了从查看、修改到重新预览的操作。文中使用自制图表和汇总数据，可通过所列官方入口与样例复核。

### 本次研究覆盖什么

| 证据 | 实际范围 | 能据此判断什么 |
| --- | --- | --- |
| 在线操作 | 5 个官方样例，进入查看器、设计器和检查器 | 字段绑定、格式编辑、翻页、参数提交、异常提示 |
| 文件复核 | 从官方演示库导出 2 份原始 PDF，共 4 页 | 页面外观、金额、行号、重复表头和文本提取 |
| 样本与代码 | 解析官方 MVC 演示目录 95 份模板，核对三条集成路径 | 模板建模、宿主责任和需要单独验证的产品差异 |

操作环境为 Edge，视口 1500 × 930。测试只用公开示例和虚构文本。官网托管演示、在线试用设计器、公开 SDK 示例分别取证。没有运行本地 SDK，也没有把厂商组件接入 TenonReport。

**原始资料**　[Reports.WEB](https://www.stimulsoft.com/en/products/reports-web) · [演示库](https://demo.stimulsoft.com/) · [在线设计器](https://designer.stimulsoft.com/) · [官方示例集](https://github.com/stimulsoft/Samples-Reports.WEB-for-ASP.NET-Core-MVC)

## 02　三种视图各自回答一个问题

从查看器点 **Edit in Designer**，采购订单进入独立设计页。选中单价后，状态栏显示控件名和尺寸。切换左侧面板，可以分别看数据来源、版面结构和当前控件的行为。

### 一个字段如何定位到版面

1. 在数据字典中找到 Products 集合下的 UnitPrice。
2. 在报表树中展开 Page1，找到 DataProducts 明细带。
3. 选择 DataProducts_UnitPrice，检查它的货币格式与精度。

数据字典解释值来自哪里，报表树解释这个值出现在哪里。一个明细带可组合多个字段。本次查看的订单明细带中包含五个控件。

| 入口 | 本次看到的行为 | 自研时保留的能力 |
| --- | --- | --- |
| Dictionary 数据字典 | 展开 Invoice_Data → Products，看到 UnitPrice、UnitsInStock 等字段 | 显示中文名、类型、单位、样例、允许的格式。作者只接触授权字段 |
| Report Tree 报表树 | Page1 下有页眉、页脚、普通标题、表头、明细和表尾 | 树与画布双向定位。章节采用业务名称，重复行单独标明 |
| Properties 属性 | 表头可以设置与首行同页、续页重复、显示范围 | 选中哪一类对象，就展示它能改变的规则，避免全局开关影响其他表 |

在 Simple List 的表头属性中，Keep Header Together 和 Print on All Pages 可以独立设置。前者决定是否尽量带上第一条明细，后者影响跨页重复。

**取舍**　首个版本先做字段、区块、属性三者联动。受控单据允许调整列宽与对齐，锁定签字来源、必备条款和正文顺序。高级设计功能按实际改版记录增加。

**原始资料**　[采购订单](https://demo.stimulsoft.com/?seeAll#Net/PurchaseOrder) · [设计器面板](https://github.com/stimulsoft/Stimulsoft.Reports.Dashboards.User.Manual/blob/main/Reports_Designer/Panels.md) · [功能分级](https://github.com/stimulsoft/Stimulsoft.Reports.Dashboards.User.Manual/blob/main/Stimulsoft_Reports_Features_Stimulsoft_Reports_Product_Line/Designers/Skill_Level.md)

## 03　同一笔金额，为什么看起来算错了

查看器中第一行显示单价 63，数量 42，行金额却是 2,625。按屏幕数字直接相乘会得到 2,646。沿报表树找到单价字段，发现货币格式指定了 **0 位小数**。

| 比较项 | 官方查看器 | 修改后的设计器预览 |
| --- | --- | --- |
| 第 1 行单价 | 63 | 62.50 |
| 数量 | 42 | 42 |
| 行金额 | 2,625 | 2,625 |
| 最后一行单价 | 264 | 263.50 |
| 总计 | 13,158 | 13,158 |

金额以美元计。试用预览中小数使用逗号，表内统一用小数点。

把单价格式改成 2 位后，第一行可复核为 62.50 × 42 = 2,625。两次显示的五笔行金额与总计 13,158 均相同。最后一行的 263.50 × 17 = 4,479.50，行金额仍取整显示为 4,480。改一个字段的精度不会自动统一其他列。

**产品要求**　字段定义区分原始值、计算与舍入规则、显示精度、区域格式。对检测值和合计结果同样适用。模板作者改显示格式时应能看到多行样例和联动影响。正式结论由业务系统提供。

**证据**　[原始订单](https://demo.stimulsoft.com/?seeAll#Net/PurchaseOrder) 导出 PDF 为 1 页，179,550 字节。核对 5 条明细及总计。改动后的数字只在预览中看到，未生成修改版 PDF。

## 04　表头开关改变了哪一页的记录

在 Simple List 设计器内选中 HeaderBand1，保留与首行同页的设置，只切换 **Print on All Pages**。两次预览都是 3 页，分界却发生变化。

两次预览的第 2 页都从第 36 条开始。去掉表头后，多放了一条记录。

| 设计器预览 | 第 1 页 | 第 2 页 | 第 3 页 |
| --- | --- | --- | --- |
| 续页重复表头 | 1–35 | 36–71 | 72–91 |
| 仅首页表头 | 1–35 | 36–72 | 73–91 |

另从演示库下载原始 PDF，文件为 90,589 字节。逐页渲染检查并按序号列位置提取，序列严格等于 1 至 91，每页都有四个文字列头。修改版只对照了设计器各页首尾及表头，试用站导出要求登录。

**动态明细表的分页建议**　把“表头必须带首行”“含明细的续页重复列头”“长说明允许拆分”“签字格必须同页”分开。官方整组保留策略允许整页也放不下时继续拆分。对必须同页的控件，应单独检查，放不下时指出控件与原因。

**原始资料**　[清单](https://demo.stimulsoft.com/?seeAll#Net/SimpleList) · [首行约束](https://github.com/stimulsoft/Stimulsoft.Reports.Dashboards.User.Manual/blob/main/Report_Internals/Creating_Lists/KeepHeaderTogether_Property.md) · [重复表头](https://github.com/stimulsoft/Stimulsoft.Reports.Dashboards.User.Manual/blob/main/Report_Internals/Creating_Lists/PrintOnAllPages_Property.md) · [整组换页](https://github.com/stimulsoft/Stimulsoft.Reports.Dashboards.User.Manual/blob/main/Report_Internals/Groups/KeepGroupTogether_Property.md)

## 05　标题能显示，导出仍可能缺字

在试用设计器的 New → Order → Open 中，将 Text02 改成“示例采购记录 · 多行中文标题换行检查 · 末尾甲七”。保持标题宽度和右对齐不变，仅切换 **Shrink Font to Fit**。

| 对照项 | 固定宽度 | 开启缩小适应 |
| --- | --- | --- |
| 可提取的预览文本 | 标题完整 | 标题完整 |
| 肉眼观察 | 开头被裁切 | 首尾文字可见 |
| 字体检查 | 提示缺字 | 仍然提示缺字 |

检查器指出控件 Text02 所用的 Microsoft Sans Serif 缺少部分中文字形，还提示粗体可能需要模拟。改变字号能改善排版，但不能补全字体。

### 三种检查各自解决不同的问题

1. **内容完整性。** 核对字段、序号、段落首尾是否出现。仅做文字检索会漏掉这次裁切。
2. **视觉完整性。** 检查控件尺寸、文本可见范围、最小字号及重叠。固定区域优先允许换行或扩高，禁止无限缩小。
3. **输出环境。** 检查服务器字体、字形覆盖、字重和最终 PDF。浏览器能回退到可用字体，不能证明服务器输出相同。

**验证边界**　采购单一次长标题预览超时，改用另一份 Order 完成上述对照。检查器报告了字形风险，未取得修改后的中文 PDF，不能据此断言文件已出现方框。

**原始资料**　[在线设计器](https://designer.stimulsoft.com/) · [设计器入口与面板](https://github.com/stimulsoft/Stimulsoft.Reports.Dashboards.User.Manual/blob/main/Reports_Designer/index.md)

## 06　95 份模板揭示的复用单位

逐份读取官方 ASP.NET Core MVC 的 NET 8.0 / Web Demo / Reports 目录。95 份 .mrt 均可解析成 JSON，内部 ReportVersion 都为 2025.1.1。以下按“文件至少命中一次”统计，可重叠，仅描述该目录。

| 模板内的声明 | 份数 | 说明 |
| --- | ---: | --- |
| StiDataBand | 56 | 由数据逐条生成的明细带 |
| StiTable | 4 | 专门的表格对象。不能用此数推断只有 4 张表格型报表 |
| StiGroupHeaderBand | 9 | 由分组键划分的区域 |
| MasterComponent | 13 | 子明细应跟随哪个父区块重复 |
| StiCondition | 16 | 对数据施加条件格式等规则 |

Master-Detail-Subdetail 显示 65 页。验证了从第 1 页跳到第 65 页，未逐页检查。

**同一个循环支持不同版式。** SimpleGroup 和 TableSimpleGroup 都将客户按公司名排序、按首字符分组并计数。一份在明细带内放 4 个独立文本，另一份使用 1 行 4 列的表格。两种编辑方式可以共享遍历、分组、排序和合计。

**数据关系与版面关系分开。** 三级样例声明 5 个数据源、44 列和 4 组关联，使用 3 个明细带展示品类、产品、订单明细。首版可让业务端提供嵌套集合，模板只指定在哪个父区块下重复。分组键、是否显示、条件着色应独立。

**原始资料**　[样本目录](https://github.com/stimulsoft/Samples-Reports.WEB-for-ASP.NET-Core-MVC/tree/master/NET%208.0/Web%20Demo/Reports) · [自由明细](https://github.com/stimulsoft/Samples-Reports.WEB-for-ASP.NET-Core-MVC/blob/master/NET%208.0/Web%20Demo/Reports/SimpleGroup.mrt#L464-L630) · [表格明细](https://github.com/stimulsoft/Samples-Reports.WEB-for-ASP.NET-Core-MVC/blob/master/NET%208.0/Web%20Demo/Reports/TableSimpleGroup.mrt#L480-L646) · [三级关联](https://github.com/stimulsoft/Samples-Reports.WEB-for-ASP.NET-Core-MVC/blob/master/NET%208.0/Web%20Demo/Reports/MasterDetailSubdetail.mrt#L952-L1169) · [条件格式](https://github.com/stimulsoft/Samples-Reports.WEB-for-ASP.NET-Core-MVC/blob/master/NET%208.0/Web%20Demo/Reports/HighlightCondition.mrt#L529-L555)

## 07　“重置”以后，屏幕上是哪一份报表

官方 Selecting Country 样例允许查看全部国家或只看一个国家。取消 All countries，选择 Canada 并提交，清单从 3 页变成 1 页。再点 Reset 后，参数回到初始状态，已经生成的报表依旧只含加拿大的三条记录。

| 操作 | 输入面板 | 已渲染的结果 |
| --- | --- | --- |
| 打开样例 | 全部国家 | 3 页 |
| 选择加拿大并提交 | Canada | 1 页，3 条加拿大记录 |
| 仅重置，等待后复核 | 全部国家 | 仍是上次的 1 页 |
| 再次提交 | 全部国家 | 恢复 3 页 |

### 给自研查看器的建议

**输入中的条件和当前结果的条件要分别保存。** 工具栏显示“当前结果 · 加拿大 · 3 条”。输入变化后提示“条件已修改，尚未更新”，并提供“应用条件”。本次没有在两者不一致时实际点击导出，不能推断厂商导出了哪一组数据。

普通查询若允许导出当前结果，应把实际条件写进文件。受控单据只允许按已授权的版次和用途取件。若前端参数已经改动，优先阻止用户误取旧结果，并指明需要重新生成。

模板预览缓存、查询结果缓存和归档文件需要分开管理。短期结果关联用户及授权范围、参数、模板版本、数据快照和用途。缓存命中仍须核对当前权限，不能凭一个文件 ID 领取文件。

**原始资料**　[国家筛选](https://demo.stimulsoft.com/?seeAll#Net/ParametersSelectingCountry) · [查看器重新绑定数据](https://github.com/stimulsoft/Stimulsoft.Reports.Dashboards.Programming.Manual/blob/main/Reports_Web/ASP_NET_Core/Using_Web_Viewer/Connecting_Data.md) · [查看器缓存](https://github.com/stimulsoft/Stimulsoft.Reports.Dashboards.Programming.Manual/blob/main/Reports_Web/ASP_NET_Core/Using_Web_Viewer/Caching.md)

## 08　Web 设计器如何把控制权交给宿主

官方 MVC 示例把加载、预览、保存、查看和导出分配给不同操作。事件划分值得借鉴，企业业务系统还需自行实现鉴权、版本和归档。

### 设计阶段

| 入口 | 示例或手册行为 | 宿主应承担的工作 |
| --- | --- | --- |
| GetReport | 加载 MRT，示例清除模板中预置的数据连接 | 检查模板编辑权，返回字段定义、当前版本和可信资源 |
| DesignerEvent | 处理设计会话内的交互 | 校验会话归属，限制可用组件、连接和操作 |
| PreviewReport | 在准备报表前为本次预览注册数据 | 仅使用虚构或脱敏数据。预览不能形成正式审批证据 |
| SaveReport | 取编辑结果，示例转为 JSON 并返回消息 | 实际保存、并发检查、变更记录、重新打开复核，另设发布动作 |

**容易漏掉的一步。** 官方保存示例将模板写入局部变量后返回提示。只有重新打开并读到相应版本，才说明模板保存成功。设计器缓存过期可能使未保存编辑丢失。需要可恢复草稿，不能用会话缓存充当版本库。

### 查看与正式出件

交互查看器在 GetReport 绑定数据，ViewerEvent 接收后续操作。PreviewReport 在准备之前运行，GetPreviewReport 处理已准备好的结果。两者适合不同的时机。官方导出示例对 PDF 做了专门设置，其余格式仍有导出路径，隐藏菜单无法替代服务端格式校验。

**后台生成可独立运行。** 官方控制台示例按加载模板、渲染、导出 PDF 的顺序运行。需要存档时可以按指定版本和数据快照生成文件。历史下载应直接取回该份文件。

### 应保留的四类对象

| 对象 | 何时变化 | 保留规则 |
| --- | --- | --- |
| 可编辑草稿 | 作者每次保存时 | 保留作者、基于哪个版本及并发标识 |
| 已发布模板 | 发布或恢复旧版时 | 发布后不可覆盖，恢复产生新版本 |
| 预览结果 | 输入、参数或模板变化时 | 临时有效，明确样张身份 |
| 归档文件 | 对应业务动作生效时 | 关联业务版次、模板、生成环境和文件指纹 |

**原始资料**　[设计器绑定](https://github.com/stimulsoft/Samples-Reports.WEB-for-ASP.NET-Core-MVC/blob/master/NET%208.0/Connecting%20to%20Data%20from%20Code/Controllers/DesignerController.cs#L28-L65) · [保存示例](https://github.com/stimulsoft/Samples-Reports.WEB-for-ASP.NET-Core-MVC/blob/master/NET%208.0/Saving%20a%20Report%20Template%20in%20the%20Designer/Controllers/DesignerController.cs#L36-L53) · [预览事件](https://github.com/stimulsoft/Stimulsoft.Reports.Dashboards.Programming.Manual/blob/main/Reports_Web/ASP_NET_Core/Using_Web_Designer/Preview.md) · [设计器缓存](https://github.com/stimulsoft/Stimulsoft.Reports.Dashboards.Programming.Manual/blob/main/Reports_Web/ASP_NET_Core/Using_Web_Designer/Caching.md) · [导出处理](https://github.com/stimulsoft/Samples-Reports.WEB-for-ASP.NET-Core-MVC/blob/master/NET%208.0/Managing%20Report%20Printing%20and%20Exporting/Controllers/ViewerController.cs#L44-L71) · [控制台](https://github.com/stimulsoft/Samples-Reports.WEB-for-ASP.NET-Core-MVC/blob/master/NET%208.0/Rendering%20and%20Exporting%20a%20Report%20in%20the%20Console%20App/Program.cs#L23-L31)

## 09　WEB、VUE 和 JS 各自证明了什么

**“能在 Vue 页面里显示报表”与“有原生 Vue 设计器并由 .NET 负责出件”是两项验收。** 官方 Vue 示例仓库名中仍有 Reports.WEB，实际引用包和入口需要分开核实。

| 交付路径 | 本次核对的公开证据 | 仍要实测的部分 |
| --- | --- | --- |
| Reports.WEB | ASP.NET Core MVC 视图嵌入 StiNetCoreDesigner。所查 MVC 例程为 .NET 8，2026.4.4 包提供 net10.0 组件 | 本地 .NET 10 应用中的设计器、保存、鉴权、缓存及中文出件 |
| Reports.VUE | .NET 10 目录中 6 个示例均围绕 Viewer。Vue 监听 loaded、export，服务端处理 InitViewer、GetReport、ViewerEvent | 同一发行物下的 Vue 原生设计器入口和授权范围 |
| Reports.JS | 独立的 Vue 示例导入 Designer，公开了新建、预览、保存和退出事件 | 与 .NET 引擎交换模板后，字体、表达式、分页和打印是否一致 |

### 一个需要谨慎解释的冲突

[Reports.VUE 的 README](https://github.com/stimulsoft/Samples-Reports.WEB-for-ASP.NET-Vue#stimulsoft-reportsvue) 提到创建和编辑，2026.4.4 后端包说明文件还出现 StiVueDesigner。对应 Vue 前端分发清单和此次找到的六份 .NET 10 示例都只证实了查看器。不能据此承诺完整的原生 Vue 设计器，也不能断言厂商没有相关能力。可以直接找到 Vue Designer 的例子属于 Reports.JS。

### 对两种实施目标分别判断

**自研复用。** 参考设计会话、模板结构和事件划分，独立定义自己的数据接口。第一版不承诺读写 MRT。模板兼容还涉及样式、脚本、表达式、关联数据和分页行为。

**采购嵌入。** 若有项目明确需要成熟设计器，优先用同源的 ASP.NET Core 设计页与 .NET 出件做隔离验证。若要求纯 Vue 设计体验，再对照 JS 路线，多引擎间必须使用同一套样表回归。

### 许可影响产品形态

厂商开发许可对业务应用内嵌、再封装分发、独立设计器和竞争性产品有不同限制。公开示例不能视为引擎源码授权。运行时免版税不自动授予将组件装进自有 SDK 进行分发的权利。采购或再分发前需按具体合同和用途书面确认。本次不作法律认定。

**原始资料**　[WEB 视图](https://github.com/stimulsoft/Samples-Reports.WEB-for-ASP.NET-Core-MVC/blob/master/NET%208.0/Saving%20a%20Report%20Template%20in%20the%20Designer/Views/Designer/Index.cshtml#L7-L16) · [Web 包](https://www.nuget.org/packages/Stimulsoft.Reports.Web/2026.4.4) · [Vue 包](https://www.nuget.org/packages/Stimulsoft.Reports.Vue/2026.4.4) · [Vue 事件](https://github.com/stimulsoft/Samples-Reports.WEB-for-ASP.NET-Vue/blob/main/NET%2010.0/Using%20Viewer%20Events/ClientApp/src/app/App.vue#L28-L50) · [后端](https://github.com/stimulsoft/Samples-Reports.WEB-for-ASP.NET-Vue/blob/main/NET%2010.0/Using%20Viewer%20Events/Controllers/ViewerController.cs#L18-L48) · [JS 设计器](https://github.com/stimulsoft/Samples-Reports.JS-for-Vue.js/blob/main/src/Working%20with%20Designer%20and%20Viewer%20Settings%20and%20Events/Using%20Designer%20Events.vue#L1-L34) · [分发清单](https://github.com/stimulsoft/Samples-Reports.WEB-for-ASP.NET-Vue/blob/main/REDISTRIBUTABLES.md#L330-L351) · [开发者协议](https://www.stimulsoft.com/licenses/DLA-License.pdf)

## 10　把研究落实为两张能验收的样板

**先把文档排版、数据绑定和输出检查做成一个可复用模块。** 采用流式章节和局部表格。实施人员可在权限内改外观，业务系统决定谁能出件、使用哪版数据及什么内容不能改。

### 最小调用约定

| 输入或结果 | 必须包含的信息 |
| --- | --- |
| 已发布模板 | 模板编号与发布版本、版面分区、受控资源、每一块的分页规则 |
| 授权后的打印数据 | 稳定字段名、类型、单位与精度、嵌套明细。业务审批和签字信息由后端提供 |
| 生成结果 | PDF 或明确错误、页数、可定位的问题。失败指出区块、字段、原因及可执行建议 |

归档时由接入系统记录用途、模板版本、生成环境和文件指纹。相同用途、相同导出记录的预览、下载和打印使用同一份文件。

### 两张样板的验证顺序

**A · 通用采购单。** 生成 5 条及 91 条明细的版本。验证小数精度、重复表头、合计、参数更改和历史下载。

**B · 巡检报告。** 更换品牌和数据结构，用多层巡检项、连续中文说明和复核格验证动态分页。针对字体缺失和复核格超高分别设置可定位的失败用例。

| 验收问题 | 通过条件 |
| --- | --- |
| 模板能否复用 | 从 A 换到 B 只换数据映射和模板，公共代码中无项目名称、审批角色和专用文件号 |
| 输出是否可信 | 序号唯一且有序，续页能判断归属，显示精度可复核，中文无缺字、裁切和重叠 |
| 失败是否可处理 | 超高签字格、未绑定必填字段、缺失字体能定位。失败不记为正式文件成功 |
| 历史是否可信 | 切换模板后旧文件仍按原指纹下载。跨单访问被拒，缓存命中仍执行授权 |

**设计取舍。** 首版优先提供能独立完成日常修改的模板设计器。自由画布、固定底图套打、任意数据连接和集中式报表服务需要分别验证需求和成本。

**相关文档**　[同类产品调研](../comparison.md) · [TenonReport 产品定义](../../product.md)
