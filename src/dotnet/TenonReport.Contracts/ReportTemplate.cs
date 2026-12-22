using System.Text.Json.Serialization;

namespace TenonReport.Contracts;

/// <summary>通用报表模板根契约。</summary>
public sealed record ReportTemplate
{
    /// <summary>模板 Schema 格式版本，当前版本为 <c>"1.0"</c>。</summary>
    public string SchemaVersion { get; init; } = "1.0";
    /// <summary>模板唯一键。</summary>
    public required string TemplateKey { get; init; }
    /// <summary>模板展示名称。</summary>
    public required string Name { get; init; }
    /// <summary>纸张尺寸、方向、边距与默认字体配置。</summary>
    public PageSettings Page { get; init; } = new();
    /// <summary>可选页眉三栏区域配置。</summary>
    public HeaderFooterBand? Header { get; init; }
    /// <summary>可选页脚三栏区域配置。</summary>
    public HeaderFooterBand? Footer { get; init; }
    /// <summary>正文区块有序集合。</summary>
    public IReadOnlyList<ReportBlock> Blocks { get; init; } = [];
}

/// <summary>页面纸张规格与默认字体设置（尺寸与边距单位均为毫米 mm）。</summary>
public sealed record PageSettings
{
    /// <summary>纸张宽度（mm），受控范围 20 ~ 2000，默认 A4 宽度 210。</summary>
    public float WidthMm { get; init; } = 210f;
    /// <summary>纸张高度（mm），受控范围 20 ~ 2000，默认 A4 高度 297。</summary>
    public float HeightMm { get; init; } = 297f;
    /// <summary>纸张方向（纵向或横向）。</summary>
    public PageOrientation Orientation { get; init; } = PageOrientation.Portrait;
    /// <summary>上边距（mm）。</summary>
    public float MarginTopMm { get; init; } = 14f;
    /// <summary>右边距（mm）。</summary>
    public float MarginRightMm { get; init; } = 14f;
    /// <summary>下边距（mm）。</summary>
    public float MarginBottomMm { get; init; } = 16f;
    /// <summary>左边距（mm）。</summary>
    public float MarginLeftMm { get; init; } = 14f;
    /// <summary>默认逻辑字体键，需与宿主字体注册表匹配。</summary>
    public string FontKey { get; init; } = "default-cjk";
}

/// <summary>页眉或页脚三栏配置，支持根级字段占位符及 <c>{page}</c> / <c>{totalPages}</c> 页码变量。</summary>
public sealed record HeaderFooterBand
{
    /// <summary>左侧文本模板。</summary>
    public string? LeftText { get; init; }
    /// <summary>中间文本模板。</summary>
    public string? CenterText { get; init; }
    /// <summary>右侧文本模板。</summary>
    public string? RightText { get; init; }
    /// <summary>字号（pt），默认 8.5 pt。</summary>
    public float FontSizePt { get; init; } = 8.5f;
    /// <summary>保留区域高度（mm），默认 8 mm。</summary>
    public float HeightMm { get; init; } = 8f;
}

/// <summary>字段值格式化选项。</summary>
public sealed record FieldFormatOptions
{
    /// <summary>数值保留小数位数（按不变区域十进制四舍五入）。</summary>
    public int? Decimals { get; init; }
    /// <summary>是否启用千分位分组符。</summary>
    public bool UseGrouping { get; init; }
    /// <summary>可选前缀文本（如货币符号）。</summary>
    public string? Prefix { get; init; }
    /// <summary>可选后缀单位文本。</summary>
    public string? Unit { get; init; }
}

/// <summary>报表区块多态基类，JSON 中通过 <c>kind</c> 判别器区分具体类型。</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(TitleBlock), "title")]
[JsonDerivedType(typeof(ParagraphBlock), "paragraph")]
[JsonDerivedType(typeof(FieldGridBlock), "fieldGrid")]
[JsonDerivedType(typeof(TableBlock), "table")]
[JsonDerivedType(typeof(SignatureGridBlock), "signatureGrid")]
[JsonDerivedType(typeof(ImageBlock), "image")]
[JsonDerivedType(typeof(CheckGroupBlock), "checkGroup")]
[JsonDerivedType(typeof(GroupBlock), "group")]
[JsonDerivedType(typeof(BarcodeBlock), "barcode")]
public abstract record ReportBlock
{
    /// <summary>模板内稳定且唯一的区块标识。</summary>
    public required string BlockId { get; init; }
    /// <summary>区块在设计器与诊断提示中的展示名称。</summary>
    public required string Label { get; init; }
}

/// <summary>标题区块，支持字段占位符与防孤行。</summary>
public sealed record TitleBlock : ReportBlock
{
    /// <summary>标题文本模板，支持 <c>{{fieldKey}}</c> 占位符。</summary>
    public required string TextTemplate { get; init; }
    /// <summary>字号（pt），默认 16 pt。</summary>
    public float FontSizePt { get; init; } = 16f;
    /// <summary>保留字段（预留供后续多字重字体注册支持；当前引擎禁用伪粗体以避免 PDF Type3 降级，不产生字重视觉差异）。</summary>
    public bool Bold { get; init; } = true;
    /// <summary>水平对齐方式。</summary>
    public TextAlign Align { get; init; } = TextAlign.Center;
    /// <summary>是否与紧随其后的区块首段保持同页。</summary>
    public bool KeepWithNext { get; init; } = true;
}

/// <summary>多行段落区块，支持字段插值与自动折行。</summary>
public sealed record ParagraphBlock : ReportBlock
{
    /// <summary>段落文本模板，支持 <c>{{fieldKey}}</c> 占位符。</summary>
    public required string TextTemplate { get; init; }
    /// <summary>字号（pt），默认 10 pt。</summary>
    public float FontSizePt { get; init; } = 10f;
    /// <summary>行高倍率，默认 1.4 倍。</summary>
    public float LineHeightMultiplier { get; init; } = 1.4f;
    /// <summary>是否尽量将末行与后继区块首段保持同页。</summary>
    public bool KeepWithNext { get; init; }
}

/// <summary>主表字段网格中的单个键值项。</summary>
public sealed record FieldGridItem
{
    /// <summary>网格项稳定标识。</summary>
    public required string ItemId { get; init; }
    /// <summary>字段前置标签文字。</summary>
    public required string Label { get; init; }
    /// <summary>绑定的标量字段键。</summary>
    public required string FieldKey { get; init; }
    /// <summary>是否必填（目录声明必填时不可降级）。</summary>
    public bool Required { get; init; }
    /// <summary>可选显示格式配置。</summary>
    public FieldFormatOptions? Format { get; init; }
}

/// <summary>主表键值网格区块，按多列展示单值字段。</summary>
public sealed record FieldGridBlock : ReportBlock
{
    /// <summary>每行列数，默认 2 列。</summary>
    public int Columns { get; init; } = 2;
    /// <summary>字号（pt），默认 9.5 pt。</summary>
    public float FontSizePt { get; init; } = 9.5f;
    /// <summary>网格项集合。</summary>
    public IReadOnlyList<FieldGridItem> Items { get; init; } = [];
}

/// <summary>明细表列定义。</summary>
public sealed record TableColumn
{
    /// <summary>列稳定标识，脱离易变的列索引位置。</summary>
    public required string ColumnId { get; init; }
    /// <summary>列头文字。</summary>
    public required string HeaderText { get; init; }
    /// <summary>绑定的集合元素字段键（或系统行号 <c>@rowNumber</c>）。</summary>
    public required string FieldKey { get; init; }
    /// <summary>相对列宽权重，默认 1。</summary>
    public float WidthWeight { get; init; } = 1f;
    /// <summary>单元格水平对齐方式。</summary>
    public TextAlign Align { get; init; } = TextAlign.Left;
    /// <summary>是否必填。</summary>
    public bool Required { get; init; }
    /// <summary>可选显示格式配置。</summary>
    public FieldFormatOptions? Format { get; init; }
    /// <summary>长文本超出当前页剩余高度时是否允许跨页续排。</summary>
    public bool AllowRowSplit { get; init; }
    /// <summary>跨页续排时插入到单元格顶部的续行提示模板，支持 <c>{rowKey}</c> 与 <c>{rowNumber}</c>。</summary>
    public string? ContinuationPrefixTemplate { get; init; }
}

/// <summary>明细表表尾汇总单元格定义。</summary>
public sealed record TableSummaryCell
{
    /// <summary>对应的目标列标识。</summary>
    public required string ColumnId { get; init; }
    /// <summary>可选静态标签前缀。</summary>
    public string? Label { get; init; }
    /// <summary>可选绑定的汇总标量字段键。</summary>
    public string? FieldKey { get; init; }
    /// <summary>水平对齐方式，默认右对齐。</summary>
    public TextAlign Align { get; init; } = TextAlign.Right;
    /// <summary>可选数值格式配置。</summary>
    public FieldFormatOptions? Format { get; init; }
}

/// <summary>可跨页重复表头的明细表区块。</summary>
public sealed record TableBlock : ReportBlock
{
    /// <summary>绑定的集合字段键。</summary>
    public required string DatasetKey { get; init; }
    /// <summary>可选稳定记录键字段名；为空时回退使用行号。</summary>
    public string? RowKeyField { get; init; }
    /// <summary>兼容预留字段；当前引擎仅根据列中显式声明的 <c>@rowNumber</c> 输出行号。</summary>
    public bool ShowRowNumber { get; init; }
    /// <summary>跨页后是否重复输出表头行，默认开启。</summary>
    public bool RepeatHeaderOnPages { get; init; } = true;
    /// <summary>表头是否至少携带首行同页排布，默认开启。</summary>
    public bool KeepHeaderWithFirstRow { get; init; } = true;
    /// <summary>表体字号（pt），默认 9 pt。</summary>
    public float FontSizePt { get; init; } = 9f;
    /// <summary>表头字号（pt），默认 9 pt。</summary>
    public float HeaderFontSizePt { get; init; } = 9f;
    /// <summary>空集合时显示的占位说明文本。</summary>
    public string EmptyText { get; init; } = "暂无明细数据";
    /// <summary>列定义集合。</summary>
    public IReadOnlyList<TableColumn> Columns { get; init; } = [];
    /// <summary>可选表尾汇总单元格集合。</summary>
    public IReadOnlyList<TableSummaryCell> SummaryCells { get; init; } = [];
}

/// <summary>签字复核区中的单个签字格定义；单人字段与多人集合字段（<see cref="EntriesFieldKey"/>）互斥。</summary>
public sealed record SignatureSlot
{
    /// <summary>签字格稳定标识。</summary>
    public required string SlotId { get; init; }
    /// <summary>签字角色标题。</summary>
    public required string RoleTitle { get; init; }
    /// <summary>单人模式姓名字段键。</summary>
    public string? NameFieldKey { get; init; }
    /// <summary>单人模式日期字段键。</summary>
    public string? DateFieldKey { get; init; }
    /// <summary>签字格最小高度（mm），默认 24 mm。</summary>
    public float MinHeightMm { get; init; } = 24f;
    /// <summary>多人签署集合字段键（与 <see cref="NameFieldKey"/> / <see cref="DateFieldKey"/> 互斥）。</summary>
    public string? EntriesFieldKey { get; init; }
    /// <summary>多人签署集合元素的姓名子字段键。</summary>
    public string? EntryNameField { get; init; }
    /// <summary>多人签署集合元素的部门子字段键。</summary>
    public string? EntryDepartmentField { get; init; }
    /// <summary>多人签署集合元素的日期子字段键。</summary>
    public string? EntryDateField { get; init; }
    /// <summary>多人集合为空或待签时显示的留白提示文本。</summary>
    public string? BlankHint { get; init; }
    /// <summary>组合分栏布局下该槽位所在区域，默认 <see cref="SignatureSlotPlacement.Auto"/>。</summary>
    public SignatureSlotPlacement Placement { get; init; } = SignatureSlotPlacement.Auto;
}

/// <summary>签字复核区区块，支持普通网格与顶部/左右分栏组合模式。</summary>
public sealed record SignatureGridBlock : ReportBlock
{
    /// <summary>网格模式列数，默认 3 列。</summary>
    public int Columns { get; init; } = 3;
    /// <summary>字号（pt），默认 9.5 pt。</summary>
    public float FontSizePt { get; init; } = 9.5f;
    /// <summary>跨页保持完整性策略，默认 <see cref="KeepTogetherMode.Required"/>。</summary>
    public KeepTogetherMode KeepTogether { get; init; } = KeepTogetherMode.Required;
    /// <summary>签字格集合。</summary>
    public IReadOnlyList<SignatureSlot> Slots { get; init; } = [];
    /// <summary>布局模式，默认 <see cref="SignatureLayoutMode.Grid"/>。</summary>
    public SignatureLayoutMode LayoutMode { get; init; } = SignatureLayoutMode.Grid;
    /// <summary>可选顶部声明文本模板，支持字段占位符。</summary>
    public string? HeaderTextTemplate { get; init; }
    /// <summary>分栏模式下左栏相对宽度权重。</summary>
    public float LeftColumnWeight { get; init; } = 1f;
    /// <summary>分栏模式下右栏相对宽度权重。</summary>
    public float RightColumnWeight { get; init; } = 1f;
    /// <summary>分栏模式下左栏内部列数。</summary>
    public int LeftColumns { get; init; } = 1;
    /// <summary>分栏模式下右栏内部列数。</summary>
    public int RightColumns { get; init; } = 1;
}

/// <summary>受控图片区块：只能通过宿主在 RenderRequest.Resources 中授权的资源键加载位图。</summary>
public sealed record ImageBlock : ReportBlock
{
    /// <summary>静态授权资源键（与 <see cref="ResourceKeyField"/> 互斥）。</summary>
    public string? ResourceKey { get; init; }
    /// <summary>动态读取授权资源键的字段名（与 <see cref="ResourceKey"/> 互斥）。</summary>
    public string? ResourceKeyField { get; init; }
    /// <summary>保留替代文本字段；当前 PDF 渲染尚未输出结构化 Alt 属性。</summary>
    public string? AltText { get; init; }
    /// <summary>渲染区域宽度（mm），默认 40 mm。</summary>
    public float WidthMm { get; init; } = 40f;
    /// <summary>渲染区域高度（mm），默认 24 mm。</summary>
    public float HeightMm { get; init; } = 24f;
    /// <summary>水平对齐方式。</summary>
    public TextAlign Align { get; init; } = TextAlign.Left;
    /// <summary>是否必填。</summary>
    public bool Required { get; init; } = true;
    /// <summary>可选图片下方图注模板。</summary>
    public string? CaptionTemplate { get; init; }
    /// <summary>图注字号（pt），默认 8.5 pt。</summary>
    public float CaptionFontSizePt { get; init; } = 8.5f;
}

/// <summary>勾选组选项定义。</summary>
public sealed record CheckOption
{
    /// <summary>选项值键，用于与运行时数据匹配。</summary>
    public required string OptionKey { get; init; }
    /// <summary>选项显示标签。</summary>
    public required string Label { get; init; }
}

/// <summary>勾选组区块：支持单选（字符串/布尔）与多选（逗号分隔字符串或字符串数组），矢量绘制复选框。</summary>
public sealed record CheckGroupBlock : ReportBlock
{
    /// <summary>绑定的数据字段键。</summary>
    public required string FieldKey { get; init; }
    /// <summary>每行排布的选项列数，默认 3 列。</summary>
    public int Columns { get; init; } = 3;
    /// <summary>字号（pt），默认 9.5 pt。</summary>
    public float FontSizePt { get; init; } = 9.5f;
    /// <summary>是否必填。</summary>
    public bool Required { get; init; }
    /// <summary>候选项集合。</summary>
    public IReadOnlyList<CheckOption> Options { get; init; } = [];
}

/// <summary>分组区块：绑定集合字段并建立嵌套词法作用域，支持分组头/尾、防孤立分组头与续页重复分组头。</summary>
public sealed record GroupBlock : ReportBlock
{
    /// <summary>绑定的集合字段键。</summary>
    public required string DatasetKey { get; init; }
    /// <summary>可选稳定分组键字段名；为空时回退使用组号。</summary>
    public string? GroupKeyField { get; init; }
    /// <summary>可选分组头文本模板，支持 <c>{{@groupNumber}}</c> 及作用域字段。</summary>
    public string? HeaderTemplate { get; init; }
    /// <summary>可选分组尾文本模板。</summary>
    public string? FooterTemplate { get; init; }
    /// <summary>分组头字号（pt），默认 11.5 pt。</summary>
    public float HeaderFontSizePt { get; init; } = 11.5f;
    /// <summary>分组尾字号（pt），默认 9.5 pt。</summary>
    public float FooterFontSizePt { get; init; } = 9.5f;
    /// <summary>是否要求分组头至少与首个子区块首段保持同页，默认开启。</summary>
    public bool KeepHeaderWithFirstChild { get; init; } = true;
    /// <summary>跨页后是否重复输出分组头，默认开启。</summary>
    public bool RepeatHeaderOnPages { get; init; } = true;
    /// <summary>续页重复分组头时追加的后缀文字，默认 <c>"（续）"</c>。</summary>
    public string? ContinuationSuffix { get; init; } = "（续）";
    /// <summary>空集合时显示的占位说明文本。</summary>
    public string EmptyText { get; init; } = "暂无分组数据";
    /// <summary>分组内嵌套子区块集合。</summary>
    public IReadOnlyList<ReportBlock> Children { get; init; } = [];
}

/// <summary>受控矢量条码/二维码区块：支持直接绑定标量字符串字段或占位符文本模板，以纯矢量矩形输出至 PDF。</summary>
public sealed record BarcodeBlock : ReportBlock
{
    /// <summary>条码或二维码制式，默认 <see cref="BarcodeSymbology.Code128"/>。</summary>
    public BarcodeSymbology Symbology { get; init; } = BarcodeSymbology.Code128;
    /// <summary>绑定的标量字符串字段键（与 <see cref="ValueTemplate"/> 互斥）。</summary>
    public string? FieldKey { get; init; }
    /// <summary>编码内容占位符模板（与 <see cref="FieldKey"/> 互斥）。</summary>
    public string? ValueTemplate { get; init; }
    /// <summary>目标绘制宽度（mm），默认 60 mm。</summary>
    public float WidthMm { get; init; } = 60f;
    /// <summary>目标绘制高度（mm），默认 18 mm。</summary>
    public float HeightMm { get; init; } = 18f;
    /// <summary>水平对齐方式。</summary>
    public TextAlign Align { get; init; } = TextAlign.Left;
    /// <summary>是否必填。</summary>
    public bool Required { get; init; } = true;
    /// <summary>是否在条码下方显示人眼可读原文。</summary>
    public bool ShowValueText { get; init; } = true;
    /// <summary>可读原文字号（pt），默认 8.5 pt。</summary>
    public float ValueFontSizePt { get; init; } = 8.5f;
    /// <summary>静区宽度（以模块数为单位）；未指定时按制式取默认值（Code128=10，QR=4）。</summary>
    public int? QuietZoneModules { get; init; }
    /// <summary>QR 二维码容错等级，默认 <see cref="QrErrorCorrectionLevel.M"/>。</summary>
    public QrErrorCorrectionLevel QrEccLevel { get; init; } = QrErrorCorrectionLevel.M;
    /// <summary>可选图注模板。</summary>
    public string? CaptionTemplate { get; init; }
    /// <summary>图注字号（pt），默认 8.5 pt。</summary>
    public float CaptionFontSizePt { get; init; } = 8.5f;
}
