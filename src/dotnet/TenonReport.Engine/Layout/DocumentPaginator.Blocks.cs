using System.Globalization;
using System.Text;
using TenonReport.Contracts;
using TenonReport.Engine.Binding;
using TenonReport.Engine.Fonts;
using TenonReport.Engine.Text;

namespace TenonReport.Engine.Layout;

internal sealed partial class DocumentPaginator
{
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
            currentPage.TextLines.Add(new LayoutTextLine(
                contentLeft,
                cursorY + block.FontSizePt,
                contentWidth,
                block.FontSizePt,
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
                        TextAlign.Left,
                        cellLines[l]));
                }
            }

            cursorY += rowHeight;
        }
    }


    private void ApplyHeadersAndFooters(
        BoundDocument boundDocument,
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
            if (boundDocument.Header is not null)
            {
                var headerLines = BuildBandLines(boundDocument.Header, page.PageNumber, totalPages, fontFamily, contentLeft, contentWidth, marginTopPt, diagnostics);
                if (diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
                {
                    break;
                }

                page.TextLines.InsertRange(0, headerLines);
            }

            if (boundDocument.Footer is not null)
            {
                var footerHeightPt = Math.Max(0f, boundDocument.Footer.HeightMm) * PointsPerMm;
                var footerTop = pageHeightPt - marginBottomPt - footerHeightPt;
                var footerLines = BuildBandLines(boundDocument.Footer, page.PageNumber, totalPages, fontFamily, contentLeft, contentWidth, footerTop, diagnostics);
                if (diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
                {
                    break;
                }

                page.TextLines.AddRange(footerLines);
            }
        }
    }

    private List<LayoutTextLine> BuildBandLines(
        BoundHeaderFooterBand band,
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

        var segments = new List<(BoundBandSegment Seg, IReadOnlyList<MeasuredLine> Lines)>(band.Segments.Count);

        foreach (var seg in band.Segments)
        {
            var resolved = MaterializeBandTokens(seg.Tokens, pageNumber, totalPages);
            if (string.IsNullOrWhiteSpace(resolved))
            {
                continue;
            }

            var diagCountBefore = diagnostics.Count;
            var lines = _shaper.MeasureAndWrap(
                resolved,
                fontFamily,
                fontSize,
                contentWidth,
                new TextMeasureContext(band.BandId, seg.ColumnId, null, null),
                diagnostics);

            var hasError = false;
            for (var dIdx = diagCountBefore; dIdx < diagnostics.Count; dIdx++)
            {
                var diag = diagnostics[dIdx];
                diagnostics[dIdx] = diag with
                {
                    PageNumber = diag.PageNumber ?? pageNumber,
                    Message = $"{seg.RegionLabel}（第 {pageNumber} 页）：{diag.Message}"
                };
                if (diag.Severity == DiagnosticSeverity.Error)
                {
                    hasError = true;
                }
            }

            if (hasError)
            {
                return [];
            }

            if (lines.Count > 0)
            {
                segments.Add((seg, lines));
            }
        }

        if (segments.Count == 0)
        {
            return [];
        }

        var tallest = segments.OrderByDescending(s => s.Lines.Count).First();
        var maxLines = tallest.Lines.Count;
        var requiredHeightPt = maxLines * lineHeight;
        if (requiredHeightPt > bandHeightPt + 0.01f || fontSize > bandHeightPt + 0.01f)
        {
            diagnostics.Add(CreateOverflow(
                band.BandId,
                pageNumber,
                $"{tallest.Seg.RegionLabel}内容共 {maxLines} 行（需 {requiredHeightPt / PointsPerMm:F1} mm，第 {pageNumber} 页），超出{band.BandLabel}配置高度 {band.HeightMm:F1} mm。",
                columnId: tallest.Seg.ColumnId));
            return [];
        }

        var topOffset = Math.Min(2f, Math.Max(0f, (bandHeightPt - requiredHeightPt) / 2f));
        var result = new List<LayoutTextLine>(maxLines * segments.Count);

        for (var l = 0; l < maxLines; l++)
        {
            var rowIntervals = new List<(float StartX, float EndX, string ColumnId, string RegionLabel)>(segments.Count);
            var baselineY = topY + topOffset + l * lineHeight + fontSize;

            foreach (var (seg, lines) in segments)
            {
                if (l >= lines.Count)
                {
                    continue;
                }

                var line = lines[l];
                if (line.WidthPt > 0.01f)
                {
                    // 先校验单段绘制区间是否完整落在有效内容区 [contentLeft, contentLeft + contentWidth] 内，再检验多段间距
                    var startX = seg.Align switch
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
                            band.BandId,
                            pageNumber,
                            $"{seg.RegionLabel}第 {l + 1} 行文本宽度（{line.WidthPt / PointsPerMm:F1} mm，第 {pageNumber} 页）超出页面有效内容宽度（{contentWidth / PointsPerMm:F1} mm）。",
                            columnId: seg.ColumnId));
                        return [];
                    }

                    rowIntervals.Add((startX, endX, seg.ColumnId, seg.RegionLabel));
                }

                result.Add(new LayoutTextLine(contentLeft, baselineY, contentWidth, fontSize, seg.Align, line, "#4B5563"));
            }

            if (rowIntervals.Count > 1)
            {
                rowIntervals.Sort((a, b) => a.StartX.CompareTo(b.StartX));
                for (var k = 0; k < rowIntervals.Count - 1; k++)
                {
                    if (rowIntervals[k].EndX + 2f > rowIntervals[k + 1].StartX)
                    {
                        diagnostics.Add(CreateOverflow(
                            band.BandId,
                            pageNumber,
                            $"{band.BandLabel}第 {l + 1} 行的{rowIntervals[k].RegionLabel}与{rowIntervals[k + 1].RegionLabel}在当前页宽下发生横向重叠（第 {pageNumber} 页），请缩短文本、换行或增加高度。",
                            columnId: rowIntervals[k + 1].ColumnId));
                        return [];
                    }
                }
            }
        }

        return result;
    }

    private static string MaterializeBandTokens(IReadOnlyList<BandTemplateToken> tokens, int pageNumber, int totalPages)
    {
        if (tokens.Count == 0)
        {
            return string.Empty;
        }

        var pageText = pageNumber.ToString(CultureInfo.InvariantCulture);
        var totalText = totalPages.ToString(CultureInfo.InvariantCulture);
        var sb = new StringBuilder();

        foreach (var token in tokens)
        {
            switch (token.Kind)
            {
                case BandTokenKind.Literal:
                    sb.Append(token.Value);
                    break;
                case BandTokenKind.PageNumber:
                    sb.Append(pageText);
                    break;
                case BandTokenKind.TotalPages:
                    sb.Append(totalText);
                    break;
            }
        }

        return sb.ToString();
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
        if (!TryAdvancePageIfNeeded(totalHeight, ref contentTop, contentBottom, startNewPage, ref currentPage, ref cursorY, isPageEmpty, diagnostics))
        {
            return;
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
            DrawCaptionLines(currentPage, captionLines, contentLeft, ref cursorY, contentWidth, block.CaptionFontSizePt, captionLineHeight, block.Align);
        }
    }

    private void LayoutBarcode(
        BoundBarcodeBlock block,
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
        if (!block.HasValue)
        {
            return;
        }

        const float minCode128ModuleWidthMm = 0.12f;
        const float minCode128HeightMm = 4.0f;
        const float minQrModuleSizeMm = 0.20f;

        var boxWidthPt = block.WidthMm * PointsPerMm;
        var boxHeightPt = block.HeightMm * PointsPerMm;
        if (boxWidthPt > contentWidth + 0.05f)
        {
            diagnostics.Add(CreateOverflow(
                block.BlockId,
                currentPage.PageNumber,
                $"条码区块 '{block.Label}' 设定宽度（{block.WidthMm:F1} mm）超出页面有效内容宽度（{contentWidth / PointsPerMm:F1} mm）。"));
            return;
        }

        var total1DModules = 0;
        var total2DModules = 0;
        if (block.Symbology == BarcodeSymbology.Code128)
        {
            if (block.Bars1D is null || block.Bars1D.Length == 0)
            {
                return;
            }

            total1DModules = block.Bars1D.Length + block.QuietZoneModules * 2;
            var moduleWidthMm = block.WidthMm / total1DModules;
            if (moduleWidthMm < minCode128ModuleWidthMm || block.HeightMm < minCode128HeightMm)
            {
                diagnostics.Add(CreateOverflow(
                    block.BlockId,
                    currentPage.PageNumber,
                    $"条码区块 '{block.Label}' 在设定尺寸（{block.WidthMm:F1} × {block.HeightMm:F1} mm）下单条模块宽度为 {moduleWidthMm:F3} mm（物理可读要求不低于 {minCode128ModuleWidthMm:F2} mm 且条高不低于 {minCode128HeightMm:F1} mm），请增大条码尺寸或缩短编码内容。"));
                return;
            }
        }
        else
        {
            if (block.Matrix2D is null || block.Matrix2D.GetLength(0) == 0)
            {
                return;
            }

            total2DModules = block.Matrix2D.GetLength(0) + block.QuietZoneModules * 2;
            var sideMm = Math.Min(block.WidthMm, block.HeightMm);
            var moduleSizeMm = sideMm / total2DModules;
            if (moduleSizeMm < minQrModuleSizeMm)
            {
                diagnostics.Add(CreateOverflow(
                    block.BlockId,
                    currentPage.PageNumber,
                    $"二维码区块 '{block.Label}' 在设定尺寸（{block.WidthMm:F1} × {block.HeightMm:F1} mm）下单模块边长为 {moduleSizeMm:F3} mm（物理可读要求不低于 {minQrModuleSizeMm:F2} mm），请增大二维码宽高或精简编码内容。"));
                return;
            }
        }

        IReadOnlyList<MeasuredLine> valueLines = [];
        var valueLineHeight = block.ValueFontSizePt * LineHeightFactor;
        var valueTextHeight = 0f;
        if (block.ShowValueText && !string.IsNullOrEmpty(block.PayloadText))
        {
            valueLines = _shaper.MeasureAndWrap(
                block.PayloadText,
                fontFamily,
                block.ValueFontSizePt,
                boxWidthPt,
                new TextMeasureContext(block.BlockId, "value", null, null),
                diagnostics);
            if (HasHorizontalOverflow(valueLines, boxWidthPt))
            {
                diagnostics.Add(CreateOverflow(block.BlockId, currentPage.PageNumber, $"条码区块 '{block.Label}' 的编码文本单字宽度超出条码区域宽度。"));
                return;
            }

            valueTextHeight = 2f + valueLines.Count * valueLineHeight;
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
                contentWidth,
                new TextMeasureContext(block.BlockId, "caption", null, null),
                diagnostics);
            if (HasHorizontalOverflow(captionLines, contentWidth))
            {
                diagnostics.Add(CreateOverflow(block.BlockId, currentPage.PageNumber, $"条码区块 '{block.Label}' 图注存在单字宽度超出页面有效宽度的内容。"));
                return;
            }

            captionHeight = 2f + captionLines.Count * captionLineHeight;
        }

        var totalHeight = boxHeightPt + valueTextHeight + captionHeight;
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
                $"条码区块 '{block.Label}' 高度超出单页有效内容区。"));
            return;
        }

        var boxX = block.Align switch
        {
            TextAlign.Center => contentLeft + (contentWidth - boxWidthPt) / 2f,
            TextAlign.Right => contentLeft + contentWidth - boxWidthPt,
            _ => contentLeft
        };

        if (block.Symbology == BarcodeSymbology.Code128 && block.Bars1D is not null)
        {
            currentPage.Rects.Add(new LayoutRect(boxX, cursorY, boxWidthPt, boxHeightPt, FillHex: "#FFFFFF"));
            var modulePt = boxWidthPt / total1DModules;
            var bars = block.Bars1D;
            var i = 0;
            while (i < bars.Length)
            {
                if (!bars[i])
                {
                    i++;
                    continue;
                }

                var start = i;
                while (i < bars.Length && bars[i])
                {
                    i++;
                }

                var barX = boxX + (block.QuietZoneModules + start) * modulePt;
                var barW = (i - start) * modulePt;
                currentPage.Rects.Add(new LayoutRect(barX, cursorY, barW, boxHeightPt, FillHex: "#000000"));
            }
        }
        else if (block.Matrix2D is not null)
        {
            var sidePt = Math.Min(boxWidthPt, boxHeightPt);
            var qrX = block.Align switch
            {
                TextAlign.Center => boxX + (boxWidthPt - sidePt) / 2f,
                TextAlign.Right => boxX + (boxWidthPt - sidePt),
                _ => boxX
            };
            var qrY = cursorY + (boxHeightPt - sidePt) / 2f;

            currentPage.Rects.Add(new LayoutRect(qrX, qrY, sidePt, sidePt, FillHex: "#FFFFFF"));
            var modulePt = sidePt / total2DModules;
            var rows = block.Matrix2D.GetLength(0);
            var cols = block.Matrix2D.GetLength(1);

            for (var r = 0; r < rows; r++)
            {
                var rowY = qrY + (block.QuietZoneModules + r) * modulePt;
                var c = 0;
                while (c < cols)
                {
                    if (!block.Matrix2D[r, c])
                    {
                        c++;
                        continue;
                    }

                    var start = c;
                    while (c < cols && block.Matrix2D[r, c])
                    {
                        c++;
                    }

                    var runX = qrX + (block.QuietZoneModules + start) * modulePt;
                    var runW = (c - start) * modulePt;
                    currentPage.Rects.Add(new LayoutRect(runX, rowY, runW, modulePt, FillHex: "#000000"));
                }
            }
        }

        cursorY += boxHeightPt;

        if (valueLines.Count > 0)
        {
            cursorY += 2f;
            foreach (var line in valueLines)
            {
                currentPage.TextLines.Add(new LayoutTextLine(
                    boxX,
                    cursorY + block.ValueFontSizePt,
                    boxWidthPt,
                    block.ValueFontSizePt,
                    TextAlign.Center,
                    line,
                    "#111827"));
                cursorY += valueLineHeight;
            }
        }

        if (captionLines.Count > 0)
        {
            cursorY += 2f;
            DrawCaptionLines(currentPage, captionLines, contentLeft, ref cursorY, contentWidth, block.CaptionFontSizePt, captionLineHeight, block.Align);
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
                TextAlign.Left,
                lines[l],
                "#1E3A8A"));
        }

        y += boxHeight;
    }

}
