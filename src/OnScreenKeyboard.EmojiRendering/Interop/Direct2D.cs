using System.Runtime.InteropServices;

namespace OnScreenKeyboard.EmojiRendering.Interop;

/// <summary>
/// Hand-written bindings for the part of Direct2D the emoji renderer uses.
/// </summary>
/// <remarks>
/// Vtable slot numbers were taken from the Windows SDK 10.0.26100.0 header <c>d2d1.h</c>: slots 0-2 are
/// <c>IUnknown</c>, then every base interface's <c>STDMETHOD</c>s in declaration order, then the
/// interface's own. The overloads in that header that take references instead of pointers are inline,
/// non-virtual helpers and occupy no slot. Methods that return a structure by value are not called.
/// </remarks>
internal static unsafe partial class Direct2D
{
    /// <summary><c>D2DERR_RECREATE_TARGET</c>: the render target lost its device and must be created again.</summary>
    public const int RecreateTarget = unchecked((int)0x8899000C);

    // ID2D1Factory (d2d1.h), slots 3-16.
    private const int FactoryCreateWicBitmapRenderTarget = 13;

    // ID2D1RenderTarget : ID2D1Resource (d2d1.h), slots 4-56; slot 3 is ID2D1Resource::GetFactory.
    private const int RenderTargetCreateSolidColorBrush = 8;
    private const int RenderTargetDrawTextLayout = 28;
    private const int RenderTargetSetTextAntialiasMode = 34;
    private const int RenderTargetClear = 47;
    private const int RenderTargetBeginDraw = 48;
    private const int RenderTargetEndDraw = 49;

    // ID2D1SolidColorBrush : ID2D1Brush : ID2D1Resource (d2d1.h), slots 8-9; ID2D1Brush has 4-7.
    private const int SolidColorBrushSetColor = 8;

    private const int FactoryTypeSingleThreaded = 0;   // D2D1_FACTORY_TYPE_SINGLE_THREADED
    private const int RenderTargetTypeSoftware = 1;    // D2D1_RENDER_TARGET_TYPE_SOFTWARE
    private const int FormatB8G8R8A8Unorm = 87;        // DXGI_FORMAT_B8G8R8A8_UNORM (dxgiformat.h)
    private const int AlphaModePremultiplied = 1;      // D2D1_ALPHA_MODE_PREMULTIPLIED (dcommon.h)
    private const int TextAntialiasModeGrayscale = 2;  // D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE
    private const int DrawTextOptionsEnableColorFont = 4; // D2D1_DRAW_TEXT_OPTIONS_ENABLE_COLOR_FONT

    private static readonly Guid FactoryId = new("06152247-6f50-465a-9245-118bfd3b6007");

    /// <summary><c>D2D1_RENDER_TARGET_PROPERTIES</c> with the nested <c>D2D1_PIXEL_FORMAT</c> written out.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct RenderTargetProperties
    {
        public int Type;
        public int Format;
        public int AlphaMode;
        public float DpiX;
        public float DpiY;
        public int Usage;
        public int MinLevel;
    }

    /// <summary><c>D2D1_COLOR_F</c> (<c>D3DCOLORVALUE</c>): straight, not premultiplied, alpha.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ColorF
    {
        public float R;
        public float G;
        public float B;
        public float A;
    }

    /// <summary><c>D2D1_POINT_2F</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Point2F
    {
        public float X;
        public float Y;
    }

    [LibraryImport("d2d1.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int D2D1CreateFactory(int factoryType, Guid* interfaceId, void* factoryOptions, nint* factory);

    /// <summary>
    /// Creates a single-threaded Direct2D factory. Its objects have no thread affinity, but Direct2D does
    /// no locking for them: the caller must make sure only one thread at a time uses them.
    /// </summary>
    public static nint CreateFactory()
    {
        Guid interfaceId = FactoryId;
        nint factory;
        Com.ThrowIfFailed(D2D1CreateFactory(FactoryTypeSingleThreaded, &interfaceId, null, &factory), nameof(D2D1CreateFactory));
        return factory;
    }

    /// <summary>
    /// Creates a software render target that draws into <paramref name="wicBitmap"/> (32bppPBGRA) at 96 DPI,
    /// so one device-independent pixel is one bitmap pixel, with greyscale text antialiasing (ClearType
    /// needs an opaque background).
    /// </summary>
    public static nint CreateWicBitmapRenderTarget(nint factory, nint wicBitmap)
    {
        RenderTargetProperties properties = new()
        {
            Type = RenderTargetTypeSoftware,
            Format = FormatB8G8R8A8Unorm,
            AlphaMode = AlphaModePremultiplied,
            DpiX = 96f,
            DpiY = 96f,
        };

        nint target;
        int hr = ((delegate* unmanaged[Stdcall, MemberFunction]<nint, nint, RenderTargetProperties*, nint*, int>)Com.Slot(factory, FactoryCreateWicBitmapRenderTarget))(
            factory, wicBitmap, &properties, &target);
        Com.ThrowIfFailed(hr, "ID2D1Factory::CreateWicBitmapRenderTarget");

        ((delegate* unmanaged[Stdcall, MemberFunction]<nint, int, void>)Com.Slot(target, RenderTargetSetTextAntialiasMode))(
            target, TextAntialiasModeGrayscale);
        return target;
    }

    /// <summary>Creates an opaque black solid colour brush on <paramref name="renderTarget"/>.</summary>
    public static nint CreateSolidColorBrush(nint renderTarget)
    {
        ColorF black = new() { A = 1f };
        nint brush;
        int hr = ((delegate* unmanaged[Stdcall, MemberFunction]<nint, ColorF*, void*, nint*, int>)Com.Slot(renderTarget, RenderTargetCreateSolidColorBrush))(
            renderTarget, &black, null, &brush);
        Com.ThrowIfFailed(hr, "ID2D1RenderTarget::CreateSolidColorBrush");
        return brush;
    }

    /// <summary>Sets the brush colour from a 0xAARRGGBB value with straight alpha.</summary>
    public static void SetBrushColor(nint brush, uint argb)
    {
        ColorF color = new()
        {
            A = (argb >> 24) / 255f,
            R = ((argb >> 16) & 0xFF) / 255f,
            G = ((argb >> 8) & 0xFF) / 255f,
            B = (argb & 0xFF) / 255f,
        };

        ((delegate* unmanaged[Stdcall, MemberFunction]<nint, ColorF*, void>)Com.Slot(brush, SolidColorBrushSetColor))(brush, &color);
    }

    /// <summary>
    /// Clears the render target to transparent and draws <paramref name="textLayout"/> with its origin at
    /// (<paramref name="originX"/>, <paramref name="originY"/>), using the font's colour glyphs where it has
    /// them and <paramref name="brush"/> for everything else.
    /// </summary>
    /// <returns>The HRESULT of <c>EndDraw</c>, which reports any error of the whole drawing pass.</returns>
    public static int DrawTextLayout(nint renderTarget, nint textLayout, float originX, float originY, nint brush)
    {
        ((delegate* unmanaged[Stdcall, MemberFunction]<nint, void>)Com.Slot(renderTarget, RenderTargetBeginDraw))(renderTarget);

        // A null colour clears to transparent black.
        ((delegate* unmanaged[Stdcall, MemberFunction]<nint, ColorF*, void>)Com.Slot(renderTarget, RenderTargetClear))(renderTarget, null);

        Point2F origin = new() { X = originX, Y = originY };
        ((delegate* unmanaged[Stdcall, MemberFunction]<nint, Point2F, nint, nint, int, void>)Com.Slot(renderTarget, RenderTargetDrawTextLayout))(
            renderTarget, origin, textLayout, brush, DrawTextOptionsEnableColorFont);

        return ((delegate* unmanaged[Stdcall, MemberFunction]<nint, ulong*, ulong*, int>)Com.Slot(renderTarget, RenderTargetEndDraw))(
            renderTarget, null, null);
    }
}
