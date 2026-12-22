using SkiaSharp;

namespace TenonReport.Engine;

/// <summary>排版引擎内部共享的物理单位换算、容差与调色板常量。</summary>
internal static class LayoutConstants
{
    internal const float PointsPerMm = 72f / 25.4f;
    internal const float MinEffectiveContentSpanPt = 20f;
    internal const float LayoutEpsilonPt = 0.01f;
    internal const float LineHeightFactor = 1.35f;

    // 调色板十六进制字符串常量（供 LayoutRect / LayoutTextLine 共享）
    internal const string TextPrimaryHex = "#111827";
    internal const string TextSecondaryHex = "#4B5563";
    internal const string TextMutedHex = "#6B7280";
    internal const string BorderLightHex = "#D1D5DB";
    internal const string FillSubtleHex = "#F3F4F6";
    internal const string FillHighlightHex = "#EFF6FF";
    internal const string BorderAccentHex = "#93C5FD";
    internal const string TextAccentHex = "#1E3A8A";

    internal static readonly SKColor TextPrimaryColor = SKColor.Parse(TextPrimaryHex);
    internal static readonly SKColor TextMutedColor = SKColor.Parse(TextMutedHex);
}
