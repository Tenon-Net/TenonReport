using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SkiaSharp;
using TenonReport.Contracts;
using TenonReport.Engine.Rendering;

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

internal sealed partial class DataBinder
{
    private static readonly string[] DateOnlyFormats =
    [
        "yyyy-MM-dd",
        "yyyy/MM/dd"
    ];

    private static readonly string[] PlainDateTimeFormats =
    [
        "yyyy-MM-dd HH:mm",
        "yyyy-MM-dd HH:mm:ss",
        "yyyy-MM-dd HH:mm:ss.FFFFFFF",
        "yyyy/MM/dd HH:mm",
        "yyyy/MM/dd HH:mm:ss",
        "yyyy/MM/dd HH:mm:ss.FFFFFFF"
    ];

    private static readonly string[] IsoLocalDateTimeFormats =
    [
        "yyyy-MM-dd'T'HH:mm",
        "yyyy-MM-dd'T'HH:mm:ss",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF"
    ];

    private static readonly string[] IsoUtcDateTimeFormats =
    [
        "yyyy-MM-dd'T'HH:mm'Z'",
        "yyyy-MM-dd'T'HH:mm:ss'Z'",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'",
        "yyyy-MM-dd'T'HH:mm'z'",
        "yyyy-MM-dd'T'HH:mm:ss'z'",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'z'",
        "yyyy-MM-dd HH:mm'Z'",
        "yyyy-MM-dd HH:mm:ss'Z'",
        "yyyy-MM-dd HH:mm:ss.FFFFFFF'Z'"
    ];

    private static readonly string[] IsoOffsetDateTimeFormats =
    [
        "yyyy-MM-dd'T'HH:mmzzz",
        "yyyy-MM-dd'T'HH:mm:sszzz",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz",
        "yyyy-MM-dd HH:mmzzz",
        "yyyy-MM-dd HH:mm:sszzz",
        "yyyy-MM-dd HH:mm:ss.FFFFFFFzzz"
    ];

    /// <summary>严格的十进制数字字符串（可选正负号 + 数字与至多一个小数点，禁止千分位逗号或区域符号）。</summary>
    [GeneratedRegex(@"^[+-]?(?:\d+(?:\.\d+)?|\.\d+)$", RegexOptions.Compiled)]
    private static partial Regex StrictDecimalStringRegex();

    public BoundDocument Bind(
        ReportTemplate template,
        JsonElement rootData,
        DataCatalog? catalog,
        IReadOnlyDictionary<string, byte[]>? resources,
        List<RenderDiagnostic> diagnostics,
        BindingMode mode = BindingMode.Compatible)
    {
        if (template.SchemaVersion != "1.0")
        {
            diagnostics.Add(new RenderDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = DiagnosticCode.INVALID_SCHEMA,
                Stage = RenderStage.Schema,
                Message = $"不支持的模板格式版本 '{template.SchemaVersion}'，当前引擎仅支持 '1.0'。"
            });
            return new BoundDocument(template, []);
        }

        TemplateValidator.Validate(template, catalog, diagnostics, mode);
        if (diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
        {
            return new BoundDocument(template, []);
        }

        if (rootData.ValueKind != JsonValueKind.Object)
        {
            diagnostics.Add(new RenderDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = DiagnosticCode.FIELD_TYPE_MISMATCH,
                Stage = RenderStage.Binding,
                Message = "打印数据根节点必须是 JSON 对象。"
            });
            return new BoundDocument(template, []);
        }

        IReadOnlyList<Dictionary<string, FieldDescriptor>>? rootCatalogStack = catalog is null
            ? null
            : [TemplateValidator.IndexFields(catalog.Fields)];

        var boundHeader = BindBand(template.Header, "page-header", "页眉", rootData, rootCatalogStack, mode, diagnostics);
        var boundFooter = BindBand(template.Footer, "page-footer", "页脚", rootData, rootCatalogStack, mode, diagnostics);

        var boundBlocks = BindBlockList(
            template.Blocks,
            [rootData],
            rootCatalogStack,
            resources,
            groupNumberText: null,
            currentRecordKey: null,
            mode,
            diagnostics);

        return new BoundDocument(template, boundBlocks, boundHeader, boundFooter);
    }

    private List<BoundBlock> BindBlockList(
        IReadOnlyList<ReportBlock> blocks,
        IReadOnlyList<JsonElement> scopeStack,
        IReadOnlyList<Dictionary<string, FieldDescriptor>>? catalogScopeStack,
        IReadOnlyDictionary<string, byte[]>? resources,
        string? groupNumberText,
        string? currentRecordKey,
        BindingMode mode,
        List<RenderDiagnostic> diagnostics)
    {
        var boundBlocks = new List<BoundBlock>(blocks.Count);

        foreach (var block in blocks)
        {
            switch (block)
            {
                case TitleBlock title:
                    var titleText = ResolveTemplateText(
                        title.TextTemplate,
                        scopeStack,
                        catalogScopeStack,
                        groupNumberText,
                        title.BlockId,
                        columnId: null,
                        currentRecordKey,
                        mode,
                        diagnostics,
                        locationPrefix: title.Label);
                    boundBlocks.Add(new BoundTitleBlock(title.BlockId, title.Label, titleText, title.FontSizePt, title.Bold, title.Align, title.KeepWithNext));
                    break;

                case ParagraphBlock paragraph:
                    var paragraphText = ResolveTemplateText(
                        paragraph.TextTemplate,
                        scopeStack,
                        catalogScopeStack,
                        groupNumberText,
                        paragraph.BlockId,
                        columnId: null,
                        currentRecordKey,
                        mode,
                        diagnostics,
                        locationPrefix: paragraph.Label);
                    boundBlocks.Add(new BoundParagraphBlock(paragraph.BlockId, paragraph.Label, paragraphText, paragraph.FontSizePt, paragraph.LineHeightMultiplier, paragraph.KeepWithNext));
                    break;

                case FieldGridBlock fieldGrid:
                    boundBlocks.Add(BindFieldGrid(fieldGrid, scopeStack, catalogScopeStack, groupNumberText, currentRecordKey, mode, diagnostics));
                    break;

                case TableBlock table:
                    boundBlocks.Add(BindTable(table, scopeStack, catalogScopeStack, groupNumberText, currentRecordKey, mode, diagnostics));
                    break;

                case SignatureGridBlock signatureGrid:
                    boundBlocks.Add(BindSignatureGrid(signatureGrid, scopeStack, catalogScopeStack, groupNumberText, currentRecordKey, mode, diagnostics));
                    break;

                case ImageBlock image:
                    boundBlocks.Add(BindImage(image, scopeStack, catalogScopeStack, resources, groupNumberText, currentRecordKey, mode, diagnostics));
                    break;

                case CheckGroupBlock checkGroup:
                    boundBlocks.Add(BindCheckGroup(checkGroup, scopeStack, catalogScopeStack, currentRecordKey, mode, diagnostics));
                    break;

                case GroupBlock group:
                    boundBlocks.Add(BindGroup(group, scopeStack, catalogScopeStack, resources, currentRecordKey, mode, diagnostics));
                    break;

                case BarcodeBlock barcode:
                    boundBlocks.Add(BindBarcode(barcode, scopeStack, catalogScopeStack, groupNumberText, currentRecordKey, mode, diagnostics));
                    break;

                default:
                    diagnostics.Add(new RenderDiagnostic
                    {
                        Severity = DiagnosticSeverity.Error,
                        Code = DiagnosticCode.INVALID_SCHEMA,
                        Stage = RenderStage.Schema,
                        BlockId = block.BlockId,
                        Message = $"遇到未知区块类型 '{block.GetType().Name}'，已阻断渲染。"
                    });
                    break;
            }
        }

        return boundBlocks;
    }

    private static BoundFieldGridBlock BindFieldGrid(
        FieldGridBlock block,
        IReadOnlyList<JsonElement> scopeStack,
        IReadOnlyList<Dictionary<string, FieldDescriptor>>? catalogScopeStack,
        string? groupNumberText,
        string? currentRecordKey,
        BindingMode mode,
        List<RenderDiagnostic> diagnostics)
    {
        var entries = new List<BoundFieldGridEntry>(block.Items.Count);
        foreach (var item in block.Items)
        {
            var value = ResolveScalarFromScopes(
                scopeStack,
                catalogScopeStack,
                groupNumberText,
                item.FieldKey,
                templateRequired: item.Required,
                format: item.Format,
                useCatalogDefaultDecimals: false,
                block.BlockId,
                columnId: item.ItemId,
                recordKey: currentRecordKey,
                mode,
                diagnostics,
                locationPrefix: block.Label);
            entries.Add(new BoundFieldGridEntry(item.ItemId, item.FieldKey, item.Label, value));
        }

        return new BoundFieldGridBlock(block.BlockId, block.Label, Math.Max(1, block.Columns), block.FontSizePt, entries);
    }

    private static BoundTableBlock BindTable(
        TableBlock block,
        IReadOnlyList<JsonElement> scopeStack,
        IReadOnlyList<Dictionary<string, FieldDescriptor>>? catalogScopeStack,
        string? groupNumberText,
        string? parentRecordKey,
        BindingMode mode,
        List<RenderDiagnostic> diagnostics)
    {
        var rows = new List<BoundTableRow>();
        var currentScope = scopeStack[0];
        FieldDescriptor? datasetDescriptor = null;
        catalogScopeStack?[0].TryGetValue(block.DatasetKey, out datasetDescriptor);

        if (!TryResolvePropertyPath(currentScope, block.DatasetKey, out var datasetElement) ||
            datasetElement.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
        {
            diagnostics.Add(new RenderDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = DiagnosticCode.MISSING_REQUIRED_FIELD,
                Stage = RenderStage.Binding,
                BlockId = block.BlockId,
                FieldKey = block.DatasetKey,
                RecordKey = parentRecordKey,
                Message = $"明细表 '{block.Label}' 绑定的集合字段 '{FormatFieldDisplay(block.DatasetKey, datasetDescriptor)}' 缺失或为空值。"
            });
        }
        else if (datasetElement.ValueKind != JsonValueKind.Array)
        {
            diagnostics.Add(new RenderDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = DiagnosticCode.FIELD_TYPE_MISMATCH,
                Stage = RenderStage.Binding,
                BlockId = block.BlockId,
                FieldKey = block.DatasetKey,
                RecordKey = parentRecordKey,
                Message = $"明细表 '{block.Label}' 绑定的字段“{FormatFieldDisplay(block.DatasetKey, datasetDescriptor)}”期望 Collection（Array），实际 {DescribeJsonKind(datasetElement.ValueKind)}。"
            });
        }
        else
        {
            var childScope = catalogScopeStack is null ? null : TemplateValidator.IndexFields(datasetDescriptor?.Children);
            IReadOnlyList<Dictionary<string, FieldDescriptor>>? rowCatalogStack = childScope is null ? null : [childScope];
            var boundRootKeys = new HashSet<string>(
                block.Columns
                    .Where(c => !string.Equals(c.FieldKey, "@rowNumber", StringComparison.Ordinal))
                    .Select(c => c.FieldKey.Split('.')[0]),
                StringComparer.Ordinal);
            if (!string.IsNullOrWhiteSpace(block.RowKeyField))
            {
                boundRootKeys.Add(block.RowKeyField.Split('.')[0]);
            }

            var index = 0;
            foreach (var rowElement in datasetElement.EnumerateArray())
            {
                index++;
                var rowNumberText = index.ToString(CultureInfo.InvariantCulture);
                var rowLocation = $"{block.Label}第 {index} 条";

                if (rowElement.ValueKind != JsonValueKind.Object)
                {
                    diagnostics.Add(new RenderDiagnostic
                    {
                        Severity = DiagnosticSeverity.Error,
                        Code = DiagnosticCode.FIELD_TYPE_MISMATCH,
                        Stage = RenderStage.Binding,
                        BlockId = block.BlockId,
                        FieldKey = block.DatasetKey,
                        RecordKey = rowNumberText,
                        Message = $"{rowLocation}：集合元素期望 JSON Object，实际 {DescribeJsonKind(rowElement.ValueKind)}。"
                    });
                    continue;
                }

                IReadOnlyList<JsonElement> rowDataStack = [rowElement];
                var recordKey = ResolveRecordKey(rowDataStack, rowCatalogStack, block.RowKeyField,
                    block.BlockId, rowNumberText, rowLocation, mode, diagnostics);
                if (recordKey is null)
                {
                    continue;
                }

                var cells = new List<BoundTableCell>(block.Columns.Count);
                foreach (var col in block.Columns)
                {
                    string cellText;
                    if (string.Equals(col.FieldKey, "@rowNumber", StringComparison.Ordinal))
                    {
                        cellText = rowNumberText;
                    }
                    else
                    {
                        cellText = ResolveScalarFromScopes(
                            rowDataStack,
                            rowCatalogStack,
                            groupNumberText: null,
                            col.FieldKey,
                            templateRequired: col.Required,
                            format: col.Format,
                            useCatalogDefaultDecimals: false,
                            block.BlockId,
                            col.ColumnId,
                            recordKey,
                            mode,
                            diagnostics,
                            locationPrefix: rowLocation);
                    }

                    string? continuationPrefix = null;
                    if (col.AllowRowSplit)
                    {
                        var prefixTemplate = string.IsNullOrWhiteSpace(col.ContinuationPrefixTemplate)
                            ? "（续 {rowKey}）"
                            : col.ContinuationPrefixTemplate;
                        continuationPrefix = MaterializeContinuationPrefix(prefixTemplate, block.BlockId, col.ColumnId, recordKey, rowNumberText);
                    }

                    cells.Add(new BoundTableCell(col.ColumnId, col.FieldKey, cellText, col.Align, col.AllowRowSplit, continuationPrefix));
                }

                ValidateUnboundDeclaredChildren(rowElement, childScope, boundRootKeys, block.BlockId, null, recordKey, mode, diagnostics, rowLocation);
                rows.Add(new BoundTableRow(recordKey, cells));
            }
        }

        var summaryCells = new List<BoundTableSummaryCell>(block.SummaryCells.Count);
        foreach (var summary in block.SummaryCells)
        {
            string text;
            if (!string.IsNullOrWhiteSpace(summary.FieldKey))
            {
                var value = ResolveScalarFromScopes(
                    scopeStack,
                    catalogScopeStack,
                    groupNumberText,
                    summary.FieldKey,
                    templateRequired: false,
                    format: summary.Format,
                    useCatalogDefaultDecimals: false,
                    block.BlockId,
                    summary.ColumnId,
                    recordKey: parentRecordKey,
                    mode,
                    diagnostics,
                    locationPrefix: $"{block.Label}汇总");
                text = string.IsNullOrWhiteSpace(summary.Label) ? value : $"{summary.Label}{value}";
            }
            else
            {
                text = summary.Label ?? string.Empty;
            }

            summaryCells.Add(new BoundTableSummaryCell(summary.ColumnId, text, summary.Align));
        }

        return new BoundTableBlock(block.BlockId, block.Label, block, rows, summaryCells);
    }

    private static BoundSignatureGridBlock BindSignatureGrid(
        SignatureGridBlock block,
        IReadOnlyList<JsonElement> scopeStack,
        IReadOnlyList<Dictionary<string, FieldDescriptor>>? catalogScopeStack,
        string? groupNumberText,
        string? currentRecordKey,
        BindingMode mode,
        List<RenderDiagnostic> diagnostics)
    {
        var headerText = string.IsNullOrWhiteSpace(block.HeaderTextTemplate)
            ? null
            : ResolveTemplateText(
                block.HeaderTextTemplate,
                scopeStack,
                catalogScopeStack,
                groupNumberText,
                block.BlockId,
                columnId: "header",
                currentRecordKey,
                mode,
                diagnostics,
                locationPrefix: $"签字区“{block.Label}”顶部声明");

        var slots = new List<BoundSignatureSlot>(block.Slots.Count);
        foreach (var slot in block.Slots)
        {
            if (!string.IsNullOrWhiteSpace(slot.EntriesFieldKey))
            {
                var entries = BindSignatureEntries(block.BlockId, slot, scopeStack, catalogScopeStack, currentRecordKey, mode, diagnostics);
                slots.Add(new BoundSignatureSlot(
                    slot.SlotId,
                    slot.RoleTitle,
                    string.Empty,
                    string.Empty,
                    slot.MinHeightMm,
                    IsMultiEntry: true,
                    entries,
                    slot.BlankHint,
                    slot.Placement));
                continue;
            }

            var slotLocation = $"签字格“{slot.RoleTitle}”";
            var nameText = string.IsNullOrWhiteSpace(slot.NameFieldKey)
                ? string.Empty
                : ResolveScalarFromScopes(
                    scopeStack,
                    catalogScopeStack,
                    groupNumberText,
                    slot.NameFieldKey,
                    templateRequired: false,
                    format: null,
                    useCatalogDefaultDecimals: false,
                    block.BlockId,
                    slot.SlotId,
                    currentRecordKey,
                    mode,
                    diagnostics,
                    locationPrefix: slotLocation);
            var dateText = string.IsNullOrWhiteSpace(slot.DateFieldKey)
                ? string.Empty
                : ResolveScalarFromScopes(
                    scopeStack,
                    catalogScopeStack,
                    groupNumberText,
                    slot.DateFieldKey,
                    templateRequired: false,
                    format: null,
                    useCatalogDefaultDecimals: false,
                    block.BlockId,
                    slot.SlotId,
                    currentRecordKey,
                    mode,
                    diagnostics,
                    locationPrefix: slotLocation);

            slots.Add(new BoundSignatureSlot(
                slot.SlotId,
                slot.RoleTitle,
                nameText,
                dateText,
                slot.MinHeightMm,
                IsMultiEntry: false,
                [],
                slot.BlankHint,
                slot.Placement));
        }

        return new BoundSignatureGridBlock(
            block.BlockId,
            block.Label,
            Math.Max(1, block.Columns),
            block.FontSizePt,
            block.KeepTogether,
            slots,
            block.LayoutMode,
            headerText,
            block.LeftColumnWeight > 0f ? block.LeftColumnWeight : 1f,
            block.RightColumnWeight > 0f ? block.RightColumnWeight : 1f,
            Math.Max(1, block.LeftColumns),
            Math.Max(1, block.RightColumns));
    }

    private static IReadOnlyList<BoundSignatureEntry> BindSignatureEntries(
        string blockId,
        SignatureSlot slot,
        IReadOnlyList<JsonElement> scopeStack,
        IReadOnlyList<Dictionary<string, FieldDescriptor>>? catalogScopeStack,
        string? parentRecordKey,
        BindingMode mode,
        List<RenderDiagnostic> diagnostics)
    {
        var entries = new List<BoundSignatureEntry>();
        var fieldKey = slot.EntriesFieldKey!;
        var exists = TryResolveScopedElement(scopeStack, catalogScopeStack, fieldKey, mode, out var el, out var entriesDescriptor);
        var effectiveRequired = entriesDescriptor?.Required ?? false;
        var fieldDisplay = FormatFieldDisplay(fieldKey, entriesDescriptor);

        if (!exists || el.ValueKind == JsonValueKind.Undefined)
        {
            if (effectiveRequired)
            {
                diagnostics.Add(new RenderDiagnostic
                {
                    Severity = DiagnosticSeverity.Error,
                    Code = DiagnosticCode.MISSING_REQUIRED_FIELD,
                    Stage = RenderStage.Binding,
                    BlockId = blockId,
                    ColumnId = slot.SlotId,
                    FieldKey = fieldKey,
                    RecordKey = parentRecordKey,
                    Message = $"签字格“{slot.RoleTitle}”：必填集合字段“{fieldDisplay}”缺失。"
                });
            }
            else if (mode == BindingMode.Strict && catalogScopeStack is null)
            {
                diagnostics.Add(new RenderDiagnostic
                {
                    Severity = DiagnosticSeverity.Error,
                    Code = DiagnosticCode.UNDEFINED_FIELD,
                    Stage = RenderStage.Binding,
                    BlockId = blockId,
                    ColumnId = slot.SlotId,
                    FieldKey = fieldKey,
                    RecordKey = parentRecordKey,
                    Message = $"签字格“{slot.RoleTitle}”：集合字段“{fieldDisplay}”在当前数据上下文中不存在。"
                });
            }

            return entries;
        }

        if (el.ValueKind == JsonValueKind.Null)
        {
            if (effectiveRequired)
            {
                diagnostics.Add(new RenderDiagnostic
                {
                    Severity = DiagnosticSeverity.Error,
                    Code = DiagnosticCode.MISSING_REQUIRED_FIELD,
                    Stage = RenderStage.Binding,
                    BlockId = blockId,
                    ColumnId = slot.SlotId,
                    FieldKey = fieldKey,
                    RecordKey = parentRecordKey,
                    Message = $"签字格“{slot.RoleTitle}”：必填集合字段“{fieldDisplay}”为空值（null）。"
                });
            }
            else if (mode == BindingMode.Strict && entriesDescriptor is { Nullable: false })
            {
                diagnostics.Add(new RenderDiagnostic
                {
                    Severity = DiagnosticSeverity.Error,
                    Code = DiagnosticCode.FIELD_TYPE_MISMATCH,
                    Stage = RenderStage.Binding,
                    BlockId = blockId,
                    ColumnId = slot.SlotId,
                    FieldKey = fieldKey,
                    RecordKey = parentRecordKey,
                    Message = $"签字格“{slot.RoleTitle}”：字段“{fieldDisplay}”声明为不可空（Nullable=false），实际收到 null。"
                });
            }

            return entries;
        }

        if (el.ValueKind != JsonValueKind.Array)
        {
            diagnostics.Add(new RenderDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = DiagnosticCode.FIELD_TYPE_MISMATCH,
                Stage = RenderStage.Binding,
                BlockId = blockId,
                ColumnId = slot.SlotId,
                FieldKey = fieldKey,
                RecordKey = parentRecordKey,
                Message = $"签字格“{slot.RoleTitle}”：绑定的字段“{fieldDisplay}”期望 Collection（Array），实际 {DescribeJsonKind(el.ValueKind)}。"
            });
            return entries;
        }

        var hasExplicitNameField = !string.IsNullOrWhiteSpace(slot.EntryNameField);
        var hasExplicitDateField = !string.IsNullOrWhiteSpace(slot.EntryDateField);
        var entryNameKey = hasExplicitNameField ? slot.EntryNameField! : "name";
        var entryDateKey = hasExplicitDateField ? slot.EntryDateField! : "date";
        var childScope = catalogScopeStack is null ? null : TemplateValidator.IndexFields(entriesDescriptor?.Children);
        IReadOnlyList<Dictionary<string, FieldDescriptor>>? entryCatalogStack = childScope is null ? null : [childScope];

        var boundKeys = new HashSet<string>(StringComparer.Ordinal) { entryNameKey.Split('.')[0], entryDateKey.Split('.')[0] };
        if (!string.IsNullOrWhiteSpace(slot.EntryDepartmentField))
        {
            boundKeys.Add(slot.EntryDepartmentField.Split('.')[0]);
        }

        var idx = 0;
        foreach (var item in el.EnumerateArray())
        {
            idx++;
            var recordKey = $"{slot.SlotId}#{idx}";
            var entryLocation = $"签字格“{slot.RoleTitle}”第 {idx} 条";
            if (item.ValueKind != JsonValueKind.Object)
            {
                diagnostics.Add(new RenderDiagnostic
                {
                    Severity = DiagnosticSeverity.Error,
                    Code = DiagnosticCode.FIELD_TYPE_MISMATCH,
                    Stage = RenderStage.Binding,
                    BlockId = blockId,
                    ColumnId = slot.SlotId,
                    FieldKey = fieldKey,
                    RecordKey = recordKey,
                    Message = $"{entryLocation}：签署记录期望 JSON Object，实际 {DescribeJsonKind(item.ValueKind)}。"
                });
                continue;
            }

            IReadOnlyList<JsonElement> entryDataStack = [item];
            var name = ResolveScalarFromScopes(
                entryDataStack,
                entryCatalogStack,
                groupNumberText: null,
                entryNameKey,
                templateRequired: false,
                format: null,
                useCatalogDefaultDecimals: false,
                blockId,
                slot.SlotId,
                recordKey,
                mode,
                diagnostics,
                locationPrefix: entryLocation);

            var dept = string.IsNullOrWhiteSpace(slot.EntryDepartmentField)
                ? string.Empty
                : ResolveScalarFromScopes(
                    entryDataStack,
                    entryCatalogStack,
                    groupNumberText: null,
                    slot.EntryDepartmentField,
                    templateRequired: false,
                    format: null,
                    useCatalogDefaultDecimals: false,
                    blockId,
                    slot.SlotId,
                    recordKey,
                    mode,
                    diagnostics,
                    locationPrefix: entryLocation);

            var dateMode = hasExplicitDateField || entryCatalogStack is not null || TryResolvePropertyPath(item, entryDateKey, out _)
                ? mode
                : BindingMode.Compatible;
            var date = ResolveScalarFromScopes(
                entryDataStack,
                entryCatalogStack,
                groupNumberText: null,
                entryDateKey,
                templateRequired: false,
                format: null,
                useCatalogDefaultDecimals: false,
                blockId,
                slot.SlotId,
                recordKey,
                dateMode,
                diagnostics,
                locationPrefix: entryLocation);

            ValidateUnboundDeclaredChildren(item, childScope, boundKeys, blockId, slot.SlotId, recordKey, mode, diagnostics, entryLocation);

            if (!string.IsNullOrWhiteSpace(name) || !string.IsNullOrWhiteSpace(dept) || !string.IsNullOrWhiteSpace(date))
            {
                entries.Add(new BoundSignatureEntry(name.Trim(), dept.Trim(), date.Trim()));
            }
        }

        return entries;
    }

    private static BoundImageBlock BindImage(
        ImageBlock block,
        IReadOnlyList<JsonElement> scopeStack,
        IReadOnlyList<Dictionary<string, FieldDescriptor>>? catalogScopeStack,
        IReadOnlyDictionary<string, byte[]>? resources,
        string? groupNumberText,
        string? currentRecordKey,
        BindingMode mode,
        List<RenderDiagnostic> diagnostics)
    {
        string? resolvedKey;
        if (!string.IsNullOrWhiteSpace(block.ResourceKey))
        {
            resolvedKey = block.ResourceKey.Trim();
        }
        else
        {
            var fieldKey = block.ResourceKeyField!;
            var exists = TryResolveScopedElement(scopeStack, catalogScopeStack, fieldKey, mode, out var value, out var descriptor);
            var effectiveRequired = block.Required || (descriptor?.Required ?? false);
            var fieldDisplay = FormatFieldDisplay(fieldKey, descriptor);

            if (!exists || value.ValueKind == JsonValueKind.Undefined)
            {
                if (effectiveRequired)
                {
                    diagnostics.Add(new RenderDiagnostic
                    {
                        Severity = DiagnosticSeverity.Error,
                        Code = DiagnosticCode.MISSING_REQUIRED_FIELD,
                        Stage = RenderStage.Binding,
                        BlockId = block.BlockId,
                        FieldKey = fieldKey,
                        RecordKey = currentRecordKey,
                        Message = $"图片区块“{block.Label}”：必填图片资源字段“{fieldDisplay}”缺失。"
                    });
                }
                else if (mode == BindingMode.Strict && catalogScopeStack is null)
                {
                    diagnostics.Add(new RenderDiagnostic
                    {
                        Severity = DiagnosticSeverity.Error,
                        Code = DiagnosticCode.UNDEFINED_FIELD,
                        Stage = RenderStage.Binding,
                        BlockId = block.BlockId,
                        FieldKey = fieldKey,
                        RecordKey = currentRecordKey,
                        Message = $"图片区块“{block.Label}”：字段“{fieldDisplay}”在当前数据上下文中不存在。"
                    });
                }

                return new BoundImageBlock(block.BlockId, block.Label, false, null, 0, 0, block.WidthMm, block.HeightMm, block.Align, null, block.CaptionFontSizePt);
            }

            if (value.ValueKind == JsonValueKind.Null)
            {
                if (effectiveRequired)
                {
                    diagnostics.Add(new RenderDiagnostic
                    {
                        Severity = DiagnosticSeverity.Error,
                        Code = DiagnosticCode.MISSING_REQUIRED_FIELD,
                        Stage = RenderStage.Binding,
                        BlockId = block.BlockId,
                        FieldKey = fieldKey,
                        RecordKey = currentRecordKey,
                        Message = $"图片区块“{block.Label}”：必填图片资源字段“{fieldDisplay}”为空值（null）。"
                    });
                }
                else if (mode == BindingMode.Strict && descriptor is { Nullable: false })
                {
                    diagnostics.Add(new RenderDiagnostic
                    {
                        Severity = DiagnosticSeverity.Error,
                        Code = DiagnosticCode.FIELD_TYPE_MISMATCH,
                        Stage = RenderStage.Binding,
                        BlockId = block.BlockId,
                        FieldKey = fieldKey,
                        RecordKey = currentRecordKey,
                        Message = $"图片区块“{block.Label}”：字段“{fieldDisplay}”声明为不可空（Nullable=false），实际收到 null。"
                    });
                }

                return new BoundImageBlock(block.BlockId, block.Label, false, null, 0, 0, block.WidthMm, block.HeightMm, block.Align, null, block.CaptionFontSizePt);
            }

            if (value.ValueKind != JsonValueKind.String)
            {
                diagnostics.Add(new RenderDiagnostic
                {
                    Severity = DiagnosticSeverity.Error,
                    Code = DiagnosticCode.FIELD_TYPE_MISMATCH,
                    Stage = RenderStage.Binding,
                    BlockId = block.BlockId,
                    FieldKey = fieldKey,
                    RecordKey = currentRecordKey,
                    Message = $"图片区块“{block.Label}”：字段“{fieldDisplay}”期望 String，实际 {DescribeJsonKind(value.ValueKind)}。"
                });
                return new BoundImageBlock(block.BlockId, block.Label, false, null, 0, 0, block.WidthMm, block.HeightMm, block.Align, null, block.CaptionFontSizePt);
            }

            resolvedKey = value.GetString()?.Trim();
            if (string.IsNullOrEmpty(resolvedKey))
            {
                if (effectiveRequired)
                {
                    diagnostics.Add(new RenderDiagnostic
                    {
                        Severity = DiagnosticSeverity.Error,
                        Code = DiagnosticCode.MISSING_REQUIRED_FIELD,
                        Stage = RenderStage.Binding,
                        BlockId = block.BlockId,
                        FieldKey = fieldKey,
                        RecordKey = currentRecordKey,
                        Message = $"图片区块“{block.Label}”：必填图片资源字段“{fieldDisplay}”为空字符串或仅包含空白字符。"
                    });
                }

                return new BoundImageBlock(block.BlockId, block.Label, false, null, 0, 0, block.WidthMm, block.HeightMm, block.Align, null, block.CaptionFontSizePt);
            }
        }

        if (resources is null || !resources.TryGetValue(resolvedKey, out var rawBytes) || rawBytes is null || rawBytes.Length == 0)
        {
            diagnostics.Add(new RenderDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = DiagnosticCode.RESOURCE_NOT_AUTHORIZED,
                Stage = RenderStage.Binding,
                BlockId = block.BlockId,
                FieldKey = block.ResourceKeyField,
                RecordKey = currentRecordKey,
                Message = $"图片区块 '{block.Label}' 引用的受控资源 '{resolvedKey}' 未在本次渲染授权资源表中注册。"
            });
            return new BoundImageBlock(block.BlockId, block.Label, false, null, 0, 0, block.WidthMm, block.HeightMm, block.Align, null, block.CaptionFontSizePt);
        }

        using var codecStream = new MemoryStream(rawBytes, writable: false);
        using var codec = SKCodec.Create(codecStream);
        if (codec is null || codec.Info.Width <= 0 || codec.Info.Height <= 0)
        {
            diagnostics.Add(new RenderDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = DiagnosticCode.INVALID_SCHEMA,
                Stage = RenderStage.Binding,
                BlockId = block.BlockId,
                FieldKey = block.ResourceKeyField,
                RecordKey = currentRecordKey,
                Message = $"受控图片资源 '{resolvedKey}' 无法解码为有效位图。"
            });
            return new BoundImageBlock(block.BlockId, block.Label, false, null, 0, 0, block.WidthMm, block.HeightMm, block.Align, null, block.CaptionFontSizePt);
        }

        if (codec.EncodedFormat == SKEncodedImageFormat.Png && !IsCompletePngStream(rawBytes))
        {
            diagnostics.Add(new RenderDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = DiagnosticCode.INVALID_SCHEMA,
                Stage = RenderStage.Binding,
                BlockId = block.BlockId,
                FieldKey = block.ResourceKeyField,
                RecordKey = currentRecordKey,
                Message = $"受控 PNG 图片资源 '{resolvedKey}' 数据流不完整或已被截断。"
            });
            return new BoundImageBlock(block.BlockId, block.Label, false, null, 0, 0, block.WidthMm, block.HeightMm, block.Align, null, block.CaptionFontSizePt);
        }

        var decodeInfo = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var bitmap = new SKBitmap(decodeInfo);
        var decodeResult = codec.GetPixels(decodeInfo, bitmap.GetPixels());
        if (decodeResult != SKCodecResult.Success)
        {
            diagnostics.Add(new RenderDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = DiagnosticCode.INVALID_SCHEMA,
                Stage = RenderStage.Binding,
                BlockId = block.BlockId,
                FieldKey = block.ResourceKeyField,
                RecordKey = currentRecordKey,
                Message = $"受控图片资源 '{resolvedKey}' 像素数据不完整或已损坏（解码状态：{decodeResult}）。"
            });
            return new BoundImageBlock(block.BlockId, block.Label, false, null, 0, 0, block.WidthMm, block.HeightMm, block.Align, null, block.CaptionFontSizePt);
        }

        var captionText = string.IsNullOrWhiteSpace(block.CaptionTemplate)
            ? null
            : ResolveTemplateText(
                block.CaptionTemplate,
                scopeStack,
                catalogScopeStack,
                groupNumberText,
                block.BlockId,
                columnId: "caption",
                currentRecordKey,
                mode,
                diagnostics,
                locationPrefix: $"图片“{block.Label}”图注");

        return new BoundImageBlock(
            block.BlockId,
            block.Label,
            true,
            rawBytes,
            bitmap.Width,
            bitmap.Height,
            block.WidthMm,
            block.HeightMm,
            block.Align,
            captionText,
            block.CaptionFontSizePt);
    }

    private static BoundBarcodeBlock BindBarcode(
        BarcodeBlock block,
        IReadOnlyList<JsonElement> scopeStack,
        IReadOnlyList<Dictionary<string, FieldDescriptor>>? catalogScopeStack,
        string? groupNumberText,
        string? currentRecordKey,
        BindingMode mode,
        List<RenderDiagnostic> diagnostics)
    {
        var defaultQuietZone = block.Symbology == BarcodeSymbology.Code128 ? 10 : 4;
        var quietZone = block.QuietZoneModules ?? defaultQuietZone;

        BoundBarcodeBlock EmptyResult() => new(
            block.BlockId,
            block.Label,
            block.Symbology,
            false,
            null,
            null,
            null,
            quietZone,
            block.WidthMm,
            block.HeightMm,
            block.Align,
            block.ShowValueText,
            block.ValueFontSizePt,
            null,
            block.CaptionFontSizePt);

        string? payload;
        if (!string.IsNullOrWhiteSpace(block.FieldKey))
        {
            var fieldKey = block.FieldKey;
            var exists = TryResolveScopedElement(scopeStack, catalogScopeStack, fieldKey, mode, out var value, out var descriptor);
            var effectiveRequired = block.Required || (descriptor?.Required ?? false);
            var fieldDisplay = FormatFieldDisplay(fieldKey, descriptor);

            if (!exists || value.ValueKind == JsonValueKind.Undefined)
            {
                if (effectiveRequired)
                {
                    diagnostics.Add(new RenderDiagnostic
                    {
                        Severity = DiagnosticSeverity.Error,
                        Code = DiagnosticCode.MISSING_REQUIRED_FIELD,
                        Stage = RenderStage.Binding,
                        BlockId = block.BlockId,
                        FieldKey = fieldKey,
                        RecordKey = currentRecordKey,
                        Message = $"条码区块“{block.Label}”：必填条码字段“{fieldDisplay}”缺失。"
                    });
                }
                else if (mode == BindingMode.Strict && catalogScopeStack is null)
                {
                    diagnostics.Add(new RenderDiagnostic
                    {
                        Severity = DiagnosticSeverity.Error,
                        Code = DiagnosticCode.UNDEFINED_FIELD,
                        Stage = RenderStage.Binding,
                        BlockId = block.BlockId,
                        FieldKey = fieldKey,
                        RecordKey = currentRecordKey,
                        Message = $"条码区块“{block.Label}”：字段“{fieldDisplay}”在当前数据上下文中不存在。"
                    });
                }

                return EmptyResult();
            }

            if (value.ValueKind == JsonValueKind.Null)
            {
                if (effectiveRequired)
                {
                    diagnostics.Add(new RenderDiagnostic
                    {
                        Severity = DiagnosticSeverity.Error,
                        Code = DiagnosticCode.MISSING_REQUIRED_FIELD,
                        Stage = RenderStage.Binding,
                        BlockId = block.BlockId,
                        FieldKey = fieldKey,
                        RecordKey = currentRecordKey,
                        Message = $"条码区块“{block.Label}”：必填条码字段“{fieldDisplay}”为空值（null）。"
                    });
                }
                else if (mode == BindingMode.Strict && descriptor is { Nullable: false })
                {
                    diagnostics.Add(new RenderDiagnostic
                    {
                        Severity = DiagnosticSeverity.Error,
                        Code = DiagnosticCode.FIELD_TYPE_MISMATCH,
                        Stage = RenderStage.Binding,
                        BlockId = block.BlockId,
                        FieldKey = fieldKey,
                        RecordKey = currentRecordKey,
                        Message = $"条码区块“{block.Label}”：字段“{fieldDisplay}”声明为不可空（Nullable=false），实际收到 null。"
                    });
                }

                return EmptyResult();
            }

            if (value.ValueKind != JsonValueKind.String)
            {
                diagnostics.Add(new RenderDiagnostic
                {
                    Severity = DiagnosticSeverity.Error,
                    Code = DiagnosticCode.FIELD_TYPE_MISMATCH,
                    Stage = RenderStage.Binding,
                    BlockId = block.BlockId,
                    FieldKey = fieldKey,
                    RecordKey = currentRecordKey,
                    Message = $"条码区块“{block.Label}”：字段“{fieldDisplay}”期望 String，实际 {DescribeJsonKind(value.ValueKind)}。"
                });
                return EmptyResult();
            }

            payload = value.GetString();
            if (string.IsNullOrWhiteSpace(payload))
            {
                if (effectiveRequired)
                {
                    diagnostics.Add(new RenderDiagnostic
                    {
                        Severity = DiagnosticSeverity.Error,
                        Code = DiagnosticCode.MISSING_REQUIRED_FIELD,
                        Stage = RenderStage.Binding,
                        BlockId = block.BlockId,
                        FieldKey = fieldKey,
                        RecordKey = currentRecordKey,
                        Message = $"条码区块“{block.Label}”：必填条码字段“{fieldDisplay}”为空字符串或仅包含空白字符。"
                    });
                }

                return EmptyResult();
            }
        }
        else
        {
            var errorCountBefore = diagnostics.Count(d => d.Severity == DiagnosticSeverity.Error);
            payload = ResolveTemplateText(
                block.ValueTemplate!,
                scopeStack,
                catalogScopeStack,
                groupNumberText,
                block.BlockId,
                columnId: "value",
                currentRecordKey,
                mode,
                diagnostics,
                locationPrefix: $"条码“{block.Label}”内容");

            if (diagnostics.Count(d => d.Severity == DiagnosticSeverity.Error) > errorCountBefore)
            {
                return EmptyResult();
            }

            if (string.IsNullOrWhiteSpace(payload))
            {
                if (block.Required)
                {
                    diagnostics.Add(new RenderDiagnostic
                    {
                        Severity = DiagnosticSeverity.Error,
                        Code = DiagnosticCode.MISSING_REQUIRED_FIELD,
                        Stage = RenderStage.Binding,
                        BlockId = block.BlockId,
                        ColumnId = "value",
                        RecordKey = currentRecordKey,
                        Message = $"条码区块“{block.Label}”：必填条码内容解析结果为空或仅包含空白字符。"
                    });
                }

                return EmptyResult();
            }
        }

        if (!BarcodeMatrixEncoder.TryEncode(
                block.Symbology,
                payload,
                block.QrEccLevel,
                out var bars1D,
                out var matrix2D,
                out var encodeErrorCode,
                out var encodeErrorMessage,
                out var suggestion))
        {
            diagnostics.Add(new RenderDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = encodeErrorCode,
                Stage = RenderStage.Binding,
                BlockId = block.BlockId,
                FieldKey = block.FieldKey,
                RecordKey = currentRecordKey,
                Suggestion = suggestion,
                Message = $"条码区块“{block.Label}”：{encodeErrorMessage}"
            });
            return EmptyResult();
        }

        var captionText = string.IsNullOrWhiteSpace(block.CaptionTemplate)
            ? null
            : ResolveTemplateText(
                block.CaptionTemplate,
                scopeStack,
                catalogScopeStack,
                groupNumberText,
                block.BlockId,
                columnId: "caption",
                currentRecordKey,
                mode,
                diagnostics,
                locationPrefix: $"条码“{block.Label}”图注");

        return new BoundBarcodeBlock(
            block.BlockId,
            block.Label,
            block.Symbology,
            true,
            payload,
            bars1D,
            matrix2D,
            quietZone,
            block.WidthMm,
            block.HeightMm,
            block.Align,
            block.ShowValueText,
            block.ValueFontSizePt,
            captionText,
            block.CaptionFontSizePt);
    }

    private static BoundCheckGroupBlock BindCheckGroup(
        CheckGroupBlock block,
        IReadOnlyList<JsonElement> scopeStack,
        IReadOnlyList<Dictionary<string, FieldDescriptor>>? catalogScopeStack,
        string? currentRecordKey,
        BindingMode mode,
        List<RenderDiagnostic> diagnostics)
    {
        var validKeys = new HashSet<string>(block.Options.Select(o => o.OptionKey), StringComparer.Ordinal);
        var selectedKeys = new HashSet<string>(StringComparer.Ordinal);
        var exists = TryResolveScopedElement(scopeStack, catalogScopeStack, block.FieldKey, mode, out var value, out var descriptor);
        var effectiveRequired = block.Required || (descriptor?.Required ?? false);
        var fieldDisplay = FormatFieldDisplay(block.FieldKey, descriptor);

        if (!exists || value.ValueKind == JsonValueKind.Undefined)
        {
            if (effectiveRequired)
            {
                diagnostics.Add(new RenderDiagnostic
                {
                    Severity = DiagnosticSeverity.Error,
                    Code = DiagnosticCode.MISSING_REQUIRED_FIELD,
                    Stage = RenderStage.Binding,
                    BlockId = block.BlockId,
                    FieldKey = block.FieldKey,
                    RecordKey = currentRecordKey,
                    Message = $"勾选组“{block.Label}”：必填勾选字段“{fieldDisplay}”缺失。"
                });
            }
            else if (mode == BindingMode.Strict && catalogScopeStack is null)
            {
                diagnostics.Add(new RenderDiagnostic
                {
                    Severity = DiagnosticSeverity.Error,
                    Code = DiagnosticCode.UNDEFINED_FIELD,
                    Stage = RenderStage.Binding,
                    BlockId = block.BlockId,
                    FieldKey = block.FieldKey,
                    RecordKey = currentRecordKey,
                    Message = $"勾选组“{block.Label}”：字段“{fieldDisplay}”在当前数据上下文中不存在。"
                });
            }
        }
        else if (value.ValueKind == JsonValueKind.Null)
        {
            if (effectiveRequired)
            {
                diagnostics.Add(new RenderDiagnostic
                {
                    Severity = DiagnosticSeverity.Error,
                    Code = DiagnosticCode.MISSING_REQUIRED_FIELD,
                    Stage = RenderStage.Binding,
                    BlockId = block.BlockId,
                    FieldKey = block.FieldKey,
                    RecordKey = currentRecordKey,
                    Message = $"勾选组“{block.Label}”：必填勾选字段“{fieldDisplay}”为空值（null）。"
                });
            }
            else if (mode == BindingMode.Strict && descriptor is { Nullable: false })
            {
                diagnostics.Add(new RenderDiagnostic
                {
                    Severity = DiagnosticSeverity.Error,
                    Code = DiagnosticCode.FIELD_TYPE_MISMATCH,
                    Stage = RenderStage.Binding,
                    BlockId = block.BlockId,
                    FieldKey = block.FieldKey,
                    RecordKey = currentRecordKey,
                    Message = $"勾选组“{block.Label}”：字段“{fieldDisplay}”声明为不可空（Nullable=false），实际收到 null。"
                });
            }
        }
        else if (descriptor?.DataType == FieldDataType.Boolean &&
                 value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            if (value.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(value.GetString()))
            {
                if (effectiveRequired)
                {
                    diagnostics.Add(new RenderDiagnostic
                    {
                        Severity = DiagnosticSeverity.Error,
                        Code = DiagnosticCode.MISSING_REQUIRED_FIELD,
                        Stage = RenderStage.Binding,
                        BlockId = block.BlockId,
                        FieldKey = block.FieldKey,
                        RecordKey = currentRecordKey,
                        Message = $"勾选组“{block.Label}”：必填勾选字段“{fieldDisplay}”为空字符串或仅包含空白字符。"
                    });
                }
            }
            else
            {
                diagnostics.Add(new RenderDiagnostic
                {
                    Severity = DiagnosticSeverity.Error,
                    Code = DiagnosticCode.FIELD_TYPE_MISMATCH,
                    Stage = RenderStage.Binding,
                    BlockId = block.BlockId,
                    FieldKey = block.FieldKey,
                    RecordKey = currentRecordKey,
                    Message = $"勾选组“{block.Label}”：字段“{fieldDisplay}”期望 Boolean，实际 {DescribeJsonKind(value.ValueKind)}。"
                });
            }
        }
        else if (descriptor?.DataType == FieldDataType.String &&
                 value.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            diagnostics.Add(new RenderDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = DiagnosticCode.FIELD_TYPE_MISMATCH,
                Stage = RenderStage.Binding,
                BlockId = block.BlockId,
                FieldKey = block.FieldKey,
                RecordKey = currentRecordKey,
                Message = $"勾选组“{block.Label}”：字段“{fieldDisplay}”期望 String，实际 Boolean。"
            });
        }
        else
        {
            switch (value.ValueKind)
            {
                case JsonValueKind.String:
                {
                    var raw = value.GetString()?.Trim() ?? string.Empty;
                    if (raw.Length == 0)
                    {
                        if (effectiveRequired)
                        {
                            diagnostics.Add(new RenderDiagnostic
                            {
                                Severity = DiagnosticSeverity.Error,
                                Code = DiagnosticCode.MISSING_REQUIRED_FIELD,
                                Stage = RenderStage.Binding,
                                BlockId = block.BlockId,
                                FieldKey = block.FieldKey,
                                RecordKey = currentRecordKey,
                                Message = $"勾选组“{block.Label}”：必填勾选字段“{fieldDisplay}”为空字符串或仅包含空白字符。"
                            });
                        }
                        break;
                    }

                    if (validKeys.Contains(raw))
                    {
                        selectedKeys.Add(raw);
                    }
                    else
                    {
                        var tokens = raw.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                        foreach (var token in tokens)
                        {
                            if (!validKeys.Contains(token))
                            {
                                diagnostics.Add(new RenderDiagnostic
                                {
                                    Severity = DiagnosticSeverity.Error,
                                    Code = DiagnosticCode.FIELD_TYPE_MISMATCH,
                                    Stage = RenderStage.Binding,
                                    BlockId = block.BlockId,
                                    FieldKey = block.FieldKey,
                                    RecordKey = currentRecordKey,
                                    Message = $"勾选组 '{block.Label}' 收到未声明的选项值 '{token}'。"
                                });
                            }
                            else
                            {
                                selectedKeys.Add(token);
                            }
                        }
                    }
                    break;
                }

                case JsonValueKind.True:
                case JsonValueKind.False:
                {
                    var boolKey = value.ValueKind == JsonValueKind.True ? "true" : "false";
                    if (!validKeys.Contains(boolKey))
                    {
                        diagnostics.Add(new RenderDiagnostic
                        {
                            Severity = DiagnosticSeverity.Error,
                            Code = DiagnosticCode.FIELD_TYPE_MISMATCH,
                            Stage = RenderStage.Binding,
                            BlockId = block.BlockId,
                            FieldKey = block.FieldKey,
                            RecordKey = currentRecordKey,
                            Message = $"勾选组 '{block.Label}' 收到布尔值 '{boolKey}'，但候选项未声明该 optionKey。"
                        });
                    }
                    else
                    {
                        selectedKeys.Add(boolKey);
                    }
                    break;
                }

                case JsonValueKind.Array:
                {
                    var count = 0;
                    foreach (var elem in value.EnumerateArray())
                    {
                        count++;
                        if (elem.ValueKind != JsonValueKind.String)
                        {
                            diagnostics.Add(new RenderDiagnostic
                            {
                                Severity = DiagnosticSeverity.Error,
                                Code = DiagnosticCode.FIELD_TYPE_MISMATCH,
                                Stage = RenderStage.Binding,
                                BlockId = block.BlockId,
                                FieldKey = block.FieldKey,
                                RecordKey = currentRecordKey,
                                Message = $"勾选组 '{block.Label}' 数组元素必须为字符串，实际为 '{DescribeJsonKind(elem.ValueKind)}'。"
                            });
                            continue;
                        }

                        var token = elem.GetString()?.Trim() ?? string.Empty;
                        if (token.Length == 0)
                        {
                            diagnostics.Add(new RenderDiagnostic
                            {
                                Severity = DiagnosticSeverity.Error,
                                Code = DiagnosticCode.FIELD_TYPE_MISMATCH,
                                Stage = RenderStage.Binding,
                                BlockId = block.BlockId,
                                FieldKey = block.FieldKey,
                                RecordKey = currentRecordKey,
                                Message = $"勾选组 '{block.Label}' 数组元素不能是空字符串或空白字符。"
                            });
                            continue;
                        }

                        if (!validKeys.Contains(token))
                        {
                            diagnostics.Add(new RenderDiagnostic
                            {
                                Severity = DiagnosticSeverity.Error,
                                Code = DiagnosticCode.FIELD_TYPE_MISMATCH,
                                Stage = RenderStage.Binding,
                                BlockId = block.BlockId,
                                FieldKey = block.FieldKey,
                                RecordKey = currentRecordKey,
                                Message = $"勾选组 '{block.Label}' 收到未声明的选项值 '{token}'。"
                            });
                        }
                        else
                        {
                            selectedKeys.Add(token);
                        }
                    }

                    if (count == 0 && effectiveRequired)
                    {
                        diagnostics.Add(new RenderDiagnostic
                        {
                            Severity = DiagnosticSeverity.Error,
                            Code = DiagnosticCode.MISSING_REQUIRED_FIELD,
                            Stage = RenderStage.Binding,
                            BlockId = block.BlockId,
                            FieldKey = block.FieldKey,
                            RecordKey = currentRecordKey,
                            Message = $"勾选组“{block.Label}”：必填勾选字段“{fieldDisplay}”为空数组。"
                        });
                    }
                    break;
                }

                default:
                    diagnostics.Add(new RenderDiagnostic
                    {
                        Severity = DiagnosticSeverity.Error,
                        Code = DiagnosticCode.FIELD_TYPE_MISMATCH,
                        Stage = RenderStage.Binding,
                        BlockId = block.BlockId,
                        FieldKey = block.FieldKey,
                        RecordKey = currentRecordKey,
                        Message = $"勾选组“{block.Label}”：字段“{fieldDisplay}”期望 String、Boolean 或 String[]，实际 {DescribeJsonKind(value.ValueKind)}。"
                    });
                    break;
            }
        }

        var options = block.Options
            .Select(o => new BoundCheckOption(o.OptionKey, o.Label, selectedKeys.Contains(o.OptionKey)))
            .ToList();

        return new BoundCheckGroupBlock(block.BlockId, block.Label, block.FieldKey, Math.Max(1, block.Columns), block.FontSizePt, options);
    }

    private BoundGroupBlock BindGroup(
        GroupBlock block,
        IReadOnlyList<JsonElement> scopeStack,
        IReadOnlyList<Dictionary<string, FieldDescriptor>>? catalogScopeStack,
        IReadOnlyDictionary<string, byte[]>? resources,
        string? parentRecordKey,
        BindingMode mode,
        List<RenderDiagnostic> diagnostics)
    {
        var instances = new List<BoundGroupInstance>();
        var currentScope = scopeStack[0];
        FieldDescriptor? datasetDescriptor = null;
        catalogScopeStack?[0].TryGetValue(block.DatasetKey, out datasetDescriptor);

        if (!TryResolvePropertyPath(currentScope, block.DatasetKey, out var datasetElement) ||
            datasetElement.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
        {
            diagnostics.Add(new RenderDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = DiagnosticCode.MISSING_REQUIRED_FIELD,
                Stage = RenderStage.Binding,
                BlockId = block.BlockId,
                FieldKey = block.DatasetKey,
                RecordKey = parentRecordKey,
                Message = $"分组区块 '{block.Label}' 绑定的集合字段 '{FormatFieldDisplay(block.DatasetKey, datasetDescriptor)}' 缺失或为空值。"
            });
            return new BoundGroupBlock(block.BlockId, block.Label, block, instances);
        }

        if (datasetElement.ValueKind != JsonValueKind.Array)
        {
            diagnostics.Add(new RenderDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = DiagnosticCode.FIELD_TYPE_MISMATCH,
                Stage = RenderStage.Binding,
                BlockId = block.BlockId,
                FieldKey = block.DatasetKey,
                RecordKey = parentRecordKey,
                Message = $"分组区块 '{block.Label}' 绑定的字段“{FormatFieldDisplay(block.DatasetKey, datasetDescriptor)}”期望 Collection（Array），实际 {DescribeJsonKind(datasetElement.ValueKind)}。"
            });
            return new BoundGroupBlock(block.BlockId, block.Label, block, instances);
        }

        Dictionary<string, FieldDescriptor>? childCatalogScope = null;
        IReadOnlyList<Dictionary<string, FieldDescriptor>>? childCatalogStack = null;
        if (catalogScopeStack is not null)
        {
            childCatalogScope = TemplateValidator.IndexFields(datasetDescriptor?.Children);
            var list = new List<Dictionary<string, FieldDescriptor>>(catalogScopeStack.Count + 1) { childCatalogScope };
            list.AddRange(catalogScopeStack);
            childCatalogStack = list;
        }

        var index = 0;
        foreach (var itemElement in datasetElement.EnumerateArray())
        {
            index++;
            var groupNumberText = index.ToString(CultureInfo.InvariantCulture);

            if (itemElement.ValueKind != JsonValueKind.Object)
            {
                diagnostics.Add(new RenderDiagnostic
                {
                    Severity = DiagnosticSeverity.Error,
                    Code = DiagnosticCode.FIELD_TYPE_MISMATCH,
                    Stage = RenderStage.Binding,
                    BlockId = block.BlockId,
                    FieldKey = block.DatasetKey,
                    RecordKey = groupNumberText,
                    Message = $"分组区块 '{block.Label}' 第 {index} 项期望 JSON Object，实际 {DescribeJsonKind(itemElement.ValueKind)}。"
                });
                continue;
            }

            var groupLocation = $"{block.Label}第 {index} 组";
            var recordKey = ResolveRecordKey([itemElement], childCatalogScope is null ? null : [childCatalogScope],
                block.GroupKeyField, block.BlockId, groupNumberText, groupLocation, mode, diagnostics);
            if (recordKey is null)
            {
                continue;
            }

            var childDataStack = new List<JsonElement>(scopeStack.Count + 1) { itemElement };
            childDataStack.AddRange(scopeStack);

            var headerText = string.IsNullOrWhiteSpace(block.HeaderTemplate)
                ? null
                : ResolveTemplateText(
                    block.HeaderTemplate,
                    childDataStack,
                    childCatalogStack,
                    groupNumberText,
                    block.BlockId,
                    columnId: "header",
                    recordKey,
                    mode,
                    diagnostics,
                    locationPrefix: groupLocation);
            var footerText = string.IsNullOrWhiteSpace(block.FooterTemplate)
                ? null
                : ResolveTemplateText(
                    block.FooterTemplate,
                    childDataStack,
                    childCatalogStack,
                    groupNumberText,
                    block.BlockId,
                    columnId: "footer",
                    recordKey,
                    mode,
                    diagnostics,
                    locationPrefix: groupLocation);
            var boundChildren = BindBlockList(block.Children, childDataStack, childCatalogStack, resources, groupNumberText, recordKey, mode, diagnostics);

            instances.Add(new BoundGroupInstance(recordKey, headerText, footerText, boundChildren));
        }

        return new BoundGroupBlock(block.BlockId, block.Label, block, instances);
    }

    private static BoundHeaderFooterBand? BindBand(
        HeaderFooterBand? band,
        string bandId,
        string bandLabel,
        JsonElement rootData,
        IReadOnlyList<Dictionary<string, FieldDescriptor>>? rootCatalogStack,
        BindingMode mode,
        List<RenderDiagnostic> diagnostics)
    {
        if (band is null)
        {
            return null;
        }

        IReadOnlyList<JsonElement> rootDataStack = [rootData];
        var segments = new List<BoundBandSegment>(3);
        foreach (var (columnId, sideName, align, rawText) in BandTemplateParser.EnumerateSegments(band))
        {
            if (string.IsNullOrEmpty(rawText))
            {
                continue;
            }

            var regionLabel = $"{bandLabel}{sideName}";
            // TemplateValidator.Validate 已在前置阶段收集过全部 Schema 级诊断，此处传入 diagnostics: null 避免重复记录 Warning
            if (!BandTemplateParser.TryParse(
                    rawText,
                    bandId,
                    columnId,
                    regionLabel,
                    diagnostics: null,
                    out var parsedTokens,
                    TemplateRegionKind.HeaderFooterBand,
                    allowGroupNumber: false,
                    mode: mode,
                    scopeChain: rootCatalogStack))
            {
                continue;
            }

            var boundTokens = new List<BandTemplateToken>(parsedTokens.Count);
            foreach (var token in parsedTokens)
            {
                if (token.Kind == BandTokenKind.Field)
                {
                    var resolved = ResolveScalarFromScopes(
                        rootDataStack,
                        rootCatalogStack,
                        groupNumberText: null,
                        token.Value,
                        templateRequired: false,
                        format: null,
                        useCatalogDefaultDecimals: true,
                        bandId,
                        columnId,
                        recordKey: null,
                        mode,
                        diagnostics,
                        locationPrefix: regionLabel);
                    boundTokens.Add(new BandTemplateToken(BandTokenKind.Literal, resolved));
                }
                else
                {
                    boundTokens.Add(token);
                }
            }

            segments.Add(new BoundBandSegment(columnId, regionLabel, align, boundTokens));
        }

        return new BoundHeaderFooterBand(bandId, bandLabel, band.FontSizePt, band.HeightMm, segments);
    }

    private static string ResolveTemplateText(
        string templateText,
        IReadOnlyList<JsonElement> scopeStack,
        IReadOnlyList<Dictionary<string, FieldDescriptor>>? catalogScopeStack,
        string? groupNumberText,
        string blockId,
        string? columnId,
        string? recordKey,
        BindingMode mode,
        List<RenderDiagnostic> diagnostics,
        string? locationPrefix = null)
    {
        if (string.IsNullOrEmpty(templateText))
        {
            return string.Empty;
        }

        if (!BandTemplateParser.TryParse(
                templateText,
                blockId,
                columnId,
                locationPrefix ?? blockId,
                diagnostics: null,
                out var tokens,
                TemplateRegionKind.BodyText,
                allowGroupNumber: groupNumberText is not null,
                mode: mode,
                scopeChain: catalogScopeStack))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(templateText.Length);
        foreach (var token in tokens)
        {
            switch (token.Kind)
            {
                case BandTokenKind.Literal:
                    sb.Append(token.Value);
                    break;

                case BandTokenKind.GroupNumber:
                    sb.Append(groupNumberText ?? string.Empty);
                    break;

                case BandTokenKind.Field:
                    var resolved = ResolveScalarFromScopes(
                        token.SelectScope(scopeStack),
                        catalogScopeStack is null ? null : token.SelectScope(catalogScopeStack),
                        groupNumberText,
                        token.Value,
                        templateRequired: false,
                        format: null,
                        useCatalogDefaultDecimals: true,
                        blockId,
                        columnId,
                        recordKey,
                        mode,
                        diagnostics,
                        locationPrefix: locationPrefix);
                    sb.Append(resolved);
                    break;
            }
        }

        return sb.ToString();
    }

    private static string MaterializeContinuationPrefix(
        string prefixTemplate,
        string blockId,
        string columnId,
        string recordKey,
        string rowNumberText)
    {
        if (!BandTemplateParser.TryParse(
                prefixTemplate,
                blockId,
                columnId,
                columnId,
                diagnostics: null,
                out var tokens,
                TemplateRegionKind.TableContinuationPrefix))
        {
            return prefixTemplate
                .Replace("{rowKey}", recordKey, StringComparison.Ordinal)
                .Replace("{rowNumber}", rowNumberText, StringComparison.Ordinal);
        }

        var sb = new StringBuilder(prefixTemplate.Length + 8);
        foreach (var token in tokens)
        {
            switch (token.Kind)
            {
                case BandTokenKind.RowKey:
                    sb.Append(recordKey);
                    break;
                case BandTokenKind.RowNumber:
                    sb.Append(rowNumberText);
                    break;
                default:
                    sb.Append(token.Value);
                    break;
            }
        }

        return sb.ToString();
    }

    // 记录键只取当前元素。校验失败时序号仅用于定位错误，不能写到续页中。
    private static string? ResolveRecordKey(
        IReadOnlyList<JsonElement> itemScope,
        IReadOnlyList<Dictionary<string, FieldDescriptor>>? itemCatalog,
        string? keyField,
        string blockId,
        string ordinal,
        string location,
        BindingMode mode,
        List<RenderDiagnostic> diagnostics)
    {
        if (string.IsNullOrWhiteSpace(keyField))
        {
            return ordinal;
        }

        var before = diagnostics.Count;
        var key = ResolveScalarFromScopes(itemScope, itemCatalog, null, keyField,
            templateRequired: false, format: null, useCatalogDefaultDecimals: false,
            blockId, null, ordinal, mode, diagnostics, location);
        if (diagnostics.Count != before)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(key))
        {
            return key;
        }

        if (mode == BindingMode.Compatible)
        {
            return ordinal;
        }

        diagnostics.Add(CreateMissingRequired(blockId, null, keyField, ordinal,
            $"{location}：指定的记录键“{keyField}”不能为空。"));
        return null;
    }

    /// <summary>统一处理标量的存在性、必填、可空、类型和格式。</summary>
    private static string ResolveScalarFromScopes(
        IReadOnlyList<JsonElement> dataScopeStack,
        IReadOnlyList<Dictionary<string, FieldDescriptor>>? catalogScopeStack,
        string? groupNumberText,
        string fieldKey,
        bool templateRequired,
        FieldFormatOptions? format,
        bool useCatalogDefaultDecimals,
        string blockId,
        string? columnId,
        string? recordKey,
        BindingMode mode,
        List<RenderDiagnostic> diagnostics,
        string? locationPrefix = null,
        bool enforceRequired = true)
    {
        if (groupNumberText is not null && string.Equals(fieldKey, "@groupNumber", StringComparison.Ordinal))
        {
            return ApplyPrefixAndUnit(groupNumberText, format);
        }

        var prefix = string.IsNullOrWhiteSpace(locationPrefix) ? string.Empty : $"{locationPrefix}：";
        var exists = TryResolveScopedElement(dataScopeStack, catalogScopeStack, fieldKey, mode, out var value, out var descriptor);
        var effectiveRequired = enforceRequired && (templateRequired || (descriptor?.Required ?? false));
        var effectiveFormat = format ?? (useCatalogDefaultDecimals && descriptor?.Decimals is int dec
            ? new FieldFormatOptions { Decimals = dec }
            : null);
        var fieldDisplay = FormatFieldDisplay(fieldKey, descriptor);

        // 1. 字段属性不存在（Undefined）
        if (!exists || value.ValueKind == JsonValueKind.Undefined)
        {
            if (effectiveRequired)
            {
                diagnostics.Add(new RenderDiagnostic
                {
                    Severity = DiagnosticSeverity.Error,
                    Code = DiagnosticCode.MISSING_REQUIRED_FIELD,
                    Stage = RenderStage.Binding,
                    BlockId = blockId,
                    ColumnId = columnId,
                    FieldKey = fieldKey,
                    RecordKey = recordKey,
                    Message = $"{prefix}必填字段“{fieldDisplay}”缺失。"
                });
            }
            else if (mode == BindingMode.Strict && catalogScopeStack is null)
            {
                diagnostics.Add(new RenderDiagnostic
                {
                    Severity = DiagnosticSeverity.Error,
                    Code = DiagnosticCode.UNDEFINED_FIELD,
                    Stage = RenderStage.Binding,
                    BlockId = blockId,
                    ColumnId = columnId,
                    FieldKey = fieldKey,
                    RecordKey = recordKey,
                    Message = $"{prefix}字段“{fieldDisplay}”在当前数据上下文中不存在。"
                });
            }

            return string.Empty;
        }

        // 2. 显式 null
        if (value.ValueKind == JsonValueKind.Null)
        {
            if (effectiveRequired)
            {
                diagnostics.Add(new RenderDiagnostic
                {
                    Severity = DiagnosticSeverity.Error,
                    Code = DiagnosticCode.MISSING_REQUIRED_FIELD,
                    Stage = RenderStage.Binding,
                    BlockId = blockId,
                    ColumnId = columnId,
                    FieldKey = fieldKey,
                    RecordKey = recordKey,
                    Message = $"{prefix}必填字段“{fieldDisplay}”为空值（null）。"
                });
            }
            else if (mode == BindingMode.Strict && descriptor is { Nullable: false })
            {
                diagnostics.Add(new RenderDiagnostic
                {
                    Severity = DiagnosticSeverity.Error,
                    Code = DiagnosticCode.FIELD_TYPE_MISMATCH,
                    Stage = RenderStage.Binding,
                    BlockId = blockId,
                    ColumnId = columnId,
                    FieldKey = fieldKey,
                    RecordKey = recordKey,
                    Message = $"{prefix}字段“{fieldDisplay}”声明为不可空（Nullable=false），实际收到 null。"
                });
            }

            return string.Empty;
        }

        var actualKind = DescribeJsonKind(value.ValueKind);
        var hasNumericFormat = effectiveFormat is not null && (effectiveFormat.Decimals.HasValue || effectiveFormat.UseGrouping);

        // 3. 有 DataCatalog 字段定义时：严格按 FieldDataType 类型兼容矩阵校验与格式化
        if (descriptor is not null)
        {
            switch (descriptor.DataType)
            {
                case FieldDataType.String:
                {
                    if (value.ValueKind != JsonValueKind.String)
                    {
                        diagnostics.Add(CreateTypeMismatch(blockId, columnId, fieldKey, recordKey, $"{prefix}字段“{fieldDisplay}”期望 String，实际 {actualKind}。"));
                        return string.Empty;
                    }

                    var str = value.GetString() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(str))
                    {
                        if (effectiveRequired)
                        {
                            diagnostics.Add(CreateMissingRequired(blockId, columnId, fieldKey, recordKey, $"{prefix}必填字段“{fieldDisplay}”为空字符串或仅包含空白字符。"));
                        }
                        return string.Empty;
                    }

                    if (hasNumericFormat)
                    {
                        if (!TryParseStrictDecimal(str, out var parsedDecimal))
                        {
                            diagnostics.Add(CreateTypeMismatch(blockId, columnId, fieldKey, recordKey, $"{prefix}字段“{fieldDisplay}”声明了数值格式，但字符串值无法解析为合法十进制数。"));
                            return string.Empty;
                        }

                        return FormatDecimal(parsedDecimal, effectiveFormat);
                    }

                    // 保留原始业务字符串（绝不无条件 Trim，保护前导缩进、多行与格式）
                    return ApplyPrefixAndUnit(str, effectiveFormat);
                }

                case FieldDataType.Number:
                {
                    if (value.ValueKind == JsonValueKind.Number)
                    {
                        if (!value.TryGetDecimal(out var decVal))
                        {
                            diagnostics.Add(CreateTypeMismatch(blockId, columnId, fieldKey, recordKey, $"{prefix}字段“{fieldDisplay}”数值超出十进制（decimal）精度范围。"));
                            return string.Empty;
                        }

                        return FormatDecimal(decVal, effectiveFormat);
                    }

                    if (value.ValueKind == JsonValueKind.String)
                    {
                        var str = value.GetString() ?? string.Empty;
                        if (string.IsNullOrWhiteSpace(str))
                        {
                            if (effectiveRequired)
                            {
                                diagnostics.Add(CreateMissingRequired(blockId, columnId, fieldKey, recordKey, $"{prefix}必填字段“{fieldDisplay}”为空字符串或仅包含空白字符。"));
                            }
                            return string.Empty;
                        }

                        if (!TryParseStrictDecimal(str, out var strDec))
                        {
                            diagnostics.Add(CreateTypeMismatch(blockId, columnId, fieldKey, recordKey, $"{prefix}字段“{fieldDisplay}”期望 Number，实际收到非法数字字符串。"));
                            return string.Empty;
                        }

                        return FormatDecimal(strDec, effectiveFormat);
                    }

                    diagnostics.Add(CreateTypeMismatch(blockId, columnId, fieldKey, recordKey, $"{prefix}字段“{fieldDisplay}”期望 Number，实际 {actualKind}。"));
                    return string.Empty;
                }

                case FieldDataType.Boolean:
                {
                    if (value.ValueKind == JsonValueKind.True)
                    {
                        return ApplyPrefixAndUnit("是", effectiveFormat);
                    }

                    if (value.ValueKind == JsonValueKind.False)
                    {
                        return ApplyPrefixAndUnit("否", effectiveFormat);
                    }

                    if (value.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(value.GetString()))
                    {
                        if (effectiveRequired)
                        {
                            diagnostics.Add(CreateMissingRequired(blockId, columnId, fieldKey, recordKey, $"{prefix}必填字段“{fieldDisplay}”为空字符串或仅包含空白字符。"));
                        }
                        return string.Empty;
                    }

                    diagnostics.Add(CreateTypeMismatch(blockId, columnId, fieldKey, recordKey, $"{prefix}字段“{fieldDisplay}”期望 Boolean，实际 {actualKind}。"));
                    return string.Empty;
                }

                case FieldDataType.Date:
                {
                    if (value.ValueKind != JsonValueKind.String)
                    {
                        diagnostics.Add(CreateTypeMismatch(blockId, columnId, fieldKey, recordKey, $"{prefix}字段“{fieldDisplay}”期望 Date，实际 {actualKind}。"));
                        return string.Empty;
                    }

                    var str = value.GetString() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(str))
                    {
                        if (effectiveRequired)
                        {
                            diagnostics.Add(CreateMissingRequired(blockId, columnId, fieldKey, recordKey, $"{prefix}必填字段“{fieldDisplay}”为空字符串或仅包含空白字符。"));
                        }
                        return string.Empty;
                    }

                    if (!TryValidateAndFormatDate(str, out var formattedDate))
                    {
                        diagnostics.Add(CreateTypeMismatch(blockId, columnId, fieldKey, recordKey, $"{prefix}字段“{fieldDisplay}”期望合法的 Date（如 yyyy-MM-dd 或 ISO-8601 日期时间），实际日期格式或日历值无效。"));
                        return string.Empty;
                    }

                    return ApplyPrefixAndUnit(formattedDate, effectiveFormat);
                }

                default:
                    diagnostics.Add(CreateTypeMismatch(blockId, columnId, fieldKey, recordKey, $"{prefix}集合字段“{fieldDisplay}”不能绑定到标量位置。"));
                    return string.Empty;
            }
        }

        // 4. 未提供 DataCatalog 时：按模板格式与 JSON 标量规则处理
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
            {
                var str = value.GetString() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(str))
                {
                    if (effectiveRequired)
                    {
                        diagnostics.Add(CreateMissingRequired(blockId, columnId, fieldKey, recordKey, $"{prefix}必填字段“{fieldDisplay}”为空字符串或仅包含空白字符。"));
                    }
                    return string.Empty;
                }

                if (hasNumericFormat)
                {
                    if (!TryParseStrictDecimal(str, out var parsedDecimal))
                    {
                        diagnostics.Add(CreateTypeMismatch(blockId, columnId, fieldKey, recordKey, $"{prefix}字段“{fieldDisplay}”声明了数值格式，但值无法按合法十进制数解析。"));
                        return string.Empty;
                    }

                    return FormatDecimal(parsedDecimal, effectiveFormat);
                }

                return ApplyPrefixAndUnit(str, effectiveFormat);
            }

            case JsonValueKind.Number:
            {
                if (!value.TryGetDecimal(out var decVal))
                {
                    diagnostics.Add(CreateTypeMismatch(blockId, columnId, fieldKey, recordKey, $"{prefix}字段“{fieldDisplay}”数值超出十进制（decimal）精度范围。"));
                    return string.Empty;
                }

                return FormatDecimal(decVal, effectiveFormat);
            }

            case JsonValueKind.True:
            case JsonValueKind.False:
            {
                if (hasNumericFormat)
                {
                    diagnostics.Add(CreateTypeMismatch(blockId, columnId, fieldKey, recordKey, $"{prefix}字段“{fieldDisplay}”声明了数值格式，实际 {actualKind}。"));
                    return string.Empty;
                }

                return ApplyPrefixAndUnit(value.ValueKind == JsonValueKind.True ? "是" : "否", effectiveFormat);
            }

            default:
                diagnostics.Add(CreateTypeMismatch(blockId, columnId, fieldKey, recordKey, $"{prefix}字段“{fieldDisplay}”期望标量值，实际 {actualKind}。"));
                return string.Empty;
        }
    }

    /// <summary>
    /// 校验集合元素中已存在但未被模板列显式绑定的目录声明子字段的数据类型兼容性（不误报未绑定字段的必填缺失）。
    /// </summary>
    private static void ValidateUnboundDeclaredChildren(
        JsonElement itemObject,
        Dictionary<string, FieldDescriptor>? declaredChildren,
        HashSet<string> alreadyBoundRootKeys,
        string blockId,
        string? columnId,
        string recordKey,
        BindingMode mode,
        List<RenderDiagnostic> diagnostics,
        string locationPrefix)
    {
        if (declaredChildren is null || declaredChildren.Count == 0 || itemObject.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        var prefix = $"{locationPrefix}：";
        foreach (var (childKey, childDesc) in declaredChildren)
        {
            if (alreadyBoundRootKeys.Contains(childKey))
            {
                continue;
            }

            if (!itemObject.TryGetProperty(childKey, out var propVal) || propVal.ValueKind == JsonValueKind.Undefined)
            {
                continue;
            }

            var fieldDisplay = FormatFieldDisplay(childKey, childDesc);
            if (propVal.ValueKind == JsonValueKind.Null)
            {
                if (mode == BindingMode.Strict && !childDesc.Nullable)
                {
                    diagnostics.Add(CreateTypeMismatch(blockId, columnId, childKey, recordKey, $"{prefix}字段“{fieldDisplay}”声明为不可空（Nullable=false），实际收到 null。"));
                }
                continue;
            }

            if (childDesc.DataType == FieldDataType.Collection)
            {
                if (propVal.ValueKind != JsonValueKind.Array)
                {
                    diagnostics.Add(CreateTypeMismatch(blockId, columnId, childKey, recordKey, $"{prefix}字段“{fieldDisplay}”期望 Collection（Array），实际 {DescribeJsonKind(propVal.ValueKind)}。"));
                }
                continue;
            }

            // 复用统一标量校验器（enforceRequired: false，仅验证未绑定字段已有值的类型与格式合法性，绝不误报未绑定列的必填缺失）
            _ = ResolveScalarFromScopes(
                [itemObject],
                [declaredChildren],
                groupNumberText: null,
                childKey,
                templateRequired: false,
                format: null,
                useCatalogDefaultDecimals: false,
                blockId,
                columnId,
                recordKey,
                mode,
                diagnostics,
                locationPrefix,
                enforceRequired: false);
        }
    }

    private static bool TryResolveScopedElement(
        IReadOnlyList<JsonElement> dataScopeStack,
        IReadOnlyList<Dictionary<string, FieldDescriptor>>? catalogScopeStack,
        string path,
        BindingMode mode,
        out JsonElement element,
        out FieldDescriptor? descriptor)
    {
        element = default;
        descriptor = null;

        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var segments = path.Split('.');
        if (segments.Length == 0 || segments.Any(string.IsNullOrWhiteSpace))
        {
            return false;
        }

        // 当存在 DataCatalog 作用域栈时，按最内层匹配的目录层级锁定唯一对应的数据作用域，杜绝同名字段跨层串读
        if (catalogScopeStack is not null)
        {
            var matchedLevel = -1;
            FieldDescriptor? currentDesc = null;
            for (var lvl = 0; lvl < catalogScopeStack.Count; lvl++)
            {
                if (catalogScopeStack[lvl].TryGetValue(segments[0], out currentDesc))
                {
                    matchedLevel = lvl;
                    break;
                }
            }

            if (matchedLevel >= 0 && currentDesc is not null)
            {
                for (var i = 1; i < segments.Length; i++)
                {
                    if (currentDesc.DataType == FieldDataType.Collection)
                    {
                        currentDesc = null;
                        break;
                    }

                    currentDesc = currentDesc.Children?.FirstOrDefault(c => string.Equals(c.FieldKey, segments[i], StringComparison.Ordinal));
                    if (currentDesc is null)
                    {
                        break;
                    }
                }

                descriptor = currentDesc;
                if (matchedLevel < dataScopeStack.Count)
                {
                    return TryResolvePropertyPath(dataScopeStack[matchedLevel], path, out element);
                }

                return false;
            }
        }

        return mode == BindingMode.Strict
            ? TryResolvePropertyPath(dataScopeStack[0], path, out element)
            : TryResolveFromStack(dataScopeStack, path, out element);
    }

    private static bool TryParseStrictDecimal(string raw, out decimal value)
    {
        value = 0m;
        var trimmed = raw.Trim();
        if (trimmed.Length == 0 || !StrictDecimalStringRegex().IsMatch(trimmed))
        {
            return false;
        }

        return decimal.TryParse(
            trimmed,
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture,
            out value);
    }

    /// <summary>
    /// 文化与服务器本地时区无关的日期/日期时间校验与显示格式化：
    /// - yyyy-MM-dd / yyyy/MM/dd 及不带 'T' 的日期时间保持原样输出；
    /// - ISO-8601 带 'T'（含无偏移、Z 或 ±HH:mm）严格校验日历有效性并按输入自身偏移量格式化，绝不转换到服务器本地时区。
    /// </summary>
    private static bool TryValidateAndFormatDate(string raw, out string formatted)
    {
        formatted = string.Empty;
        var trimmed = raw.Trim();
        if (trimmed.Length == 0)
        {
            return false;
        }

        if (DateOnly.TryParseExact(trimmed, DateOnlyFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
        {
            formatted = raw;
            return true;
        }

        if (DateTime.TryParseExact(trimmed, PlainDateTimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
        {
            formatted = raw;
            return true;
        }

        if (DateTime.TryParseExact(trimmed, IsoLocalDateTimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var isoLocal))
        {
            var hasSeconds = trimmed.Length > 16;
            formatted = isoLocal.ToString(hasSeconds ? "yyyy-MM-dd HH:mm:ss" : "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            return true;
        }

        if (DateTimeOffset.TryParseExact(trimmed, IsoUtcDateTimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var isoUtc))
        {
            formatted = $"{isoUtc.DateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}Z";
            return true;
        }

        if (DateTimeOffset.TryParseExact(trimmed, IsoOffsetDateTimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var isoOffset))
        {
            formatted = isoOffset.ToString("yyyy-MM-dd HH:mm:sszzz", CultureInfo.InvariantCulture);
            return true;
        }

        return false;
    }

    private static string FormatFieldDisplay(string fieldKey, FieldDescriptor? descriptor) =>
        descriptor is not null && !string.IsNullOrWhiteSpace(descriptor.Label) && !string.Equals(descriptor.Label, fieldKey, StringComparison.Ordinal)
            ? $"{descriptor.Label}（{fieldKey}）"
            : fieldKey;

    private static string DescribeJsonKind(JsonValueKind kind) => kind switch
    {
        JsonValueKind.True or JsonValueKind.False => "Boolean",
        JsonValueKind.String => "String",
        JsonValueKind.Number => "Number",
        JsonValueKind.Object => "Object",
        JsonValueKind.Array => "Array",
        JsonValueKind.Null => "Null",
        _ => "Undefined"
    };

    private static RenderDiagnostic CreateMissingRequired(
        string blockId,
        string? columnId,
        string fieldKey,
        string? recordKey,
        string message) => new()
    {
        Severity = DiagnosticSeverity.Error,
        Code = DiagnosticCode.MISSING_REQUIRED_FIELD,
        Stage = RenderStage.Binding,
        BlockId = blockId,
        ColumnId = columnId,
        FieldKey = fieldKey,
        RecordKey = recordKey,
        Message = message
    };

    private static RenderDiagnostic CreateTypeMismatch(
        string blockId,
        string? columnId,
        string fieldKey,
        string? recordKey,
        string message) => new()
    {
        Severity = DiagnosticSeverity.Error,
        Code = DiagnosticCode.FIELD_TYPE_MISMATCH,
        Stage = RenderStage.Binding,
        BlockId = blockId,
        ColumnId = columnId,
        FieldKey = fieldKey,
        RecordKey = recordKey,
        Message = message
    };

    private static string FormatDecimal(decimal value, FieldFormatOptions? format)
    {
        if (format is null)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        string formatted;
        if (format.Decimals.HasValue)
        {
            var decimals = Math.Clamp(format.Decimals.Value, 0, 10);
            var specifier = format.UseGrouping ? $"N{decimals}" : $"F{decimals}";
            formatted = value.ToString(specifier, CultureInfo.InvariantCulture);
        }
        else if (format.UseGrouping)
        {
            formatted = value.ToString("#,##0.##########", CultureInfo.InvariantCulture);
        }
        else
        {
            formatted = value.ToString(CultureInfo.InvariantCulture);
        }

        return ApplyPrefixAndUnit(formatted, format);
    }

    private static string ApplyPrefixAndUnit(string text, FieldFormatOptions? format)
    {
        if (format is null)
        {
            return text;
        }

        var prefix = format.Prefix ?? string.Empty;
        var unit = format.Unit ?? string.Empty;
        return $"{prefix}{text}{unit}";
    }

    /// <summary>校验 PNG 8 字节签名及完整块帧结构，确保正常抵达未截断的 IEND 结束块。</summary>
    private static bool IsCompletePngStream(byte[] bytes)
    {
        ReadOnlySpan<byte> signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (bytes.Length < signature.Length + 12 || !bytes.AsSpan(0, 8).SequenceEqual(signature))
        {
            return false;
        }

        var offset = 8;
        while (offset + 12 <= bytes.Length)
        {
            var chunkLength = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(offset, 4));
            if (chunkLength > (uint)(bytes.Length - offset - 12))
            {
                return false;
            }

            var typeSpan = bytes.AsSpan(offset + 4, 4);
            var isIend = typeSpan[0] == (byte)'I' && typeSpan[1] == (byte)'E' && typeSpan[2] == (byte)'N' && typeSpan[3] == (byte)'D';
            var crcOffset = offset + 8 + (int)chunkLength;
            offset = crcOffset + 4;

            if (isIend)
            {
                ReadOnlySpan<byte> expectedIendCrc = [0xAE, 0x42, 0x60, 0x82];
                return chunkLength == 0 && offset == bytes.Length && bytes.AsSpan(crcOffset, 4).SequenceEqual(expectedIendCrc);
            }
        }

        return false;
    }

    private static bool TryResolveFromStack(IReadOnlyList<JsonElement> scopeStack, string path, out JsonElement result)
    {
        foreach (var scope in scopeStack)
        {
            if (scope.ValueKind == JsonValueKind.Object && TryResolvePropertyPath(scope, path, out result))
            {
                return true;
            }
        }

        result = default;
        return false;
    }

    private static bool TryResolvePropertyPath(JsonElement scope, string path, out JsonElement result)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            result = default;
            return false;
        }

        var segments = path.Split('.');
        if (segments.Length == 0 || segments.Any(string.IsNullOrWhiteSpace))
        {
            result = default;
            return false;
        }

        var current = scope;
        foreach (var segment in segments)
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(segment, out current))
            {
                result = default;
                return false;
            }
        }

        result = current;
        return true;
    }
}
