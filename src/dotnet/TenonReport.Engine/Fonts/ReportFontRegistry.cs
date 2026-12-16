using System.Security.Cryptography;
using HarfBuzzSharp;
using SkiaSharp;

namespace TenonReport.Engine.Fonts;

public sealed class RegisteredFontFace : IDisposable
{
    public string SourceName { get; }
    public string Sha256 { get; }
    public int ByteLength { get; }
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

        var pinnedBytes = GC.AllocateArray<byte>(fontBytes.Length, pinned: true);
        System.Buffer.BlockCopy(fontBytes, 0, pinnedBytes, 0, fontBytes.Length);
        var handle = System.Runtime.InteropServices.GCHandle.Alloc(pinnedBytes, System.Runtime.InteropServices.GCHandleType.Pinned);
        HarfBuzzBlob = new Blob(handle.AddrOfPinnedObject(), pinnedBytes.Length, MemoryMode.ReadOnly, () => handle.Free());
        HarfBuzzFace = new Face(HarfBuzzBlob, 0);
        UnitsPerEm = HarfBuzzFace.UnitsPerEm > 0 ? HarfBuzzFace.UnitsPerEm : 1000;
        HarfBuzzFont = new Font(HarfBuzzFace);
        HarfBuzzFont.SetScale(UnitsPerEm, UnitsPerEm);
    }

    public bool HasGlyph(int codePoint)
    {
        return HarfBuzzFont.TryGetGlyph((uint)codePoint, out var glyph) && glyph != 0;
    }

    public void Dispose()
    {
        HarfBuzzFont.Dispose();
        HarfBuzzFace.Dispose();
        HarfBuzzBlob.Dispose();
        Typeface.Dispose();
    }
}

public sealed class RegisteredFontFamily : IDisposable
{
    public string FontKey { get; }
    public IReadOnlyList<RegisteredFontFace> Faces { get; }

    public RegisteredFontFamily(string fontKey, IReadOnlyList<RegisteredFontFace> faces)
    {
        FontKey = fontKey;
        Faces = faces;
    }

    public void Dispose()
    {
        foreach (var face in Faces)
        {
            face.Dispose();
        }
    }
}

public sealed class ReportFontRegistry : IDisposable
{
    private readonly Dictionary<string, RegisteredFontFamily> _families = new(StringComparer.Ordinal);

    public void RegisterFont(
        string fontKey,
        byte[] primaryFontBytes,
        string primarySourceName = "primary-font",
        IEnumerable<(string SourceName, byte[] Bytes)>? fallbackFonts = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fontKey);

        var faces = new List<RegisteredFontFace>
        {
            new(primarySourceName, primaryFontBytes)
        };

        if (fallbackFonts is not null)
        {
            foreach (var (sourceName, bytes) in fallbackFonts)
            {
                faces.Add(new RegisteredFontFace(sourceName, bytes));
            }
        }

        if (_families.TryGetValue(fontKey, out var existing))
        {
            existing.Dispose();
        }

        _families[fontKey] = new RegisteredFontFamily(fontKey, faces);
    }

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

    public bool TryGetFamily(string fontKey, out RegisteredFontFamily? family)
    {
        return _families.TryGetValue(fontKey, out family);
    }

    public void Dispose()
    {
        foreach (var family in _families.Values)
        {
            family.Dispose();
        }
        _families.Clear();
    }
}
