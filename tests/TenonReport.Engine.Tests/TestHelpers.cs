using System.Text.RegularExpressions;
using TenonReport.Contracts;
using TenonReport.Engine;
using TenonReport.Engine.Fonts;

namespace TenonReport.Engine.Tests;

internal static partial class TestHelpers
{
    public static string FindRepoRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "TenonReport.sln")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new InvalidOperationException("未找到仓库根目录（TenonReport.sln）。");
    }

    public static string ResolveTestResultsDirectory(string folderName)
    {
        var outputDir = Path.Combine(FindRepoRoot(), "TestResults", folderName);
        Directory.CreateDirectory(outputDir);
        return outputDir;
    }

    public static string NormalizeText(string text) =>
        WhitespaceRegex().Replace(text, string.Empty);

    public static string FormatDiagnostics(IReadOnlyList<RenderDiagnostic> diagnostics, bool includePageNumber = false) =>
        string.Join(
            "; ",
            diagnostics.Select(d => includePageNumber
                ? $"[{d.Severity}/{d.Code}/{d.Stage}] {d.BlockId}:{d.ColumnId}:{d.FieldKey}@p{d.PageNumber} - {d.Message}"
                : $"[{d.Severity}/{d.Code}/{d.Stage}] {d.BlockId}:{d.ColumnId}:{d.FieldKey} - {d.Message}"));

    public static ReportRenderer CreateRenderer(ReportFontRegistry registry, string fontKey = "cjk-main", bool latinOnly = false)
    {
        var fontPath = latinOnly
            ? TestFontFixture.ResolveLatinOnlyFontPath()
            : TestFontFixture.ResolveCjkStaticFontPath();
        registry.RegisterFontFromFiles(fontKey, fontPath);
        return new ReportRenderer(registry);
    }

    [GeneratedRegex(@"\s+", RegexOptions.Compiled)]
    private static partial Regex WhitespaceRegex();
}
