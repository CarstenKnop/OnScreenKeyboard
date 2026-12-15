namespace OnScreenKeyboard.EmojiRendering;

/// <summary>
/// A rendered emoji as a raw pixel buffer: 32 bits per pixel, byte order blue, green, red, alpha,
/// colour channels premultiplied by alpha, rows stored top-down.
/// </summary>
/// <remarks>
/// This is the layout WPF calls <c>PixelFormats.Pbgra32</c>, so the buffer can be handed to
/// <c>BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Pbgra32, null, Pixels, Stride)</c> unchanged.
/// The record does not copy <paramref name="Pixels"/>; treat the array as read-only once the bitmap is shared.
/// </remarks>
/// <param name="Width">Width of the bitmap in pixels.</param>
/// <param name="Height">Height of the bitmap in pixels.</param>
/// <param name="Stride">Number of bytes per row (<c>Width * 4</c> for bitmaps made by <see cref="ColorEmojiRenderer"/>).</param>
/// <param name="Pixels">The pixel data, <c>Stride * Height</c> bytes. Pixels outside the glyph are fully transparent (all four bytes zero).</param>
public sealed record EmojiBitmap(int Width, int Height, int Stride, byte[] Pixels);
