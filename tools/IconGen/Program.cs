using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace IconGen;

/// <summary>
/// Writes the app icon as an .ico file with every size Windows asks for. The picture is the one the
/// tray icon draws (TrayIcon.RenderIcon in the app): a blue keyboard with white keys. Sizes up to 64
/// are stored as plain 32-bit bitmaps, which every part of Windows reads; 256 as PNG.
/// </summary>
internal static class Program
{
    private static readonly int[] Sizes = [16, 20, 24, 32, 40, 48, 64, 256];

    [STAThread]
    private static int Main(string[] args)
    {
        string output = Path.GetFullPath(args.Length > 0 ? args[0] : Path.Combine("src", "OnScreenKeyboard.App", "app.ico"));
        if (!Directory.Exists(Path.GetDirectoryName(output)))
        {
            Console.Error.WriteLine($"Folder not found for {output}. Run from the repository root or pass the output path.");
            return 1;
        }

        List<(int Size, byte[] Data)> images = [.. Sizes.Select(size => (size, size >= 256 ? Png(Render(size)) : Dib(Render(size))))];
        using (FileStream file = File.Create(output))
        using (var writer = new BinaryWriter(file))
        {
            // ICONDIR, then one ICONDIRENTRY per image, then the images.
            writer.Write((ushort)0);
            writer.Write((ushort)1);
            writer.Write((ushort)images.Count);
            int offset = 6 + (16 * images.Count);
            foreach ((int size, byte[] data) in images)
            {
                writer.Write((byte)(size >= 256 ? 0 : size));
                writer.Write((byte)(size >= 256 ? 0 : size));
                writer.Write((byte)0);
                writer.Write((byte)0);
                writer.Write((ushort)1);
                writer.Write((ushort)32);
                writer.Write(data.Length);
                writer.Write(offset);
                offset += data.Length;
            }

            foreach ((_, byte[] data) in images)
            {
                writer.Write(data);
            }
        }

        Console.WriteLine($"Wrote {output} ({string.Join(", ", Sizes)} px).");
        return 0;
    }

    /// <summary>The same drawing as TrayIcon.RenderIcon in the app.</summary>
    private static BitmapSource Render(int pixels)
    {
        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
        {
            double s = pixels;
            var body = new Rect(s * 0.03, s * 0.19, s * 0.94, s * 0.62);
            var fill = new SolidColorBrush(Color.FromRgb(0x3B, 0x82, 0xF6));
            var edge = new Pen(new SolidColorBrush(Color.FromRgb(0x1D, 0x4E, 0xD8)), Math.Max(1, s / 32));
            dc.DrawRoundedRectangle(fill, edge, body, s * 0.12, s * 0.12);

            Brush keys = Brushes.White;
            double key = s * 0.13;
            double gap = s * 0.055;
            double left = body.Left + ((body.Width - ((key * 5) + (gap * 4))) / 2);
            for (int row = 0; row < 2; row++)
            {
                for (int column = 0; column < 5; column++)
                {
                    dc.DrawRectangle(keys, null, new Rect(left + (column * (key + gap)), body.Top + (s * 0.1) + (row * (key + gap)), key, key));
                }
            }

            dc.DrawRectangle(keys, null, new Rect(left + key + gap, body.Top + (s * 0.1) + (2 * (key + gap)), (key * 3) + (gap * 2), key * 0.8));
        }

        var bitmap = new RenderTargetBitmap(pixels, pixels, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private static byte[] Png(BitmapSource image)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    /// <summary>An icon image in the classic form: BITMAPINFOHEADER, 32-bit BGRA rows bottom-up, then the 1-bit mask.</summary>
    private static byte[] Dib(BitmapSource image)
    {
        int size = image.PixelWidth;

        // Icons use straight alpha; WPF draws premultiplied.
        var straight = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        int stride = size * 4;
        byte[] pixels = new byte[stride * size];
        straight.CopyPixels(pixels, stride, 0);

        int maskStride = ((size + 31) / 32) * 4;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(40);
        writer.Write(size);
        writer.Write(size * 2);
        writer.Write((ushort)1);
        writer.Write((ushort)32);
        writer.Write(0);
        writer.Write((stride * size) + (maskStride * size));
        writer.Write(0);
        writer.Write(0);
        writer.Write(0);
        writer.Write(0);

        for (int y = size - 1; y >= 0; y--)
        {
            writer.Write(pixels, y * stride, stride);
        }

        // Mask bit 1 = transparent (for programs that ignore the alpha channel).
        for (int y = size - 1; y >= 0; y--)
        {
            byte[] row = new byte[maskStride];
            for (int x = 0; x < size; x++)
            {
                if (pixels[(y * stride) + (x * 4) + 3] == 0)
                {
                    row[x / 8] |= (byte)(0x80 >> (x % 8));
                }
            }

            writer.Write(row);
        }

        writer.Flush();
        return stream.ToArray();
    }
}
