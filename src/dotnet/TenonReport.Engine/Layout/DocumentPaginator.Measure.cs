using System.Globalization;
using System.Text;
using TenonReport.Contracts;
using TenonReport.Engine.Binding;
using TenonReport.Engine.Fonts;
using TenonReport.Engine.Text;

namespace TenonReport.Engine.Layout;

internal sealed partial class DocumentPaginator
{
    private float[] ComputeCompanionHeights(
        IReadOnlyList<BoundBlock> blocks,
        RegisteredFontFamily fontFamily,
        float contentWidth,
        float contentHeight,
        float trailingCompanionHeight = 0f)
    {
        var companionHeights = new float[blocks.Count];
        var scratch = new List<RenderDiagnostic>();
        var nextVisibleStartHeight = 0f;
        var hasSeenVisible = false;

        for (var i = blocks.Count - 1; i >= 0; i--)
        {
            if (IsEmptyBlock(blocks[i]))
            {
                companionHeights[i] = 0f;
                continue;
            }

            var companion = hasSeenVisible
                ? (nextVisibleStartHeight > 0f ? BlockSpacingPt + nextVisibleStartHeight : 0f)
                : trailingCompanionHeight;
            companionHeights[i] = companion;
            hasSeenVisible = true;

            nextVisibleStartHeight = MeasureBlockStartHeight(blocks[i], companion, fontFamily, contentWidth, contentHeight, scratch);
        }

        return companionHeights;
    }

    private float MeasureFirstVisibleStartHeight(
        IReadOnlyList<BoundBlock> blocks,
        RegisteredFontFamily fontFamily,
        float contentWidth,
        float contentHeight,
        float trailingCompanionHeight)
    {
        if (blocks.Count == 0)
        {
            return 0f;
        }

        var companions = ComputeCompanionHeights(blocks, fontFamily, contentWidth, contentHeight, trailingCompanionHeight);
        var scratch = new List<RenderDiagnostic>();
        for (var i = 0; i < blocks.Count; i++)
        {
            if (IsEmptyBlock(blocks[i]))
            {
                continue;
            }

            return MeasureBlockStartHeight(blocks[i], companions[i], fontFamily, contentWidth, contentHeight, scratch);
        }

        return 0f;
    }

    private float MeasureBlockStartHeight(
        BoundBlock block,
        float companion,
        RegisteredFontFamily fontFamily,
        float contentWidth,
        float contentHeight,
        List<RenderDiagnostic> scratch) => block switch
    {
        BoundTitleBlock title => MeasureTitleStartHeight(title, companion, fontFamily, contentWidth, scratch),
        BoundParagraphBlock paragraph => MeasureParagraphStartHeight(paragraph, companion, fontFamily, contentWidth, contentHeight, scratch),
        BoundFieldGridBlock grid => MeasureFieldGridFirstRowHeight(grid, fontFamily, contentWidth, scratch),
        BoundTableBlock table => MeasureTableFirstUnitHeight(table, fontFamily, contentWidth, scratch),
        BoundSignatureGridBlock signature => MeasureSignatureStartHeight(signature, fontFamily, contentWidth, scratch),
        BoundImageBlock image => MeasureImageStartHeight(image, fontFamily, contentWidth, scratch),
        BoundBarcodeBlock barcode => MeasureBarcodeStartHeight(barcode, fontFamily, contentWidth, scratch),
        BoundCheckGroupBlock checkGroup => MeasureCheckGroupFirstUnitHeight(checkGroup, fontFamily, contentWidth, scratch),
        BoundGroupBlock group => MeasureGroupStartHeight(group, fontFamily, contentWidth, contentHeight, scratch),
        _ => 0f
    };

    private float MeasureImageStartHeight(
        BoundImageBlock image,
        RegisteredFontFamily fontFamily,
        float contentWidth,
        List<RenderDiagnostic> scratch)
    {
        if (!image.HasImage)
        {
            return 0f;
        }

        var total = image.HeightMm * PointsPerMm;
        if (!string.IsNullOrWhiteSpace(image.CaptionText))
        {
            var lines = _shaper.MeasureAndWrap(image.CaptionText, fontFamily, image.CaptionFontSizePt, contentWidth,
                new TextMeasureContext(image.BlockId, null, null, null), scratch);
            total += 2f + lines.Count * image.CaptionFontSizePt * LineHeightFactor;
        }

        return total;
    }

    private float MeasureBarcodeStartHeight(
        BoundBarcodeBlock barcode,
        RegisteredFontFamily fontFamily,
        float contentWidth,
        List<RenderDiagnostic> scratch)
    {
        if (!barcode.HasValue)
        {
            return 0f;
        }

        var boxWidthPt = barcode.WidthMm * PointsPerMm;
        var total = barcode.HeightMm * PointsPerMm;

        if (barcode.ShowValueText && !string.IsNullOrEmpty(barcode.PayloadText))
        {
            var valueLines = _shaper.MeasureAndWrap(barcode.PayloadText, fontFamily, barcode.ValueFontSizePt, boxWidthPt,
                new TextMeasureContext(barcode.BlockId, "value", null, null), scratch);
            total += 2f + valueLines.Count * barcode.ValueFontSizePt * LineHeightFactor;
        }

        if (!string.IsNullOrWhiteSpace(barcode.CaptionText))
        {
            var captionLines = _shaper.MeasureAndWrap(barcode.CaptionText, fontFamily, barcode.CaptionFontSizePt, contentWidth,
                new TextMeasureContext(barcode.BlockId, "caption", null, null), scratch);
            total += 2f + captionLines.Count * barcode.CaptionFontSizePt * LineHeightFactor;
        }

        return total;
    }

    private float MeasureCheckGroupFirstUnitHeight(
        BoundCheckGroupBlock checkGroup,
        RegisteredFontFamily fontFamily,
        float contentWidth,
        List<RenderDiagnostic> scratch)
    {
        if (checkGroup.Options.Count == 0)
        {
            return 0f;
        }

        var lineHeight = checkGroup.FontSizePt * LineHeightFactor;
        var checkboxSize = Math.Clamp(checkGroup.FontSizePt * 0.85f, 6f, 11f);
        var labelHeight = 0f;
        if (!string.IsNullOrWhiteSpace(checkGroup.Label))
        {
            var labelLines = _shaper.MeasureAndWrap($"{checkGroup.Label}：", fontFamily, checkGroup.FontSizePt, contentWidth,
                new TextMeasureContext(checkGroup.BlockId, null, checkGroup.FieldKey, null), scratch);
            labelHeight = labelLines.Count * lineHeight + 2f;
        }

        var colWidth = contentWidth / checkGroup.Columns;
        var textInnerWidth = colWidth - CellPadXPt * 2 - checkboxSize - 4f;
        var maxLines = 1;
        foreach (var opt in checkGroup.Options.Take(checkGroup.Columns))
        {
            var lines = _shaper.MeasureAndWrap(opt.Label, fontFamily, checkGroup.FontSizePt, textInnerWidth,
                new TextMeasureContext(checkGroup.BlockId, opt.OptionKey, checkGroup.FieldKey, null), scratch);
            maxLines = Math.Max(maxLines, lines.Count);
        }

        var firstRowHeight = Math.Max(checkboxSize + CellPadYPt * 2, maxLines * lineHeight + CellPadYPt * 2);
        return labelHeight + firstRowHeight;
    }

    private float MeasureGroupStartHeight(
        BoundGroupBlock group,
        RegisteredFontFamily fontFamily,
        float contentWidth,
        float contentHeight,
        List<RenderDiagnostic> scratch)
    {
        var innerBoxWidth = contentWidth - CellPadXPt * 2;
        if (group.Instances.Count == 0)
        {
            var emptyLines = _shaper.MeasureAndWrap(group.Definition.EmptyText, fontFamily, group.Definition.FooterFontSizePt, innerBoxWidth,
                new TextMeasureContext(group.BlockId, null, group.Definition.DatasetKey, null), scratch);
            return emptyLines.Count * group.Definition.FooterFontSizePt * LineHeightFactor + CellPadYPt * 2;
        }

        var first = group.Instances[0];
        var headerHeight = 0f;
        if (!string.IsNullOrWhiteSpace(first.HeaderText))
        {
            var headerLines = _shaper.MeasureAndWrap(first.HeaderText, fontFamily, group.Definition.HeaderFontSizePt, innerBoxWidth,
                new TextMeasureContext(group.BlockId, null, group.Definition.DatasetKey, first.RecordKey), scratch);
            headerHeight = headerLines.Count * group.Definition.HeaderFontSizePt * LineHeightFactor + CellPadYPt * 2;
        }

        var footerHeight = 0f;
        if (!string.IsNullOrWhiteSpace(first.FooterText))
        {
            var footerLines = _shaper.MeasureAndWrap(first.FooterText, fontFamily, group.Definition.FooterFontSizePt, innerBoxWidth,
                new TextMeasureContext(group.BlockId, null, group.Definition.DatasetKey, first.RecordKey), scratch);
            footerHeight = footerLines.Count * group.Definition.FooterFontSizePt * LineHeightFactor + CellPadYPt * 2;
        }

        // 起始页首段测算仅按起始分组头扣除空间，不提前受未使用的 ContinuationSuffix 影响
        var childAvailableHeight = Math.Max(20f, contentHeight - headerHeight - (headerHeight > 0f ? BlockSpacingPt : 0f));

        var firstChildHeight = MeasureFirstVisibleStartHeight(
            first.Children,
            fontFamily,
            contentWidth,
            childAvailableHeight,
            footerHeight > 0f ? BlockSpacingPt + footerHeight : 0f);
        var follower = firstChildHeight > 0f ? firstChildHeight : footerHeight;

        if (headerHeight > 0f)
        {
            return group.Definition.KeepHeaderWithFirstChild && follower > 0f
                ? headerHeight + BlockSpacingPt + follower
                : headerHeight;
        }

        return follower;
    }

    private float MeasureTitleStartHeight(
        BoundTitleBlock title,
        float companion,
        RegisteredFontFamily fontFamily,
        float contentWidth,
        List<RenderDiagnostic> scratch)
    {
        var lines = _shaper.MeasureAndWrap(title.Text, fontFamily, title.FontSizePt, contentWidth,
            new TextMeasureContext(title.BlockId, null, null, null), scratch);
        var blockHeight = lines.Count * title.FontSizePt * 1.35f;
        return blockHeight + (title.KeepWithNext ? companion : 0f);
    }

    private float MeasureParagraphStartHeight(
        BoundParagraphBlock paragraph,
        float companion,
        RegisteredFontFamily fontFamily,
        float contentWidth,
        float contentHeight,
        List<RenderDiagnostic> scratch)
    {
        var lines = _shaper.MeasureAndWrap(paragraph.Text, fontFamily, paragraph.FontSizePt, contentWidth,
            new TextMeasureContext(paragraph.BlockId, null, null, null), scratch);
        var lineHeight = paragraph.FontSizePt * Math.Max(1.1f, paragraph.LineHeightMultiplier);
        return ComputeParagraphFirstChunkHeight(lines.Count, lineHeight, paragraph.KeepWithNext && companion > 0f, companion, contentHeight);
    }

    private static float ComputeParagraphFirstChunkHeight(
        int lineCount,
        float lineHeight,
        bool keepNext,
        float companionHeight,
        float contentHeight)
    {
        if (!keepNext)
        {
            return lineHeight;
        }

        if (lineCount <= 1)
        {
            return lineHeight + companionHeight;
        }

        if (lineCount == 2 && 2 * lineHeight + companionHeight <= contentHeight + 0.01f)
        {
            return 2 * lineHeight + companionHeight;
        }

        return 2 * lineHeight <= contentHeight + 0.01f ? 2 * lineHeight : lineHeight;
    }

    private float MeasureFieldGridFirstRowHeight(
        BoundFieldGridBlock grid,
        RegisteredFontFamily fontFamily,
        float contentWidth,
        List<RenderDiagnostic> scratch)
    {
        if (grid.Entries.Count == 0)
        {
            return 0f;
        }

        var colWidth = contentWidth / grid.Columns;
        var maxLines = 1;
        foreach (var entry in grid.Entries.Take(grid.Columns))
        {
            var lines = _shaper.MeasureAndWrap($"{entry.Label}：{entry.Value}", fontFamily, grid.FontSizePt,
                colWidth - CellPadXPt * 2, new TextMeasureContext(grid.BlockId, entry.ItemId, entry.FieldKey, null), scratch);
            maxLines = Math.Max(maxLines, lines.Count);
        }

        return maxLines * grid.FontSizePt * LineHeightFactor + CellPadYPt * 2;
    }

    private float MeasureSignatureStartHeight(
        BoundSignatureGridBlock signature,
        RegisteredFontFamily fontFamily,
        float contentWidth,
        List<RenderDiagnostic> scratch)
    {
        var plan = MeasureSignatureLayout(signature, fontFamily, contentWidth, 1, scratch);
        if (plan is null || plan.Segments.Count == 0)
        {
            return 0f;
        }

        return signature.KeepTogether == KeepTogetherMode.Required
            ? plan.TotalHeight
            : plan.Segments[0].SegmentHeight;
    }

    private float MeasureTableFirstUnitHeight(
        BoundTableBlock table,
        RegisteredFontFamily fontFamily,
        float contentWidth,
        List<RenderDiagnostic> scratch)
    {
        var columns = table.Definition.Columns;
        if (columns.Count == 0)
        {
            return 0f;
        }

        var totalWeight = columns.Sum(c => Math.Max(0.1f, c.WidthWeight));
        var colWidths = columns.Select(c => contentWidth * (Math.Max(0.1f, c.WidthWeight) / totalWeight)).ToArray();
        var headerLines = 1;
        for (var c = 0; c < columns.Count; c++)
        {
            var lines = _shaper.MeasureAndWrap(columns[c].HeaderText, fontFamily, table.Definition.HeaderFontSizePt,
                colWidths[c] - CellPadXPt * 2, new TextMeasureContext(table.BlockId, columns[c].ColumnId, columns[c].FieldKey, null), scratch);
            headerLines = Math.Max(headerLines, lines.Count);
        }

        var headerHeight = headerLines * table.Definition.HeaderFontSizePt * LineHeightFactor + CellPadYPt * 2;
        var bodyFont = table.Definition.FontSizePt;
        var bodyLineHeight = bodyFont * LineHeightFactor;

        if (table.Rows.Count == 0)
        {
            var empty = _shaper.MeasureAndWrap(table.Definition.EmptyText, fontFamily, bodyFont,
                contentWidth - CellPadXPt * 2, new TextMeasureContext(table.BlockId, null, table.Definition.DatasetKey, null), scratch);
            return headerHeight + empty.Count * bodyLineHeight + CellPadYPt * 2;
        }

        if (!table.Definition.KeepHeaderWithFirstRow)
        {
            return headerHeight;
        }

        var first = table.Rows[0];
        var nonSplitMax = 0;
        var splitMax = 0;
        for (var c = 0; c < columns.Count; c++)
        {
            var lines = _shaper.MeasureAndWrap(first.Cells[c].Text, fontFamily, bodyFont,
                colWidths[c] - CellPadXPt * 2, new TextMeasureContext(table.BlockId, columns[c].ColumnId, columns[c].FieldKey, first.RecordKey), scratch);
            if (columns[c].AllowRowSplit && lines.Count > 1)
            {
                splitMax = Math.Max(splitMax, lines.Count);
            }
            else
            {
                nonSplitMax = Math.Max(nonSplitMax, lines.Count);
            }
        }

        var firstSliceLines = splitMax > 0 ? Math.Max(nonSplitMax, Math.Min(splitMax, 2)) : nonSplitMax;
        return headerHeight + Math.Max(1, firstSliceLines) * bodyLineHeight + CellPadYPt * 2;
    }

}
