using System.Runtime.InteropServices;

namespace OnScreenKeyboard.EmojiRendering.Interop;

/// <summary>
/// Hand-written bindings for the part of DirectWrite the emoji renderer uses.
/// </summary>
/// <remarks>
/// Vtable slot numbers were taken from the Windows SDK 10.0.26100.0 headers <c>dwrite.h</c> and
/// <c>dwrite_2.h</c>: slots 0-2 are <c>IUnknown</c>, then every base interface's methods in declaration
/// order, then the interface's own. None of the interfaces used here declares two overloads of one name
/// inside the same interface, so declaration order is vtable order.
/// </remarks>
internal static unsafe partial class DirectWrite
{
    // IDWriteFactory (dwrite.h), slots 3-23.
    private const int FactoryGetSystemFontCollection = 3;
    private const int FactoryCreateTextFormat = 15;
    private const int FactoryCreateTextLayout = 18;

    // IDWriteFactory2 : IDWriteFactory1 : IDWriteFactory (dwrite_2.h), slots 26-30.
    private const int Factory2CreateFontFallbackBuilder = 27;

    // IDWriteFontCollection (dwrite.h), slots 3-6.
    private const int FontCollectionFindFamilyName = 5;

    // IDWriteFontFallbackBuilder (dwrite_2.h), slots 3-5.
    private const int FontFallbackBuilderCreateFontFallback = 5;

    // IDWriteTextFormat (dwrite.h), slots 3-27.
    private const int TextFormatSetWordWrapping = 5;

    // IDWriteTextFormat1 : IDWriteTextFormat (dwrite_2.h), slots 28-35.
    private const int TextFormat1SetFontFallback = 34;

    // IDWriteTextLayout : IDWriteTextFormat (dwrite.h), slots 28-66.
    private const int TextLayoutSetFontSize = 35;
    private const int TextLayoutDraw = 58;
    private const int TextLayoutGetOverhangMetrics = 61;
    private const int TextLayoutGetClusterMetrics = 62;

    private const int FactoryTypeShared = 0;    // DWRITE_FACTORY_TYPE_SHARED
    private const int FontWeightNormal = 400;   // DWRITE_FONT_WEIGHT_NORMAL
    private const int FontStyleNormal = 0;      // DWRITE_FONT_STYLE_NORMAL
    private const int FontStretchNormal = 5;    // DWRITE_FONT_STRETCH_NORMAL
    private const int WordWrappingNoWrap = 1;   // DWRITE_WORD_WRAPPING_NO_WRAP

    /// <summary>Texts up to this many UTF-16 code units get their cluster metrics on the stack.</summary>
    private const int StackClusterLimit = 64;

    private static readonly Guid Factory2Id = new("0439fc60-ca44-4994-8dee-3a9af7b732ec");
    private static readonly Guid TextFormat1Id = new("5f174b49-0d8b-4cfb-8bca-f1cce9d06c67");

    /// <summary><c>DWRITE_OVERHANG_METRICS</c>: how far the ink reaches outside the layout box on each side.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct OverhangMetrics
    {
        public float Left;
        public float Top;
        public float Right;
        public float Bottom;
    }

    /// <summary><c>DWRITE_GLYPH_RUN</c>, as handed to <c>IDWriteTextRenderer::DrawGlyphRun</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct GlyphRun
    {
        public nint FontFace;
        public float FontEmSize;
        public uint GlyphCount;
        public ushort* GlyphIndices;
        public float* GlyphAdvances;
        public void* GlyphOffsets;
        public int IsSideways;
        public uint BidiLevel;
    }

    /// <summary><c>DWRITE_CLUSTER_METRICS</c>; the five one-bit flags share <see cref="Flags"/>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ClusterMetrics
    {
        public float Width;
        public ushort Length;
        public ushort Flags;
    }

    /// <summary><c>DWRITE_TEXT_RANGE</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct TextRange
    {
        public uint StartPosition;
        public uint Length;
    }

    [LibraryImport("dwrite.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int DWriteCreateFactory(int factoryType, Guid* interfaceId, nint* factory);

    /// <summary>Gets a reference to the process-wide shared DirectWrite factory as <c>IDWriteFactory2</c>.</summary>
    public static nint CreateFactory()
    {
        Guid interfaceId = Factory2Id;
        nint factory;
        Com.ThrowIfFailed(DWriteCreateFactory(FactoryTypeShared, &interfaceId, &factory), nameof(DWriteCreateFactory));
        return factory;
    }

    /// <summary>Tells whether the system font collection has a family called <paramref name="familyName"/>.</summary>
    public static bool FontFamilyExists(nint factory, string familyName)
    {
        nint collection;
        int hr = ((delegate* unmanaged[Stdcall, MemberFunction]<nint, nint*, int, int>)Com.Slot(factory, FactoryGetSystemFontCollection))(
            factory, &collection, 0);
        Com.ThrowIfFailed(hr, "IDWriteFactory::GetSystemFontCollection");
        try
        {
            uint index;
            int exists;
            fixed (char* name = familyName)
            {
                hr = ((delegate* unmanaged[Stdcall, MemberFunction]<nint, char*, uint*, int*, int>)Com.Slot(collection, FontCollectionFindFamilyName))(
                    collection, name, &index, &exists);
            }

            Com.ThrowIfFailed(hr, "IDWriteFontCollection::FindFamilyName");
            return exists != 0;
        }
        finally
        {
            Com.Release(ref collection);
        }
    }

    /// <summary>
    /// Builds an <c>IDWriteFontFallback</c> without any mapping. A layout that uses it never substitutes
    /// another font: characters the requested font lacks come out as that font's missing glyph (index 0).
    /// </summary>
    public static nint CreateEmptyFontFallback(nint factory)
    {
        nint builder;
        int hr = ((delegate* unmanaged[Stdcall, MemberFunction]<nint, nint*, int>)Com.Slot(factory, Factory2CreateFontFallbackBuilder))(
            factory, &builder);
        Com.ThrowIfFailed(hr, "IDWriteFactory2::CreateFontFallbackBuilder");
        try
        {
            nint fallback;
            hr = ((delegate* unmanaged[Stdcall, MemberFunction]<nint, nint*, int>)Com.Slot(builder, FontFallbackBuilderCreateFontFallback))(
                builder, &fallback);
            Com.ThrowIfFailed(hr, "IDWriteFontFallbackBuilder::CreateFontFallback");
            return fallback;
        }
        finally
        {
            Com.Release(ref builder);
        }
    }

    /// <summary>
    /// Creates a single-line text format for <paramref name="familyName"/> from the system font collection
    /// that uses <paramref name="fontFallback"/> instead of the system font fallback.
    /// </summary>
    public static nint CreateTextFormat(nint factory, string familyName, float fontSize, nint fontFallback)
    {
        nint format;
        int hr;
        fixed (char* family = familyName)
        fixed (char* locale = "en-us")
        {
            hr = ((delegate* unmanaged[Stdcall, MemberFunction]<nint, char*, nint, int, int, int, float, char*, nint*, int>)Com.Slot(factory, FactoryCreateTextFormat))(
                factory, family, 0, FontWeightNormal, FontStyleNormal, FontStretchNormal, fontSize, locale, &format);
        }

        Com.ThrowIfFailed(hr, "IDWriteFactory::CreateTextFormat");
        try
        {
            hr = ((delegate* unmanaged[Stdcall, MemberFunction]<nint, int, int>)Com.Slot(format, TextFormatSetWordWrapping))(
                format, WordWrappingNoWrap);
            Com.ThrowIfFailed(hr, "IDWriteTextFormat::SetWordWrapping");

            nint format1 = Com.QueryInterface(format, TextFormat1Id, "IDWriteTextFormat1");
            try
            {
                hr = ((delegate* unmanaged[Stdcall, MemberFunction]<nint, nint, int>)Com.Slot(format1, TextFormat1SetFontFallback))(
                    format1, fontFallback);
                Com.ThrowIfFailed(hr, "IDWriteTextFormat1::SetFontFallback");
            }
            finally
            {
                Com.Release(ref format1);
            }

            return format;
        }
        catch
        {
            Com.Release(ref format);
            throw;
        }
    }

    /// <summary>
    /// Lays out <paramref name="text"/> with <paramref name="format"/> in a layout box of size zero, so the
    /// text starts at the layout origin and overhang metrics are plain offsets from that origin.
    /// </summary>
    /// <param name="factory">The DirectWrite factory.</param>
    /// <param name="text">The text; must not be empty.</param>
    /// <param name="format">The text format to copy font and paragraph settings from.</param>
    public static nint CreateTextLayout(nint factory, ReadOnlySpan<char> text, nint format)
    {
        nint layout;
        int hr;
        fixed (char* characters = text)
        {
            hr = ((delegate* unmanaged[Stdcall, MemberFunction]<nint, char*, uint, nint, float, float, nint*, int>)Com.Slot(factory, FactoryCreateTextLayout))(
                factory, characters, (uint)text.Length, format, 0f, 0f, &layout);
        }

        Com.ThrowIfFailed(hr, "IDWriteFactory::CreateTextLayout");
        return layout;
    }

    /// <summary>Changes the font size of the first <paramref name="textLength"/> UTF-16 code units of the layout.</summary>
    public static void SetFontSize(nint layout, float fontSize, int textLength)
    {
        TextRange range = new() { StartPosition = 0, Length = (uint)textLength };
        int hr = ((delegate* unmanaged[Stdcall, MemberFunction]<nint, float, TextRange, int>)Com.Slot(layout, TextLayoutSetFontSize))(
            layout, fontSize, range);
        Com.ThrowIfFailed(hr, "IDWriteTextLayout::SetFontSize");
    }

    /// <summary>Gets how far the glyph outlines reach beyond the (zero-sized) layout box.</summary>
    public static OverhangMetrics GetOverhangMetrics(nint layout)
    {
        OverhangMetrics overhangs;
        int hr = ((delegate* unmanaged[Stdcall, MemberFunction]<nint, OverhangMetrics*, int>)Com.Slot(layout, TextLayoutGetOverhangMetrics))(
            layout, &overhangs);
        Com.ThrowIfFailed(hr, "IDWriteTextLayout::GetOverhangMetrics");
        return overhangs;
    }

    /// <summary>Counts the glyph clusters of the layout that move the pen, that is, have a width above zero.</summary>
    /// <param name="layout">The text layout.</param>
    /// <param name="textLength">Length of the laid out text in UTF-16 code units.</param>
    public static int CountAdvancingClusters(nint layout, int textLength)
    {
        // A cluster covers at least one UTF-16 code unit, so textLength entries are always enough.
        Span<ClusterMetrics> clusters = textLength <= StackClusterLimit
            ? stackalloc ClusterMetrics[StackClusterLimit]
            : new ClusterMetrics[textLength];

        uint count;
        fixed (ClusterMetrics* buffer = clusters)
        {
            int hr = ((delegate* unmanaged[Stdcall, MemberFunction]<nint, ClusterMetrics*, uint, uint*, int>)Com.Slot(layout, TextLayoutGetClusterMetrics))(
                layout, buffer, (uint)clusters.Length, &count);
            Com.ThrowIfFailed(hr, "IDWriteTextLayout::GetClusterMetrics");
        }

        int advancing = 0;
        foreach (ref readonly ClusterMetrics cluster in clusters[..(int)count])
        {
            if (cluster.Width > 0f)
            {
                advancing++;
            }
        }

        return advancing;
    }

    /// <summary>
    /// Replays the layout's glyph runs into <paramref name="textRenderer"/> (an <c>IDWriteTextRenderer</c>),
    /// passing <paramref name="drawingContext"/> through to every callback.
    /// </summary>
    public static void Draw(nint layout, void* drawingContext, nint textRenderer)
    {
        int hr = ((delegate* unmanaged[Stdcall, MemberFunction]<nint, void*, nint, float, float, int>)Com.Slot(layout, TextLayoutDraw))(
            layout, drawingContext, textRenderer, 0f, 0f);
        Com.ThrowIfFailed(hr, "IDWriteTextLayout::Draw");
    }
}
