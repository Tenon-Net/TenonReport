using System.Globalization;
using System.Text;
using TenonReport.Contracts;
using TenonReport.Engine.Binding;
using TenonReport.Engine.Fonts;
using TenonReport.Engine.Text;

namespace TenonReport.Engine.Layout;

internal sealed partial class DocumentPaginator
{
    private const float PointsPerMm = LayoutConstants.PointsPerMm;
    private const float BlockSpacingPt = 8f;
    private const float CellPadXPt = 4f;
    private const float CellPadYPt = 3.5f;
    private const float LineHeightFactor = LayoutConstants.LineHeightFactor;
    private const float SignatureEntryGapPt = 1.5f;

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

        // 有效内容区尺寸已在前置 TemplateValidator.ValidatePageSettings 校验拦截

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
            ApplyHeadersAndFooters(boundDocument, pages, fontFamily, marginLeftPt, contentWidth, marginTopPt, pageHeightPt, marginBottomPt, diagnostics);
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

                case BoundBarcodeBlock barcode:
                    LayoutBarcode(barcode, fontFamily, contentLeft, contentWidth, ref contentTop, contentBottom, startNewPage, ref currentPage, ref cursorY, isPageEmpty, diagnostics);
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


    private static bool IsEmptyBlock(BoundBlock block) => block switch
    {
        BoundFieldGridBlock grid => grid.Entries.Count == 0,
        BoundTableBlock table => table.Definition.Columns.Count == 0,
        BoundSignatureGridBlock signature => signature.Slots.Count == 0 && string.IsNullOrWhiteSpace(signature.HeaderText),
        BoundImageBlock image => !image.HasImage,
        BoundBarcodeBlock barcode => !barcode.HasValue,
        BoundCheckGroupBlock checkGroup => checkGroup.Options.Count == 0,
        _ => false
    };

    /// <summary>
    /// 自后向前预计算各区块与其后“首个非空可见区块”之间的保留高度（含 KeepWithNext 链式传递），使用丢弃型诊断列表，避免重复写入正式诊断。
    /// </summary>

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
        var diagnostic = EngineDiagnostics.Overflow(blockId, pageNumber, message, columnId, recordKey);
        return fieldKey is null ? diagnostic : diagnostic with { FieldKey = fieldKey };
    }

    private static bool TryAdvancePageIfNeeded(
        float requiredHeight,
        ref float contentTop,
        float contentBottom,
        PageStarter startNewPage,
        ref LayoutPage currentPage,
        ref float cursorY,
        Func<bool> isPageEmpty,
        List<RenderDiagnostic> diagnostics)
    {
        if (!isPageEmpty() && cursorY + requiredHeight > contentBottom + LayoutConstants.LayoutEpsilonPt)
        {
            currentPage = startNewPage(out contentTop);
            cursorY = contentTop;
            return !HasPaginationError(diagnostics);
        }

        return true;
    }

    private static void DrawCaptionLines(
        LayoutPage page,
        IReadOnlyList<MeasuredLine> lines,
        float x,
        ref float cursorY,
        float maxWidth,
        float fontSizePt,
        float lineHeight,
        TextAlign align,
        string colorHex = LayoutConstants.TextSecondaryHex)
    {
        foreach (var line in lines)
        {
            page.TextLines.Add(new LayoutTextLine(x, cursorY + fontSizePt, maxWidth, fontSizePt, align, line, colorHex));
            cursorY += lineHeight;
        }
    }
}
