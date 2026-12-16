using TenonReport.Contracts;
using TenonReport.Engine.Binding;
using TenonReport.Engine.Fonts;
using TenonReport.Engine.Text;

namespace TenonReport.Engine.Layout;

internal sealed class DocumentPaginator
{
    private const float PointsPerMm = 72f / 25.4f;
    private const float BlockSpacingPt = 8f;
    private const float CellPadXPt = 4f;
    private const float CellPadYPt = 3.5f;
    private const float LineHeightFactor = 1.35f;

    private delegate LayoutPage PageStarter(out float newContentTop);

    private static bool HasPaginationError(List<RenderDiagnostic> diagnostics) =>
        diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error && d.Stage == RenderStage.Pagination);

    private readonly TextShaper _shaper;

    public DocumentPaginator(TextShaper shaper)
    {
        _shaper = shaper;
    }

    public LayoutDocument Paginate(
        BoundDocument boundDocument,
        RegisteredFontFamily fontFamily,
        List<RenderDiagnostic> diagnostics)
    {
        var pageSettings = boundDocument.Template.Page;
        var widthMm = pageSettings.Orientation == PageOrientation.Landscape ? pageSettings.HeightMm : pageSettings.WidthMm;
        var heightMm = pageSettings.Orientation == PageOrientation.Landscape ? pageSettings.WidthMm : pageSettings.HeightMm;

        var pageWidthPt = widthMm * PointsPerMm;
        var pageHeightPt = heightMm * PointsPerMm;
        var marginLeftPt = pageSettings.MarginLeftMm * PointsPerMm;
        var marginRightPt = pageSettings.MarginRightMm * PointsPerMm;
        var marginTopPt = pageSettings.MarginTopMm * PointsPerMm;
        var marginBottomPt = pageSettings.MarginBottomMm * PointsPerMm;

        var headerHeightPt = boundDocument.Template.Header is not null
            ? Math.Max(0f, boundDocument.Template.Header.HeightMm) * PointsPerMm
            : 0f;
        var footerHeightPt = boundDocument.Template.Footer is not null
            ? Math.Max(0f, boundDocument.Template.Footer.HeightMm) * PointsPerMm
            : 0f;

        var contentLeft = marginLeftPt;
        var contentWidth = pageWidthPt - marginLeftPt - marginRightPt;
        var contentTop = marginTopPt + headerHeightPt;
        var contentBottom = pageHeightPt - marginBottomPt - footerHeightPt;
        var contentHeight = contentBottom - contentTop;

        if (contentWidth <= 20f || contentHeight <= 20f)
        {
            diagnostics.Add(new RenderDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = DiagnosticCode.INVALID_SCHEMA,
                Stage = RenderStage.Pagination,
                Message = "页面尺寸扣除页边距及页眉页脚后，有效内容区宽高不足，无法排版。"
            });
            return new LayoutDocument([]);
        }

        var pages = new List<LayoutPage>();
        LayoutPage StartNewPage(out float newContentTop)
        {
            var page = new LayoutPage(pages.Count + 1, pageWidthPt, pageHeightPt);
            pages.Add(page);
            newContentTop = contentTop;
            return page;
        }

        var currentPage = StartNewPage(out var activeContentTop);
        var cursorY = activeContentTop;
        bool IsPageEmpty() => cursorY <= activeContentTop + 0.01f;

        LayoutBlockList(
            boundDocument.Blocks,
            fontFamily,
            contentLeft,
            contentWidth,
            ref activeContentTop,
            contentBottom,
            StartNewPage,
            pages,
            ref currentPage,
            ref cursorY,
            IsPageEmpty,
            trailingCompanionHeight: 0f,
            diagnostics);

        if (!HasPaginationError(diagnostics))
        {
            ApplyHeadersAndFooters(boundDocument.Template, pages, fontFamily, marginLeftPt, contentWidth, marginTopPt, pageHeightPt, marginBottomPt, diagnostics);
        }

        return new LayoutDocument(pages);
    }

    private void LayoutBlockList(
        IReadOnlyList<BoundBlock> blocks,
        RegisteredFontFamily fontFamily,
        float contentLeft,
        float contentWidth,
        ref float contentTop,
        float contentBottom,
        PageStarter startNewPage,
        List<LayoutPage> pages,
        ref LayoutPage currentPage,
        ref float cursorY,
        Func<bool> isPageEmpty,
        float trailingCompanionHeight,
        List<RenderDiagnostic> diagnostics)
    {
        var contentHeight = contentBottom - contentTop;
        var companionHeights = ComputeCompanionHeights(blocks, fontFamily, contentWidth, contentHeight, trailingCompanionHeight);

        for (var i = 0; i < blocks.Count; i++)
        {
            var block = blocks[i];
            var pageCountBefore = pages.Count;
            var cursorBefore = cursorY;
            var companionHeight = companionHeights[i];

            switch (block)
            {
                case BoundTitleBlock title:
                    LayoutTitle(title, companionHeight, fontFamily, contentLeft, contentWidth, ref contentTop, contentBottom, startNewPage, ref currentPage, ref cursorY, isPageEmpty, diagnostics);
                    break;

                case BoundParagraphBlock paragraph:
                    LayoutParagraph(paragraph, companionHeight, fontFamily, contentLeft, contentWidth, ref contentTop, contentBottom, startNewPage, ref currentPage, ref cursorY, isPageEmpty, diagnostics);
                    break;

                case BoundFieldGridBlock fieldGrid:
                    LayoutFieldGrid(fieldGrid, fontFamily, contentLeft, contentWidth, ref contentTop, contentBottom, startNewPage, ref currentPage, ref cursorY, isPageEmpty, diagnostics);
                    break;

                case BoundTableBlock table:
                    LayoutTable(table, fontFamily, contentLeft, contentWidth, ref contentTop, contentBottom, startNewPage, ref currentPage, ref cursorY, isPageEmpty, diagnostics);
                    break;

                case BoundSignatureGridBlock signatureGrid:
                    LayoutSignatureGrid(signatureGrid, fontFamily, contentLeft, contentWidth, ref contentTop, contentBottom, startNewPage, ref currentPage, ref cursorY, isPageEmpty, diagnostics);
                    break;

                case BoundImageBlock image:
                    LayoutImage(image, fontFamily, contentLeft, contentWidth, ref contentTop, contentBottom, startNewPage, ref currentPage, ref cursorY, isPageEmpty, diagnostics);
                    break;

                case BoundCheckGroupBlock checkGroup:
                    LayoutCheckGroup(checkGroup, fontFamily, contentLeft, contentWidth, ref contentTop, contentBottom, startNewPage, ref currentPage, ref cursorY, isPageEmpty, diagnostics);
                    break;

                case BoundGroupBlock group:
                    LayoutGroup(group, fontFamily, contentLeft, contentWidth, ref contentTop, contentBottom, startNewPage, pages, ref currentPage, ref cursorY, isPageEmpty, diagnostics);
                    break;
            }

            if (HasPaginationError(diagnostics))
            {
                break;
            }

            // 仅当当前区块实际产出内容且后续仍有非空可见区块（或分组尾）时，才累加一次块间距（与预计算完全一致）
            var blockProducedOutput = pages.Count != pageCountBefore || Math.Abs(cursorY - cursorBefore) > 0.001f;
            if (blockProducedOutput && companionHeight > 0f && !isPageEmpty())
            {
                cursorY += BlockSpacingPt;
            }
        }
    }

    private void LayoutTitle(
        BoundTitleBlock block,
        float companionHeight,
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
        var lines = _shaper.MeasureAndWrap(
            block.Text,
            fontFamily,
            block.FontSizePt,
            block.Bold,
            contentWidth,
            new TextMeasureContext(block.BlockId, null, null, null),
            diagnostics);

        if (HasHorizontalOverflow(lines, contentWidth))
        {
            diagnostics.Add(CreateOverflow(block.BlockId, currentPage.PageNumber, $"标题区块 '{block.Label}' 存在单字宽度超出页面有效内容宽度的内容。"));
            return;
        }

        var lineHeight = block.FontSizePt * 1.35f;
        var blockHeight = lines.Count * lineHeight;
        var requiredSamePageHeight = blockHeight + (block.KeepWithNext ? companionHeight : 0f);

        if (!isPageEmpty() && cursorY + requiredSamePageHeight > contentBottom + 0.01f)
        {
            currentPage = startNewPage(out contentTop);
            cursorY = contentTop;
            if (HasPaginationError(diagnostics))
            {
                return;
            }
        }

        if (cursorY + blockHeight > contentBottom + 0.01f)
        {
            diagnostics.Add(CreateOverflow(block.BlockId, currentPage.PageNumber, $"标题区块 '{block.Label}' 高度超出单页有效内容区。"));
            return;
        }

        if (cursorY + requiredSamePageHeight > contentBottom + 0.01f)
        {
            diagnostics.Add(CreateOverflow(block.BlockId, currentPage.PageNumber, $"标题区块 '{block.Label}' 开启了与下段同页（KeepWithNext），但标题与后继区块首段总高度超出单页有效内容区。"));
            return;
        }

        foreach (var line in lines)
        {
            if (cursorY + lineHeight > contentBottom + 0.01f)
            {
                currentPage = startNewPage(out contentTop);
                cursorY = contentTop;
                if (HasPaginationError(diagnostics))
                {
                    return;
                }
            }

            currentPage.TextLines.Add(new LayoutTextLine(
                contentLeft,
                cursorY + block.FontSizePt,
                contentWidth,
                block.FontSizePt,
                block.Bold,
                block.Align,
                line));
            cursorY += lineHeight;
        }
    }

    private void LayoutParagraph(
        BoundParagraphBlock block,
        float companionHeight,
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
        var lines = _shaper.MeasureAndWrap(
            block.Text,
            fontFamily,
            block.FontSizePt,
            false,
            contentWidth,
            new TextMeasureContext(block.BlockId, null, null, null),
            diagnostics);

        if (HasHorizontalOverflow(lines, contentWidth))
        {
            diagnostics.Add(CreateOverflow(block.BlockId, currentPage.PageNumber, $"段落区块 '{block.Label}' 存在单字宽度超出页面有效内容宽度的内容。"));
            return;
        }

        var contentHeight = contentBottom - contentTop;
        var lineHeight = block.FontSizePt * Math.Max(1.1f, block.LineHeightMultiplier);
        if (lineHeight > contentHeight + 0.01f)
        {
            diagnostics.Add(CreateOverflow(block.BlockId, currentPage.PageNumber, $"段落区块 '{block.Label}' 单行高度超过页面内容区。"));
            return;
        }

        var keepNext = block.KeepWithNext && companionHeight > 0f;
        if (keepNext && lineHeight + companionHeight > contentHeight + 0.01f)
        {
            diagnostics.Add(CreateOverflow(block.BlockId, currentPage.PageNumber, $"段落区块 '{block.Label}' 开启了与下段同页（KeepWithNext），但末行与后继区块首段总高度超出单页有效内容区。"));
            return;
        }

        var minFirstChunk = ComputeParagraphFirstChunkHeight(lines.Count, lineHeight, keepNext, companionHeight, contentHeight);
        if (!isPageEmpty() && cursorY + minFirstChunk > contentBottom + 0.01f)
        {
            currentPage = startNewPage(out contentTop);
            cursorY = contentTop;
            if (HasPaginationError(diagnostics))
            {
                return;
            }
        }

        for (var lineIndex = 0; lineIndex < lines.Count; lineIndex++)
        {
            var line = lines[lineIndex];
            var isLastLine = lineIndex == lines.Count - 1;

            // 末行必须与后继区块同页：放不下“末行 + 后继首单元”时，把末行带到下一页
            var requiredHere = keepNext && isLastLine ? lineHeight + companionHeight : lineHeight;
            var needsPage = cursorY + requiredHere > contentBottom + 0.01f;

            if (needsPage)
            {
                currentPage = startNewPage(out contentTop);
                cursorY = contentTop;
                if (HasPaginationError(diagnostics))
                {
                    return;
                }

                if (cursorY + requiredHere > contentBottom + 0.01f)
                {
                    diagnostics.Add(CreateOverflow(block.BlockId, currentPage.PageNumber, $"段落区块 '{block.Label}' 换页后单行或与下段同页总高度超出页面有效内容区。"));
                    return;
                }
            }

            currentPage.TextLines.Add(new LayoutTextLine(
                contentLeft,
                cursorY + block.FontSizePt,
                contentWidth,
                block.FontSizePt,
                false,
                TextAlign.Left,
                line));
            cursorY += lineHeight;
        }
    }

    private void LayoutFieldGrid(
        BoundFieldGridBlock block,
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
        if (block.Entries.Count == 0)
        {
            return;
        }

        var colWidth = contentWidth / block.Columns;
        var lineHeight = block.FontSizePt * LineHeightFactor;

        for (var idx = 0; idx < block.Entries.Count; idx += block.Columns)
        {
            var rowEntries = block.Entries.Skip(idx).Take(block.Columns).ToList();
            var measuredCells = new List<IReadOnlyList<MeasuredLine>>(rowEntries.Count);
            var maxLines = 1;

            foreach (var entry in rowEntries)
            {
                var displayText = $"{entry.Label}：{entry.Value}";
                var innerWidth = colWidth - CellPadXPt * 2;
                var lines = _shaper.MeasureAndWrap(
                    displayText,
                    fontFamily,
                    block.FontSizePt,
                    false,
                    innerWidth,
                    new TextMeasureContext(block.BlockId, entry.ItemId, entry.FieldKey, null),
                    diagnostics);
                if (HasHorizontalOverflow(lines, innerWidth))
                {
                    diagnostics.Add(CreateOverflow(
                        block.BlockId,
                        currentPage.PageNumber,
                        $"字段网格 '{block.Label}' 单元格有效宽度不足以容纳单字内容。",
                        columnId: entry.ItemId,
                        fieldKey: entry.FieldKey));
                    return;
                }
                measuredCells.Add(lines);
                maxLines = Math.Max(maxLines, lines.Count);
            }

            var rowHeight = maxLines * lineHeight + CellPadYPt * 2;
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
                diagnostics.Add(CreateOverflow(block.BlockId, currentPage.PageNumber, $"字段网格 '{block.Label}' 单行高度超出单页有效内容区。"));
                return;
            }

            for (var c = 0; c < rowEntries.Count; c++)
            {
                var cellX = contentLeft + c * colWidth;
                var cellLines = measuredCells[c];
                for (var l = 0; l < cellLines.Count; l++)
                {
                    currentPage.TextLines.Add(new LayoutTextLine(
                        cellX + CellPadXPt,
                        cursorY + CellPadYPt + l * lineHeight + block.FontSizePt,
                        colWidth - CellPadXPt * 2,
                        block.FontSizePt,
                        false,
                        TextAlign.Left,
                        cellLines[l]));
                }
            }

            cursorY += rowHeight;
        }
    }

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
                true,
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
                        true,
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
                false,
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
                    false,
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
                    false,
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
                                true,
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
                var sliceBoldPrefixCount = new int[columns.Count];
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
                            sliceBoldPrefixCount[c] = prefixLinesPerCol[c]!.Count;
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
                DrawTableRowSlice(currentPage, ref cursorY, colXs, colWidths, columns, sliceLinesPerCol, bodyFontSize, bodyLineHeight, sliceHeight, sliceBoldPrefixCount);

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
                    true,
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
                    true,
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
        float rowHeight,
        int[]? boldPrefixCounts = null)
    {
        for (var c = 0; c < columns.Count; c++)
        {
            page.Rects.Add(new LayoutRect(colXs[c], y, colWidths[c], rowHeight, StrokeHex: "#D1D5DB"));
            var lines = cellLines[c];
            var boldCount = boldPrefixCounts?[c] ?? 0;
            for (var l = 0; l < lines.Count; l++)
            {
                page.TextLines.Add(new LayoutTextLine(
                    colXs[c] + CellPadXPt,
                    y + CellPadYPt + l * lineHeight + fontSizePt,
                    colWidths[c] - CellPadXPt * 2,
                    fontSizePt,
                    l < boldCount,
                    columns[c].Align,
                    lines[l]));
            }
        }
        y += rowHeight;
    }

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
        if (block.Slots.Count == 0)
        {
            return;
        }

        var colWidth = contentWidth / block.Columns;
        var lineHeight = block.FontSizePt * LineHeightFactor;
        var rowEntries = new List<(List<(BoundSignatureSlot Slot, IReadOnlyList<MeasuredLine> Lines)> Cells, float RowHeight)>();

        for (var i = 0; i < block.Slots.Count; i += block.Columns)
        {
            var group = block.Slots.Skip(i).Take(block.Columns).ToList();
            var cells = new List<(BoundSignatureSlot, IReadOnlyList<MeasuredLine>)>(group.Count);
            var rowHeight = 0f;

            foreach (var slot in group)
            {
                var text = $"{slot.RoleTitle}\n签字：{slot.NameText}\n日期：{slot.DateText}";
                var innerWidth = colWidth - CellPadXPt * 2;
                var lines = _shaper.MeasureAndWrap(
                    text,
                    fontFamily,
                    block.FontSizePt,
                    false,
                    innerWidth,
                    new TextMeasureContext(block.BlockId, slot.SlotId, null, null),
                    diagnostics);
                if (HasHorizontalOverflow(lines, innerWidth))
                {
                    diagnostics.Add(CreateOverflow(
                        block.BlockId,
                        currentPage.PageNumber,
                        $"签字复核区 '{block.Label}' 签字格 '{slot.SlotId}' 有效宽度不足以容纳单字内容。",
                        columnId: slot.SlotId));
                    return;
                }
                var measuredHeight = lines.Count * lineHeight + CellPadYPt * 2;
                var minHeightPt = slot.MinHeightMm * PointsPerMm;
                var slotHeight = Math.Max(minHeightPt, measuredHeight);
                rowHeight = Math.Max(rowHeight, slotHeight);
                cells.Add((slot, lines));
            }

            rowEntries.Add((cells, rowHeight));
        }

        var totalHeight = rowEntries.Sum(r => r.RowHeight);
        var fullPageContentHeight = contentBottom - contentTop;

        if (block.KeepTogether == KeepTogetherMode.Required)
        {
            if (totalHeight > fullPageContentHeight + 0.01f)
            {
                diagnostics.Add(CreateOverflow(
                    block.BlockId,
                    currentPage.PageNumber,
                    $"签字复核区 '{block.Label}' 总高度（{totalHeight / PointsPerMm:F1} mm）超过单页有效内容区（{fullPageContentHeight / PointsPerMm:F1} mm），已阻断出件。"));
                return;
            }

            if (!isPageEmpty() && cursorY + totalHeight > contentBottom + 0.01f)
            {
                currentPage = startNewPage(out contentTop);
                cursorY = contentTop;
                if (HasPaginationError(diagnostics))
                {
                    return;
                }

                fullPageContentHeight = contentBottom - contentTop;
                if (cursorY + totalHeight > contentBottom + 0.01f)
                {
                    diagnostics.Add(CreateOverflow(
                        block.BlockId,
                        currentPage.PageNumber,
                        $"签字复核区 '{block.Label}' 总高度（{totalHeight / PointsPerMm:F1} mm）超过续页有效内容区（{fullPageContentHeight / PointsPerMm:F1} mm），已阻断出件。"));
                    return;
                }
            }
        }

        foreach (var (cells, rowHeight) in rowEntries)
        {
            if (rowHeight > fullPageContentHeight + 0.01f)
            {
                diagnostics.Add(CreateOverflow(
                    block.BlockId,
                    currentPage.PageNumber,
                    $"签字复核区 '{block.Label}' 单行高度超出单页有效内容区，已阻断出件。"));
                return;
            }

            if (!isPageEmpty() && cursorY + rowHeight > contentBottom + 0.01f)
            {
                currentPage = startNewPage(out contentTop);
                cursorY = contentTop;
                if (HasPaginationError(diagnostics))
                {
                    return;
                }

                fullPageContentHeight = contentBottom - contentTop;
                if (cursorY + rowHeight > contentBottom + 0.01f)
                {
                    diagnostics.Add(CreateOverflow(
                        block.BlockId,
                        currentPage.PageNumber,
                        $"签字复核区 '{block.Label}' 单行高度超出续页有效内容区，已阻断出件。"));
                    return;
                }
            }

            for (var c = 0; c < cells.Count; c++)
            {
                var cellX = contentLeft + c * colWidth;
                currentPage.Rects.Add(new LayoutRect(cellX, cursorY, colWidth, rowHeight, StrokeHex: "#9CA3AF"));
                var lines = cells[c].Lines;
                for (var l = 0; l < lines.Count; l++)
                {
                    currentPage.TextLines.Add(new LayoutTextLine(
                        cellX + CellPadXPt,
                        cursorY + CellPadYPt + l * lineHeight + block.FontSizePt,
                        colWidth - CellPadXPt * 2,
                        block.FontSizePt,
                        l == 0,
                        TextAlign.Left,
                        lines[l]));
                }
            }

            cursorY += rowHeight;
        }
    }

    private void ApplyHeadersAndFooters(
        ReportTemplate template,
        List<LayoutPage> pages,
        RegisteredFontFamily fontFamily,
        float contentLeft,
        float contentWidth,
        float marginTopPt,
        float pageHeightPt,
        float marginBottomPt,
        List<RenderDiagnostic> diagnostics)
    {
        var totalPages = pages.Count;
        foreach (var page in pages)
        {
            if (template.Header is not null)
            {
                var headerLines = BuildBandLines(template.Header, "page-header", "页眉", page.PageNumber, totalPages, fontFamily, contentLeft, contentWidth, marginTopPt, diagnostics);
                if (diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error && d.Stage == RenderStage.Pagination))
                {
                    break;
                }

                page.TextLines.InsertRange(0, headerLines);
            }

            if (template.Footer is not null)
            {
                var footerHeightPt = Math.Max(0f, template.Footer.HeightMm) * PointsPerMm;
                var footerTop = pageHeightPt - marginBottomPt - footerHeightPt;
                var footerLines = BuildBandLines(template.Footer, "page-footer", "页脚", page.PageNumber, totalPages, fontFamily, contentLeft, contentWidth, footerTop, diagnostics);
                if (diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error && d.Stage == RenderStage.Pagination))
                {
                    break;
                }

                page.TextLines.AddRange(footerLines);
            }
        }
    }

    private List<LayoutTextLine> BuildBandLines(
        HeaderFooterBand band,
        string bandId,
        string bandLabel,
        int pageNumber,
        int totalPages,
        RegisteredFontFamily fontFamily,
        float contentLeft,
        float contentWidth,
        float topY,
        List<RenderDiagnostic> diagnostics)
    {
        var fontSize = band.FontSizePt;
        var bandHeightPt = Math.Max(0f, band.HeightMm) * PointsPerMm;
        var lineHeight = fontSize * LineHeightFactor;

        var segments = new List<(TextAlign Align, IReadOnlyList<MeasuredLine> Lines)>(3);

        void MeasureSegment(string? raw, TextAlign align)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return;
            }

            var resolved = raw
                .Replace("{page}", pageNumber.ToString(), StringComparison.Ordinal)
                .Replace("{totalPages}", totalPages.ToString(), StringComparison.Ordinal);

            var lines = _shaper.MeasureAndWrap(
                resolved,
                fontFamily,
                fontSize,
                false,
                contentWidth,
                new TextMeasureContext(bandId, null, null, null),
                diagnostics);

            if (lines.Count > 0)
            {
                segments.Add((align, lines));
            }
        }

        MeasureSegment(band.LeftText, TextAlign.Left);
        MeasureSegment(band.CenterText, TextAlign.Center);
        MeasureSegment(band.RightText, TextAlign.Right);

        if (segments.Count == 0)
        {
            return [];
        }

        var maxLines = segments.Max(s => s.Lines.Count);
        var requiredHeightPt = maxLines * lineHeight;
        if (requiredHeightPt > bandHeightPt + 0.01f || fontSize > bandHeightPt + 0.01f)
        {
            diagnostics.Add(CreateOverflow(
                bandId,
                pageNumber,
                $"{bandLabel}内容共 {maxLines} 行（需 {requiredHeightPt / PointsPerMm:F1} mm），超出配置高度 {band.HeightMm:F1} mm。"));
            return [];
        }

        var topOffset = Math.Min(2f, Math.Max(0f, (bandHeightPt - requiredHeightPt) / 2f));
        var result = new List<LayoutTextLine>(maxLines * segments.Count);

        for (var l = 0; l < maxLines; l++)
        {
            var rowIntervals = new List<(float StartX, float EndX)>(segments.Count);
            var baselineY = topY + topOffset + l * lineHeight + fontSize;

            foreach (var (align, lines) in segments)
            {
                if (l >= lines.Count)
                {
                    continue;
                }

                var line = lines[l];
                if (line.WidthPt > 0.01f)
                {
                    // 先校验单段绘制区间是否完整落在有效内容区 [contentLeft, contentLeft + contentWidth] 内，再检验多段间距
                    var startX = align switch
                    {
                        TextAlign.Center => contentLeft + (contentWidth - line.WidthPt) / 2f,
                        TextAlign.Right => contentLeft + contentWidth - line.WidthPt,
                        _ => contentLeft
                    };
                    var endX = startX + line.WidthPt;
                    if (contentWidth <= 0.01f ||
                        line.WidthPt > contentWidth + 0.05f ||
                        startX < contentLeft - 0.05f ||
                        endX > contentLeft + contentWidth + 0.05f)
                    {
                        diagnostics.Add(CreateOverflow(
                            bandId,
                            pageNumber,
                            $"{bandLabel}第 {l + 1} 行文本宽度（{line.WidthPt / PointsPerMm:F1} mm）超出页面有效内容宽度（{contentWidth / PointsPerMm:F1} mm）。"));
                        return [];
                    }

                    rowIntervals.Add((startX, endX));
                }

                result.Add(new LayoutTextLine(contentLeft, baselineY, contentWidth, fontSize, false, align, line, "#4B5563"));
            }

            if (rowIntervals.Count > 1)
            {
                rowIntervals.Sort((a, b) => a.StartX.CompareTo(b.StartX));
                for (var k = 0; k < rowIntervals.Count - 1; k++)
                {
                    if (rowIntervals[k].EndX + 2f > rowIntervals[k + 1].StartX)
                    {
                        diagnostics.Add(CreateOverflow(
                            bandId,
                            pageNumber,
                            $"{bandLabel}第 {l + 1} 行的左/中/右文本在当前页宽下发生横向重叠，请缩短文本或分行配置。"));
                        return [];
                    }
                }
            }
        }

        return result;
    }

    private void LayoutImage(
        BoundImageBlock block,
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
        if (!block.HasImage || block.ImageBytes is null)
        {
            return;
        }

        var boxWidthPt = block.WidthMm * PointsPerMm;
        var boxHeightPt = block.HeightMm * PointsPerMm;
        if (boxWidthPt > contentWidth + 0.05f)
        {
            diagnostics.Add(CreateOverflow(
                block.BlockId,
                currentPage.PageNumber,
                $"图片区块 '{block.Label}' 设定宽度（{block.WidthMm:F1} mm）超出页面有效内容宽度（{contentWidth / PointsPerMm:F1} mm）。"));
            return;
        }

        IReadOnlyList<MeasuredLine> captionLines = [];
        var captionLineHeight = block.CaptionFontSizePt * LineHeightFactor;
        var captionHeight = 0f;
        if (!string.IsNullOrWhiteSpace(block.CaptionText))
        {
            captionLines = _shaper.MeasureAndWrap(
                block.CaptionText,
                fontFamily,
                block.CaptionFontSizePt,
                false,
                contentWidth,
                new TextMeasureContext(block.BlockId, null, null, null),
                diagnostics);
            if (HasHorizontalOverflow(captionLines, contentWidth))
            {
                diagnostics.Add(CreateOverflow(block.BlockId, currentPage.PageNumber, $"图片区块 '{block.Label}' 图注存在单字宽度超出页面有效宽度的内容。"));
                return;
            }

            captionHeight = 2f + captionLines.Count * captionLineHeight;
        }

        var totalHeight = boxHeightPt + captionHeight;
        if (!isPageEmpty() && cursorY + totalHeight > contentBottom + 0.01f)
        {
            currentPage = startNewPage(out contentTop);
            cursorY = contentTop;
            if (HasPaginationError(diagnostics))
            {
                return;
            }
        }

        if (cursorY + totalHeight > contentBottom + 0.01f)
        {
            diagnostics.Add(CreateOverflow(
                block.BlockId,
                currentPage.PageNumber,
                $"图片区块 '{block.Label}' 高度超出单页有效内容区。"));
            return;
        }

        var imgX = block.Align switch
        {
            TextAlign.Center => contentLeft + (contentWidth - boxWidthPt) / 2f,
            TextAlign.Right => contentLeft + contentWidth - boxWidthPt,
            _ => contentLeft
        };

        currentPage.Rects.Add(new LayoutRect(imgX, cursorY, boxWidthPt, boxHeightPt, StrokeHex: "#D1D5DB", StrokeWidthPt: 0.5f));
        currentPage.Images.Add(new LayoutImage(imgX, cursorY, boxWidthPt, boxHeightPt, block.IntrinsicWidth, block.IntrinsicHeight, block.ImageBytes));
        cursorY += boxHeightPt;

        if (captionLines.Count > 0)
        {
            cursorY += 2f;
            foreach (var line in captionLines)
            {
                currentPage.TextLines.Add(new LayoutTextLine(
                    contentLeft,
                    cursorY + block.CaptionFontSizePt,
                    contentWidth,
                    block.CaptionFontSizePt,
                    false,
                    block.Align,
                    line,
                    "#4B5563"));
                cursorY += captionLineHeight;
            }
        }
    }

    private void LayoutCheckGroup(
        BoundCheckGroupBlock block,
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
        if (block.Options.Count == 0)
        {
            return;
        }

        var lineHeight = block.FontSizePt * LineHeightFactor;
        var checkboxSize = Math.Clamp(block.FontSizePt * 0.85f, 6f, 11f);
        const float checkboxGap = 4f;
        var colWidth = contentWidth / block.Columns;
        var textInnerWidth = colWidth - CellPadXPt * 2 - checkboxSize - checkboxGap;

        IReadOnlyList<MeasuredLine> labelLines = [];
        var labelHeight = 0f;
        if (!string.IsNullOrWhiteSpace(block.Label))
        {
            labelLines = _shaper.MeasureAndWrap(
                $"{block.Label}：",
                fontFamily,
                block.FontSizePt,
                true,
                contentWidth,
                new TextMeasureContext(block.BlockId, null, block.FieldKey, null),
                diagnostics);
            if (HasHorizontalOverflow(labelLines, contentWidth))
            {
                diagnostics.Add(CreateOverflow(block.BlockId, currentPage.PageNumber, $"勾选组 '{block.Label}' 标题单字宽度超出页面有效宽度。", fieldKey: block.FieldKey));
                return;
            }

            labelHeight = labelLines.Count * lineHeight + 2f;
        }

        var rows = new List<(List<(BoundCheckOption Option, IReadOnlyList<MeasuredLine> Lines)> Cells, float RowHeight)>();
        for (var i = 0; i < block.Options.Count; i += block.Columns)
        {
            var group = block.Options.Skip(i).Take(block.Columns).ToList();
            var cells = new List<(BoundCheckOption, IReadOnlyList<MeasuredLine>)>(group.Count);
            var maxLines = 1;

            foreach (var option in group)
            {
                var lines = _shaper.MeasureAndWrap(
                    option.Label,
                    fontFamily,
                    block.FontSizePt,
                    false,
                    textInnerWidth,
                    new TextMeasureContext(block.BlockId, option.OptionKey, block.FieldKey, null),
                    diagnostics);
                if (HasHorizontalOverflow(lines, textInnerWidth))
                {
                    diagnostics.Add(CreateOverflow(
                        block.BlockId,
                        currentPage.PageNumber,
                        $"勾选组 '{block.Label}' 选项 '{option.OptionKey}' 有效宽度不足以容纳单字内容。",
                        columnId: option.OptionKey,
                        fieldKey: block.FieldKey));
                    return;
                }

                cells.Add((option, lines));
                maxLines = Math.Max(maxLines, lines.Count);
            }

            var rowHeight = Math.Max(checkboxSize + CellPadYPt * 2, maxLines * lineHeight + CellPadYPt * 2);
            rows.Add((cells, rowHeight));
        }

        var firstUnitHeight = labelHeight + rows[0].RowHeight;
        if (!isPageEmpty() && cursorY + firstUnitHeight > contentBottom + 0.01f)
        {
            currentPage = startNewPage(out contentTop);
            cursorY = contentTop;
            if (HasPaginationError(diagnostics))
            {
                return;
            }
        }

        if (cursorY + firstUnitHeight > contentBottom + 0.01f)
        {
            diagnostics.Add(CreateOverflow(block.BlockId, currentPage.PageNumber, $"勾选组 '{block.Label}' 高度超出单页有效内容区。", fieldKey: block.FieldKey));
            return;
        }

        if (labelLines.Count > 0)
        {
            foreach (var line in labelLines)
            {
                currentPage.TextLines.Add(new LayoutTextLine(
                    contentLeft,
                    cursorY + block.FontSizePt,
                    contentWidth,
                    block.FontSizePt,
                    true,
                    TextAlign.Left,
                    line));
                cursorY += lineHeight;
            }
            cursorY += 2f;
        }

        foreach (var (cells, rowHeight) in rows)
        {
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
                diagnostics.Add(CreateOverflow(block.BlockId, currentPage.PageNumber, $"勾选组 '{block.Label}' 单行高度超出单页有效内容区。", fieldKey: block.FieldKey));
                return;
            }

            for (var c = 0; c < cells.Count; c++)
            {
                var (option, lines) = cells[c];
                var cellX = contentLeft + c * colWidth;
                var boxX = cellX + CellPadXPt;
                var boxY = cursorY + CellPadYPt + Math.Max(0f, (block.FontSizePt - checkboxSize) * 0.5f + 1f);

                currentPage.Rects.Add(new LayoutRect(boxX, boxY, checkboxSize, checkboxSize, StrokeHex: "#374151", StrokeWidthPt: 0.8f));
                if (option.Checked)
                {
                    var inset = Math.Min(1.8f, checkboxSize * 0.25f);
                    currentPage.Rects.Add(new LayoutRect(
                        boxX + inset,
                        boxY + inset,
                        checkboxSize - inset * 2,
                        checkboxSize - inset * 2,
                        FillHex: "#111827"));
                }

                var textX = boxX + checkboxSize + checkboxGap;
                for (var l = 0; l < lines.Count; l++)
                {
                    currentPage.TextLines.Add(new LayoutTextLine(
                        textX,
                        cursorY + CellPadYPt + l * lineHeight + block.FontSizePt,
                        textInnerWidth,
                        block.FontSizePt,
                        false,
                        TextAlign.Left,
                        lines[l]));
                }
            }

            cursorY += rowHeight;
        }
    }

    private void LayoutGroup(
        BoundGroupBlock block,
        RegisteredFontFamily fontFamily,
        float contentLeft,
        float contentWidth,
        ref float contentTop,
        float contentBottom,
        PageStarter startNewPage,
        List<LayoutPage> pages,
        ref LayoutPage currentPage,
        ref float cursorY,
        Func<bool> isPageEmpty,
        List<RenderDiagnostic> diagnostics)
    {
        var innerBoxWidth = contentWidth - CellPadXPt * 2;
        var headerFont = block.Definition.HeaderFontSizePt;
        var headerLineHeight = headerFont * LineHeightFactor;
        var footerFont = block.Definition.FooterFontSizePt;
        var footerLineHeight = footerFont * LineHeightFactor;

        if (block.Instances.Count == 0)
        {
            var emptyLines = _shaper.MeasureAndWrap(
                block.Definition.EmptyText,
                fontFamily,
                footerFont,
                false,
                innerBoxWidth,
                new TextMeasureContext(block.BlockId, null, block.Definition.DatasetKey, null),
                diagnostics);
            if (HasHorizontalOverflow(emptyLines, innerBoxWidth))
            {
                diagnostics.Add(CreateOverflow(block.BlockId, currentPage.PageNumber, $"分组 '{block.Label}' 空集合提示行单字宽度超出页面有效宽度。"));
                return;
            }

            var emptyHeight = emptyLines.Count * footerLineHeight + CellPadYPt * 2;
            if (!isPageEmpty() && cursorY + emptyHeight > contentBottom + 0.01f)
            {
                currentPage = startNewPage(out contentTop);
                cursorY = contentTop;
                if (HasPaginationError(diagnostics))
                {
                    return;
                }
            }

            if (cursorY + emptyHeight > contentBottom + 0.01f)
            {
                diagnostics.Add(CreateOverflow(block.BlockId, currentPage.PageNumber, $"分组 '{block.Label}' 空集合提示行高度超出单页有效内容区。"));
                return;
            }

            currentPage.Rects.Add(new LayoutRect(contentLeft, cursorY, contentWidth, emptyHeight, StrokeHex: "#D1D5DB"));
            for (var l = 0; l < emptyLines.Count; l++)
            {
                currentPage.TextLines.Add(new LayoutTextLine(
                    contentLeft + CellPadXPt,
                    cursorY + CellPadYPt + l * footerLineHeight + footerFont,
                    innerBoxWidth,
                    footerFont,
                    false,
                    TextAlign.Center,
                    emptyLines[l],
                    "#6B7280"));
            }

            cursorY += emptyHeight;
            return;
        }

        for (var idx = 0; idx < block.Instances.Count; idx++)
        {
            var instance = block.Instances[idx];
            IReadOnlyList<MeasuredLine>? headerLines = null;
            var headerBoxHeight = 0f;
            if (!string.IsNullOrWhiteSpace(instance.HeaderText))
            {
                headerLines = _shaper.MeasureAndWrap(
                    instance.HeaderText,
                    fontFamily,
                    headerFont,
                    true,
                    innerBoxWidth,
                    new TextMeasureContext(block.BlockId, null, block.Definition.DatasetKey, instance.RecordKey),
                    diagnostics);
                if (HasHorizontalOverflow(headerLines, innerBoxWidth))
                {
                    diagnostics.Add(CreateOverflow(block.BlockId, currentPage.PageNumber, $"分组 '{block.Label}' 记录 '{instance.RecordKey}' 分组头存在单字超宽内容。", instance.RecordKey));
                    return;
                }

                headerBoxHeight = headerLines.Count * headerLineHeight + CellPadYPt * 2;
            }

            IReadOnlyList<MeasuredLine>? footerLines = null;
            var footerBoxHeight = 0f;
            if (!string.IsNullOrWhiteSpace(instance.FooterText))
            {
                footerLines = _shaper.MeasureAndWrap(
                    instance.FooterText,
                    fontFamily,
                    footerFont,
                    false,
                    innerBoxWidth,
                    new TextMeasureContext(block.BlockId, null, block.Definition.DatasetKey, instance.RecordKey),
                    diagnostics);
                if (HasHorizontalOverflow(footerLines, innerBoxWidth))
                {
                    diagnostics.Add(CreateOverflow(block.BlockId, currentPage.PageNumber, $"分组 '{block.Label}' 记录 '{instance.RecordKey}' 分组尾存在单字超宽内容。", instance.RecordKey));
                    return;
                }

                footerBoxHeight = footerLines.Count * footerLineHeight + CellPadYPt * 2;
            }

            // 起始页仅按起始分组头可用高度测算子块首段；续页分组头（含 ContinuationSuffix）仅在真正发生跨页时惰性测量与校验
            var openingChildAvailable = Math.Max(20f, contentBottom - contentTop - headerBoxHeight - (headerBoxHeight > 0f ? BlockSpacingPt : 0f));
            var trailingFooterCompanion = footerBoxHeight > 0f ? BlockSpacingPt + footerBoxHeight : 0f;
            var firstChildStartHeight = MeasureFirstVisibleStartHeight(
                instance.Children,
                fontFamily,
                contentWidth,
                openingChildAvailable,
                trailingFooterCompanion);
            var effectiveFirstFollower = firstChildStartHeight > 0f ? firstChildStartHeight : footerBoxHeight;

            var startedAtPageTop = isPageEmpty();
            if (headerLines is not null)
            {
                var openHeight = block.Definition.KeepHeaderWithFirstChild && effectiveFirstFollower > 0f
                    ? headerBoxHeight + BlockSpacingPt + effectiveFirstFollower
                    : headerBoxHeight;

                if (!isPageEmpty() && cursorY + openHeight > contentBottom + 0.01f)
                {
                    currentPage = startNewPage(out contentTop);
                    cursorY = contentTop;
                    if (HasPaginationError(diagnostics))
                    {
                        return;
                    }
                    startedAtPageTop = true;
                }

                if (cursorY + openHeight > contentBottom + 0.01f)
                {
                    diagnostics.Add(CreateOverflow(
                        block.BlockId,
                        currentPage.PageNumber,
                        $"分组 '{block.Label}' 记录 '{instance.RecordKey}' 的分组头与首个子区块首段在单页内仍放不下。",
                        instance.RecordKey));
                    return;
                }

                DrawGroupHeaderBox(currentPage, ref cursorY, contentLeft, contentWidth, headerLines, headerFont, headerLineHeight, headerBoxHeight);
                if (effectiveFirstFollower > 0f)
                {
                    cursorY += BlockSpacingPt;
                }
            }

            // 惰性缓存续页分组头：单页可排完时完全不触发，仅在实际换页时才校验容量并绘制
            IReadOnlyList<MeasuredLine>? contHeaderLines = null;
            var contHeaderBoxHeight = 0f;
            var outerContentTopForChild = contentTop;

            LayoutPage ChildStartNewPage(out float newChildTop)
            {
                var next = startNewPage(out outerContentTopForChild);
                if (HasPaginationError(diagnostics))
                {
                    newChildTop = outerContentTopForChild;
                    return next;
                }

                if (!block.Definition.RepeatHeaderOnPages || string.IsNullOrWhiteSpace(instance.HeaderText))
                {
                    newChildTop = outerContentTopForChild;
                    return next;
                }

                if (contHeaderLines is null)
                {
                    var suffix = block.Definition.ContinuationSuffix ?? string.Empty;
                    var contText = string.IsNullOrEmpty(suffix) ? instance.HeaderText : $"{instance.HeaderText}{suffix}";
                    contHeaderLines = _shaper.MeasureAndWrap(
                        contText,
                        fontFamily,
                        headerFont,
                        true,
                        innerBoxWidth,
                        new TextMeasureContext(block.BlockId, null, block.Definition.DatasetKey, instance.RecordKey),
                        diagnostics);
                    if (HasHorizontalOverflow(contHeaderLines, innerBoxWidth))
                    {
                        diagnostics.Add(CreateOverflow(
                            block.BlockId,
                            next.PageNumber,
                            $"分组 '{block.Label}' 记录 '{instance.RecordKey}' 续页分组头存在单字超宽内容。",
                            instance.RecordKey));
                        newChildTop = outerContentTopForChild;
                        return next;
                    }

                    contHeaderBoxHeight = contHeaderLines.Count * headerLineHeight + CellPadYPt * 2;
                    if (contentBottom - (outerContentTopForChild + contHeaderBoxHeight + BlockSpacingPt) <= 20f)
                    {
                        diagnostics.Add(CreateOverflow(
                            block.BlockId,
                            next.PageNumber,
                            $"分组 '{block.Label}' 续页分组头高度过大，剩余内容区不足以排版子区块。",
                            instance.RecordKey));
                        newChildTop = outerContentTopForChild;
                        return next;
                    }
                }

                var y = outerContentTopForChild;
                DrawGroupHeaderBox(next, ref y, contentLeft, contentWidth, contHeaderLines, headerFont, headerLineHeight, contHeaderBoxHeight);
                newChildTop = outerContentTopForChild + contHeaderBoxHeight + BlockSpacingPt;
                return next;
            }

            var localCursor = cursorY;
            var localPage = currentPage;
            var localChildTop = startedAtPageTop && block.Definition.RepeatHeaderOnPages && headerLines is not null
                ? localCursor
                : contentTop;
            bool ChildIsPageEmpty() => localCursor <= localChildTop + 0.01f;

            LayoutBlockList(
                instance.Children,
                fontFamily,
                contentLeft,
                contentWidth,
                ref localChildTop,
                contentBottom,
                ChildStartNewPage,
                pages,
                ref localPage,
                ref localCursor,
                ChildIsPageEmpty,
                trailingFooterCompanion,
                diagnostics);

            currentPage = localPage;
            cursorY = localCursor;
            contentTop = outerContentTopForChild;

            if (HasPaginationError(diagnostics))
            {
                return;
            }

            if (footerLines is not null)
            {
                if (!ChildIsPageEmpty() && cursorY + footerBoxHeight > contentBottom + 0.01f)
                {
                    currentPage = ChildStartNewPage(out localChildTop);
                    cursorY = localChildTop;
                    contentTop = outerContentTopForChild;
                    if (HasPaginationError(diagnostics))
                    {
                        return;
                    }
                }

                if (cursorY + footerBoxHeight > contentBottom + 0.01f)
                {
                    diagnostics.Add(CreateOverflow(
                        block.BlockId,
                        currentPage.PageNumber,
                        $"分组 '{block.Label}' 记录 '{instance.RecordKey}' 分组尾高度超出单页有效内容区。",
                        instance.RecordKey));
                    return;
                }

                currentPage.Rects.Add(new LayoutRect(contentLeft, cursorY, contentWidth, footerBoxHeight, FillHex: "#F9FAFB", StrokeHex: "#D1D5DB"));
                for (var l = 0; l < footerLines.Count; l++)
                {
                    currentPage.TextLines.Add(new LayoutTextLine(
                        contentLeft + CellPadXPt,
                        cursorY + CellPadYPt + l * footerLineHeight + footerFont,
                        innerBoxWidth,
                        footerFont,
                        false,
                        TextAlign.Left,
                        footerLines[l],
                        "#374151"));
                }

                cursorY += footerBoxHeight;
            }

            if (idx < block.Instances.Count - 1 && !isPageEmpty())
            {
                cursorY += BlockSpacingPt;
            }
        }
    }

    private static void DrawGroupHeaderBox(
        LayoutPage page,
        ref float y,
        float contentLeft,
        float contentWidth,
        IReadOnlyList<MeasuredLine> lines,
        float fontSizePt,
        float lineHeight,
        float boxHeight)
    {
        page.Rects.Add(new LayoutRect(contentLeft, y, contentWidth, boxHeight, FillHex: "#EFF6FF", StrokeHex: "#93C5FD"));
        for (var l = 0; l < lines.Count; l++)
        {
            page.TextLines.Add(new LayoutTextLine(
                contentLeft + CellPadXPt,
                y + CellPadYPt + l * lineHeight + fontSizePt,
                contentWidth - CellPadXPt * 2,
                fontSizePt,
                true,
                TextAlign.Left,
                lines[l],
                "#1E3A8A"));
        }

        y += boxHeight;
    }

    private static bool IsEmptyBlock(BoundBlock block) => block switch
    {
        BoundFieldGridBlock grid => grid.Entries.Count == 0,
        BoundTableBlock table => table.Definition.Columns.Count == 0,
        BoundSignatureGridBlock signature => signature.Slots.Count == 0,
        BoundImageBlock image => !image.HasImage,
        BoundCheckGroupBlock checkGroup => checkGroup.Options.Count == 0,
        _ => false
    };

    /// <summary>
    /// 自后向前预计算各区块与其后“首个非空可见区块”之间的保留高度（含 KeepWithNext 链式传递），使用丢弃型诊断列表，避免重复写入正式诊断。
    /// </summary>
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
            var lines = _shaper.MeasureAndWrap(image.CaptionText, fontFamily, image.CaptionFontSizePt, false, contentWidth,
                new TextMeasureContext(image.BlockId, null, null, null), scratch);
            total += 2f + lines.Count * image.CaptionFontSizePt * LineHeightFactor;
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
            var labelLines = _shaper.MeasureAndWrap($"{checkGroup.Label}：", fontFamily, checkGroup.FontSizePt, true, contentWidth,
                new TextMeasureContext(checkGroup.BlockId, null, checkGroup.FieldKey, null), scratch);
            labelHeight = labelLines.Count * lineHeight + 2f;
        }

        var colWidth = contentWidth / checkGroup.Columns;
        var textInnerWidth = colWidth - CellPadXPt * 2 - checkboxSize - 4f;
        var maxLines = 1;
        foreach (var opt in checkGroup.Options.Take(checkGroup.Columns))
        {
            var lines = _shaper.MeasureAndWrap(opt.Label, fontFamily, checkGroup.FontSizePt, false, textInnerWidth,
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
            var emptyLines = _shaper.MeasureAndWrap(group.Definition.EmptyText, fontFamily, group.Definition.FooterFontSizePt, false, innerBoxWidth,
                new TextMeasureContext(group.BlockId, null, group.Definition.DatasetKey, null), scratch);
            return emptyLines.Count * group.Definition.FooterFontSizePt * LineHeightFactor + CellPadYPt * 2;
        }

        var first = group.Instances[0];
        var headerHeight = 0f;
        if (!string.IsNullOrWhiteSpace(first.HeaderText))
        {
            var headerLines = _shaper.MeasureAndWrap(first.HeaderText, fontFamily, group.Definition.HeaderFontSizePt, true, innerBoxWidth,
                new TextMeasureContext(group.BlockId, null, group.Definition.DatasetKey, first.RecordKey), scratch);
            headerHeight = headerLines.Count * group.Definition.HeaderFontSizePt * LineHeightFactor + CellPadYPt * 2;
        }

        var footerHeight = 0f;
        if (!string.IsNullOrWhiteSpace(first.FooterText))
        {
            var footerLines = _shaper.MeasureAndWrap(first.FooterText, fontFamily, group.Definition.FooterFontSizePt, false, innerBoxWidth,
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
        var lines = _shaper.MeasureAndWrap(title.Text, fontFamily, title.FontSizePt, title.Bold, contentWidth,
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
        var lines = _shaper.MeasureAndWrap(paragraph.Text, fontFamily, paragraph.FontSizePt, false, contentWidth,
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
            var lines = _shaper.MeasureAndWrap($"{entry.Label}：{entry.Value}", fontFamily, grid.FontSizePt, false,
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
        if (signature.Slots.Count == 0)
        {
            return 0f;
        }

        var colWidth = contentWidth / signature.Columns;
        var lineHeight = signature.FontSizePt * LineHeightFactor;
        var rowHeights = new List<float>();
        for (var i = 0; i < signature.Slots.Count; i += signature.Columns)
        {
            var rowHeight = 0f;
            foreach (var slot in signature.Slots.Skip(i).Take(signature.Columns))
            {
                var lines = _shaper.MeasureAndWrap($"{slot.RoleTitle}\n签字：{slot.NameText}\n日期：{slot.DateText}", fontFamily,
                    signature.FontSizePt, false, colWidth - CellPadXPt * 2,
                    new TextMeasureContext(signature.BlockId, slot.SlotId, null, null), scratch);
                rowHeight = Math.Max(rowHeight, Math.Max(slot.MinHeightMm * PointsPerMm, lines.Count * lineHeight + CellPadYPt * 2));
            }

            rowHeights.Add(rowHeight);
        }

        return signature.KeepTogether == KeepTogetherMode.Required ? rowHeights.Sum() : rowHeights[0];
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
            var lines = _shaper.MeasureAndWrap(columns[c].HeaderText, fontFamily, table.Definition.HeaderFontSizePt, true,
                colWidths[c] - CellPadXPt * 2, new TextMeasureContext(table.BlockId, columns[c].ColumnId, columns[c].FieldKey, null), scratch);
            headerLines = Math.Max(headerLines, lines.Count);
        }

        var headerHeight = headerLines * table.Definition.HeaderFontSizePt * LineHeightFactor + CellPadYPt * 2;
        var bodyFont = table.Definition.FontSizePt;
        var bodyLineHeight = bodyFont * LineHeightFactor;

        if (table.Rows.Count == 0)
        {
            var empty = _shaper.MeasureAndWrap(table.Definition.EmptyText, fontFamily, bodyFont, false,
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
            var lines = _shaper.MeasureAndWrap(first.Cells[c].Text, fontFamily, bodyFont, false,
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

    private static bool HasHorizontalOverflow(IReadOnlyList<MeasuredLine> lines, float maxWidthPt)
    {
        foreach (var line in lines)
        {
            if (line.WidthPt > 0.01f && (maxWidthPt <= 0.01f || line.WidthPt > maxWidthPt + 0.05f))
            {
                return true;
            }
        }

        return false;
    }

    private static RenderDiagnostic CreateOverflow(
        string blockId,
        int pageNumber,
        string message,
        string? recordKey = null,
        string? columnId = null,
        string? fieldKey = null)
    {
        return new RenderDiagnostic
        {
            Severity = DiagnosticSeverity.Error,
            Code = DiagnosticCode.BLOCK_OVERFLOW_PAGE,
            Stage = RenderStage.Pagination,
            BlockId = blockId,
            ColumnId = columnId,
            FieldKey = fieldKey,
            RecordKey = recordKey,
            PageNumber = pageNumber,
            Message = message
        };
    }
}
