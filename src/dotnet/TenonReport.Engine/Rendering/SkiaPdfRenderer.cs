using SkiaSharp;
using TenonReport.Contracts;
using TenonReport.Engine.Fonts;
using TenonReport.Engine.Layout;
using TenonReport.Engine.Text;

namespace TenonReport.Engine.Rendering;

internal sealed class SkiaPdfRenderer
{
    public byte[] RenderPdf(LayoutDocument document, string title)
    {
        var subsetTypefaces = BuildDocumentSubsetTypefaces(document);
        try
        {
            using var stream = new MemoryStream();
            var metadata = new SKDocumentPdfMetadata
            {
                Title = title,
                Creator = "TenonReport.Engine",
                Producer = "TenonReport SkiaSharp + HarfBuzz Subset PDF Backend",
                EncodingQuality = 100
            };

            using (var pdfDoc = SKDocument.CreatePdf(stream, metadata))
            {
                foreach (var page in document.Pages)
                {
                    using var canvas = pdfDoc.BeginPage(page.WidthPt, page.HeightPt);
                    canvas.Clear(SKColors.White);

                    DrawRects(canvas, page.Rects);
                    DrawImages(canvas, page.Images);
                    DrawTextLines(canvas, page.TextLines, subsetTypefaces);
                    if (document.Watermark is not null)
                    {
                        DrawWatermark(canvas, page, document.Watermark, subsetTypefaces);
                    }

                    pdfDoc.EndPage();
                }

                pdfDoc.Close();
            }

            return stream.ToArray();
        }
        finally
        {
            foreach (var typeface in subsetTypefaces.Values)
            {
                typeface.Dispose();
            }
        }
    }

    private static Dictionary<RegisteredFontFace, SKTypeface> BuildDocumentSubsetTypefaces(LayoutDocument document)
    {
        var usedCodePointsByFace = new Dictionary<RegisteredFontFace, HashSet<int>>();

        foreach (var page in document.Pages)
        {
            foreach (var textLine in page.TextLines)
            {
                CollectLineCodePoints(textLine.Line, usedCodePointsByFace);
            }
        }

        if (document.Watermark is not null)
        {
            foreach (var line in document.Watermark.Lines)
            {
                CollectLineCodePoints(line, usedCodePointsByFace);
            }
        }

        var subsetMap = new Dictionary<RegisteredFontFace, SKTypeface>(usedCodePointsByFace.Count);
        try
        {
            foreach (var (face, codePoints) in usedCodePointsByFace)
            {
                subsetMap[face] = HarfBuzzFontSubsetter.CreateSubsetTypeface(face, codePoints);
            }
        }
        catch
        {
            foreach (var created in subsetMap.Values)
            {
                created.Dispose();
            }
            throw;
        }

        return subsetMap;
    }

    private static void CollectLineCodePoints(Text.MeasuredLine line, Dictionary<RegisteredFontFace, HashSet<int>> usedCodePointsByFace)
    {
        foreach (var run in line.Runs)
        {
            if (string.IsNullOrEmpty(run.Text))
            {
                continue;
            }

            if (!usedCodePointsByFace.TryGetValue(run.Face, out var set))
            {
                set = [];
                usedCodePointsByFace[run.Face] = set;
            }

            foreach (var rune in run.Text.EnumerateRunes())
            {
                set.Add(rune.Value);
            }
        }
    }

    private static void DrawRects(SKCanvas canvas, IReadOnlyList<LayoutRect> rects)
    {
        foreach (var rect in rects)
        {
            var skRect = SKRect.Create(rect.X, rect.Y, rect.Width, rect.Height);

            if (!string.IsNullOrWhiteSpace(rect.FillHex) && SKColor.TryParse(rect.FillHex, out var fillColor))
            {
                using var fillPaint = new SKPaint
                {
                    Style = SKPaintStyle.Fill,
                    Color = fillColor,
                    IsAntialias = false
                };
                canvas.DrawRect(skRect, fillPaint);
            }

            if (!string.IsNullOrWhiteSpace(rect.StrokeHex) && SKColor.TryParse(rect.StrokeHex, out var strokeColor))
            {
                using var strokePaint = new SKPaint
                {
                    Style = SKPaintStyle.Stroke,
                    Color = strokeColor,
                    StrokeWidth = rect.StrokeWidthPt,
                    IsAntialias = false
                };
                canvas.DrawRect(skRect, strokePaint);
            }
        }
    }

    private static void DrawImages(SKCanvas canvas, IReadOnlyList<LayoutImage> images)
    {
        foreach (var item in images)
        {
            if (item.ImageBytes.Length == 0 || item.IntrinsicWidth <= 0 || item.IntrinsicHeight <= 0)
            {
                continue;
            }

            using var image = SKImage.FromEncodedData(item.ImageBytes);
            if (image is null)
            {
                continue;
            }

            // 等比居中缩放（contain），严禁拉伸变形或画出目标框边界
            var scale = Math.Min(item.Width / item.IntrinsicWidth, item.Height / item.IntrinsicHeight);
            var drawW = item.IntrinsicWidth * scale;
            var drawH = item.IntrinsicHeight * scale;
            var drawX = item.X + (item.Width - drawW) / 2f;
            var drawY = item.Y + (item.Height - drawH) / 2f;
            var destRect = SKRect.Create(drawX, drawY, drawW, drawH);

            canvas.DrawImage(image, destRect, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        }
    }

    private static void DrawTextLines(
        SKCanvas canvas,
        IReadOnlyList<LayoutTextLine> textLines,
        Dictionary<RegisteredFontFace, SKTypeface> subsetTypefaces)
    {
        foreach (var item in textLines)
        {
            if (item.Line.Runs.Count == 0)
            {
                continue;
            }

            var startX = item.Align switch
            {
                TextAlign.Center => item.X + Math.Max(0f, (item.MaxWidth - item.Line.WidthPt) / 2f),
                TextAlign.Right => item.X + Math.Max(0f, item.MaxWidth - item.Line.WidthPt),
                _ => item.X
            };

            var color = SKColor.TryParse(item.ColorHex, out var parsedColor) ? parsedColor : SKColors.Black;
            using var paint = new SKPaint
            {
                Style = SKPaintStyle.Fill,
                Color = color,
                IsAntialias = true
            };

            DrawMeasuredLine(canvas, item.Line, cursorX: startX, item.BaselineY, item.FontSizePt, subsetTypefaces, paint);
        }
    }

    private static void DrawWatermark(
        SKCanvas canvas,
        LayoutPage page,
        LayoutWatermark watermark,
        Dictionary<RegisteredFontFace, SKTypeface> subsetTypefaces)
    {
        if (watermark.Lines.Count == 0)
        {
            return;
        }

        var baseColor = SKColor.TryParse(watermark.ColorHex, out var parsed)
            ? parsed
            : LayoutConstants.TextMutedColor;
        var alpha = (byte)Math.Clamp((int)Math.Round(watermark.Opacity * 255f), 1, 255);
        var color = baseColor.WithAlpha(alpha);

        using var paint = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            Color = color,
            IsAntialias = true
        };

        var lineHeight = watermark.FontSizePt * 1.25f;
        var totalHeight = watermark.Lines.Count * lineHeight;
        // 平铺模式沿页面高度取上/中/下三档（22% / 50% / 78%）避开贴边裁切，单水印居中排布。
        var centerYs = watermark.RepeatTile
            ? new[] { page.HeightPt * 0.22f, page.HeightPt * 0.50f, page.HeightPt * 0.78f }
            : new[] { page.HeightPt * 0.50f };

        foreach (var centerY in centerYs)
        {
            canvas.Save();
            canvas.Translate(page.WidthPt / 2f, centerY);
            canvas.RotateDegrees(watermark.AngleDegrees);

            var topY = -totalHeight / 2f;
            for (var i = 0; i < watermark.Lines.Count; i++)
            {
                var line = watermark.Lines[i];
                var baselineY = topY + i * lineHeight + watermark.FontSizePt;
                DrawMeasuredLine(canvas, line, -line.WidthPt / 2f, baselineY, watermark.FontSizePt, subsetTypefaces, paint);
            }

            canvas.Restore();
        }
    }

    /// <summary>按同字体 Run 使用文档级子集字体绘制整行文本（保留完整 UTF-8 字符串以便 PDF 可检索）。</summary>
    private static void DrawMeasuredLine(
        SKCanvas canvas,
        MeasuredLine line,
        float cursorX,
        float baselineY,
        float fontSizePt,
        Dictionary<RegisteredFontFace, SKTypeface> subsetTypefaces,
        SKPaint paint)
    {
        foreach (var run in line.Runs)
        {
            if (string.IsNullOrEmpty(run.Text))
            {
                continue;
            }

            var typeface = subsetTypefaces.TryGetValue(run.Face, out var subset)
                ? subset
                : run.Face.Typeface;

            using var skFont = new SKFont(typeface, fontSizePt)
            {
                Edging = SKFontEdging.Antialias,
                Subpixel = true,
                Embolden = false
            };

            canvas.DrawText(run.Text, cursorX, baselineY, SKTextAlign.Left, skFont, paint);
            cursorX += run.WidthPt;
        }
    }
}
