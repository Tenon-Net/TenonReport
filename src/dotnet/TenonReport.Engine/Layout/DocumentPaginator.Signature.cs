using System.Globalization;
using System.Text;
using TenonReport.Contracts;
using TenonReport.Engine.Binding;
using TenonReport.Engine.Fonts;
using TenonReport.Engine.Text;

namespace TenonReport.Engine.Layout;

internal sealed partial class DocumentPaginator
{
    private sealed record SignatureCellBox(
        float RelX,
        float RelY,
        float Width,
        float Height,
        bool IsHeaderBand,
        IReadOnlyList<MeasuredLine> HeaderOrTitleLines,
        IReadOnlyList<IReadOnlyList<MeasuredLine>> BodyGroups,
        string? FillHex);

    private sealed record SignatureSegmentPlan(
        IReadOnlyList<SignatureCellBox> Boxes,
        float SegmentHeight);

    private sealed record SignatureLayoutPlan(
        IReadOnlyList<SignatureSegmentPlan> Segments,
        float TotalHeight,
        float LineHeight);

    private sealed record MeasuredSignatureSlot(
        BoundSignatureSlot Slot,
        IReadOnlyList<MeasuredLine> TitleLines,
        IReadOnlyList<IReadOnlyList<MeasuredLine>> BodyGroups,
        float NaturalHeightPt);


    private void LayoutSignatureGrid(
        BoundSignatureGridBlock block,
        RegisteredFontFamily fontFamily,
        float contentLeft,
        float contentWidth,
        ref float contentTop,
        float contentBottom,
        PageStarter startNewPage,
        ref LayoutPage currentPage,
        ref float cursorY,
        Func<bool> isPageEmpty,
        List<RenderDiagnostic> diagnostics)
    {
        var plan = MeasureSignatureLayout(block, fontFamily, contentWidth, currentPage.PageNumber, diagnostics);
        if (plan is null || plan.Segments.Count == 0)
        {
            return;
        }

        var fullPageContentHeight = contentBottom - contentTop;

        if (block.KeepTogether == KeepTogetherMode.Required)
        {
            if (plan.TotalHeight > fullPageContentHeight + 0.01f)
            {
                diagnostics.Add(CreateOverflow(
                    block.BlockId,
                    currentPage.PageNumber,
                    $"签字复核区 '{block.Label}' 总高度（{plan.TotalHeight / PointsPerMm:F1} mm）超过单页有效内容区（{fullPageContentHeight / PointsPerMm:F1} mm），已阻断出件。"));
                return;
            }

            if (!isPageEmpty() && cursorY + plan.TotalHeight > contentBottom + 0.01f)
            {
                currentPage = startNewPage(out contentTop);
                cursorY = contentTop;
                if (HasPaginationError(diagnostics))
                {
                    return;
                }

                fullPageContentHeight = contentBottom - contentTop;
                if (cursorY + plan.TotalHeight > contentBottom + 0.01f)
                {
                    diagnostics.Add(CreateOverflow(
                        block.BlockId,
                        currentPage.PageNumber,
                        $"签字复核区 '{block.Label}' 总高度（{plan.TotalHeight / PointsPerMm:F1} mm）超过续页有效内容区（{fullPageContentHeight / PointsPerMm:F1} mm），已阻断出件。"));
                    return;
                }
            }
        }

        foreach (var segment in plan.Segments)
        {
            if (segment.SegmentHeight > fullPageContentHeight + 0.01f)
            {
                diagnostics.Add(CreateOverflow(
                    block.BlockId,
                    currentPage.PageNumber,
                    $"签字复核区 '{block.Label}' 区域高度（{segment.SegmentHeight / PointsPerMm:F1} mm）超出单页有效内容区（{fullPageContentHeight / PointsPerMm:F1} mm），已阻断出件。"));
                return;
            }

            if (!isPageEmpty() && cursorY + segment.SegmentHeight > contentBottom + 0.01f)
            {
                currentPage = startNewPage(out contentTop);
                cursorY = contentTop;
                if (HasPaginationError(diagnostics))
                {
                    return;
                }

                fullPageContentHeight = contentBottom - contentTop;
                if (cursorY + segment.SegmentHeight > contentBottom + 0.01f)
                {
                    diagnostics.Add(CreateOverflow(
                        block.BlockId,
                        currentPage.PageNumber,
                        $"签字复核区 '{block.Label}' 区域高度超出续页有效内容区，已阻断出件。"));
                    return;
                }
            }

            DrawSignatureSegment(currentPage, contentLeft, cursorY, block.FontSizePt, plan.LineHeight, segment);
            cursorY += segment.SegmentHeight;
        }
    }

    private SignatureLayoutPlan? MeasureSignatureLayout(
        BoundSignatureGridBlock block,
        RegisteredFontFamily fontFamily,
        float contentWidth,
        int pageNumber,
        List<RenderDiagnostic> diagnostics)
    {
        if (block.Slots.Count == 0 && string.IsNullOrWhiteSpace(block.HeaderText))
        {
            return new SignatureLayoutPlan([], 0f, block.FontSizePt * LineHeightFactor);
        }

        var lineHeight = block.FontSizePt * LineHeightFactor;
        var segments = new List<SignatureSegmentPlan>();

        if (!string.IsNullOrWhiteSpace(block.HeaderText))
        {
            var innerWidth = contentWidth - CellPadXPt * 2;
            var headerLines = _shaper.MeasureAndWrap(
                block.HeaderText,
                fontFamily,
                block.FontSizePt,
                innerWidth,
                new TextMeasureContext(block.BlockId, null, null, null),
                diagnostics);
            if (HasHorizontalOverflow(headerLines, innerWidth))
            {
                diagnostics.Add(CreateOverflow(
                    block.BlockId,
                    pageNumber,
                    $"签字复核区 '{block.Label}' 顶部声明宽度不足以容纳单字内容。"));
                return null;
            }

            var headerBoxHeight = headerLines.Count * lineHeight + CellPadYPt * 2;
            segments.Add(new SignatureSegmentPlan(
                [new SignatureCellBox(0f, 0f, contentWidth, headerBoxHeight, true, headerLines, [], "#F9FAFB")],
                headerBoxHeight));
        }

        if (block.LayoutMode == SignatureLayoutMode.SplitColumns)
        {
            var topSlots = block.Slots.Where(s => s.Placement == SignatureSlotPlacement.Top).ToList();
            var leftSlots = block.Slots.Where(s => s.Placement is SignatureSlotPlacement.Left or SignatureSlotPlacement.Auto).ToList();
            var rightSlots = block.Slots.Where(s => s.Placement == SignatureSlotPlacement.Right).ToList();

            foreach (var topSlot in topSlots)
            {
                var measured = MeasureSingleSignatureSlot(block, topSlot, contentWidth, lineHeight, fontFamily, pageNumber, diagnostics);
                if (measured is null)
                {
                    return null;
                }

                segments.Add(new SignatureSegmentPlan(
                    [new SignatureCellBox(0f, 0f, contentWidth, measured.NaturalHeightPt, false, measured.TitleLines, measured.BodyGroups, null)],
                    measured.NaturalHeightPt));
            }

            if (leftSlots.Count > 0 || rightSlots.Count > 0)
            {
                var leftWeight = block.LeftColumnWeight > 0f ? block.LeftColumnWeight : 1f;
                var rightWeight = block.RightColumnWeight > 0f ? block.RightColumnWeight : 1f;
                var leftWidth = contentWidth * (leftWeight / (leftWeight + rightWeight));
                var rightWidth = contentWidth - leftWidth;

                var leftRows = MeasureSignatureSlotRows(block, leftSlots, leftWidth, Math.Max(1, block.LeftColumns), lineHeight, fontFamily, pageNumber, diagnostics);
                if (leftRows is null)
                {
                    return null;
                }

                var rightRows = MeasureSignatureSlotRows(block, rightSlots, rightWidth, Math.Max(1, block.RightColumns), lineHeight, fontFamily, pageNumber, diagnostics);
                if (rightRows is null)
                {
                    return null;
                }

                var leftTotalH = leftRows.Sum(r => r.RowHeight);
                var rightTotalH = rightRows.Sum(r => r.RowHeight);
                var splitHeight = Math.Max(leftTotalH, rightTotalH);

                var boxes = new List<SignatureCellBox>();
                AppendColumnBoxes(boxes, leftRows, 0f, leftWidth, Math.Max(1, block.LeftColumns), leftTotalH, splitHeight);
                AppendColumnBoxes(boxes, rightRows, leftWidth, rightWidth, Math.Max(1, block.RightColumns), rightTotalH, splitHeight);
                segments.Add(new SignatureSegmentPlan(boxes, splitHeight));
            }
        }
        else
        {
            var colCount = Math.Max(1, block.Columns);
            var colWidth = contentWidth / colCount;
            var rows = MeasureSignatureSlotRows(block, block.Slots, contentWidth, colCount, lineHeight, fontFamily, pageNumber, diagnostics);
            if (rows is null)
            {
                return null;
            }

            foreach (var (cells, rowHeight) in rows)
            {
                var boxes = new List<SignatureCellBox>(cells.Count);
                for (var c = 0; c < cells.Count; c++)
                {
                    boxes.Add(new SignatureCellBox(c * colWidth, 0f, colWidth, rowHeight, false, cells[c].TitleLines, cells[c].BodyGroups, null));
                }

                segments.Add(new SignatureSegmentPlan(boxes, rowHeight));
            }
        }

        return new SignatureLayoutPlan(segments, segments.Sum(s => s.SegmentHeight), lineHeight);
    }

    private List<(List<MeasuredSignatureSlot> Cells, float RowHeight)>? MeasureSignatureSlotRows(
        BoundSignatureGridBlock block,
        IReadOnlyList<BoundSignatureSlot> slots,
        float areaWidth,
        int colCount,
        float lineHeight,
        RegisteredFontFamily fontFamily,
        int pageNumber,
        List<RenderDiagnostic> diagnostics)
    {
        var result = new List<(List<MeasuredSignatureSlot>, float)>();
        if (slots.Count == 0)
        {
            return result;
        }

        var safeCols = Math.Max(1, colCount);
        var colWidth = areaWidth / safeCols;

        for (var i = 0; i < slots.Count; i += safeCols)
        {
            var group = slots.Skip(i).Take(safeCols).ToList();
            var cells = new List<MeasuredSignatureSlot>(group.Count);
            var rowHeight = 0f;

            foreach (var slot in group)
            {
                var measured = MeasureSingleSignatureSlot(block, slot, colWidth, lineHeight, fontFamily, pageNumber, diagnostics);
                if (measured is null)
                {
                    return null;
                }

                rowHeight = Math.Max(rowHeight, measured.NaturalHeightPt);
                cells.Add(measured);
            }

            result.Add((cells, rowHeight));
        }

        return result;
    }

    private MeasuredSignatureSlot? MeasureSingleSignatureSlot(
        BoundSignatureGridBlock block,
        BoundSignatureSlot slot,
        float colWidth,
        float lineHeight,
        RegisteredFontFamily fontFamily,
        int pageNumber,
        List<RenderDiagnostic> diagnostics)
    {
        var innerWidth = colWidth - CellPadXPt * 2;
        var ctx = new TextMeasureContext(block.BlockId, slot.SlotId, null, null);
        var titleLines = _shaper.MeasureAndWrap(slot.RoleTitle, fontFamily, block.FontSizePt, innerWidth, ctx, diagnostics);
        if (HasHorizontalOverflow(titleLines, innerWidth))
        {
            diagnostics.Add(CreateOverflow(
                block.BlockId,
                pageNumber,
                $"签字复核区 '{block.Label}' 签字格 '{slot.SlotId}' 有效宽度不足以容纳单字内容。",
                columnId: slot.SlotId));
            return null;
        }

        var bodyTexts = BuildSignatureBodyGroupTexts(slot);
        var bodyGroups = new List<IReadOnlyList<MeasuredLine>>(bodyTexts.Count);
        var totalBodyLines = 0;

        foreach (var groupText in bodyTexts)
        {
            var lines = _shaper.MeasureAndWrap(groupText, fontFamily, block.FontSizePt, innerWidth, ctx, diagnostics);
            if (HasHorizontalOverflow(lines, innerWidth))
            {
                diagnostics.Add(CreateOverflow(
                    block.BlockId,
                    pageNumber,
                    $"签字复核区 '{block.Label}' 签字格 '{slot.SlotId}' 有效宽度不足以容纳单字内容。",
                    columnId: slot.SlotId));
                return null;
            }

            bodyGroups.Add(lines);
            totalBodyLines += lines.Count;
        }

        var textHeight = (titleLines.Count + totalBodyLines) * lineHeight
            + (bodyGroups.Count > 1 ? (bodyGroups.Count - 1) * SignatureEntryGapPt : 0f);
        var minHeightPt = slot.MinHeightMm * PointsPerMm;
        var naturalHeight = Math.Max(minHeightPt, textHeight + CellPadYPt * 2);

        return new MeasuredSignatureSlot(slot, titleLines, bodyGroups, naturalHeight);
    }

    private static IReadOnlyList<string> BuildSignatureBodyGroupTexts(BoundSignatureSlot slot)
    {
        if (slot.IsMultiEntry)
        {
            if (slot.Entries.Count == 0)
            {
                return [!string.IsNullOrWhiteSpace(slot.BlankHint) ? slot.BlankHint! : "签字：\n日期："];
            }

            var list = new List<string>(slot.Entries.Count);
            foreach (var entry in slot.Entries)
            {
                var hasName = !string.IsNullOrWhiteSpace(entry.Name);
                var hasDept = !string.IsNullOrWhiteSpace(entry.Department);
                var hasDate = !string.IsNullOrWhiteSpace(entry.Date);

                string line;
                if (hasName && hasDept && hasDate)
                {
                    line = $"{entry.Name}（{entry.Department}）  {entry.Date}";
                }
                else if (hasName && hasDept)
                {
                    line = $"{entry.Name}（{entry.Department}）";
                }
                else if (hasName && hasDate)
                {
                    line = $"{entry.Name}  {entry.Date}";
                }
                else if (hasDept && hasDate)
                {
                    line = $"{entry.Department}  {entry.Date}";
                }
                else
                {
                    line = hasName ? entry.Name : (hasDept ? entry.Department : entry.Date);
                }

                if (!string.IsNullOrWhiteSpace(line))
                {
                    list.Add(line);
                }
            }

            return list.Count > 0 ? list : [!string.IsNullOrWhiteSpace(slot.BlankHint) ? slot.BlankHint! : "签字：\n日期："];
        }

        if (string.IsNullOrWhiteSpace(slot.NameText) &&
            string.IsNullOrWhiteSpace(slot.DateText) &&
            !string.IsNullOrWhiteSpace(slot.BlankHint))
        {
            return [slot.BlankHint!];
        }

        return [$"签字：{slot.NameText}\n日期：{slot.DateText}"];
    }

    private static void AppendColumnBoxes(
        List<SignatureCellBox> target,
        List<(List<MeasuredSignatureSlot> Cells, float RowHeight)> rows,
        float colBaseX,
        float colTotalWidth,
        int colCount,
        float colTotalHeight,
        float targetTotalHeight)
    {
        if (rows.Count == 0)
        {
            target.Add(new SignatureCellBox(colBaseX, 0f, colTotalWidth, targetTotalHeight, false, [], [], null));
            return;
        }

        var extraPerRow = (targetTotalHeight - colTotalHeight) / rows.Count;
        var cellWidth = colTotalWidth / Math.Max(1, colCount);
        var relY = 0f;

        for (var r = 0; r < rows.Count; r++)
        {
            var (cells, naturalRowH) = rows[r];
            var adjustedH = r == rows.Count - 1
                ? Math.Max(naturalRowH, targetTotalHeight - relY)
                : naturalRowH + extraPerRow;

            for (var c = 0; c < cells.Count; c++)
            {
                target.Add(new SignatureCellBox(
                    colBaseX + c * cellWidth,
                    relY,
                    cellWidth,
                    adjustedH,
                    false,
                    cells[c].TitleLines,
                    cells[c].BodyGroups,
                    null));
            }

            relY += adjustedH;
        }
    }

    private static void DrawSignatureSegment(
        LayoutPage page,
        float contentLeft,
        float segmentTopY,
        float fontSizePt,
        float lineHeight,
        SignatureSegmentPlan segment)
    {
        foreach (var box in segment.Boxes)
        {
            var boxX = contentLeft + box.RelX;
            var boxY = segmentTopY + box.RelY;
            page.Rects.Add(new LayoutRect(boxX, boxY, box.Width, box.Height, FillHex: box.FillHex, StrokeHex: "#9CA3AF"));

            var innerWidth = Math.Max(0f, box.Width - CellPadXPt * 2);
            var textY = boxY + CellPadYPt;
            var textColor = box.IsHeaderBand ? "#374151" : "#111827";

            foreach (var line in box.HeaderOrTitleLines)
            {
                page.TextLines.Add(new LayoutTextLine(
                    boxX + CellPadXPt,
                    textY + fontSizePt,
                    innerWidth,
                    fontSizePt,
                    TextAlign.Left,
                    line,
                    textColor));
                textY += lineHeight;
            }

            for (var g = 0; g < box.BodyGroups.Count; g++)
            {
                if (g > 0)
                {
                    textY += SignatureEntryGapPt;
                }

                foreach (var line in box.BodyGroups[g])
                {
                    page.TextLines.Add(new LayoutTextLine(
                        boxX + CellPadXPt,
                        textY + fontSizePt,
                        innerWidth,
                        fontSizePt,
                        TextAlign.Left,
                        line));
                    textY += lineHeight;
                }
            }
        }
    }

}
