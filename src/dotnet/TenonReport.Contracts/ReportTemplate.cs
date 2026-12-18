using System.Text.Json.Serialization;

namespace TenonReport.Contracts;

public sealed record ReportTemplate
{
    public string SchemaVersion { get; init; } = "1.0";
    public required string TemplateKey { get; init; }
    public required string Name { get; init; }
    public PageSettings Page { get; init; } = new();
    public HeaderFooterBand? Header { get; init; }
    public HeaderFooterBand? Footer { get; init; }
    public IReadOnlyList<ReportBlock> Blocks { get; init; } = [];
}

public sealed record PageSettings
{
    public float WidthMm { get; init; } = 210f;
    public float HeightMm { get; init; } = 297f;
    public PageOrientation Orientation { get; init; } = PageOrientation.Portrait;
    public float MarginTopMm { get; init; } = 14f;
    public float MarginRightMm { get; init; } = 14f;
    public float MarginBottomMm { get; init; } = 16f;
    public float MarginLeftMm { get; init; } = 14f;
    public string FontKey { get; init; } = "default-cjk";
}

public sealed record HeaderFooterBand
{
    public string? LeftText { get; init; }
    public string? CenterText { get; init; }
    public string? RightText { get; init; }
    public float FontSizePt { get; init; } = 8.5f;
    public float HeightMm { get; init; } = 8f;
}

public sealed record FieldFormatOptions
{
    public int? Decimals { get; init; }
    public bool UseGrouping { get; init; }
    public string? Prefix { get; init; }
    public string? Unit { get; init; }
}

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
    public required string BlockId { get; init; }
    public required string Label { get; init; }
}

public sealed record TitleBlock : ReportBlock
{
    public required string TextTemplate { get; init; }
    public float FontSizePt { get; init; } = 16f;
    public bool Bold { get; init; } = true;
    public TextAlign Align { get; init; } = TextAlign.Center;
    public bool KeepWithNext { get; init; } = true;
}

public sealed record ParagraphBlock : ReportBlock
{
    public required string TextTemplate { get; init; }
    public float FontSizePt { get; init; } = 10f;
    public float LineHeightMultiplier { get; init; } = 1.4f;
    public bool KeepWithNext { get; init; }
}

public sealed record FieldGridItem
{
    public required string ItemId { get; init; }
    public required string Label { get; init; }
    public required string FieldKey { get; init; }
    public bool Required { get; init; }
    public FieldFormatOptions? Format { get; init; }
}

public sealed record FieldGridBlock : ReportBlock
{
    public int Columns { get; init; } = 2;
    public float FontSizePt { get; init; } = 9.5f;
    public IReadOnlyList<FieldGridItem> Items { get; init; } = [];
}

public sealed record TableColumn
{
    public required string ColumnId { get; init; }
    public required string HeaderText { get; init; }
    public required string FieldKey { get; init; }
    public float WidthWeight { get; init; } = 1f;
    public TextAlign Align { get; init; } = TextAlign.Left;
    public bool Required { get; init; }
    public FieldFormatOptions? Format { get; init; }
    public bool AllowRowSplit { get; init; }
    public string? ContinuationPrefixTemplate { get; init; }
}

public sealed record TableSummaryCell
{
    public required string ColumnId { get; init; }
    public string? Label { get; init; }
    public string? FieldKey { get; init; }
    public TextAlign Align { get; init; } = TextAlign.Right;
    public FieldFormatOptions? Format { get; init; }
}

public sealed record TableBlock : ReportBlock
{
    public required string DatasetKey { get; init; }
    public string? RowKeyField { get; init; }
    public bool ShowRowNumber { get; init; }
    public bool RepeatHeaderOnPages { get; init; } = true;
    public bool KeepHeaderWithFirstRow { get; init; } = true;
    public float FontSizePt { get; init; } = 9f;
    public float HeaderFontSizePt { get; init; } = 9f;
    public string EmptyText { get; init; } = "暂无明细数据";
    public IReadOnlyList<TableColumn> Columns { get; init; } = [];
    public IReadOnlyList<TableSummaryCell> SummaryCells { get; init; } = [];
}

public sealed record SignatureSlot
{
    public required string SlotId { get; init; }
    public required string RoleTitle { get; init; }
    public string? NameFieldKey { get; init; }
    public string? DateFieldKey { get; init; }
    public float MinHeightMm { get; init; } = 24f;
    public string? EntriesFieldKey { get; init; }
    public string? EntryNameField { get; init; }
    public string? EntryDepartmentField { get; init; }
    public string? EntryDateField { get; init; }
    public string? BlankHint { get; init; }
    public SignatureSlotPlacement Placement { get; init; } = SignatureSlotPlacement.Auto;
}

public sealed record SignatureGridBlock : ReportBlock
{
    public int Columns { get; init; } = 3;
    public float FontSizePt { get; init; } = 9.5f;
    public KeepTogetherMode KeepTogether { get; init; } = KeepTogetherMode.Required;
    public IReadOnlyList<SignatureSlot> Slots { get; init; } = [];
    public SignatureLayoutMode LayoutMode { get; init; } = SignatureLayoutMode.Grid;
    public string? HeaderTextTemplate { get; init; }
    public float LeftColumnWeight { get; init; } = 1f;
    public float RightColumnWeight { get; init; } = 1f;
    public int LeftColumns { get; init; } = 1;
    public int RightColumns { get; init; } = 1;
}

/// <summary>受控图片区块：只能通过宿主在 RenderRequest.Resources 中授权的资源键加载位图。</summary>
public sealed record ImageBlock : ReportBlock
{
    public string? ResourceKey { get; init; }
    public string? ResourceKeyField { get; init; }
    public string? AltText { get; init; }
    public float WidthMm { get; init; } = 40f;
    public float HeightMm { get; init; } = 24f;
    public TextAlign Align { get; init; } = TextAlign.Left;
    public bool Required { get; init; } = true;
    public string? CaptionTemplate { get; init; }
    public float CaptionFontSizePt { get; init; } = 8.5f;
}

public sealed record CheckOption
{
    public required string OptionKey { get; init; }
    public required string Label { get; init; }
}

/// <summary>勾选组区块：支持单选（字符串/布尔）与多选（逗号分隔字符串或字符串数组），矢量绘制复选框。</summary>
public sealed record CheckGroupBlock : ReportBlock
{
    public required string FieldKey { get; init; }
    public int Columns { get; init; } = 3;
    public float FontSizePt { get; init; } = 9.5f;
    public bool Required { get; init; }
    public IReadOnlyList<CheckOption> Options { get; init; } = [];
}

/// <summary>分组区块：绑定集合字段并建立嵌套词法作用域，支持分组头/尾、防孤立分组头与续页重复分组头。</summary>
public sealed record GroupBlock : ReportBlock
{
    public required string DatasetKey { get; init; }
    public string? GroupKeyField { get; init; }
    public string? HeaderTemplate { get; init; }
    public string? FooterTemplate { get; init; }
    public float HeaderFontSizePt { get; init; } = 11.5f;
    public float FooterFontSizePt { get; init; } = 9.5f;
    public bool KeepHeaderWithFirstChild { get; init; } = true;
    public bool RepeatHeaderOnPages { get; init; } = true;
    public string? ContinuationSuffix { get; init; } = "（续）";
    public string EmptyText { get; init; } = "暂无分组数据";
    public IReadOnlyList<ReportBlock> Children { get; init; } = [];
}

/// <summary>受控矢量条码/二维码区块：支持直接绑定标量字符串字段或占位符文本模板，以纯矢量矩形输出至 PDF。</summary>
public sealed record BarcodeBlock : ReportBlock
{
    public BarcodeSymbology Symbology { get; init; } = BarcodeSymbology.Code128;
    public string? FieldKey { get; init; }
    public string? ValueTemplate { get; init; }
    public float WidthMm { get; init; } = 60f;
    public float HeightMm { get; init; } = 18f;
    public TextAlign Align { get; init; } = TextAlign.Left;
    public bool Required { get; init; } = true;
    public bool ShowValueText { get; init; } = true;
    public float ValueFontSizePt { get; init; } = 8.5f;
    public int? QuietZoneModules { get; init; }
    public QrErrorCorrectionLevel QrEccLevel { get; init; } = QrErrorCorrectionLevel.M;
    public string? CaptionTemplate { get; init; }
    public float CaptionFontSizePt { get; init; } = 8.5f;
}
