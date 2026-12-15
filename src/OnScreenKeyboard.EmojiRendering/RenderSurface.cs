using OnScreenKeyboard.EmojiRendering.Interop;

namespace OnScreenKeyboard.EmojiRendering;

/// <summary>
/// The square scratch bitmap emoji are drawn on before the inked part is copied out: a WIC bitmap, the
/// Direct2D render target that draws into it and the brush for glyphs without colour layers.
/// </summary>
/// <remarks>Not thread-safe; <see cref="ColorEmojiRenderer"/> only touches it while holding its lock.</remarks>
internal sealed class RenderSurface : IDisposable
{
    private nint _bitmap;
    private nint _renderTarget;
    private nint _brush;

    /// <summary>Creates a transparent surface of <paramref name="size"/> by <paramref name="size"/> pixels.</summary>
    /// <param name="direct2DFactory">An <c>ID2D1Factory</c>.</param>
    /// <param name="imagingFactory">An <c>IWICImagingFactory</c>.</param>
    /// <param name="size">Width and height in pixels.</param>
    public RenderSurface(nint direct2DFactory, nint imagingFactory, int size)
    {
        Size = size;
        try
        {
            _bitmap = Wic.CreateBitmap(imagingFactory, size, size);
            _renderTarget = Direct2D.CreateWicBitmapRenderTarget(direct2DFactory, _bitmap);
            _brush = Direct2D.CreateSolidColorBrush(_renderTarget);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Width and height of the surface in pixels.</summary>
    public int Size { get; }

    /// <summary>
    /// Clears the surface and draws <paramref name="textLayout"/> (an <c>IDWriteTextLayout</c>) with its
    /// origin at (<paramref name="originX"/>, <paramref name="originY"/>).
    /// </summary>
    /// <param name="textLayout">The layout to draw.</param>
    /// <param name="originX">Horizontal position of the layout origin in pixels.</param>
    /// <param name="originY">Vertical position of the layout origin in pixels.</param>
    /// <param name="foregroundArgb">Colour (0xAARRGGBB) for glyphs and glyph layers that have no colour of their own.</param>
    /// <returns>
    /// <see langword="false"/> when Direct2D reported <c>D2DERR_RECREATE_TARGET</c>: this surface is then
    /// unusable and the caller has to replace it. Any other failure throws.
    /// </returns>
    public bool TryDraw(nint textLayout, float originX, float originY, uint foregroundArgb)
    {
        Direct2D.SetBrushColor(_brush, foregroundArgb);
        int hr = Direct2D.DrawTextLayout(_renderTarget, textLayout, originX, originY, _brush);
        if (hr == Direct2D.RecreateTarget)
        {
            return false;
        }

        Com.ThrowIfFailed(hr, "ID2D1RenderTarget::EndDraw");
        return true;
    }

    /// <summary>Gives read access to the pixels drawn last. Dispose the result before drawing again.</summary>
    public unsafe SurfacePixels LockPixels()
    {
        nint bitmapLock = Wic.LockForRead(_bitmap, Size, Size, out byte* data, out int stride);
        return new SurfacePixels(bitmapLock, data, stride, Size);
    }

    /// <summary>Releases the brush, the render target and the bitmap.</summary>
    public void Dispose()
    {
        Com.Release(ref _brush);
        Com.Release(ref _renderTarget);
        Com.Release(ref _bitmap);
    }
}
