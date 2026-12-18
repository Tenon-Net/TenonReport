using System.Security.Cryptography;
using SkiaSharp;
using TenonReport.Contracts;
using TenonReport.Engine.Binding;
using TenonReport.Engine.Fonts;
using TenonReport.Engine.Layout;
using TenonReport.Engine.Rendering;
using TenonReport.Engine.Text;

namespace TenonReport.Engine;

public sealed class ReportRenderer
{
    private readonly ReportFontRegistry _fontRegistry;
    private readonly DataBinder _dataBinder = new();
    private readonly TextShaper _textShaper = new();
    private readonly DocumentPaginator _paginator;
    private readonly SkiaPdfRenderer _pdfRenderer = new();

    public ReportRenderer(ReportFontRegistry fontRegistry)
    {
        _fontRegistry = fontRegistry ?? throw new ArgumentNullException(nameof(fontRegistry));
        _paginator = new DocumentPaginator(_textShaper);
    }

    /// <summary>静态校验模板结构及与指定字段目录的绑定兼容性（不依赖运行时业务数据）。</summary>
    public static IReadOnlyList<RenderDiagnostic> ValidateTemplate(
        ReportTemplate template,
        DataCatalog? catalog = null,
        BindingMode mode = BindingMode.Compatible)
    {
        ArgumentNullException.ThrowIfNull(template);
        var diagnostics = new List<RenderDiagnostic>();
        TemplateValidator.Validate(template, catalog, diagnostics, mode);
        return diagnostics;
    }

    public RenderResult Render(RenderRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Template);

        var diagnostics = new List<RenderDiagnostic>();
        var fontKey = string.IsNullOrWhiteSpace(request.FontKey)
            ? request.Template.Page.FontKey
            : request.FontKey;

        if (!_fontRegistry.TryGetFamily(fontKey, out var fontFamily) || fontFamily is null)
        {
            diagnostics.Add(new RenderDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = DiagnosticCode.FONT_NOT_REGISTERED,
                Stage = RenderStage.Schema,
                Message = $"未注册逻辑字体 '{fontKey}'，请在渲染前由宿主注册受控字体。"
            });

            return new RenderResult
            {
                Success = false,
                Diagnostics = diagnostics
            };
        }

        var bindingMode = request.Binding?.Mode ?? BindingMode.Compatible;
        var watermark = BuildWatermark(request.Watermark, fontFamily, diagnostics);
        var boundDocument = _dataBinder.Bind(request.Template, request.Data, request.Catalog, request.Resources, diagnostics, bindingMode);
        if (HasErrors(diagnostics))
        {
            return new RenderResult
            {
                Success = false,
                Diagnostics = diagnostics
            };
        }

        var layoutDocument = _paginator.Paginate(boundDocument, fontFamily, diagnostics);
        if (HasErrors(diagnostics) || layoutDocument.Pages.Count == 0)
        {
            return new RenderResult
            {
                Success = false,
                Diagnostics = diagnostics
            };
        }

        var finalDocument = watermark is null
            ? layoutDocument
            : new LayoutDocument(layoutDocument.Pages, watermark);
        var pdfBytes = _pdfRenderer.RenderPdf(finalDocument, request.Template.Name);
        var sha256 = Convert.ToHexString(SHA256.HashData(pdfBytes)).ToLowerInvariant();

        return new RenderResult
        {
            Success = true,
            PdfBytes = pdfBytes,
            PageCount = finalDocument.Pages.Count,
            PdfSha256 = sha256,
            Diagnostics = diagnostics
        };
    }

    private LayoutWatermark? BuildWatermark(
        PageWatermarkOptions? options,
        RegisteredFontFamily fontFamily,
        List<RenderDiagnostic> diagnostics)
    {
        if (options is null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(options.Text))
        {
            diagnostics.Add(WatermarkSchemaError("水印文字不能为空。"));
            return null;
        }

        if (options.FontSizePt <= 0f || !float.IsFinite(options.FontSizePt))
        {
            diagnostics.Add(WatermarkSchemaError("水印字号必须大于 0 pt。"));
            return null;
        }

        if (options.Opacity <= 0f || options.Opacity > 1f || !float.IsFinite(options.Opacity))
        {
            diagnostics.Add(WatermarkSchemaError("水印透明度必须在 (0, 1] 范围内。"));
            return null;
        }

        if (!float.IsFinite(options.AngleDegrees))
        {
            diagnostics.Add(WatermarkSchemaError("水印角度必须是有效数值。"));
            return null;
        }

        var colorHex = string.IsNullOrWhiteSpace(options.ColorHex) ? "#6B7280" : options.ColorHex.Trim();
        if (!SKColor.TryParse(colorHex, out _))
        {
            diagnostics.Add(WatermarkSchemaError($"水印颜色 '{options.ColorHex}' 格式无效。"));
            return null;
        }

        var lines = _textShaper.MeasureAndWrap(
            options.Text,
            fontFamily,
            options.FontSizePt,
            bold: false,
            maxWidthPt: 100_000f,
            new TextMeasureContext("page-watermark", null, null, null),
            diagnostics);

        return new LayoutWatermark(
            lines,
            options.FontSizePt,
            options.AngleDegrees,
            options.Opacity,
            colorHex,
            options.RepeatTile);
    }

    private static RenderDiagnostic WatermarkSchemaError(string message) => new()
    {
        Severity = DiagnosticSeverity.Error,
        Code = DiagnosticCode.INVALID_SCHEMA,
        Stage = RenderStage.Schema,
        BlockId = "page-watermark",
        Message = message
    };

    private static bool HasErrors(List<RenderDiagnostic> diagnostics) =>
        diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error);
}
