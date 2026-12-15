using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OnScreenKeyboard.EmojiRendering;

namespace EmojiProbe;

/// <summary>The WPF bitmap plumbing the probe steps share.</summary>
internal static class Png
{
    /// <summary>
    /// Turns a rendered emoji into a WPF image, exactly the way the keyboard app is meant to do it.
    /// </summary>
    public static BitmapSource ToBitmapSource(EmojiBitmap bitmap)
    {
        BitmapSource source = BitmapSource.Create(
            bitmap.Width, bitmap.Height, 96, 96, PixelFormats.Pbgra32, null, bitmap.Pixels, bitmap.Stride);
        source.Freeze();
        return source;
    }

    /// <summary>Draws <paramref name="visual"/> off-screen into a bitmap of the given size; no window is involved.</summary>
    public static RenderTargetBitmap Rasterize(Visual visual, int width, int height)
    {
        RenderTargetBitmap bitmap = new(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>Copies the pixels of a 32-bit bitmap into a new array with a stride of <c>width * 4</c> bytes.</summary>
    public static byte[] CopyPixels(BitmapSource bitmap)
    {
        byte[] pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
        return pixels;
    }

    /// <summary>Writes <paramref name="bitmap"/> to a PNG file, replacing an existing one.</summary>
    public static void Save(BitmapSource bitmap, string path)
    {
        PngBitmapEncoder encoder = new();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using FileStream stream = File.Create(path);
        encoder.Save(stream);
    }
}
