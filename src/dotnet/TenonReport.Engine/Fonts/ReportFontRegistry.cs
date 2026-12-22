using System.Security.Cryptography;
using HarfBuzzSharp;
using SkiaSharp;

namespace TenonReport.Engine.Fonts;

/// <summary>单个已加载的受控静态字体面，同时持有 Skia 与 HarfBuzz 原生句柄。</summary>
public sealed class RegisteredFontFace : IDisposable
{
    /// <summary>字体来源标识（通常为文件名）。</summary>
    public string SourceName { get; }
    /// <summary>原始字体字节的 SHA-256 小写十六进制哈希。</summary>
    public string Sha256 { get; }
    /// <summary>原始字体字节长度。</summary>
    public int ByteLength { get; }
    /// <summary>供 Skia 测量与 PDF 渲染使用的 typeface 实例。</summary>
    public SKTypeface Typeface { get; }
    internal Blob HarfBuzzBlob { get; }
    internal Face HarfBuzzFace { get; }
    internal Font HarfBuzzFont { get; }
    internal int UnitsPerEm { get; }

    internal RegisteredFontFace(string sourceName, byte[] fontBytes)
    {
        if (fontBytes is null || fontBytes.Length == 0)
        {
            throw new ArgumentException("字体字节数据不能为空。", nameof(fontBytes));
        }

        SourceName = sourceName;
        ByteLength = fontBytes.Length;
        Sha256 = Convert.ToHexString(SHA256.HashData(fontBytes)).ToLowerInvariant();

        using var skData = SKData.CreateCopy(fontBytes);
        var typeface = SKTypeface.FromData(skData)
            ?? throw new InvalidOperationException($"无法使用 Skia 加载字体 '{sourceName}'，请确认传入有效的静态 TTF/OTF 字体。");

        Typeface = typeface;

        var pinnedBytes = new byte[fontBytes.Length];
        System.Buffer.BlockCopy(fontBytes, 0, pinnedBytes, 0, fontBytes.Length);
        var handle = System.Runtime.InteropServices.GCHandle.Alloc(pinnedBytes, System.Runtime.InteropServices.GCHandleType.Pinned);
        var blobOwnsHandle = false;
        Blob? hbBlob = null;
        Face? hbFace = null;
        Font? hbFont = null;
        try
        {
            hbBlob = new Blob(handle.AddrOfPinnedObject(), pinnedBytes.Length, MemoryMode.ReadOnly, () => handle.Free());
            blobOwnsHandle = true;
            hbFace = new Face(hbBlob, 0);
            UnitsPerEm = hbFace.UnitsPerEm > 0 ? hbFace.UnitsPerEm : 1000;
            hbFont = new Font(hbFace);
            hbFont.SetScale(UnitsPerEm, UnitsPerEm);

            HarfBuzzBlob = hbBlob;
            HarfBuzzFace = hbFace;
            HarfBuzzFont = hbFont;
        }
        catch
        {
            hbFont?.Dispose();
            hbFace?.Dispose();
            if (hbBlob is not null)
            {
                hbBlob.Dispose();
            }
            else if (!blobOwnsHandle && handle.IsAllocated)
            {
                handle.Free();
            }

            typeface.Dispose();
            throw;
        }
    }

    /// <summary>检查当前字体面是否包含指定 Unicode 码点的有效字形（非 .notdef）。</summary>
    public bool HasGlyph(int codePoint)
    {
        return HarfBuzzFont.TryGetGlyph((uint)codePoint, out var glyph) && glyph != 0;
    }

    /// <summary>释放 HarfBuzz 与 Skia 原生字体资源。</summary>
    public void Dispose()
    {
        HarfBuzzFont.Dispose();
        HarfBuzzFace.Dispose();
        HarfBuzzBlob.Dispose();
        Typeface.Dispose();
    }
}

/// <summary>逻辑字体族：按主字体与回退链顺序组织一组 <see cref="RegisteredFontFace"/>。</summary>
public sealed class RegisteredFontFamily : IDisposable
{
    /// <summary>逻辑字体键。</summary>
    public string FontKey { get; }
    /// <summary>按优先级排列的字体面列表（第 0 项为主字体）。</summary>
    public IReadOnlyList<RegisteredFontFace> Faces { get; }

    /// <summary>初始化逻辑字体族。</summary>
    public RegisteredFontFamily(string fontKey, IReadOnlyList<RegisteredFontFace> faces)
    {
        FontKey = fontKey;
        Faces = faces;
    }

    /// <summary>释放字体族内的全部字体面资源。</summary>
    public void Dispose()
    {
        foreach (var face in Faces)
        {
            face.Dispose();
        }
    }
}

/// <summary>
/// 受控静态字体注册表，负责管理逻辑字体键与字体字节句柄。
/// 注意：字典读写本身已加锁保护，但已取出的 <see cref="RegisteredFontFace"/> 内含 <c>HarfBuzzSharp.Font</c>
/// 原生状态；多个线程共享同一注册表并发渲染时须由宿主串行门控，且避免在渲染期间覆盖或释放仍在使用的字体键。
/// </summary>
public sealed class ReportFontRegistry : IDisposable
{
    private readonly object _sync = new();
    private readonly Dictionary<string, RegisteredFontFamily> _families = new(StringComparer.Ordinal);

    /// <summary>从字体字节流注册或替换指定逻辑字体键及其回退字体链。</summary>
    public void RegisterFont(
        string fontKey,
        byte[] primaryFontBytes,
        string primarySourceName = "primary-font",
        IEnumerable<(string SourceName, byte[] Bytes)>? fallbackFonts = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fontKey);

        var faces = new List<RegisteredFontFace>();
        try
        {
            faces.Add(new RegisteredFontFace(primarySourceName, primaryFontBytes));

            if (fallbackFonts is not null)
            {
                foreach (var (sourceName, bytes) in fallbackFonts)
                {
                    faces.Add(new RegisteredFontFace(sourceName, bytes));
                }
            }
        }
        catch
        {
            foreach (var face in faces)
            {
                face.Dispose();
            }

            throw;
        }

        RegisteredFontFamily? existing;
        lock (_sync)
        {
            _families.TryGetValue(fontKey, out existing);
            _families[fontKey] = new RegisteredFontFamily(fontKey, faces);
        }

        existing?.Dispose();
    }

    /// <summary>从本地静态字体文件（.ttf / .otf / .ttc）读取字节并注册逻辑字体键。</summary>
    public void RegisterFontFromFiles(
        string fontKey,
        string primaryFilePath,
        IEnumerable<string>? fallbackFilePaths = null)
    {
        var primaryBytes = File.ReadAllBytes(primaryFilePath);
        var fallbacks = fallbackFilePaths?
            .Select(path => (Path.GetFileName(path), File.ReadAllBytes(path)))
            .ToList();

        RegisterFont(fontKey, primaryBytes, Path.GetFileName(primaryFilePath), fallbacks);
    }

    /// <summary>尝试按逻辑字体键获取已注册的字体族。</summary>
    public bool TryGetFamily(string fontKey, out RegisteredFontFamily? family)
    {
        lock (_sync)
        {
            return _families.TryGetValue(fontKey, out family);
        }
    }

    /// <summary>释放注册表内全部字体族及其原生句柄。</summary>
    public void Dispose()
    {
        List<RegisteredFontFamily> families;
        lock (_sync)
        {
            families = [.. _families.Values];
            _families.Clear();
        }

        foreach (var family in families)
        {
            family.Dispose();
        }
    }
}
