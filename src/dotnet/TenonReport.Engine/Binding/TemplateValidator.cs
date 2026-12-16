using System.Text.RegularExpressions;
using TenonReport.Contracts;

namespace TenonReport.Engine.Binding;

/// <summary>
/// 模板 Schema 自检与字段目录契约校验。仅按稳定 fieldKey / columnId 校验，完全忽略显示名。
/// </summary>
internal static partial class TemplateValidator
{
    private const int MaxGroupNestingDepth = 4;

    [GeneratedRegex(@"\{\{\s*([A-Za-z0-9_.\-@]+)\s*\}\}", RegexOptions.Compiled)]
    private static partial Regex PlaceholderRegex();

    public static void Validate(ReportTemplate template, DataCatalog? catalog, List<RenderDiagnostic> diagnostics)
    {
        ValidateStructure(template, diagnostics);

        if (catalog is null)
        {
            return;
        }

        ValidateCatalogTree(catalog.Fields, "字段目录", diagnostics);
        var rootScope = IndexFields(catalog.Fields);
        ValidateBlocksAgainstCatalog(template.Blocks, [rootScope], inGroup: false, diagnostics);
    }

    private static void ValidateStructure(ReportTemplate template, List<RenderDiagnostic> diagnostics)
    {
        ValidateBand(template.Header, "page-header", "页眉", diagnostics);
        ValidateBand(template.Footer, "page-footer", "页脚", diagnostics);

        var seenBlockIds = new HashSet<string>(StringComparer.Ordinal);
        ValidateStructureBlocks(template.Blocks, seenBlockIds, groupDepth: 0, diagnostics);
    }

    private static void ValidateStructureBlocks(
        IReadOnlyList<ReportBlock> blocks,
        HashSet<string> seenBlockIds,
        int groupDepth,
        List<RenderDiagnostic> diagnostics)
    {
        foreach (var block in blocks)
        {
            if (string.IsNullOrWhiteSpace(block.BlockId))
            {
                diagnostics.Add(SchemaError(null, null, null, "存在 blockId 为空的区块，每个区块必须有稳定的 blockId。"));
                continue;
            }

            if (!seenBlockIds.Add(block.BlockId))
            {
                diagnostics.Add(SchemaError(block.BlockId, null, null, $"blockId '{block.BlockId}' 重复，区块标识在模板内必须全局唯一。"));
            }

            switch (block)
            {
                case TableBlock table:
                    ValidateTableStructure(table, diagnostics);
                    break;

                case ImageBlock image:
                    ValidateImageStructure(image, diagnostics);
                    break;

                case CheckGroupBlock checkGroup:
                    ValidateCheckGroupStructure(checkGroup, diagnostics);
                    break;

                case GroupBlock group:
                    ValidateGroupStructure(group, seenBlockIds, groupDepth, diagnostics);
                    break;
            }
        }
    }

    private static void ValidateTableStructure(TableBlock table, List<RenderDiagnostic> diagnostics)
    {
        if (table.Columns.Count == 0)
        {
            diagnostics.Add(SchemaError(table.BlockId, null, null, $"明细表 '{table.Label}' 没有任何列。"));
        }

        var seenColumnIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var column in table.Columns)
        {
            if (string.IsNullOrWhiteSpace(column.ColumnId))
            {
                diagnostics.Add(SchemaError(table.BlockId, null, column.FieldKey, $"明细表 '{table.Label}' 存在 columnId 为空的列。"));
                continue;
            }

            if (!seenColumnIds.Add(column.ColumnId))
            {
                diagnostics.Add(SchemaError(table.BlockId, column.ColumnId, column.FieldKey, $"明细表 '{table.Label}' 中 columnId '{column.ColumnId}' 重复。"));
            }

            if (column.WidthWeight <= 0f)
            {
                diagnostics.Add(SchemaError(table.BlockId, column.ColumnId, column.FieldKey, $"明细表列 '{column.ColumnId}' 的宽度权重必须大于 0。"));
            }
        }

        var seenSummaryColumnIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var summary in table.SummaryCells)
        {
            if (string.IsNullOrWhiteSpace(summary.ColumnId))
            {
                diagnostics.Add(SchemaError(table.BlockId, null, summary.FieldKey, $"明细表 '{table.Label}' 的表尾汇总存在 columnId 为空的项。"));
                continue;
            }

            if (!seenColumnIds.Contains(summary.ColumnId))
            {
                diagnostics.Add(SchemaError(table.BlockId, summary.ColumnId, summary.FieldKey, $"表尾汇总引用了不存在的列 '{summary.ColumnId}'。"));
                continue;
            }

            if (!seenSummaryColumnIds.Add(summary.ColumnId))
            {
                diagnostics.Add(SchemaError(table.BlockId, summary.ColumnId, summary.FieldKey, $"表尾汇总重复引用了同一列 '{summary.ColumnId}'。"));
            }
        }
    }

    private static void ValidateImageStructure(ImageBlock image, List<RenderDiagnostic> diagnostics)
    {
        var hasStatic = !string.IsNullOrWhiteSpace(image.ResourceKey);
        var hasField = !string.IsNullOrWhiteSpace(image.ResourceKeyField);
        if (!hasStatic && !hasField)
        {
            diagnostics.Add(SchemaError(image.BlockId, null, null, $"图片区块 '{image.Label}' 必须配置静态受控资源键（resourceKey）或绑定字段（resourceKeyField）。"));
        }
        else if (hasStatic && hasField)
        {
            diagnostics.Add(SchemaError(image.BlockId, null, image.ResourceKeyField, $"图片区块 '{image.Label}' 不能同时设置 resourceKey 与 resourceKeyField，请只保留一种来源。"));
        }

        if (image.WidthMm <= 0f || image.HeightMm <= 0f)
        {
            diagnostics.Add(SchemaError(image.BlockId, null, image.ResourceKeyField, $"图片区块 '{image.Label}' 的宽高必须大于 0 mm。"));
        }

        if (image.CaptionFontSizePt <= 0f)
        {
            diagnostics.Add(SchemaError(image.BlockId, null, image.ResourceKeyField, $"图片区块 '{image.Label}' 的图注字号必须大于 0 pt。"));
        }
    }

    private static void ValidateCheckGroupStructure(CheckGroupBlock checkGroup, List<RenderDiagnostic> diagnostics)
    {
        if (string.IsNullOrWhiteSpace(checkGroup.FieldKey))
        {
            diagnostics.Add(SchemaError(checkGroup.BlockId, null, null, $"勾选组 '{checkGroup.Label}' 必须绑定字段标识（fieldKey）。"));
        }

        if (checkGroup.Columns <= 0)
        {
            diagnostics.Add(SchemaError(checkGroup.BlockId, null, checkGroup.FieldKey, $"勾选组 '{checkGroup.Label}' 的列数必须大于 0。"));
        }

        if (checkGroup.FontSizePt <= 0f)
        {
            diagnostics.Add(SchemaError(checkGroup.BlockId, null, checkGroup.FieldKey, $"勾选组 '{checkGroup.Label}' 的字号必须大于 0 pt。"));
        }

        if (checkGroup.Options.Count == 0)
        {
            diagnostics.Add(SchemaError(checkGroup.BlockId, null, checkGroup.FieldKey, $"勾选组 '{checkGroup.Label}' 至少需要配置 1 个候选项。"));
            return;
        }

        var seenOptionKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var option in checkGroup.Options)
        {
            if (string.IsNullOrWhiteSpace(option.OptionKey))
            {
                diagnostics.Add(SchemaError(checkGroup.BlockId, null, checkGroup.FieldKey, $"勾选组 '{checkGroup.Label}' 存在 optionKey 为空的候选项。"));
                continue;
            }

            if (!seenOptionKeys.Add(option.OptionKey))
            {
                diagnostics.Add(SchemaError(checkGroup.BlockId, option.OptionKey, checkGroup.FieldKey, $"勾选组 '{checkGroup.Label}' 中 optionKey '{option.OptionKey}' 重复。"));
            }

            if (string.IsNullOrWhiteSpace(option.Label))
            {
                diagnostics.Add(SchemaError(checkGroup.BlockId, option.OptionKey, checkGroup.FieldKey, $"勾选组 '{checkGroup.Label}' 候选项 '{option.OptionKey}' 的显示文本不能为空。"));
            }
        }
    }

    private static void ValidateGroupStructure(
        GroupBlock group,
        HashSet<string> seenBlockIds,
        int groupDepth,
        List<RenderDiagnostic> diagnostics)
    {
        if (groupDepth + 1 > MaxGroupNestingDepth)
        {
            diagnostics.Add(SchemaError(group.BlockId, null, group.DatasetKey, $"分组区块 '{group.Label}' 嵌套深度超过上限（最多 {MaxGroupNestingDepth} 层）。"));
            return;
        }

        if (string.IsNullOrWhiteSpace(group.DatasetKey))
        {
            diagnostics.Add(SchemaError(group.BlockId, null, null, $"分组区块 '{group.Label}' 必须绑定集合字段（datasetKey）。"));
        }

        if (group.HeaderFontSizePt <= 0f || group.FooterFontSizePt <= 0f)
        {
            diagnostics.Add(SchemaError(group.BlockId, null, group.DatasetKey, $"分组区块 '{group.Label}' 的分组头与分组尾字号必须大于 0 pt。"));
        }

        if (group.Children.Count == 0 &&
            string.IsNullOrWhiteSpace(group.HeaderTemplate) &&
            string.IsNullOrWhiteSpace(group.FooterTemplate))
        {
            diagnostics.Add(SchemaError(group.BlockId, null, group.DatasetKey, $"分组区块 '{group.Label}' 至少需要配置分组头、子区块或分组尾之一。"));
        }

        ValidateStructureBlocks(group.Children, seenBlockIds, groupDepth + 1, diagnostics);
    }

    private static void ValidateBlocksAgainstCatalog(
        IReadOnlyList<ReportBlock> blocks,
        IReadOnlyList<Dictionary<string, FieldDescriptor>> scopeChain,
        bool inGroup,
        List<RenderDiagnostic> diagnostics)
    {
        foreach (var block in blocks)
        {
            switch (block)
            {
                case TitleBlock title:
                    ValidatePlaceholders(title.TextTemplate, title.BlockId, scopeChain, inGroup, diagnostics);
                    break;

                case ParagraphBlock paragraph:
                    ValidatePlaceholders(paragraph.TextTemplate, paragraph.BlockId, scopeChain, inGroup, diagnostics);
                    break;

                case FieldGridBlock grid:
                    foreach (var item in grid.Items)
                    {
                        ValidateScalarBinding(item.FieldKey, item.Format, grid.BlockId, item.ItemId, scopeChain, inGroup, diagnostics);
                    }
                    break;

                case TableBlock table:
                    ValidateTable(table, scopeChain, inGroup, diagnostics);
                    break;

                case SignatureGridBlock signature:
                    foreach (var slot in signature.Slots)
                    {
                        if (!string.IsNullOrWhiteSpace(slot.NameFieldKey))
                        {
                            ValidateScalarBinding(slot.NameFieldKey, null, signature.BlockId, slot.SlotId, scopeChain, inGroup, diagnostics);
                        }

                        if (!string.IsNullOrWhiteSpace(slot.DateFieldKey))
                        {
                            ValidateScalarBinding(slot.DateFieldKey, null, signature.BlockId, slot.SlotId, scopeChain, inGroup, diagnostics);
                        }
                    }
                    break;

                case ImageBlock image:
                    ValidateImageAgainstCatalog(image, scopeChain, inGroup, diagnostics);
                    break;

                case CheckGroupBlock checkGroup:
                    ValidateCheckGroupAgainstCatalog(checkGroup, scopeChain, diagnostics);
                    break;

                case GroupBlock group:
                    ValidateGroupAgainstCatalog(group, scopeChain, diagnostics);
                    break;
            }
        }
    }

    private static void ValidateImageAgainstCatalog(
        ImageBlock image,
        IReadOnlyList<Dictionary<string, FieldDescriptor>> scopeChain,
        bool inGroup,
        List<RenderDiagnostic> diagnostics)
    {
        if (!string.IsNullOrWhiteSpace(image.ResourceKeyField))
        {
            var descriptor = ValidateScalarBinding(image.ResourceKeyField, null, image.BlockId, null, scopeChain, inGroup: false, diagnostics);
            if (descriptor is not null && descriptor.DataType != FieldDataType.String)
            {
                diagnostics.Add(new RenderDiagnostic
                {
                    Severity = DiagnosticSeverity.Error,
                    Code = DiagnosticCode.FIELD_TYPE_MISMATCH,
                    Stage = RenderStage.Schema,
                    BlockId = image.BlockId,
                    FieldKey = image.ResourceKeyField,
                    Message = $"图片区块 '{image.Label}' 绑定的资源键字段 '{image.ResourceKeyField}' 必须是字符串类型，实际为 {descriptor.DataType}。"
                });
            }
        }

        if (!string.IsNullOrWhiteSpace(image.CaptionTemplate))
        {
            ValidatePlaceholders(image.CaptionTemplate, image.BlockId, scopeChain, inGroup, diagnostics);
        }
    }

    private static void ValidateCheckGroupAgainstCatalog(
        CheckGroupBlock checkGroup,
        IReadOnlyList<Dictionary<string, FieldDescriptor>> scopeChain,
        List<RenderDiagnostic> diagnostics)
    {
        if (string.IsNullOrWhiteSpace(checkGroup.FieldKey))
        {
            return;
        }

        var descriptor = ValidateScalarBinding(checkGroup.FieldKey, null, checkGroup.BlockId, null, scopeChain, inGroup: false, diagnostics);
        if (descriptor is not null && descriptor.DataType is not (FieldDataType.String or FieldDataType.Boolean))
        {
            diagnostics.Add(new RenderDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = DiagnosticCode.FIELD_TYPE_MISMATCH,
                Stage = RenderStage.Schema,
                BlockId = checkGroup.BlockId,
                FieldKey = checkGroup.FieldKey,
                Message = $"勾选组 '{checkGroup.Label}' 绑定的字段 '{checkGroup.FieldKey}' 必须为字符串或布尔类型，实际为 {descriptor.DataType}。"
            });
        }
    }

    private static void ValidateGroupAgainstCatalog(
        GroupBlock group,
        IReadOnlyList<Dictionary<string, FieldDescriptor>> scopeChain,
        List<RenderDiagnostic> diagnostics)
    {
        if (string.IsNullOrWhiteSpace(group.DatasetKey))
        {
            return;
        }

        var currentScope = scopeChain[0];
        if (!currentScope.TryGetValue(group.DatasetKey, out var dataset))
        {
            diagnostics.Add(new RenderDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = DiagnosticCode.MISSING_REQUIRED_FIELD,
                Stage = RenderStage.Schema,
                BlockId = group.BlockId,
                FieldKey = group.DatasetKey,
                Message = $"在当前字段目录作用域中找不到分组集合 '{group.DatasetKey}'，请重新绑定分组 '{group.Label}'。"
            });
            return;
        }

        if (dataset.DataType != FieldDataType.Collection)
        {
            diagnostics.Add(new RenderDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = DiagnosticCode.FIELD_TYPE_MISMATCH,
                Stage = RenderStage.Schema,
                BlockId = group.BlockId,
                FieldKey = group.DatasetKey,
                Message = $"字段 '{group.DatasetKey}' 不是集合类型，不能作为分组区块数据源。"
            });
            return;
        }

        // 集合未声明 Children（为 null 或空）时仍按空子目录压栈，严格校验内部绑定，绝不绕过
        var childScope = IndexFields(dataset.Children);
        var nextChain = new List<Dictionary<string, FieldDescriptor>>(scopeChain.Count + 1) { childScope };
        nextChain.AddRange(scopeChain);

        if (!string.IsNullOrWhiteSpace(group.GroupKeyField))
        {
            ValidateScalarBinding(group.GroupKeyField, null, group.BlockId, null, [childScope], inGroup: false, diagnostics);
        }

        if (!string.IsNullOrWhiteSpace(group.HeaderTemplate))
        {
            ValidatePlaceholders(group.HeaderTemplate, group.BlockId, nextChain, inGroup: true, diagnostics);
        }

        if (!string.IsNullOrWhiteSpace(group.FooterTemplate))
        {
            ValidatePlaceholders(group.FooterTemplate, group.BlockId, nextChain, inGroup: true, diagnostics);
        }

        ValidateBlocksAgainstCatalog(group.Children, nextChain, inGroup: true, diagnostics);
    }

    private static void ValidatePlaceholders(
        string text,
        string blockId,
        IReadOnlyList<Dictionary<string, FieldDescriptor>> scopeChain,
        bool inGroup,
        List<RenderDiagnostic> diagnostics)
    {
        foreach (Match match in PlaceholderRegex().Matches(text))
        {
            ValidateScalarBinding(match.Groups[1].Value, null, blockId, null, scopeChain, inGroup, diagnostics);
        }
    }

    private static void ValidateCatalogTree(
        IEnumerable<FieldDescriptor> fields,
        string scopeName,
        List<RenderDiagnostic> diagnostics)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in fields)
        {
            if (string.IsNullOrWhiteSpace(field.FieldKey))
            {
                diagnostics.Add(SchemaError(null, null, null, $"{scopeName}中存在 fieldKey 为空的字段。"));
                continue;
            }

            if (!seen.Add(field.FieldKey))
            {
                diagnostics.Add(SchemaError(null, null, field.FieldKey, $"{scopeName}中 fieldKey '{field.FieldKey}' 重复，已保留首个定义。"));
                continue;
            }

            if (field.Children is { Count: > 0 })
            {
                ValidateCatalogTree(field.Children, $"字段 '{field.FieldKey}' 的子字段", diagnostics);
            }
        }
    }

    private static Dictionary<string, FieldDescriptor> IndexFields(IEnumerable<FieldDescriptor>? fields)
    {
        var index = new Dictionary<string, FieldDescriptor>(StringComparer.Ordinal);
        if (fields is null)
        {
            return index;
        }

        foreach (var field in fields)
        {
            if (!string.IsNullOrWhiteSpace(field.FieldKey))
            {
                index.TryAdd(field.FieldKey, field);
            }
        }

        return index;
    }

    private static void ValidateTable(
        TableBlock table,
        IReadOnlyList<Dictionary<string, FieldDescriptor>> scopeChain,
        bool inGroup,
        List<RenderDiagnostic> diagnostics)
    {
        // 表尾汇总绑定当前或外层标量：先校验，不因为数据集缺失而漏掉
        foreach (var summary in table.SummaryCells)
        {
            if (!string.IsNullOrWhiteSpace(summary.FieldKey))
            {
                ValidateScalarBinding(summary.FieldKey, summary.Format, table.BlockId, summary.ColumnId, scopeChain, inGroup, diagnostics);
            }
        }

        var currentScope = scopeChain[0];
        if (!currentScope.TryGetValue(table.DatasetKey, out var dataset))
        {
            diagnostics.Add(new RenderDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = DiagnosticCode.MISSING_REQUIRED_FIELD,
                Stage = RenderStage.Schema,
                BlockId = table.BlockId,
                FieldKey = table.DatasetKey,
                Message = $"在字段目录中找不到明细集合 '{table.DatasetKey}'，请重新绑定明细表 '{table.Label}'。"
            });
            return;
        }

        if (dataset.DataType != FieldDataType.Collection)
        {
            diagnostics.Add(new RenderDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = DiagnosticCode.FIELD_TYPE_MISMATCH,
                Stage = RenderStage.Schema,
                BlockId = table.BlockId,
                FieldKey = table.DatasetKey,
                Message = $"字段 '{table.DatasetKey}' 不是集合类型，不能作为明细表数据源。"
            });
            return;
        }

        // 即使集合未声明 Children（为 null 或空列表），也按空目录严格校验每一列，避免绕过目录检查
        var children = IndexFields(dataset.Children);
        foreach (var column in table.Columns)
        {
            if (string.Equals(column.FieldKey, "@rowNumber", StringComparison.Ordinal))
            {
                continue;
            }

            ValidateScalarBinding(column.FieldKey, column.Format, table.BlockId, column.ColumnId, [children], inGroup: false, diagnostics);
        }
    }

    private static FieldDescriptor? ValidateScalarBinding(
        string fieldKey,
        FieldFormatOptions? format,
        string blockId,
        string? columnId,
        IReadOnlyList<Dictionary<string, FieldDescriptor>> scopeChain,
        bool inGroup,
        List<RenderDiagnostic> diagnostics)
    {
        if (inGroup && string.Equals(fieldKey, "@groupNumber", StringComparison.Ordinal))
        {
            return null;
        }

        if (!TryResolveScalarDescriptor(scopeChain, fieldKey, out var descriptor, out var traversedCollection))
        {
            if (traversedCollection)
            {
                diagnostics.Add(new RenderDiagnostic
                {
                    Severity = DiagnosticSeverity.Error,
                    Code = DiagnosticCode.FIELD_TYPE_MISMATCH,
                    Stage = RenderStage.Schema,
                    BlockId = blockId,
                    ColumnId = columnId,
                    FieldKey = fieldKey,
                    Message = $"标量绑定路径 '{fieldKey}' 不能穿过集合字段访问子字段，请改用明细表或分组作用域。"
                });
                return null;
            }

            diagnostics.Add(new RenderDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = DiagnosticCode.MISSING_REQUIRED_FIELD,
                Stage = RenderStage.Schema,
                BlockId = blockId,
                ColumnId = columnId,
                FieldKey = fieldKey,
                Message = $"在字段目录中找不到绑定字段 '{fieldKey}'，请重新绑定。"
            });
            return null;
        }

        if (descriptor!.DataType == FieldDataType.Collection)
        {
            diagnostics.Add(new RenderDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = DiagnosticCode.FIELD_TYPE_MISMATCH,
                Stage = RenderStage.Schema,
                BlockId = blockId,
                ColumnId = columnId,
                FieldKey = fieldKey,
                Message = $"集合字段 '{fieldKey}' 不能绑定到标量控件。"
            });
            return null;
        }

        var hasNumericFormat = format is not null && (format.Decimals.HasValue || format.UseGrouping);
        if (hasNumericFormat && descriptor.DataType is FieldDataType.Boolean or FieldDataType.Date)
        {
            diagnostics.Add(new RenderDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = DiagnosticCode.FIELD_TYPE_MISMATCH,
                Stage = RenderStage.Schema,
                BlockId = blockId,
                ColumnId = columnId,
                FieldKey = fieldKey,
                Message = $"字段 '{fieldKey}' 的目录类型为 {descriptor.DataType}，不能应用数值格式。"
            });
        }

        return descriptor;
    }

    private static bool TryResolveScalarDescriptor(
        IReadOnlyList<Dictionary<string, FieldDescriptor>> scopeChain,
        string path,
        out FieldDescriptor? descriptor,
        out bool traversedCollection)
    {
        descriptor = null;
        traversedCollection = false;

        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var segments = path.Split('.');
        if (segments.Length == 0 || segments.Any(string.IsNullOrWhiteSpace))
        {
            return false;
        }

        FieldDescriptor? current = null;
        foreach (var scope in scopeChain)
        {
            if (scope.TryGetValue(segments[0], out current))
            {
                break;
            }
        }

        if (current is null)
        {
            return false;
        }

        for (var i = 1; i < segments.Length; i++)
        {
            if (current.DataType == FieldDataType.Collection)
            {
                traversedCollection = true;
                return false;
            }

            var next = current.Children?.FirstOrDefault(c => string.Equals(c.FieldKey, segments[i], StringComparison.Ordinal));
            if (next is null)
            {
                return false;
            }

            current = next;
        }

        descriptor = current;
        return true;
    }

    private static void ValidateBand(HeaderFooterBand? band, string bandId, string bandLabel, List<RenderDiagnostic> diagnostics)
    {
        if (band is null)
        {
            return;
        }

        if (band.HeightMm < 0f)
        {
            diagnostics.Add(SchemaError(bandId, null, null, $"{bandLabel}高度不能小于 0 mm。"));
        }

        if (band.FontSizePt <= 0f)
        {
            diagnostics.Add(SchemaError(bandId, null, null, $"{bandLabel}字号必须大于 0 pt。"));
        }
    }

    private static RenderDiagnostic SchemaError(string? blockId, string? columnId, string? fieldKey, string message) => new()
    {
        Severity = DiagnosticSeverity.Error,
        Code = DiagnosticCode.INVALID_SCHEMA,
        Stage = RenderStage.Schema,
        BlockId = blockId,
        ColumnId = columnId,
        FieldKey = fieldKey,
        Message = message
    };
}
