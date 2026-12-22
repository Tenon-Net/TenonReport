using System.Globalization;
using System.Text;
using HarfBuzzSharp;
using SkiaSharp;
using TenonReport.Contracts;
using TenonReport.Engine.Fonts;

namespace TenonReport.Engine.Text;

internal sealed record ShapedRun(string Text, RegisteredFontFace Face, float WidthPt);

internal sealed record MeasuredLine(IReadOnlyList<ShapedRun> Runs, float WidthPt);

internal sealed record TextMeasureContext(
    string? BlockId,
    string? ColumnId,
    string? FieldKey,
    string? RecordKey);

internal sealed class TextShaper
{
    public IReadOnlyList<MeasuredLine> MeasureAndWrap(
        string? rawText,
        RegisteredFontFamily family,
        float fontSizePt,
        float maxWidthPt,
        TextMeasureContext context,
        List<RenderDiagnostic> diagnostics)
    {
        if (string.IsNullOrEmpty(rawText))
        {
            return [new MeasuredLine([], 0f)];
        }

        var normalized = rawText.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var paragraphs = normalized.Split('\n');
        var allLines = new List<MeasuredLine>();

        foreach (var paragraph in paragraphs)
        {
            if (paragraph.Length == 0)
            {
                allLines.Add(new MeasuredLine([], 0f));
                continue;
            }

            var cleaned = FilterControlCharacters(paragraph);
            if (cleaned.Length == 0)
            {
                allLines.Add(new MeasuredLine([], 0f));
                continue;
            }

            var runs = SegmentAndValidateGlyphs(cleaned, family, fontSizePt, context, diagnostics);
            var wrapped = WrapRunsToLines(runs, fontSizePt, maxWidthPt);
            allLines.AddRange(wrapped);
        }

        return allLines.Count > 0 ? allLines : [new MeasuredLine([], 0f)];
    }

    private static string FilterControlCharacters(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value == '\t')
            {
                sb.Append("    ");
                continue;
            }

            if (IsIgnorableOrControl(rune))
            {
                continue;
            }

            sb.Append(rune.ToString());
        }

        return sb.ToString();
    }

    private static bool IsIgnorableOrControl(Rune rune)
    {
        var value = rune.Value;
        if (value == 0xFEFF || value == 0x00AD || (value >= 0x200B && value <= 0x200F) ||
            (value >= 0x202A && value <= 0x202E) || (value >= 0x2060 && value <= 0x206F))
        {
            return true;
        }

        var category = Rune.GetUnicodeCategory(rune);
        return category is UnicodeCategory.Control or UnicodeCategory.Format;
    }

    private static List<ShapedRun> SegmentAndValidateGlyphs(
        string text,
        RegisteredFontFamily family,
        float fontSizePt,
        TextMeasureContext context,
        List<RenderDiagnostic> diagnostics)
    {
        var runs = new List<ShapedRun>();
        var missingChars = new List<string>();
        RegisteredFontFace? currentFace = null;
        var currentBuffer = new StringBuilder();

        foreach (var rune in text.EnumerateRunes())
        {
            var matchedFace = FindFaceForRune(family, rune);
            if (matchedFace is null)
            {
                missingChars.Add(rune.ToString());
                matchedFace = family.Faces[0];
            }

            if (currentFace is not null && !ReferenceEquals(currentFace, matchedFace) && currentBuffer.Length > 0)
            {
                var segmentText = currentBuffer.ToString();
                ValidateShapedRun(segmentText, currentFace, missingChars);
                runs.Add(new ShapedRun(segmentText, currentFace, MeasureRunWidth(segmentText, currentFace, fontSizePt)));
                currentBuffer.Clear();
            }

            currentFace = matchedFace;
            currentBuffer.Append(rune.ToString());
        }

        if (currentFace is not null && currentBuffer.Length > 0)
        {
            var segmentText = currentBuffer.ToString();
            ValidateShapedRun(segmentText, currentFace, missingChars);
            runs.Add(new ShapedRun(segmentText, currentFace, MeasureRunWidth(segmentText, currentFace, fontSizePt)));
        }

        if (missingChars.Count > 0)
        {
            var sample = string.Concat(missingChars.Distinct().Take(12));
            var triedFonts = string.Join(", ", family.Faces.Select(f => f.SourceName));
            diagnostics.Add(new RenderDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = DiagnosticCode.MISSING_FONT_GLYPH,
                Stage = RenderStage.Shaping,
                BlockId = context.BlockId,
                ColumnId = context.ColumnId,
                FieldKey = context.FieldKey,
                RecordKey = context.RecordKey,
                Message = $"字体族 '{family.FontKey}'（已尝试：{triedFonts}）缺少以下字符字形：{sample}"
            });
        }

        return runs;
    }

    private static RegisteredFontFace? FindFaceForRune(RegisteredFontFamily family, Rune rune)
    {
        if (Rune.IsWhiteSpace(rune))
        {
            return family.Faces[0];
        }

        foreach (var face in family.Faces)
        {
            if (face.HasGlyph(rune.Value))
            {
                return face;
            }
        }

        return null;
    }

    private static void ValidateShapedRun(string text, RegisteredFontFace face, List<string> missingChars)
    {
        using var hbBuffer = new HarfBuzzSharp.Buffer();
        hbBuffer.AddUtf16(text);
        hbBuffer.GuessSegmentProperties();
        face.HarfBuzzFont.Shape(hbBuffer);

        var glyphInfos = hbBuffer.GlyphInfos;
        for (var i = 0; i < glyphInfos.Length; i++)
        {
            if (glyphInfos[i].Codepoint != 0)
            {
                continue;
            }

            var clusterIndex = (int)glyphInfos[i].Cluster;
            if (clusterIndex >= 0 && clusterIndex < text.Length && Rune.TryGetRuneAt(text, clusterIndex, out var rune))
            {
                if (!Rune.IsWhiteSpace(rune) && !IsIgnorableOrControl(rune))
                {
                    missingChars.Add(rune.ToString());
                }
            }
        }
    }

    private static List<MeasuredLine> WrapRunsToLines(
        List<ShapedRun> runs,
        float fontSizePt,
        float maxWidthPt)
    {
        var effectiveMaxWidth = Math.Max(0f, maxWidthPt);
        var lines = new List<MeasuredLine>();
        var currentLineRuns = new List<ShapedRun>();
        var currentWidth = 0f;

        foreach (var run in runs)
        {
            var tokens = TokenizeForWrap(run.Text);
            foreach (var token in tokens)
            {
                var tokenWidth = MeasureRunWidth(token, run.Face, fontSizePt);
                if (currentWidth + tokenWidth <= effectiveMaxWidth + 0.01f)
                {
                    AppendToRunList(currentLineRuns, token, run.Face, tokenWidth);
                    currentWidth += tokenWidth;
                    continue;
                }

                if (tokenWidth <= effectiveMaxWidth + 0.01f)
                {
                    if (currentLineRuns.Count > 0)
                    {
                        lines.Add(new MeasuredLine(currentLineRuns, currentWidth));
                        currentLineRuns = [];
                        currentWidth = 0f;
                    }

                    var trimmedToken = token.TrimStart(' ');
                    if (trimmedToken.Length > 0)
                    {
                        var trimmedWidth = MeasureRunWidth(trimmedToken, run.Face, fontSizePt);
                        AppendToRunList(currentLineRuns, trimmedToken, run.Face, trimmedWidth);
                        currentWidth = trimmedWidth;
                    }
                    continue;
                }

                // 单个连续词超出行宽，按字符精确拆分（空行至少放入 1 个字符以保证循环终止；若单字仍超宽由分页器阻断）
                foreach (var rune in token.EnumerateRunes())
                {
                    if (currentLineRuns.Count == 0 && lines.Count > 0 && rune.Value == ' ')
                    {
                        continue;
                    }

                    var ch = rune.ToString();
                    var chWidth = MeasureRunWidth(ch, run.Face, fontSizePt);
                    if (currentLineRuns.Count > 0 && currentWidth + chWidth > effectiveMaxWidth + 0.01f)
                    {
                        lines.Add(new MeasuredLine(currentLineRuns, currentWidth));
                        currentLineRuns = [];
                        currentWidth = 0f;
                        if (rune.Value == ' ')
                        {
                            continue;
                        }
                    }

                    AppendToRunList(currentLineRuns, ch, run.Face, chWidth);
                    currentWidth += chWidth;
                }
            }
        }

        if (currentLineRuns.Count > 0)
        {
            lines.Add(new MeasuredLine(currentLineRuns, currentWidth));
        }

        return lines.Count > 0 ? lines : [new MeasuredLine([], 0f)];
    }

    private static List<string> TokenizeForWrap(string text)
    {
        var tokens = new List<string>();
        var sb = new StringBuilder();

        foreach (var rune in text.EnumerateRunes())
        {
            if (IsCjkOrBreakableRune(rune))
            {
                if (sb.Length > 0)
                {
                    tokens.Add(sb.ToString());
                    sb.Clear();
                }
                tokens.Add(rune.ToString());
            }
            else if (rune.Value == ' ')
            {
                sb.Append(' ');
                tokens.Add(sb.ToString());
                sb.Clear();
            }
            else
            {
                sb.Append(rune.ToString());
            }
        }

        if (sb.Length > 0)
        {
            tokens.Add(sb.ToString());
        }

        return tokens;
    }

    private static bool IsCjkOrBreakableRune(Rune rune)
    {
        var v = rune.Value;
        return (v >= 0x4E00 && v <= 0x9FFF) ||
               (v >= 0x3400 && v <= 0x4DBF) ||
               (v >= 0x3000 && v <= 0x303F) ||
               (v >= 0xFF00 && v <= 0xFFEF) ||
               (v >= 0x20000 && v <= 0x2A6DF);
    }

    private static void AppendToRunList(List<ShapedRun> runs, string text, RegisteredFontFace face, float widthPt)
    {
        if (runs.Count > 0 && ReferenceEquals(runs[^1].Face, face))
        {
            var prev = runs[^1];
            runs[^1] = new ShapedRun(prev.Text + text, face, prev.WidthPt + widthPt);
            return;
        }

        runs.Add(new ShapedRun(text, face, widthPt));
    }

    internal static float MeasureRunWidth(string text, RegisteredFontFace face, float fontSizePt)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0f;
        }

        using var skFont = CreateSkFont(face, fontSizePt);
        return skFont.MeasureText(text);
    }

    /// <summary>
    /// 禁用伪粗体（Embolden = false）：Skia PDF 后端会对伪粗体降级输出 Type3 轮廓字体，
    /// 破坏文本可检索性与子集体积。如需真实粗体字重，后续应通过独立粗体字体文件注册实现。
    /// </summary>
    internal static SKFont CreateSkFont(RegisteredFontFace face, float fontSizePt)
    {
        return new SKFont(face.Typeface, fontSizePt)
        {
            Edging = SKFontEdging.Antialias,
            Subpixel = true,
            Embolden = false
        };
    }
}
