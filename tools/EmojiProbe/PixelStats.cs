namespace EmojiProbe;

/// <summary>
/// What a block of premultiplied BGRA pixels contains: how many pixels are really coloured, how many are
/// drawn at all, and how far the drawing stays away from each edge.
/// </summary>
/// <param name="Coloured">Pixels whose red, green and blue values lie more than <see cref="ColourThreshold"/> apart.</param>
/// <param name="Inked">Pixels that are not fully transparent.</param>
/// <param name="Left">Empty pixel columns left of the drawing.</param>
/// <param name="Top">Empty pixel rows above the drawing.</param>
/// <param name="Right">Empty pixel columns right of the drawing.</param>
/// <param name="Bottom">Empty pixel rows below the drawing.</param>
internal readonly record struct PixelStats(int Coloured, int Inked, int Left, int Top, int Right, int Bottom)
{
    /// <summary>
    /// A pixel counts as coloured when its largest and smallest colour channel differ by more than this;
    /// greys, black and white never do.
    /// </summary>
    public const int ColourThreshold = 24;

    /// <summary>The drawing reaches an edge of the bitmap, so part of it may be missing.</summary>
    public bool TouchesEdge => Inked > 0 && (Left == 0 || Top == 0 || Right == 0 || Bottom == 0);

    /// <summary>The drawing sits in the middle of the bitmap, give or take the one pixel an odd margin leaves over.</summary>
    public bool IsCentred => Inked > 0 && Math.Abs(Left - Right) <= 1 && Math.Abs(Top - Bottom) <= 1;

    /// <summary>Measures a bitmap of 32-bit BGRA pixels.</summary>
    public static PixelStats Measure(ReadOnlySpan<byte> pixels, int width, int height, int stride)
    {
        int coloured = 0;
        int inked = 0;
        int minX = width;
        int maxX = -1;
        int minY = height;
        int maxY = -1;

        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<byte> row = pixels.Slice(y * stride, width * 4);
            for (int x = 0; x < width; x++)
            {
                byte blue = row[x * 4];
                byte green = row[(x * 4) + 1];
                byte red = row[(x * 4) + 2];
                byte alpha = row[(x * 4) + 3];
                if (alpha == 0)
                {
                    continue;
                }

                inked++;
                minX = Math.Min(minX, x);
                maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y);
                maxY = Math.Max(maxY, y);

                int highest = Math.Max(red, Math.Max(green, blue));
                int lowest = Math.Min(red, Math.Min(green, blue));
                if (highest - lowest > ColourThreshold)
                {
                    coloured++;
                }
            }
        }

        return inked == 0
            ? new PixelStats(0, 0, width, height, width, height)
            : new PixelStats(coloured, inked, minX, minY, width - 1 - maxX, height - 1 - maxY);
    }
}
