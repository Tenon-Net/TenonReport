using System.Security.Cryptography;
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
    public static IReadOnlyList<RenderDiagnostic> ValidateTemplate(ReportTemplate template, DataCatalog? catalog = null)
    {
        ArgumentNullException.ThrowIfNull(template);
        var diagnostics = new List<RenderDiagnostic>();
        TemplateValidator.Validate(template, catalog, diagnostics);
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

        var boundDocument = _dataBinder.Bind(request.Template, request.Data, request.Catalog, request.Resources, diagnostics);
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

        var pdfBytes = _pdfRenderer.RenderPdf(layoutDocument, request.Template.Name);
        var sha256 = Convert.ToHexString(SHA256.HashData(pdfBytes)).ToLowerInvariant();

        return new RenderResult
        {
            Success = true,
            PdfBytes = pdfBytes,
            PageCount = layoutDocument.Pages.Count,
            PdfSha256 = sha256,
            Diagnostics = diagnostics
        };
    }

    private static bool HasErrors(List<RenderDiagnostic> diagnostics) =>
        diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error);
}
