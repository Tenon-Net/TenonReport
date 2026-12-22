using TenonReport.Contracts;

namespace TenonReport.Engine.Binding;

internal abstract record BoundBlock(string BlockId, string Label);

internal sealed record BoundTitleBlock(
    string BlockId,
    string Label,
    string Text,
    float FontSizePt,
    bool Bold,
    TextAlign Align,
    bool KeepWithNext) : BoundBlock(BlockId, Label);

internal sealed record BoundParagraphBlock(
    string BlockId,
    string Label,
    string Text,
    float FontSizePt,
    float LineHeightMultiplier,
    bool KeepWithNext) : BoundBlock(BlockId, Label);

internal sealed record BoundFieldGridEntry(string ItemId, string FieldKey, string Label, string Value);

internal sealed record BoundFieldGridBlock(
    string BlockId,
    string Label,
    int Columns,
    float FontSizePt,
    IReadOnlyList<BoundFieldGridEntry> Entries) : BoundBlock(BlockId, Label);

internal sealed record BoundTableCell(string ColumnId, string FieldKey, string Text, TextAlign Align, bool AllowRowSplit, string? ContinuationPrefix);

internal sealed record BoundTableRow(string RecordKey, IReadOnlyList<BoundTableCell> Cells);

internal sealed record BoundTableSummaryCell(string ColumnId, string Text, TextAlign Align);

internal sealed record BoundTableBlock(
    string BlockId,
    string Label,
    TableBlock Definition,
    IReadOnlyList<BoundTableRow> Rows,
    IReadOnlyList<BoundTableSummaryCell> SummaryCells) : BoundBlock(BlockId, Label);

internal sealed record BoundSignatureEntry(string Name, string Department, string Date);

internal sealed record BoundSignatureSlot(
    string SlotId,
    string RoleTitle,
    string NameText,
    string DateText,
    float MinHeightMm,
    bool IsMultiEntry,
    IReadOnlyList<BoundSignatureEntry> Entries,
    string? BlankHint,
    SignatureSlotPlacement Placement);

internal sealed record BoundSignatureGridBlock(
    string BlockId,
    string Label,
    int Columns,
    float FontSizePt,
    KeepTogetherMode KeepTogether,
    IReadOnlyList<BoundSignatureSlot> Slots,
    SignatureLayoutMode LayoutMode,
    string? HeaderText,
    float LeftColumnWeight,
    float RightColumnWeight,
    int LeftColumns,
    int RightColumns) : BoundBlock(BlockId, Label);

internal sealed record BoundImageBlock(
    string BlockId,
    string Label,
    bool HasImage,
    byte[]? ImageBytes,
    int IntrinsicWidth,
    int IntrinsicHeight,
    float WidthMm,
    float HeightMm,
    TextAlign Align,
    string? CaptionText,
    float CaptionFontSizePt) : BoundBlock(BlockId, Label);

internal sealed record BoundCheckOption(string OptionKey, string Label, bool Checked);

internal sealed record BoundCheckGroupBlock(
    string BlockId,
    string Label,
    string FieldKey,
    int Columns,
    float FontSizePt,
    IReadOnlyList<BoundCheckOption> Options) : BoundBlock(BlockId, Label);

internal sealed record BoundGroupInstance(
    string RecordKey,
    string? HeaderText,
    string? FooterText,
    IReadOnlyList<BoundBlock> Children);

internal sealed record BoundGroupBlock(
    string BlockId,
    string Label,
    GroupBlock Definition,
    IReadOnlyList<BoundGroupInstance> Instances) : BoundBlock(BlockId, Label);

internal sealed record BoundBarcodeBlock(
    string BlockId,
    string Label,
    BarcodeSymbology Symbology,
    bool HasValue,
    string? PayloadText,
    bool[]? Bars1D,
    bool[,]? Matrix2D,
    int QuietZoneModules,
    float WidthMm,
    float HeightMm,
    TextAlign Align,
    bool ShowValueText,
    float ValueFontSizePt,
    string? CaptionText,
    float CaptionFontSizePt) : BoundBlock(BlockId, Label);

internal sealed record BoundBandSegment(
    string ColumnId,
    string RegionLabel,
    TextAlign Align,
    IReadOnlyList<BandTemplateToken> Tokens);

internal sealed record BoundHeaderFooterBand(
    string BandId,
    string BandLabel,
    float FontSizePt,
    float HeightMm,
    IReadOnlyList<BoundBandSegment> Segments);

internal sealed record BoundDocument(
    ReportTemplate Template,
    IReadOnlyList<BoundBlock> Blocks,
    BoundHeaderFooterBand? Header = null,
    BoundHeaderFooterBand? Footer = null);
