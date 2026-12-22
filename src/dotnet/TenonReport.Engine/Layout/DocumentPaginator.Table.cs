using System.Globalization;
using System.Text;
using TenonReport.Contracts;
using TenonReport.Engine.Binding;
using TenonReport.Engine.Fonts;
using TenonReport.Engine.Text;

namespace TenonReport.Engine.Layout;

internal sealed partial class DocumentPaginator
{
    private void LayoutTable(
        BoundTableBlock block,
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
        var columns = block.Definition.Columns;
        if (columns.Count == 0)
        {
            return;
        }

        var totalWeight = columns.Sum(c => Math.Max(0.1f, c.WidthWeight));
        var colWidths = columns.Select(c => contentWidth * (Math.Max(0.1f, c.WidthWeight) / totalWeight)).ToArray();
        var colXs = new float[columns.Count];
        var accX = contentLeft;
        for (var i = 0; i < columns.Count; i++)
        {
            colXs[i] = accX;
            accX += colWidths[i];
        }

        var headerFontSize = block.Definition.HeaderFontSizePt;
        var headerLineHeight = headerFontSize * LineHeightFactor;
        var bodyFontSize = block.Definition.FontSizePt;
        var bodyLineHeight = bodyFontSize * LineHeightFactor;

        var headerLinesPerCol = new List<IReadOnlyList<MeasuredLine>>(columns.Count);
        var maxHeaderLines = 1;
        for (var c = 0; c < columns.Count; c++)
        {
            var innerWidth = colWidths[c] - CellPadXPt * 2;
            var lines = _shaper.MeasureAndWrap(
                columns[c].HeaderText,
                fontFamily,
                headerFontSize,
                innerWidth,
                new TextMeasureContext(block.BlockId, columns[c].ColumnId, columns[c].FieldKey, null),
                diagnostics);
            if (HasHorizontalOverflow(lines, innerWidth))
            {
                diagnostics.Add(CreateOverflow(
                    block.BlockId,
                    currentPage.PageNumber,
                    $"明细表 '{block.Label}' 列 '{columns[c].ColumnId}' 表头有效宽度不足以容纳单字内容。",
                    columnId: columns[c].ColumnId,
                    fieldKey: columns[c].FieldKey));
                return;
            }
            headerLinesPerCol.Add(lines);
            maxHeaderLines = Math.Max(maxHeaderLines, lines.Count);
        }

        var headerHeight = maxHeaderLines * headerLineHeight + CellPadYPt * 2;
        if (headerHeight >= contentBottom - contentTop - bodyLineHeight)
        {
            diagnostics.Add(CreateOverflow(block.BlockId, currentPage.PageNumber, $"明细表 '{block.Label}' 表头高度过大，页面剩余空间不足以容纳任何明细行。"));
            return;
        }

        void DrawHeader(LayoutPage page, ref float y)
        {
            for (var c = 0; c < columns.Count; c++)
            {
                page.Rects.Add(new LayoutRect(colXs[c], y, colWidths[c], headerHeight, FillHex: "#F3F4F6", StrokeHex: "#9CA3AF"));
                var lines = headerLinesPerCol[c];
                for (var l = 0; l < lines.Count; l++)
                {
                    page.TextLines.Add(new LayoutTextLine(
                        colXs[c] + CellPadXPt,
                        y + CellPadYPt + l * headerLineHeight + headerFontSize,
                        colWidths[c] - CellPadXPt * 2,
                        headerFontSize,
                        columns[c].Align,
                        lines[l]));
                }
            }
            y += headerHeight;
        }

        // 空集合 []：渲染表头 + 空状态行
        if (block.Rows.Count == 0)
        {
            var emptyInnerWidth = contentWidth - CellPadXPt * 2;
            var emptyLines = _shaper.MeasureAndWrap(
                block.Definition.EmptyText,
                fontFamily,
                bodyFontSize,
                emptyInnerWidth,
                new TextMeasureContext(block.BlockId, null, block.Definition.DatasetKey, null),
                diagnostics);
            if (HasHorizontalOverflow(emptyLines, emptyInnerWidth))
            {
                diagnostics.Add(CreateOverflow(block.BlockId, currentPage.PageNumber, $"明细表 '{block.Label}' 空集合提示行单字宽度超出有效宽度。"));
                return;
            }
            var emptyRowHeight = emptyLines.Count * bodyLineHeight + CellPadYPt * 2;

            if (!isPageEmpty() && cursorY + headerHeight + emptyRowHeight > contentBottom + 0.01f)
            {
                currentPage = startNewPage(out contentTop);
                cursorY = contentTop;
                if (HasPaginationError(diagnostics))
                {
                    return;
                }
            }

            if (cursorY + headerHeight + emptyRowHeight > contentBottom + 0.01f)
            {
                diagnostics.Add(CreateOverflow(block.BlockId, currentPage.PageNumber, $"明细表 '{block.Label}' 的表头与空集合提示行在单页内仍放不下。"));
                return;
            }

            DrawHeader(currentPage, ref cursorY);
            currentPage.Rects.Add(new LayoutRect(contentLeft, cursorY, contentWidth, emptyRowHeight, StrokeHex: "#D1D5DB"));
            for (var l = 0; l < emptyLines.Count; l++)
            {
                currentPage.TextLines.Add(new LayoutTextLine(
                    contentLeft + CellPadXPt,
                    cursorY + CellPadYPt + l * bodyLineHeight + bodyFontSize,
                    contentWidth - CellPadXPt * 2,
                    bodyFontSize,
                    TextAlign.Center,
                    emptyLines[l],
                    "#6B7280"));
            }
            cursorY += emptyRowHeight;
            DrawSummaryRowIfAny(block, fontFamily, colXs, colWidths, bodyFontSize, bodyLineHeight, ref contentTop, contentBottom, startNewPage, ref currentPage, ref cursorY, isPageEmpty, diagnostics);
            return;
        }

        // 预测量所有明细行
        var measuredRows = new List<(BoundTableRow Row, IReadOnlyList<MeasuredLine>[] CellLines, bool HasSplittableMultiLine)>(block.Rows.Count);
        foreach (var row in block.Rows)
        {
            var cellLines = new IReadOnlyList<MeasuredLine>[columns.Count];
            var hasSplittable = false;
            for (var c = 0; c < columns.Count; c++)
            {
                var cell = row.Cells[c];
                var innerWidth = colWidths[c] - CellPadXPt * 2;
                var lines = _shaper.MeasureAndWrap(
                    cell.Text,
                    fontFamily,
                    bodyFontSize,
                    innerWidth,
                    new TextMeasureContext(block.BlockId, cell.ColumnId, cell.FieldKey, row.RecordKey),
                    diagnostics);
                if (HasHorizontalOverflow(lines, innerWidth))
                {
                    diagnostics.Add(CreateOverflow(
                        block.BlockId,
                        currentPage.PageNumber,
                        $"明细表 '{block.Label}' 列 '{cell.ColumnId}' 记录 '{row.RecordKey}' 存在单字宽度超出列有效宽度的内容。",
                        recordKey: row.RecordKey,
                        columnId: cell.ColumnId,
                        fieldKey: cell.FieldKey));
                    return;
                }
                cellLines[c] = lines;
                if (cell.AllowRowSplit && lines.Count > 1)
                {
                    hasSplittable = true;
                }
            }
            measuredRows.Add((row, cellLines, hasSplittable));
        }

        // 首段所需的最小行数：不可拆列必须完整放入首段；可拆列至少首段 2 行（不足 2 行则全部）
        int GetRowFirstSliceMinLines(IReadOnlyList<MeasuredLine>[] rowCellLines, bool rowHasSplittable)
        {
            if (!rowHasSplittable)
            {
                return rowCellLines.Max(l => l.Count);
            }

            var nonSplitMax = 0;
            var splitMax = 0;
            for (var c = 0; c < columns.Count; c++)
            {
                if (columns[c].AllowRowSplit)
                {
                    splitMax = Math.Max(splitMax, rowCellLines[c].Count);
                }
                else
                {
                    nonSplitMax = Math.Max(nonSplitMax, rowCellLines[c].Count);
                }
            }

            return Math.Max(nonSplitMax, Math.Min(splitMax, 2));
        }

        // 表头与首行首段同页检查（不留下孤表头）
        var firstRow = measuredRows[0];
        var firstRowMinHeight = GetRowFirstSliceMinLines(firstRow.CellLines, firstRow.HasSplittableMultiLine) * bodyLineHeight + CellPadYPt * 2;
        if (block.Definition.KeepHeaderWithFirstRow)
        {
            if (!isPageEmpty() && cursorY + headerHeight + firstRowMinHeight > contentBottom + 0.01f)
            {
                currentPage = startNewPage(out contentTop);
                cursorY = contentTop;
                if (HasPaginationError(diagnostics))
                {
                    return;
                }
            }

            if (cursorY + headerHeight + firstRowMinHeight > contentBottom + 0.01f)
            {
                diagnostics.Add(CreateOverflow(
                    block.BlockId,
                    currentPage.PageNumber,
                    $"明细表 '{block.Label}' 的表头与首行首段在单页内仍放不下。",
                    firstRow.Row.RecordKey));
                return;
            }
        }
        else if (!isPageEmpty() && cursorY + headerHeight > contentBottom + 0.01f)
        {
            currentPage = startNewPage(out contentTop);
            cursorY = contentTop;
            if (HasPaginationError(diagnostics))
            {
                return;
            }
        }

        DrawHeader(currentPage, ref cursorY);
        var freshPageCursorY = contentTop + (block.Definition.RepeatHeaderOnPages ? headerHeight : 0f);

        foreach (var (row, cellLines, hasSplittable) in measuredRows)
        {
            var maxCellLines = cellLines.Max(l => l.Count);
            var fullRowHeight = maxCellLines * bodyLineHeight + CellPadYPt * 2;

            // 情况 1：当前页直接放得下整行
            if (cursorY + fullRowHeight <= contentBottom + 0.01f)
            {
                DrawTableRowSlice(currentPage, ref cursorY, colXs, colWidths, columns, cellLines, bodyFontSize, bodyLineHeight, fullRowHeight);
                continue;
            }

            // 情况 2：不可拆行 → 整行移至下一页
            if (!hasSplittable)
            {
                currentPage = startNewPage(out contentTop);
                cursorY = contentTop;
                if (HasPaginationError(diagnostics))
                {
                    return;
                }
                if (block.Definition.RepeatHeaderOnPages)
                {
                    DrawHeader(currentPage, ref cursorY);
                }

                freshPageCursorY = contentTop + (block.Definition.RepeatHeaderOnPages ? headerHeight : 0f);

                if (cursorY + fullRowHeight > contentBottom + 0.01f)
                {
                    diagnostics.Add(CreateOverflow(
                        block.BlockId,
                        currentPage.PageNumber,
                        $"明细表 '{block.Label}' 记录 '{row.RecordKey}' 不可拆行高度超出单页有效区。",
                        row.RecordKey));
                    return;
                }

                DrawTableRowSlice(currentPage, ref cursorY, colXs, colWidths, columns, cellLines, bodyFontSize, bodyLineHeight, fullRowHeight);
                continue;
            }

            // 情况 3：允许跨页拆分的长文本行（严格执行单步前进不变量）
            var consumed = new int[columns.Count];
            var isContinuation = false;
            var nonSplitMaxLines = 0;
            for (var c = 0; c < columns.Count; c++)
            {
                if (!columns[c].AllowRowSplit)
                {
                    nonSplitMaxLines = Math.Max(nonSplitMaxLines, cellLines[c].Count);
                }
            }

            while (HasRemainingSplittableContent(cellLines, consumed, columns, isContinuation))
            {
                var remainingMax = GetMaxRemainingLines(cellLines, consumed, columns, isContinuation);
                if (remainingMax <= 0)
                {
                    break;
                }

                // 计算续页标识占用行数
                var prefixLinesPerCol = new IReadOnlyList<MeasuredLine>?[columns.Count];
                var extraPrefixLines = 0;
                if (isContinuation)
                {
                    for (var c = 0; c < columns.Count; c++)
                    {
                        if (columns[c].AllowRowSplit && consumed[c] < cellLines[c].Count && !string.IsNullOrWhiteSpace(row.Cells[c].ContinuationPrefix))
                        {
                            var innerWidth = colWidths[c] - CellPadXPt * 2;
                            var prefixLines = _shaper.MeasureAndWrap(
                                row.Cells[c].ContinuationPrefix,
                                fontFamily,
                                bodyFontSize,
                                innerWidth,
                                new TextMeasureContext(block.BlockId, columns[c].ColumnId, columns[c].FieldKey, row.RecordKey),
                                diagnostics);
                            if (HasHorizontalOverflow(prefixLines, innerWidth))
                            {
                                diagnostics.Add(CreateOverflow(
                                    block.BlockId,
                                    currentPage.PageNumber,
                                    $"明细表 '{block.Label}' 列 '{columns[c].ColumnId}' 的续页标识单字宽度超出列有效宽度。",
                                    recordKey: row.RecordKey,
                                    columnId: columns[c].ColumnId,
                                    fieldKey: columns[c].FieldKey));
                                return;
                            }
                            prefixLinesPerCol[c] = prefixLines;
                            extraPrefixLines = Math.Max(extraPrefixLines, prefixLines.Count);
                        }
                    }
                }

                int ComputeFitBodyLines(float availableHeight)
                {
                    var usable = availableHeight - CellPadYPt * 2 - extraPrefixLines * bodyLineHeight;
                    return usable <= 0f ? 0 : (int)Math.Floor((usable + 0.01f) / bodyLineHeight);
                }

                var fitLines = ComputeFitBodyLines(contentBottom - cursorY);

                // 首段必须完整容纳不可拆列（且可拆列至少 2 行）；续段至少 1 行正文。只要换到新页能获得更大可用空间则先换页
                var minRequiredHere = isContinuation ? 1 : Math.Max(nonSplitMaxLines, Math.Min(remainingMax, 2));
                if (fitLines < minRequiredHere && cursorY > freshPageCursorY + 0.01f)
                {
                    currentPage = startNewPage(out contentTop);
                    cursorY = contentTop;
                    if (HasPaginationError(diagnostics))
                    {
                        return;
                    }
                    if (block.Definition.RepeatHeaderOnPages)
                    {
                        DrawHeader(currentPage, ref cursorY);
                    }

                    freshPageCursorY = contentTop + (block.Definition.RepeatHeaderOnPages ? headerHeight : 0f);
                    fitLines = ComputeFitBodyLines(contentBottom - cursorY);
                }

                if (fitLines <= 0 || (!isContinuation && fitLines < nonSplitMaxLines))
                {
                    diagnostics.Add(CreateOverflow(
                        block.BlockId,
                        currentPage.PageNumber,
                        $"明细表 '{block.Label}' 记录 '{row.RecordKey}' 在扣除表头与续页标识后，单页仍无法容纳该行的不可拆列或 1 行正文。",
                        row.RecordKey));
                    return;
                }

                var takeLines = Math.Min(fitLines, remainingMax);
                var sliceLinesPerCol = new IReadOnlyList<MeasuredLine>[columns.Count];
                var sliceMaxLines = 1;

                for (var c = 0; c < columns.Count; c++)
                {
                    var colList = new List<MeasuredLine>();
                    if (!isContinuation && !columns[c].AllowRowSplit)
                    {
                        // 不可拆列在首段完整输出，绝不截断
                        colList.AddRange(cellLines[c]);
                        consumed[c] = cellLines[c].Count;
                    }
                    else if (columns[c].AllowRowSplit && consumed[c] < cellLines[c].Count)
                    {
                        if (prefixLinesPerCol[c] is not null)
                        {
                            colList.AddRange(prefixLinesPerCol[c]!);
                        }

                        var availableInCol = cellLines[c].Count - consumed[c];
                        var takeCol = Math.Min(availableInCol, takeLines);
                        for (var k = 0; k < takeCol; k++)
                        {
                            colList.Add(cellLines[c][consumed[c] + k]);
                        }
                        consumed[c] += takeCol;
                    }

                    sliceLinesPerCol[c] = colList;
                    sliceMaxLines = Math.Max(sliceMaxLines, colList.Count);
                }

                var sliceHeight = sliceMaxLines * bodyLineHeight + CellPadYPt * 2;
                DrawTableRowSlice(currentPage, ref cursorY, colXs, colWidths, columns, sliceLinesPerCol, bodyFontSize, bodyLineHeight, sliceHeight);

                if (HasRemainingSplittableContent(cellLines, consumed, columns, isContinuation: true))
                {
                    isContinuation = true;
                    currentPage = startNewPage(out contentTop);
                    cursorY = contentTop;
                    if (HasPaginationError(diagnostics))
                    {
                        return;
                    }
                    if (block.Definition.RepeatHeaderOnPages)
                    {
                        DrawHeader(currentPage, ref cursorY);
                    }

                    freshPageCursorY = contentTop + (block.Definition.RepeatHeaderOnPages ? headerHeight : 0f);
                }
                else
                {
                    break;
                }
            }
        }

        DrawSummaryRowIfAny(block, fontFamily, colXs, colWidths, bodyFontSize, bodyLineHeight, ref contentTop, contentBottom, startNewPage, ref currentPage, ref cursorY, isPageEmpty, diagnostics);
    }

    private void DrawSummaryRowIfAny(
        BoundTableBlock block,
        RegisteredFontFamily fontFamily,
        float[] colXs,
        float[] colWidths,
        float bodyFontSize,
        float bodyLineHeight,
        ref float contentTop,
        float contentBottom,
        PageStarter startNewPage,
        ref LayoutPage currentPage,
        ref float cursorY,
        Func<bool> isPageEmpty,
        List<RenderDiagnostic> diagnostics)
    {
        if (block.SummaryCells.Count == 0)
        {
            return;
        }

        var columns = block.Definition.Columns;
        var summaryMap = new Dictionary<string, BoundTableSummaryCell>(StringComparer.Ordinal);
        foreach (var summary in block.SummaryCells)
        {
            summaryMap.TryAdd(summary.ColumnId, summary);
        }
        var cellLines = new IReadOnlyList<MeasuredLine>[columns.Count];
        var maxLines = 1;

        for (var c = 0; c < columns.Count; c++)
        {
            if (summaryMap.TryGetValue(columns[c].ColumnId, out var summary))
            {
                var innerWidth = colWidths[c] - CellPadXPt * 2;
                var lines = _shaper.MeasureAndWrap(
                    summary.Text,
                    fontFamily,
                    bodyFontSize,
                    innerWidth,
                    new TextMeasureContext(block.BlockId, columns[c].ColumnId, null, null),
                    diagnostics);
                if (HasHorizontalOverflow(lines, innerWidth))
                {
                    diagnostics.Add(CreateOverflow(
                        block.BlockId,
                        currentPage.PageNumber,
                        $"明细表 '{block.Label}' 表尾汇总列 '{columns[c].ColumnId}' 存在单字宽度超出列有效宽度的内容。",
                        columnId: columns[c].ColumnId));
                    return;
                }
                cellLines[c] = lines;
                maxLines = Math.Max(maxLines, lines.Count);
            }
            else
            {
                cellLines[c] = [];
            }
        }

        var rowHeight = maxLines * bodyLineHeight + CellPadYPt * 2;
        if (!isPageEmpty() && cursorY + rowHeight > contentBottom + 0.01f)
        {
            currentPage = startNewPage(out contentTop);
            cursorY = contentTop;
            if (HasPaginationError(diagnostics))
            {
                return;
            }
        }

        if (cursorY + rowHeight > contentBottom + 0.01f)
        {
            diagnostics.Add(CreateOverflow(
                block.BlockId,
                currentPage.PageNumber,
                $"明细表 '{block.Label}' 的表尾汇总行高度超出单页有效内容区。"));
            return;
        }

        for (var c = 0; c < columns.Count; c++)
        {
            currentPage.Rects.Add(new LayoutRect(colXs[c], cursorY, colWidths[c], rowHeight, FillHex: "#F9FAFB", StrokeHex: "#9CA3AF"));
            var align = summaryMap.TryGetValue(columns[c].ColumnId, out var s) ? s.Align : columns[c].Align;
            var lines = cellLines[c];
            for (var l = 0; l < lines.Count; l++)
            {
                currentPage.TextLines.Add(new LayoutTextLine(
                    colXs[c] + CellPadXPt,
                    cursorY + CellPadYPt + l * bodyLineHeight + bodyFontSize,
                    colWidths[c] - CellPadXPt * 2,
                    bodyFontSize,
                    align,
                    lines[l]));
            }
        }

        cursorY += rowHeight;
    }

    private static bool HasRemainingSplittableContent(
        IReadOnlyList<MeasuredLine>[] cellLines,
        int[] consumed,
        IReadOnlyList<TableColumn> columns,
        bool isContinuation)
    {
        for (var c = 0; c < columns.Count; c++)
        {
            if ((!isContinuation || columns[c].AllowRowSplit) && consumed[c] < cellLines[c].Count)
            {
                return true;
            }
        }
        return false;
    }

    private static int GetMaxRemainingLines(
        IReadOnlyList<MeasuredLine>[] cellLines,
        int[] consumed,
        IReadOnlyList<TableColumn> columns,
        bool isContinuation)
    {
        var max = 0;
        for (var c = 0; c < columns.Count; c++)
        {
            if (!isContinuation || columns[c].AllowRowSplit)
            {
                max = Math.Max(max, cellLines[c].Count - consumed[c]);
            }
        }
        return max;
    }

    private static void DrawTableRowSlice(
        LayoutPage page,
        ref float y,
        float[] colXs,
        float[] colWidths,
        IReadOnlyList<TableColumn> columns,
        IReadOnlyList<MeasuredLine>[] cellLines,
        float fontSizePt,
        float lineHeight,
        float rowHeight)
    {
        for (var c = 0; c < columns.Count; c++)
        {
            page.Rects.Add(new LayoutRect(colXs[c], y, colWidths[c], rowHeight, StrokeHex: "#D1D5DB"));
            var lines = cellLines[c];
            for (var l = 0; l < lines.Count; l++)
            {
                page.TextLines.Add(new LayoutTextLine(
                    colXs[c] + CellPadXPt,
                    y + CellPadYPt + l * lineHeight + fontSizePt,
                    colWidths[c] - CellPadXPt * 2,
                    fontSizePt,
                    columns[c].Align,
                    lines[l]));
            }
        }
        y += rowHeight;
    }

}
