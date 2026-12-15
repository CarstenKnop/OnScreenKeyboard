using OnScreenKeyboard.EmojiRendering.Interop;

namespace OnScreenKeyboard.EmojiRendering;

/// <summary>The smallest rectangle that contains every pixel that is not fully transparent.</summary>
/// <param name="Left">Column of the leftmost inked pixel.</param>
/// <param name="Top">Row of the topmost inked pixel.</param>
/// <param name="Width">Width in pixels; zero when nothing was drawn.</param>
/// <param name="Height">Height in pixels; zero when nothing was drawn.</param>
internal readonly record struct InkBounds(int Left, int Top, int Width, int Height)
{
    /// <summary>Nothing was drawn at all.</summary>
    public bool IsEmpty => Width == 0;

    /// <summary>
    /// The ink reaches the border of a square surface of <paramref name="surfaceSize"/> pixels, so part of
    /// the drawing may have fallen outside it.
    /// </summary>
    public bool TouchesEdgeOf(int surfaceSize) =>
        Left == 0 || Top == 0 || Left + Width == surfaceSize || Top + Height == surfaceSize;
}

/// <summary>
/// Read access to the locked pixels of a <see cref="RenderSurface"/> (premultiplied BGRA, top-down).
/// Disposing releases the lock.
/// </summary>
internal unsafe ref struct SurfacePixels
{
    private const int BytesPerPixel = 4;

    private readonly byte* _data;
    private readonly int _stride;
    private readonly int _size;
    private nint _bitmapLock;

    /// <summary>Wraps a held <c>IWICBitmapLock</c> and takes over its reference.</summary>
    public SurfacePixels(nint bitmapLock, byte* data, int stride, int size)
    {
        _bitmapLock = bitmapLock;
        _data = data;
        _stride = stride;
        _size = size;
    }

    /// <summary>Finds the bounding box of everything that was drawn.</summary>
    public readonly InkBounds MeasureInk()
    {
        int left = _size;
        int right = -1;
        int top = -1;
        int bottom = -1;

        for (int y = 0; y < _size; y++)
        {
            // The pixels are premultiplied, so a pixel is fully transparent exactly when all 32 bits are zero.
            ReadOnlySpan<uint> row = new(_data + ((nint)y * _stride), _size);
            int first = row.IndexOfAnyExcept(0u);
            if (first < 0)
            {
                continue;
            }

            if (top < 0)
            {
                top = y;
            }

            bottom = y;
            left = Math.Min(left, first);
            right = Math.Max(right, row.LastIndexOfAnyExcept(0u));
        }

        return top < 0 ? default : new InkBounds(left, top, right - left + 1, bottom - top + 1);
    }

    /// <summary>
    /// Copies the pixels inside <paramref name="ink"/> to the middle of a square, zero-initialised bitmap of
    /// <paramref name="destinationSize"/> pixels with a stride of <c>destinationSize * 4</c> bytes. Ink that
    /// is larger than the destination is cropped evenly on both sides.
    /// </summary>
    public readonly void CopyCentered(InkBounds ink, Span<byte> destination, int destinationSize)
    {
        int width = Math.Min(ink.Width, destinationSize);
        int height = Math.Min(ink.Height, destinationSize);
        int sourceLeft = ink.Left + ((ink.Width - width) / 2);
        int sourceTop = ink.Top + ((ink.Height - height) / 2);
        int destinationLeft = (destinationSize - width) / 2;
        int destinationTop = (destinationSize - height) / 2;
        int destinationStride = destinationSize * BytesPerPixel;

        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<byte> source = new(
                _data + ((nint)(sourceTop + y) * _stride) + (sourceLeft * BytesPerPixel),
                width * BytesPerPixel);
            source.CopyTo(destination[(((destinationTop + y) * destinationStride) + (destinationLeft * BytesPerPixel))..]);
        }
    }

    /// <summary>Releases the bitmap lock.</summary>
    public void Dispose() => Com.Release(ref _bitmapLock);
}
