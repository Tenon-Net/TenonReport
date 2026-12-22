using System.Security.Cryptography;
using SkiaSharp;
using TenonReport.Contracts;
using TenonReport.Engine.Binding;
using TenonReport.Engine.Fonts;
using TenonReport.Engine.Layout;
using TenonReport.Engine.Rendering;
using TenonReport.Engine.Text;

namespace TenonReport.Engine;

/// <summary>
/// TenonReport 核心渲染入口：依次执行模板校验、数据绑定、文字塑形缺字检查、流式分页与矢量 PDF 写出。
/// 注意：当多个并发请求共享同一个 <see cref="ReportFontRegistry"/> 实例时，内部 <c>HarfBuzzSharp.Font</c>
/// 句柄不保证并发安全，宿主必须在外部使用信号量或锁串行化渲染调用（或按线程/请求隔离字体注册表）。
/// </summary>
public sealed class ReportRenderer
{
    private readonly ReportFontRegistry _fontRegistry;
    private readonly DataBinder _dataBinder = new();
    private readonly TextShaper _textShaper = new();
    private readonly DocumentPaginator _paginator;
    private readonly SkiaPdfRenderer _pdfRenderer = new();

    /// <summary>使用指定的受控字体注册表初始化渲染器。</summary>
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

    /// <summary>执行完整报表渲染并返回结构化结果；存在任意 Error 级诊断时 <see cref="RenderResult.PdfBytes"/> 必为 <c>null</c>。</summary>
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
