using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using SkiaSharp;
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

internal sealed record BoundSignatureSlot(string SlotId, string RoleTitle, string NameText, string DateText, float MinHeightMm);

internal sealed record BoundSignatureGridBlock(
    string BlockId,
    string Label,
    int Columns,
    float FontSizePt,
    KeepTogetherMode KeepTogether,
    IReadOnlyList<BoundSignatureSlot> Slots) : BoundBlock(BlockId, Label);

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

internal sealed record BoundDocument(
    ReportTemplate Template,
    IReadOnlyList<BoundBlock> Blocks);

internal sealed partial class DataBinder
{
    [GeneratedRegex(@"\{\{\s*([A-Za-z0-9_.\-@]+)\s*\}\}", RegexOptions.Compiled)]
    private static partial Regex PlaceholderRegex();

    public BoundDocument Bind(
        ReportTemplate template,
        JsonElement rootData,
        DataCatalog? catalog,
        IReadOnlyDictionary<string, byte[]>? resources,
        List<RenderDiagnostic> diagnostics)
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

        TemplateValidator.Validate(template, catalog, diagnostics);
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

        var boundBlocks = BindBlockList(
            template.Blocks,
            [rootData],
            resources,
            groupNumberText: null,
            currentRecordKey: null,
            diagnostics);

        return new BoundDocument(template, boundBlocks);
    }

    private List<BoundBlock> BindBlockList(
        IReadOnlyList<ReportBlock> blocks,
        IReadOnlyList<JsonElement> scopeStack,
        IReadOnlyDictionary<string, byte[]>? resources,
        string? groupNumberText,
        string? currentRecordKey,
        List<RenderDiagnostic> diagnostics)
    {
        var boundBlocks = new List<BoundBlock>(blocks.Count);

        foreach (var block in blocks)
        {
            switch (block)
            {
                case TitleBlock title:
                    var titleText = ResolveTemplateText(title.TextTemplate, scopeStack, groupNumberText, title.BlockId, null, currentRecordKey, diagnostics);
                    boundBlocks.Add(new BoundTitleBlock(title.BlockId, title.Label, titleText, title.FontSizePt, title.Bold, title.Align, title.KeepWithNext));
                    break;

                case ParagraphBlock paragraph:
                    var paragraphText = ResolveTemplateText(paragraph.TextTemplate, scopeStack, groupNumberText, paragraph.BlockId, null, currentRecordKey, diagnostics);
                    boundBlocks.Add(new BoundParagraphBlock(paragraph.BlockId, paragraph.Label, paragraphText, paragraph.FontSizePt, paragraph.LineHeightMultiplier, paragraph.KeepWithNext));
                    break;

                case FieldGridBlock fieldGrid:
                    boundBlocks.Add(BindFieldGrid(fieldGrid, scopeStack, groupNumberText, currentRecordKey, diagnostics));
                    break;

                case TableBlock table:
                    boundBlocks.Add(BindTable(table, scopeStack, groupNumberText, currentRecordKey, diagnostics));
                    break;

                case SignatureGridBlock signatureGrid:
                    boundBlocks.Add(BindSignatureGrid(signatureGrid, scopeStack, groupNumberText, currentRecordKey, diagnostics));
                    break;

                case ImageBlock image:
                    boundBlocks.Add(BindImage(image, scopeStack, resources, groupNumberText, currentRecordKey, diagnostics));
                    break;

                case CheckGroupBlock checkGroup:
                    boundBlocks.Add(BindCheckGroup(checkGroup, scopeStack, currentRecordKey, diagnostics));
                    break;

                case GroupBlock group:
                    boundBlocks.Add(BindGroup(group, scopeStack, resources, currentRecordKey, diagnostics));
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

    private BoundFieldGridBlock BindFieldGrid(
        FieldGridBlock block,
        IReadOnlyList<JsonElement> scopeStack,
        string? groupNumberText,
        string? currentRecordKey,
        List<RenderDiagnostic> diagnostics)
    {
        var entries = new List<BoundFieldGridEntry>(block.Items.Count);
        foreach (var item in block.Items)
        {
            var value = ResolveScalarFieldFromStack(
                scopeStack,
                groupNumberText,
                item.FieldKey,
                item.Required,
                item.Format,
                block.BlockId,
                columnId: item.ItemId,
                recordKey: currentRecordKey,
                diagnostics);
            entries.Add(new BoundFieldGridEntry(item.ItemId, item.FieldKey, item.Label, value));
        }

        return new BoundFieldGridBlock(block.BlockId, block.Label, Math.Max(1, block.Columns), block.FontSizePt, entries);
    }

    private BoundTableBlock BindTable(
        TableBlock block,
        IReadOnlyList<JsonElement> scopeStack,
        string? groupNumberText,
        string? parentRecordKey,
        List<RenderDiagnostic> diagnostics)
    {
        var rows = new List<BoundTableRow>();
        var currentScope = scopeStack[0];

        if (!TryResolvePropertyPath(currentScope, block.DatasetKey, out var datasetElement) ||
            datasetElement.ValueKind == JsonValueKind.Null)
        {
            diagnostics.Add(new RenderDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = DiagnosticCode.MISSING_REQUIRED_FIELD,
                Stage = RenderStage.Binding,
                BlockId = block.BlockId,
                FieldKey = block.DatasetKey,
                RecordKey = parentRecordKey,
                Message = $"明细表 '{block.Label}' 绑定的集合字段 '{block.DatasetKey}' 缺失或为空值。"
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
                Message = $"明细表 '{block.Label}' 绑定的字段 '{block.DatasetKey}' 必须是数组集合。"
            });
        }
        else
        {
            var index = 0;
            foreach (var rowElement in datasetElement.EnumerateArray())
            {
                index++;
                var rowNumberText = index.ToString(CultureInfo.InvariantCulture);
                var recordKey = rowNumberText;

                if (!string.IsNullOrWhiteSpace(block.RowKeyField) &&
                    rowElement.ValueKind == JsonValueKind.Object &&
                    TryResolvePropertyPath(rowElement, block.RowKeyField, out var keyEl) &&
                    keyEl.ValueKind is JsonValueKind.String or JsonValueKind.Number)
                {
                    recordKey = keyEl.ToString();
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
                        cellText = ResolveScalarField(
                            rowElement,
                            col.FieldKey,
                            col.Required,
                            col.Format,
                            block.BlockId,
                            col.ColumnId,
                            recordKey,
                            diagnostics);
                    }

                    string? continuationPrefix = null;
                    if (col.AllowRowSplit)
                    {
                        var prefixTemplate = string.IsNullOrWhiteSpace(col.ContinuationPrefixTemplate)
                            ? "（续 {rowKey}）"
                            : col.ContinuationPrefixTemplate;
                        continuationPrefix = prefixTemplate
                            .Replace("{rowKey}", recordKey, StringComparison.Ordinal)
                            .Replace("{rowNumber}", rowNumberText, StringComparison.Ordinal);
                    }

                    cells.Add(new BoundTableCell(col.ColumnId, col.FieldKey, cellText, col.Align, col.AllowRowSplit, continuationPrefix));
                }

                rows.Add(new BoundTableRow(recordKey, cells));
            }
        }

        var summaryCells = new List<BoundTableSummaryCell>(block.SummaryCells.Count);
        foreach (var summary in block.SummaryCells)
        {
            string text;
            if (!string.IsNullOrWhiteSpace(summary.FieldKey))
            {
                var value = ResolveScalarFieldFromStack(
                    scopeStack,
                    groupNumberText,
                    summary.FieldKey,
                    required: false,
                    summary.Format,
                    block.BlockId,
                    summary.ColumnId,
                    recordKey: parentRecordKey,
                    diagnostics);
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

    private BoundSignatureGridBlock BindSignatureGrid(
        SignatureGridBlock block,
        IReadOnlyList<JsonElement> scopeStack,
        string? groupNumberText,
        string? currentRecordKey,
        List<RenderDiagnostic> diagnostics)
    {
        var slots = new List<BoundSignatureSlot>(block.Slots.Count);
        foreach (var slot in block.Slots)
        {
            var nameText = string.IsNullOrWhiteSpace(slot.NameFieldKey)
                ? string.Empty
                : ResolveScalarFieldFromStack(scopeStack, groupNumberText, slot.NameFieldKey, false, null, block.BlockId, slot.SlotId, currentRecordKey, diagnostics);
            var dateText = string.IsNullOrWhiteSpace(slot.DateFieldKey)
                ? string.Empty
                : ResolveScalarFieldFromStack(scopeStack, groupNumberText, slot.DateFieldKey, false, null, block.BlockId, slot.SlotId, currentRecordKey, diagnostics);

            slots.Add(new BoundSignatureSlot(slot.SlotId, slot.RoleTitle, nameText, dateText, slot.MinHeightMm));
        }

        return new BoundSignatureGridBlock(block.BlockId, block.Label, Math.Max(1, block.Columns), block.FontSizePt, block.KeepTogether, slots);
    }

    private BoundImageBlock BindImage(
        ImageBlock block,
        IReadOnlyList<JsonElement> scopeStack,
        IReadOnlyDictionary<string, byte[]>? resources,
        string? groupNumberText,
        string? currentRecordKey,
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
            if (!TryResolveFromStack(scopeStack, fieldKey, out var value) || value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            {
                if (block.Required)
                {
                    diagnostics.Add(new RenderDiagnostic
                    {
                        Severity = DiagnosticSeverity.Error,
                        Code = DiagnosticCode.MISSING_REQUIRED_FIELD,
                        Stage = RenderStage.Binding,
                        BlockId = block.BlockId,
                        FieldKey = fieldKey,
                        RecordKey = currentRecordKey,
                        Message = $"必填图片资源字段 '{fieldKey}' 缺失或为空值。"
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
                    Message = $"图片资源键字段 '{fieldKey}' 必须是字符串，实际为 '{value.ValueKind}'。"
                });
                return new BoundImageBlock(block.BlockId, block.Label, false, null, 0, 0, block.WidthMm, block.HeightMm, block.Align, null, block.CaptionFontSizePt);
            }

            resolvedKey = value.GetString()?.Trim();
            if (string.IsNullOrEmpty(resolvedKey))
            {
                if (block.Required)
                {
                    diagnostics.Add(new RenderDiagnostic
                    {
                        Severity = DiagnosticSeverity.Error,
                        Code = DiagnosticCode.MISSING_REQUIRED_FIELD,
                        Stage = RenderStage.Binding,
                        BlockId = block.BlockId,
                        FieldKey = fieldKey,
                        RecordKey = currentRecordKey,
                        Message = $"必填图片资源字段 '{fieldKey}' 为空字符串。"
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
            : ResolveTemplateText(block.CaptionTemplate, scopeStack, groupNumberText, block.BlockId, null, currentRecordKey, diagnostics);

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

    private BoundCheckGroupBlock BindCheckGroup(
        CheckGroupBlock block,
        IReadOnlyList<JsonElement> scopeStack,
        string? currentRecordKey,
        List<RenderDiagnostic> diagnostics)
    {
        var validKeys = new HashSet<string>(block.Options.Select(o => o.OptionKey), StringComparer.Ordinal);
        var selectedKeys = new HashSet<string>(StringComparer.Ordinal);

        if (!TryResolveFromStack(scopeStack, block.FieldKey, out var value) || value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
        {
            if (block.Required)
            {
                diagnostics.Add(new RenderDiagnostic
                {
                    Severity = DiagnosticSeverity.Error,
                    Code = DiagnosticCode.MISSING_REQUIRED_FIELD,
                    Stage = RenderStage.Binding,
                    BlockId = block.BlockId,
                    FieldKey = block.FieldKey,
                    RecordKey = currentRecordKey,
                    Message = $"必填勾选字段 '{block.FieldKey}' 缺失或为空值。"
                });
            }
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
                        if (block.Required)
                        {
                            diagnostics.Add(new RenderDiagnostic
                            {
                                Severity = DiagnosticSeverity.Error,
                                Code = DiagnosticCode.MISSING_REQUIRED_FIELD,
                                Stage = RenderStage.Binding,
                                BlockId = block.BlockId,
                                FieldKey = block.FieldKey,
                                RecordKey = currentRecordKey,
                                Message = $"必填勾选字段 '{block.FieldKey}' 为空字符串。"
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
                                Message = $"勾选组 '{block.Label}' 数组元素必须为字符串，实际为 '{elem.ValueKind}'。"
                            });
                            continue;
                        }

                        var token = elem.GetString()?.Trim() ?? string.Empty;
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

                    if (count == 0 && block.Required)
                    {
                        diagnostics.Add(new RenderDiagnostic
                        {
                            Severity = DiagnosticSeverity.Error,
                            Code = DiagnosticCode.MISSING_REQUIRED_FIELD,
                            Stage = RenderStage.Binding,
                            BlockId = block.BlockId,
                            FieldKey = block.FieldKey,
                            RecordKey = currentRecordKey,
                            Message = $"必填勾选字段 '{block.FieldKey}' 为空数组。"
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
                        Message = $"勾选组 '{block.Label}' 期望字符串、布尔或字符串数组，实际为 '{value.ValueKind}'。"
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
        IReadOnlyDictionary<string, byte[]>? resources,
        string? parentRecordKey,
        List<RenderDiagnostic> diagnostics)
    {
        var instances = new List<BoundGroupInstance>();
        var currentScope = scopeStack[0];

        if (!TryResolvePropertyPath(currentScope, block.DatasetKey, out var datasetElement) ||
            datasetElement.ValueKind == JsonValueKind.Null)
        {
            diagnostics.Add(new RenderDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = DiagnosticCode.MISSING_REQUIRED_FIELD,
                Stage = RenderStage.Binding,
                BlockId = block.BlockId,
                FieldKey = block.DatasetKey,
                RecordKey = parentRecordKey,
                Message = $"分组区块 '{block.Label}' 绑定的集合字段 '{block.DatasetKey}' 缺失或为空值。"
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
                Message = $"分组区块 '{block.Label}' 绑定的字段 '{block.DatasetKey}' 必须是数组集合。"
            });
            return new BoundGroupBlock(block.BlockId, block.Label, block, instances);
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
                    Message = $"分组区块 '{block.Label}' 第 {index} 项必须是 JSON 对象。"
                });
                continue;
            }

            var recordKey = groupNumberText;
            if (!string.IsNullOrWhiteSpace(block.GroupKeyField) &&
                TryResolvePropertyPath(itemElement, block.GroupKeyField, out var keyEl) &&
                keyEl.ValueKind is JsonValueKind.String or JsonValueKind.Number)
            {
                recordKey = keyEl.ToString();
            }

            var childStack = new List<JsonElement>(scopeStack.Count + 1) { itemElement };
            childStack.AddRange(scopeStack);

            var headerText = string.IsNullOrWhiteSpace(block.HeaderTemplate)
                ? null
                : ResolveTemplateText(block.HeaderTemplate, childStack, groupNumberText, block.BlockId, null, recordKey, diagnostics);
            var footerText = string.IsNullOrWhiteSpace(block.FooterTemplate)
                ? null
                : ResolveTemplateText(block.FooterTemplate, childStack, groupNumberText, block.BlockId, null, recordKey, diagnostics);
            var boundChildren = BindBlockList(block.Children, childStack, resources, groupNumberText, recordKey, diagnostics);

            instances.Add(new BoundGroupInstance(recordKey, headerText, footerText, boundChildren));
        }

        return new BoundGroupBlock(block.BlockId, block.Label, block, instances);
    }

    private string ResolveTemplateText(
        string templateText,
        IReadOnlyList<JsonElement> scopeStack,
        string? groupNumberText,
        string blockId,
        string? columnId,
        string? recordKey,
        List<RenderDiagnostic> diagnostics)
    {
        return PlaceholderRegex().Replace(templateText, match =>
        {
            var fieldKey = match.Groups[1].Value;
            return ResolveScalarFieldFromStack(scopeStack, groupNumberText, fieldKey, required: false, format: null, blockId, columnId, recordKey, diagnostics);
        });
    }

    private static string ResolveScalarFieldFromStack(
        IReadOnlyList<JsonElement> scopeStack,
        string? groupNumberText,
        string fieldKey,
        bool required,
        FieldFormatOptions? format,
        string blockId,
        string? columnId,
        string? recordKey,
        List<RenderDiagnostic> diagnostics)
    {
        if (groupNumberText is not null && string.Equals(fieldKey, "@groupNumber", StringComparison.Ordinal))
        {
            return ApplyPrefixAndUnit(groupNumberText, format);
        }

        if (!TryResolveFromStack(scopeStack, fieldKey, out var value))
        {
            if (required)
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
                    Message = $"必填字段 '{fieldKey}' 缺失。"
                });
            }
            return string.Empty;
        }

        return FormatResolvedScalar(value, fieldKey, required, format, blockId, columnId, recordKey, diagnostics);
    }

    private static string ResolveScalarField(
        JsonElement scope,
        string fieldKey,
        bool required,
        FieldFormatOptions? format,
        string blockId,
        string? columnId,
        string? recordKey,
        List<RenderDiagnostic> diagnostics)
    {
        if (scope.ValueKind != JsonValueKind.Object || !TryResolvePropertyPath(scope, fieldKey, out var value))
        {
            if (required)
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
                    Message = $"必填字段 '{fieldKey}' 缺失。"
                });
            }
            return string.Empty;
        }

        return FormatResolvedScalar(value, fieldKey, required, format, blockId, columnId, recordKey, diagnostics);
    }

    private static string FormatResolvedScalar(
        JsonElement value,
        string fieldKey,
        bool required,
        FieldFormatOptions? format,
        string blockId,
        string? columnId,
        string? recordKey,
        List<RenderDiagnostic> diagnostics)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Undefined:
            case JsonValueKind.Null:
                if (required)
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
                        Message = $"必填字段 '{fieldKey}' 为空值。"
                    });
                }
                return string.Empty;

            case JsonValueKind.String:
                var str = value.GetString() ?? string.Empty;
                if (string.IsNullOrEmpty(str))
                {
                    if (required)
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
                            Message = $"必填字段 '{fieldKey}' 为空字符串。"
                        });
                    }
                    return string.Empty;
                }

                if (format is not null && (format.Decimals.HasValue || format.UseGrouping))
                {
                    if (decimal.TryParse(str, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsedDecimal))
                    {
                        return FormatDecimal(parsedDecimal, format);
                    }

                    diagnostics.Add(new RenderDiagnostic
                    {
                        Severity = DiagnosticSeverity.Error,
                        Code = DiagnosticCode.FIELD_TYPE_MISMATCH,
                        Stage = RenderStage.Binding,
                        BlockId = blockId,
                        ColumnId = columnId,
                        FieldKey = fieldKey,
                        RecordKey = recordKey,
                        Message = $"字段 '{fieldKey}' 声明了数值格式，但值无法按十进制解析。"
                    });
                    return string.Empty;
                }

                return ApplyPrefixAndUnit(str, format);

            case JsonValueKind.Number:
                // 严格按 decimal 解析，数值 0 为合法有效值
                if (value.TryGetDecimal(out var decVal))
                {
                    return FormatDecimal(decVal, format);
                }

                return ApplyPrefixAndUnit(value.GetRawText(), format);

            case JsonValueKind.True:
                return "是";

            case JsonValueKind.False:
                return "否";

            default:
                diagnostics.Add(new RenderDiagnostic
                {
                    Severity = DiagnosticSeverity.Error,
                    Code = DiagnosticCode.FIELD_TYPE_MISMATCH,
                    Stage = RenderStage.Binding,
                    BlockId = blockId,
                    ColumnId = columnId,
                    FieldKey = fieldKey,
                    RecordKey = recordKey,
                    Message = $"字段 '{fieldKey}' 期望标量值，实际为 '{value.ValueKind}'。"
                });
                return string.Empty;
        }
    }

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
