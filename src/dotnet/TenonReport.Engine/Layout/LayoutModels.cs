using TenonReport.Contracts;
using TenonReport.Engine.Text;

namespace TenonReport.Engine.Layout;

internal sealed record LayoutRect(
    float X,
    float Y,
    float Width,
    float Height,
    string? FillHex = null,
    string? StrokeHex = null,
    float StrokeWidthPt = 0.5f);

internal sealed record LayoutTextLine(
    float X,
    float BaselineY,
    float MaxWidth,
    float FontSizePt,
    bool Bold,
    TextAlign Align,
    MeasuredLine Line,
    string ColorHex = "#111827");

internal sealed record LayoutImage(
    float X,
    float Y,
    float Width,
    float Height,
    int IntrinsicWidth,
    int IntrinsicHeight,
    byte[] ImageBytes);

internal sealed class LayoutPage
{
    public int PageNumber { get; }
    public float WidthPt { get; }
    public float HeightPt { get; }
    public List<LayoutRect> Rects { get; } = [];
    public List<LayoutImage> Images { get; } = [];
    public List<LayoutTextLine> TextLines { get; } = [];

    public LayoutPage(int pageNumber, float widthPt, float heightPt)
    {
        PageNumber = pageNumber;
        WidthPt = widthPt;
        HeightPt = heightPt;
    }
}

internal sealed record LayoutWatermark(
    IReadOnlyList<MeasuredLine> Lines,
    float FontSizePt,
    float AngleDegrees,
    float Opacity,
    string ColorHex,
    bool RepeatTile);

internal sealed class LayoutDocument
{
    public IReadOnlyList<LayoutPage> Pages { get; }
    public LayoutWatermark? Watermark { get; }

    public LayoutDocument(IReadOnlyList<LayoutPage> pages, LayoutWatermark? watermark = null)
    {
        Pages = pages;
        Watermark = watermark;
    }
}
