using TenonReport.Engine.Fonts;

namespace TenonReport.Sample.Host;

/// <summary>
/// 示例宿主在启动时注册受控字体。字体路径不写死：优先环境变量 TENON_REPORT_FONT_PATH，
/// 其次按标准系统字体目录探测静态 TTF。找不到字体时只记录警告，渲染时由引擎返回 FONT_NOT_REGISTERED。
/// </summary>
public static class FontBootstrap
{
    private static readonly string[] Candidates =
    [
        "simhei.ttf",
        "NotoSansSC-Regular.ttf",
        "NotoSansCJKsc-Regular.otf",
        "SourceHanSansSC-Regular.otf",
        "wqy-microhei.ttc"
    ];

    public static string? ResolveFontPath()
    {
        var env = Environment.GetEnvironmentVariable("TENON_REPORT_FONT_PATH");
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env))
        {
            return env;
        }

        var dirs = new List<string>();
        var standard = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        if (!string.IsNullOrWhiteSpace(standard))
        {
            dirs.Add(standard);
        }

        dirs.Add("/usr/share/fonts");
        dirs.Add("/usr/local/share/fonts");

        foreach (var dir in dirs.Where(Directory.Exists))
        {
            foreach (var candidate in Candidates)
            {
                var direct = Path.Combine(dir, candidate);
                if (File.Exists(direct))
                {
                    return direct;
                }

                try
                {
                    var found = Directory.EnumerateFiles(dir, candidate, SearchOption.AllDirectories).FirstOrDefault();
                    if (found is not null)
                    {
                        return found;
                    }
                }
                catch (UnauthorizedAccessException)
                {
                    // 忽略无权限目录
                }
            }
        }

        return null;
    }

    public static ReportFontRegistry CreateRegistry(ILogger logger)
    {
        var registry = new ReportFontRegistry();
        var path = ResolveFontPath();
        if (path is null)
        {
            logger.LogWarning("未找到可用的静态中文字体，请设置环境变量 TENON_REPORT_FONT_PATH。渲染请求将返回 FONT_NOT_REGISTERED。");
            return registry;
        }

        foreach (var key in new[] { "default-cjk", "cjk-main" })
        {
            registry.RegisterFontFromFiles(key, path);
        }

        logger.LogInformation("已注册受控字体：{FontFile}", Path.GetFileName(path));
        return registry;
    }
}
