using System.Runtime.InteropServices;
using SkiaSharp;

namespace TenonReport.Engine.Fonts;

internal static class HarfBuzzFontSubsetter
{
    private const string HarfBuzzLib = "libHarfBuzzSharp";

    static HarfBuzzFontSubsetter()
    {
        // 通过 HarfBuzzSharp 程序集位置解析同平台原生库 libHarfBuzzSharp（避免跨平台名称/路径差异）。
        NativeLibrary.SetDllImportResolver(typeof(HarfBuzzFontSubsetter).Assembly, static (libraryName, _, searchPath) =>
        {
            if (string.Equals(libraryName, HarfBuzzLib, StringComparison.Ordinal) &&
                NativeLibrary.TryLoad(libraryName, typeof(HarfBuzzSharp.Face).Assembly, searchPath, out var handle))
            {
                return handle;
            }

            return IntPtr.Zero;
        });
    }

    public static SKTypeface CreateSubsetTypeface(RegisteredFontFace sourceFace, IEnumerable<int> usedCodePoints)
    {
        ArgumentNullException.ThrowIfNull(sourceFace);
        ArgumentNullException.ThrowIfNull(usedCodePoints);

        var input = hb_subset_input_create_or_fail();
        if (input == IntPtr.Zero)
        {
            throw new InvalidOperationException("无法创建 HarfBuzz 字体子集化输入上下文。");
        }

        IntPtr subsetFace = IntPtr.Zero;
        IntPtr subsetBlob = IntPtr.Zero;

        try
        {
            var unicodeSet = hb_subset_input_unicode_set(input);
            // 始终保留半角空格（U+0020），避免仅含标点或空白测量的子集字体缺失空格度量信息。
            hb_set_add(unicodeSet, 0x20u);

            foreach (var cp in usedCodePoints)
            {
                if (cp > 0)
                {
                    hb_set_add(unicodeSet, (uint)cp);
                }
            }

            subsetFace = hb_subset_or_fail(sourceFace.HarfBuzzFace.Handle, input);
            if (subsetFace == IntPtr.Zero)
            {
                throw new InvalidOperationException($"无法对字体 '{sourceFace.SourceName}' 执行 HarfBuzz 子集化。");
            }

            subsetBlob = hb_face_reference_blob(subsetFace);
            if (subsetBlob == IntPtr.Zero)
            {
                throw new InvalidOperationException($"字体 '{sourceFace.SourceName}' 子集化未返回有效字体流。");
            }

            var dataPtr = hb_blob_get_data(subsetBlob, out var length);
            if (dataPtr == IntPtr.Zero || length == 0)
            {
                throw new InvalidOperationException($"字体 '{sourceFace.SourceName}' 子集化产出字节为空。");
            }

            var subsetBytes = new byte[length];
            Marshal.Copy(dataPtr, subsetBytes, 0, (int)length);

            using var skData = SKData.CreateCopy(subsetBytes);
            return SKTypeface.FromData(skData)
                ?? throw new InvalidOperationException($"Skia 无法加载子集化后的字体 '{sourceFace.SourceName}'。");
        }
        finally
        {
            // 按引用依赖逆序释放原生指针：blob -> face -> subset input。
            if (subsetBlob != IntPtr.Zero)
            {
                hb_blob_destroy(subsetBlob);
            }

            if (subsetFace != IntPtr.Zero)
            {
                hb_face_destroy(subsetFace);
            }

            hb_subset_input_destroy(input);
        }
    }

    [DllImport(HarfBuzzLib, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr hb_subset_input_create_or_fail();

    [DllImport(HarfBuzzLib, CallingConvention = CallingConvention.Cdecl)]
    private static extern void hb_subset_input_destroy(IntPtr input);

    [DllImport(HarfBuzzLib, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr hb_subset_input_unicode_set(IntPtr input);

    [DllImport(HarfBuzzLib, CallingConvention = CallingConvention.Cdecl)]
    private static extern void hb_set_add(IntPtr set, uint codepoint);

    [DllImport(HarfBuzzLib, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr hb_subset_or_fail(IntPtr sourceFace, IntPtr input);

    [DllImport(HarfBuzzLib, CallingConvention = CallingConvention.Cdecl)]
    private static extern void hb_face_destroy(IntPtr face);

    [DllImport(HarfBuzzLib, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr hb_face_reference_blob(IntPtr face);

    [DllImport(HarfBuzzLib, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr hb_blob_get_data(IntPtr blob, out uint length);

    [DllImport(HarfBuzzLib, CallingConvention = CallingConvention.Cdecl)]
    private static extern void hb_blob_destroy(IntPtr blob);
}
