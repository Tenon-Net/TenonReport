using TenonReport.Contracts;

namespace TenonReport.Engine.Binding;

/// <summary>
/// 模板 Schema 自检与字段目录契约校验。仅按稳定 fieldKey / columnId 校验，完全忽略显示名。
/// </summary>
internal static class TemplateValidator
{
    private const int MaxGroupNestingDepth = 4;
    private const float PointsPerMm = 72f / 25.4f;
    private const float MinPageDimensionMm = 20f;
    private const float MaxPageDimensionMm = 2000f;
    private const float MinEffectiveContentSpanPt = 20f;

    public static void Validate(
        ReportTemplate template,
        DataCatalog? catalog,
        List<RenderDiagnostic> diagnostics,
        BindingMode mode = BindingMode.Compatible)
    {
        Dictionary<string, FieldDescriptor>? rootScope = catalog is null ? null : IndexFields(catalog.Fields);
        IReadOnlyList<Dictionary<string, FieldDescriptor>>? rootChain = rootScope is null ? null : [rootScope];

        ValidateStructure(template, mode, rootChain, diagnostics);

        if (catalog is null || rootScope is null || rootChain is null)
        {
            return;
        }

        ValidateCatalogTree(catalog.Fields, "字段目录", diagnostics);
        ValidateBandAgainstCatalog(template.Header, "page-header", "页眉", rootChain, diagnostics);
        ValidateBandAgainstCatalog(template.Footer, "page-footer", "页脚", rootChain, diagnostics);
        ValidateBlocksAgainstCatalog(template.Blocks, rootChain, inGroup: false, diagnostics);
    }

    private static void ValidateStructure(
        ReportTemplate template,
        BindingMode mode,
        IReadOnlyList<Dictionary<string, FieldDescriptor>>? rootChain,
        List<RenderDiagnostic> diagnostics)
    {
        ValidatePageSettings(template.Page, template.Header, template.Footer, diagnostics);
        ValidateBand(template.Header, "page-header", "页眉", mode, rootChain, diagnostics);
        ValidateBand(template.Footer, "page-footer", "页脚", mode, rootChain, diagnostics);

        var seenBlockIds = new HashSet<string>(StringComparer.Ordinal);
        ValidateStructureBlocks(template.Blocks, seenBlockIds, groupDepth: 0, mode, rootChain, diagnostics);
    }

    private static void ValidatePageSettings(
        PageSettings? page,
        HeaderFooterBand? header,
        HeaderFooterBand? footer,
        List<RenderDiagnostic> diagnostics)
    {
        if (page is null)
        {
            diagnostics.Add(SchemaError("page-settings", null, null, "模板缺少页面设置（page）。"));
            return;
        }

        var dimensionsValid = true;
        if (!float.IsFinite(page.WidthMm) || page.WidthMm < MinPageDimensionMm || page.WidthMm > MaxPageDimensionMm)
        {
            diagnostics.Add(SchemaError(
                "page-settings",
                "widthMm",
                null,
                $"页面宽度（{page.WidthMm} mm）无效，必须在 {MinPageDimensionMm:F0} ~ {MaxPageDimensionMm:F0} mm 范围内。"));
            dimensionsValid = false;
        }

        if (!float.IsFinite(page.HeightMm) || page.HeightMm < MinPageDimensionMm || page.HeightMm > MaxPageDimensionMm)
        {
            diagnostics.Add(SchemaError(
                "page-settings",
                "heightMm",
                null,
                $"页面高度（{page.HeightMm} mm）无效，必须在 {MinPageDimensionMm:F0} ~ {MaxPageDimensionMm:F0} mm 范围内。"));
            dimensionsValid = false;
        }

        var marginsValid = true;
        ValidateMargin(page.MarginTopMm, "marginTopMm", "上边距", ref marginsValid, diagnostics);
        ValidateMargin(page.MarginRightMm, "marginRightMm", "右边距", ref marginsValid, diagnostics);
        ValidateMargin(page.MarginBottomMm, "marginBottomMm", "下边距", ref marginsValid, diagnostics);
        ValidateMargin(page.MarginLeftMm, "marginLeftMm", "左边距", ref marginsValid, diagnostics);

        if (string.IsNullOrWhiteSpace(page.FontKey))
        {
            diagnostics.Add(SchemaError("page-settings", "fontKey", null, "页面默认逻辑字体键（fontKey）不能为空。"));
        }

        if (!dimensionsValid || !marginsValid)
        {
            return;
        }

        var effectiveWidthMm = page.Orientation == PageOrientation.Landscape ? page.HeightMm : page.WidthMm;
        var effectiveHeightMm = page.Orientation == PageOrientation.Landscape ? page.WidthMm : page.HeightMm;
        var headerHeightMm = header is not null && float.IsFinite(header.HeightMm) ? Math.Max(0f, header.HeightMm) : 0f;
        var footerHeightMm = footer is not null && float.IsFinite(footer.HeightMm) ? Math.Max(0f, footer.HeightMm) : 0f;

        var contentWidthMm = effectiveWidthMm - page.MarginLeftMm - page.MarginRightMm;
        var contentHeightMm = effectiveHeightMm - page.MarginTopMm - page.MarginBottomMm - headerHeightMm - footerHeightMm;

        if (contentWidthMm * PointsPerMm <= MinEffectiveContentSpanPt ||
            contentHeightMm * PointsPerMm <= MinEffectiveContentSpanPt)
        {
            diagnostics.Add(SchemaError(
                "page-settings",
                null,
                null,
                $"页面尺寸（{effectiveWidthMm:F1} × {effectiveHeightMm:F1} mm）扣除页边距及页眉页脚后，有效内容区（{contentWidthMm:F1} × {contentHeightMm:F1} mm）宽高不足，请调小页边距或增大纸张尺寸。"));
        }
    }

    private static void ValidateMargin(
        float value,
        string columnId,
        string label,
        ref bool marginsValid,
        List<RenderDiagnostic> diagnostics)
    {
        if (!float.IsFinite(value) || value < 0f)
        {
            diagnostics.Add(SchemaError("page-settings", columnId, null, $"页面{label}（{value} mm）无效，必须为不小于 0 的有限数值。"));
            marginsValid = false;
        }
    }

    private static void ValidateStructureBlocks(
        IReadOnlyList<ReportBlock> blocks,
        HashSet<string> seenBlockIds,
        int groupDepth,
        BindingMode mode,
        IReadOnlyList<Dictionary<string, FieldDescriptor>>? scopeChain,
        List<RenderDiagnostic> diagnostics)
    {
        var inGroup = groupDepth > 0;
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
                case TitleBlock title:
                    BandTemplateParser.TryParse(
                        title.TextTemplate,
                        title.BlockId,
                        columnId: null,
                        $"标题 '{title.Label}'",
                        diagnostics,
                        out _,
                        TemplateRegionKind.BodyText,
                        allowGroupNumber: inGroup,
                        mode: mode,
                        scopeChain: scopeChain);
                    break;

                case ParagraphBlock paragraph:
                    BandTemplateParser.TryParse(
                        paragraph.TextTemplate,
                        paragraph.BlockId,
                        columnId: null,
                        $"段落 '{paragraph.Label}'",
                        diagnostics,
                        out _,
                        TemplateRegionKind.BodyText,
                        allowGroupNumber: inGroup,
                        mode: mode,
                        scopeChain: scopeChain);
                    break;

                case TableBlock table:
                    ValidateTableStructure(table, mode, diagnostics);
                    break;

                case SignatureGridBlock signature:
                    ValidateSignatureStructure(signature, inGroup, mode, scopeChain, diagnostics);
                    break;

                case ImageBlock image:
                    ValidateImageStructure(image, inGroup, mode, scopeChain, diagnostics);
                    break;

                case CheckGroupBlock checkGroup:
                    ValidateCheckGroupStructure(checkGroup, diagnostics);
                    break;

                case GroupBlock group:
                    ValidateGroupStructure(group, seenBlockIds, groupDepth, mode, scopeChain, diagnostics);
                    break;

                case BarcodeBlock barcode:
                    ValidateBarcodeStructure(barcode, inGroup, mode, scopeChain, diagnostics);
                    break;
            }
        }
    }

    private static void ValidateTableStructure(TableBlock table, BindingMode mode, List<RenderDiagnostic> diagnostics)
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

            if (column.AllowRowSplit && !string.IsNullOrWhiteSpace(column.ContinuationPrefixTemplate))
            {
                BandTemplateParser.TryParse(
                    column.ContinuationPrefixTemplate,
                    table.BlockId,
                    column.ColumnId,
                    $"明细表 '{table.Label}' 列 '{column.HeaderText}' 续行前缀",
                    diagnostics,
                    out _,
                    TemplateRegionKind.TableContinuationPrefix,
                    allowGroupNumber: false,
                    mode: mode);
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

    private static void ValidateSignatureStructure(
        SignatureGridBlock signature,
        bool inGroup,
        BindingMode mode,
        IReadOnlyList<Dictionary<string, FieldDescriptor>>? scopeChain,
        List<RenderDiagnostic> diagnostics)
    {
        if (!string.IsNullOrWhiteSpace(signature.HeaderTextTemplate))
        {
            BandTemplateParser.TryParse(
                signature.HeaderTextTemplate,
                signature.BlockId,
                columnId: "header",
                $"签字区 '{signature.Label}' 顶部声明",
                diagnostics,
                out _,
                TemplateRegionKind.BodyText,
                allowGroupNumber: inGroup,
                mode: mode,
                scopeChain: scopeChain);
        }

        if (signature.Columns <= 0)
        {
            diagnostics.Add(SchemaError(signature.BlockId, null, null, $"签字区 '{signature.Label}' 的列数必须大于 0。"));
        }

        if (signature.FontSizePt <= 0f || !float.IsFinite(signature.FontSizePt))
        {
            diagnostics.Add(SchemaError(signature.BlockId, null, null, $"签字区 '{signature.Label}' 的字号必须大于 0 pt。"));
        }

        if (signature.LayoutMode == SignatureLayoutMode.SplitColumns)
        {
            if (signature.LeftColumnWeight <= 0f || !float.IsFinite(signature.LeftColumnWeight) ||
                signature.RightColumnWeight <= 0f || !float.IsFinite(signature.RightColumnWeight))
            {
                diagnostics.Add(SchemaError(signature.BlockId, null, null, $"组合签字区 '{signature.Label}' 的左右列宽权重必须大于 0。"));
            }

            if (signature.LeftColumns <= 0 || signature.RightColumns <= 0)
            {
                diagnostics.Add(SchemaError(signature.BlockId, null, null, $"组合签字区 '{signature.Label}' 的左右栏列数必须大于 0。"));
            }
        }

        var seenSlotIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var slot in signature.Slots)
        {
            if (string.IsNullOrWhiteSpace(slot.SlotId))
            {
                diagnostics.Add(SchemaError(signature.BlockId, null, null, $"签字区 '{signature.Label}' 存在 slotId 为空的签署项。"));
                continue;
            }

            if (!seenSlotIds.Add(slot.SlotId))
            {
                diagnostics.Add(SchemaError(signature.BlockId, slot.SlotId, null, $"签字区 '{signature.Label}' 中 slotId '{slot.SlotId}' 重复。"));
            }

            if (slot.MinHeightMm <= 0f || !float.IsFinite(slot.MinHeightMm))
            {
                diagnostics.Add(SchemaError(signature.BlockId, slot.SlotId, null, $"签字格 '{slot.SlotId}' 的最小高度必须大于 0 mm。"));
            }

            if (!string.IsNullOrWhiteSpace(slot.EntriesFieldKey) &&
                (!string.IsNullOrWhiteSpace(slot.NameFieldKey) || !string.IsNullOrWhiteSpace(slot.DateFieldKey)))
            {
                diagnostics.Add(SchemaError(
                    signature.BlockId,
                    slot.SlotId,
                    slot.EntriesFieldKey,
                    $"签字格 '{slot.SlotId}' 不能同时配置多人记录集合与单人姓名/日期字段，请只保留一种绑定方式。"));
            }
        }
    }

    private static void ValidateImageStructure(
        ImageBlock image,
        bool inGroup,
        BindingMode mode,
        IReadOnlyList<Dictionary<string, FieldDescriptor>>? scopeChain,
        List<RenderDiagnostic> diagnostics)
    {
        if (!string.IsNullOrWhiteSpace(image.CaptionTemplate))
        {
            BandTemplateParser.TryParse(
                image.CaptionTemplate,
                image.BlockId,
                columnId: "caption",
                $"图片 '{image.Label}' 图注",
                diagnostics,
                out _,
                TemplateRegionKind.BodyText,
                allowGroupNumber: inGroup,
                mode: mode,
                scopeChain: scopeChain);
        }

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

    private static void ValidateBarcodeStructure(
        BarcodeBlock barcode,
        bool inGroup,
        BindingMode mode,
        IReadOnlyList<Dictionary<string, FieldDescriptor>>? scopeChain,
        List<RenderDiagnostic> diagnostics)
    {
        var hasField = !string.IsNullOrWhiteSpace(barcode.FieldKey);
        var hasTemplate = !string.IsNullOrWhiteSpace(barcode.ValueTemplate);
        if (!hasField && !hasTemplate)
        {
            diagnostics.Add(SchemaError(barcode.BlockId, null, null, $"条码区块 '{barcode.Label}' 必须配置绑定字段（fieldKey）或内容模板（valueTemplate）。"));
        }
        else if (hasField && hasTemplate)
        {
            diagnostics.Add(SchemaError(barcode.BlockId, null, barcode.FieldKey, $"条码区块 '{barcode.Label}' 不能同时设置 fieldKey 与 valueTemplate，请只保留一种来源。"));
        }

        if (hasTemplate)
        {
            BandTemplateParser.TryParse(
                barcode.ValueTemplate,
                barcode.BlockId,
                columnId: "value",
                $"条码 '{barcode.Label}' 内容模板",
                diagnostics,
                out _,
                TemplateRegionKind.BodyText,
                allowGroupNumber: inGroup,
                mode: mode,
                scopeChain: scopeChain);
        }

        if (!string.IsNullOrWhiteSpace(barcode.CaptionTemplate))
        {
            BandTemplateParser.TryParse(
                barcode.CaptionTemplate,
                barcode.BlockId,
                columnId: "caption",
                $"条码 '{barcode.Label}' 图注",
                diagnostics,
                out _,
                TemplateRegionKind.BodyText,
                allowGroupNumber: inGroup,
                mode: mode,
                scopeChain: scopeChain);
        }

        if (!float.IsFinite(barcode.WidthMm) || barcode.WidthMm <= 0f ||
            !float.IsFinite(barcode.HeightMm) || barcode.HeightMm <= 0f)
        {
            diagnostics.Add(SchemaError(barcode.BlockId, null, barcode.FieldKey, $"条码区块 '{barcode.Label}' 的宽高必须大于 0 mm。"));
        }

        if (!float.IsFinite(barcode.ValueFontSizePt) || barcode.ValueFontSizePt <= 0f)
        {
            diagnostics.Add(SchemaError(barcode.BlockId, null, barcode.FieldKey, $"条码区块 '{barcode.Label}' 的编码文本字号必须大于 0 pt。"));
        }

        if (!float.IsFinite(barcode.CaptionFontSizePt) || barcode.CaptionFontSizePt <= 0f)
        {
            diagnostics.Add(SchemaError(barcode.BlockId, null, barcode.FieldKey, $"条码区块 '{barcode.Label}' 的图注字号必须大于 0 pt。"));
        }

        if (barcode.QuietZoneModules is int qz)
        {
            var (minQz, maxQz) = barcode.Symbology == BarcodeSymbology.Code128 ? (4, 40) : (1, 20);
            if (qz < minQz || qz > maxQz)
            {
                diagnostics.Add(SchemaError(
                    barcode.BlockId,
                    "quietZoneModules",
                    barcode.FieldKey,
                    $"条码区块 '{barcode.Label}' 的静区模块数（{qz}）必须在 {minQz} ~ {maxQz} 范围内。"));
            }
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
        BindingMode mode,
        IReadOnlyList<Dictionary<string, FieldDescriptor>>? scopeChain,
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

        IReadOnlyList<Dictionary<string, FieldDescriptor>>? childChain = null;
        if (scopeChain is not null && !string.IsNullOrWhiteSpace(group.DatasetKey))
        {
            scopeChain[0].TryGetValue(group.DatasetKey, out var ds);
            var childScope = IndexFields(ds?.Children);
            var list = new List<Dictionary<string, FieldDescriptor>>(scopeChain.Count + 1) { childScope };
            list.AddRange(scopeChain);
            childChain = list;
        }

        if (!string.IsNullOrWhiteSpace(group.HeaderTemplate))
        {
            BandTemplateParser.TryParse(
                group.HeaderTemplate,
                group.BlockId,
                columnId: "header",
                $"分组 '{group.Label}' 分组头",
                diagnostics,
                out _,
                TemplateRegionKind.BodyText,
                allowGroupNumber: true,
                mode: mode,
                scopeChain: childChain);
        }

        if (!string.IsNullOrWhiteSpace(group.FooterTemplate))
        {
            BandTemplateParser.TryParse(
                group.FooterTemplate,
                group.BlockId,
                columnId: "footer",
                $"分组 '{group.Label}' 分组尾",
                diagnostics,
                out _,
                TemplateRegionKind.BodyText,
                allowGroupNumber: true,
                mode: mode,
                scopeChain: childChain);
        }

        ValidateStructureBlocks(group.Children, seenBlockIds, groupDepth + 1, mode, childChain, diagnostics);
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
                    ValidateSignatureAgainstCatalog(signature, scopeChain, inGroup, diagnostics);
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

                case BarcodeBlock barcode:
                    ValidateBarcodeAgainstCatalog(barcode, scopeChain, inGroup, diagnostics);
                    break;
            }
        }
    }

    private static void ValidateSignatureAgainstCatalog(
        SignatureGridBlock signature,
        IReadOnlyList<Dictionary<string, FieldDescriptor>> scopeChain,
        bool inGroup,
        List<RenderDiagnostic> diagnostics)
    {
        if (!string.IsNullOrWhiteSpace(signature.HeaderTextTemplate))
        {
            ValidatePlaceholders(signature.HeaderTextTemplate, signature.BlockId, scopeChain, inGroup, diagnostics);
        }

        foreach (var slot in signature.Slots)
        {
            if (!string.IsNullOrWhiteSpace(slot.EntriesFieldKey))
            {
                if (!TryResolveScalarDescriptor(scopeChain, slot.EntriesFieldKey, out var dataset, out var traversedCollection))
                {
                    if (traversedCollection)
                    {
                        diagnostics.Add(new RenderDiagnostic
                        {
                            Severity = DiagnosticSeverity.Error,
                            Code = DiagnosticCode.FIELD_TYPE_MISMATCH,
                            Stage = RenderStage.Schema,
                            BlockId = signature.BlockId,
                            ColumnId = slot.SlotId,
                            FieldKey = slot.EntriesFieldKey,
                            Message = $"签字格 '{slot.RoleTitle}' 的集合路径 '{slot.EntriesFieldKey}' 不能穿过其他集合字段。"
                        });
                    }
                    else
                    {
                        diagnostics.Add(new RenderDiagnostic
                        {
                            Severity = DiagnosticSeverity.Error,
                            Code = DiagnosticCode.MISSING_REQUIRED_FIELD,
                            Stage = RenderStage.Schema,
                            BlockId = signature.BlockId,
                            ColumnId = slot.SlotId,
                            FieldKey = slot.EntriesFieldKey,
                            Message = $"在字段目录中找不到签署记录集合 '{slot.EntriesFieldKey}'，请重新绑定。"
                        });
                    }
                    continue;
                }

                if (dataset!.DataType != FieldDataType.Collection)
                {
                    diagnostics.Add(new RenderDiagnostic
                    {
                        Severity = DiagnosticSeverity.Error,
                        Code = DiagnosticCode.FIELD_TYPE_MISMATCH,
                        Stage = RenderStage.Schema,
                        BlockId = signature.BlockId,
                        ColumnId = slot.SlotId,
                        FieldKey = slot.EntriesFieldKey,
                        Message = $"字段 '{slot.EntriesFieldKey}' 不是集合类型，不能用于多人签署记录绑定。"
                    });
                    continue;
                }

                var childScope = IndexFields(dataset.Children);
                var entryNameKey = string.IsNullOrWhiteSpace(slot.EntryNameField) ? "name" : slot.EntryNameField;
                var entryDateKey = string.IsNullOrWhiteSpace(slot.EntryDateField) ? "date" : slot.EntryDateField;
                ValidateScalarBinding(entryNameKey, null, signature.BlockId, slot.SlotId, [childScope], inGroup: false, diagnostics);
                if (!string.IsNullOrWhiteSpace(slot.EntryDepartmentField))
                {
                    ValidateScalarBinding(slot.EntryDepartmentField, null, signature.BlockId, slot.SlotId, [childScope], inGroup: false, diagnostics);
                }
                ValidateScalarBinding(entryDateKey, null, signature.BlockId, slot.SlotId, [childScope], inGroup: false, diagnostics);
                continue;
            }

            if (!string.IsNullOrWhiteSpace(slot.NameFieldKey))
            {
                ValidateScalarBinding(slot.NameFieldKey, null, signature.BlockId, slot.SlotId, scopeChain, inGroup, diagnostics);
            }

            if (!string.IsNullOrWhiteSpace(slot.DateFieldKey))
            {
                ValidateScalarBinding(slot.DateFieldKey, null, signature.BlockId, slot.SlotId, scopeChain, inGroup, diagnostics);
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

    private static void ValidateBarcodeAgainstCatalog(
        BarcodeBlock barcode,
        IReadOnlyList<Dictionary<string, FieldDescriptor>> scopeChain,
        bool inGroup,
        List<RenderDiagnostic> diagnostics)
    {
        if (!string.IsNullOrWhiteSpace(barcode.FieldKey))
        {
            var descriptor = ValidateScalarBinding(barcode.FieldKey, null, barcode.BlockId, null, scopeChain, inGroup, diagnostics);
            if (descriptor is not null && descriptor.DataType != FieldDataType.String)
            {
                diagnostics.Add(new RenderDiagnostic
                {
                    Severity = DiagnosticSeverity.Error,
                    Code = DiagnosticCode.FIELD_TYPE_MISMATCH,
                    Stage = RenderStage.Schema,
                    BlockId = barcode.BlockId,
                    FieldKey = barcode.FieldKey,
                    Message = $"条码区块 '{barcode.Label}' 直接绑定的字段 '{barcode.FieldKey}' 必须是字符串类型，实际为 {descriptor.DataType}（如需格式化数值或日期，请改用 valueTemplate）。"
                });
            }
        }

        if (!string.IsNullOrWhiteSpace(barcode.ValueTemplate))
        {
            ValidatePlaceholders(barcode.ValueTemplate, barcode.BlockId, scopeChain, inGroup, diagnostics);
        }

        if (!string.IsNullOrWhiteSpace(barcode.CaptionTemplate))
        {
            ValidatePlaceholders(barcode.CaptionTemplate, barcode.BlockId, scopeChain, inGroup, diagnostics);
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
        List<RenderDiagnostic> diagnostics,
        string? columnId = null)
    {
        if (!BandTemplateParser.TryParse(
                text,
                blockId,
                columnId,
                blockId,
                diagnostics: null,
                out var tokens,
                TemplateRegionKind.BodyText,
                allowGroupNumber: inGroup))
        {
            return;
        }

        foreach (var token in tokens)
        {
            if (token.Kind == BandTokenKind.Field)
            {
                ValidateScalarBinding(token.Value, null, blockId, columnId, token.SelectScope(scopeChain), inGroup, diagnostics);
            }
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

    internal static Dictionary<string, FieldDescriptor> IndexFields(IEnumerable<FieldDescriptor>? fields)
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
        if (!string.IsNullOrWhiteSpace(table.RowKeyField))
        {
            ValidateScalarBinding(table.RowKeyField, null, table.BlockId, null, [children], inGroup: false, diagnostics);
        }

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
        List<RenderDiagnostic> diagnostics,
        string? locationPrefix = null)
    {
        var prefix = string.IsNullOrWhiteSpace(locationPrefix) ? string.Empty : $"{locationPrefix}：";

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
                    Message = $"{prefix}标量绑定路径 '{fieldKey}' 不能穿过集合字段访问子字段，请改用明细表或分组作用域。"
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
                Message = $"{prefix}在字段目录中找不到绑定字段 '{fieldKey}'，请重新绑定。"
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
                Message = $"{prefix}集合字段 '{fieldKey}' 不能绑定到标量控件。"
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
                Message = $"{prefix}字段 '{fieldKey}' 的目录类型为 {descriptor.DataType}，不能应用数值格式。"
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

    private static void ValidateBand(
        HeaderFooterBand? band,
        string bandId,
        string bandLabel,
        BindingMode mode,
        IReadOnlyList<Dictionary<string, FieldDescriptor>>? rootChain,
        List<RenderDiagnostic> diagnostics)
    {
        if (band is null)
        {
            return;
        }

        if (band.HeightMm < 0f || !float.IsFinite(band.HeightMm))
        {
            diagnostics.Add(SchemaError(bandId, null, null, $"{bandLabel}高度不能小于 0 mm。"));
        }

        if (band.FontSizePt <= 0f || !float.IsFinite(band.FontSizePt))
        {
            diagnostics.Add(SchemaError(bandId, null, null, $"{bandLabel}字号必须大于 0 pt。"));
        }

        foreach (var (columnId, sideName, _, rawText) in BandTemplateParser.EnumerateSegments(band))
        {
            BandTemplateParser.TryParse(
                rawText,
                bandId,
                columnId,
                $"{bandLabel}{sideName}",
                diagnostics,
                out _,
                TemplateRegionKind.HeaderFooterBand,
                allowGroupNumber: false,
                mode: mode,
                scopeChain: rootChain);
        }
    }

    private static void ValidateBandAgainstCatalog(
        HeaderFooterBand? band,
        string bandId,
        string bandLabel,
        IReadOnlyList<Dictionary<string, FieldDescriptor>> rootScopeChain,
        List<RenderDiagnostic> diagnostics)
    {
        if (band is null)
        {
            return;
        }

        var scratch = new List<RenderDiagnostic>();
        foreach (var (columnId, sideName, _, rawText) in BandTemplateParser.EnumerateSegments(band))
        {
            var regionLabel = $"{bandLabel}{sideName}";
            if (!BandTemplateParser.TryParse(rawText, bandId, columnId, regionLabel, scratch, out var tokens))
            {
                continue;
            }

            foreach (var token in tokens)
            {
                if (token.Kind == BandTokenKind.Field)
                {
                    ValidateScalarBinding(
                        token.Value,
                        format: null,
                        blockId: bandId,
                        columnId: columnId,
                        scopeChain: rootScopeChain,
                        inGroup: false,
                        diagnostics,
                        locationPrefix: regionLabel);
                }
            }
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
