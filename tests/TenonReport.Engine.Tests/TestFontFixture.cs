namespace TenonReport.Engine.Tests;

internal static class TestFontFixture
{
    private static readonly string[] CjkFontCandidates =
    [
        "simhei.ttf",
        "NotoSansSC-Regular.ttf",
        "NotoSansCJKsc-Regular.otf",
        "SourceHanSansSC-Regular.otf",
        "wqy-microhei.ttc"
    ];

    private static readonly string[] LatinOnlyFontCandidates =
    [
        "NotoSans-Regular.ttf",
        "arial.ttf",
        "LiberationSans-Regular.ttf",
        "DejaVuSans.ttf"
    ];

    public static string ResolveCjkStaticFontPath()
    {
        var envPath = Environment.GetEnvironmentVariable("TENON_REPORT_FONT_PATH");
        if (!string.IsNullOrWhiteSpace(envPath) && File.Exists(envPath))
        {
            return envPath;
        }

        foreach (var dir in GetSystemFontDirectories())
        {
            foreach (var candidate in CjkFontCandidates)
            {
                var found = FindFile(dir, candidate);
                if (found is not null)
                {
                    return found;
                }
            }
        }

        throw new InvalidOperationException("未在环境变量 TENON_REPORT_FONT_PATH 或标准系统字体目录中找到可用的中文字体文件。");
    }

    public static string ResolveLatinOnlyFontPath()
    {
        foreach (var dir in GetSystemFontDirectories())
        {
            foreach (var candidate in LatinOnlyFontCandidates)
            {
                var found = FindFile(dir, candidate);
                if (found is not null)
                {
                    return found;
                }
            }
        }

        throw new InvalidOperationException("未在标准系统字体目录中找到可用的纯西文静态 TTF 测试字体。");
    }

    public static string ResolveSampleOutputDirectory()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null && !File.Exists(Path.Combine(current.FullName, "TenonReport.sln")))
        {
            current = current.Parent;
        }

        var root = current?.FullName ?? AppContext.BaseDirectory;
        var outputDir = Path.Combine(root, "TestResults", "stage0-samples");
        Directory.CreateDirectory(outputDir);
        return outputDir;
    }

    private static IEnumerable<string> GetSystemFontDirectories()
    {
        var standardFontsDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        if (!string.IsNullOrWhiteSpace(standardFontsDir) && Directory.Exists(standardFontsDir))
        {
            yield return standardFontsDir;
        }

        var unixDirs = new[] { "/usr/share/fonts", "/usr/local/share/fonts" };
        foreach (var dir in unixDirs)
        {
            if (Directory.Exists(dir))
            {
                yield return dir;
            }
        }
    }

    private static string? FindFile(string directory, string fileName)
    {
        var direct = Path.Combine(directory, fileName);
        if (File.Exists(direct))
        {
            return direct;
        }

        try
        {
            return Directory.EnumerateFiles(directory, fileName, SearchOption.AllDirectories).FirstOrDefault();
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }
}
