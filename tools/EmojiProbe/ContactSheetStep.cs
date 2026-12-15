using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using OnScreenKeyboard.EmojiRendering;

namespace EmojiProbe;

/// <summary>
/// Step 2: renders every <see cref="Sample"/> through <see cref="ColorEmojiRenderer"/>, checks the pixels
/// (colour, centring, nothing cut off, <c>IsSingleGlyph</c> as expected) and writes a contact sheet PNG.
/// </summary>
/// <remarks>
/// The sheet is composed by WPF from <c>BitmapSource.Create(..., PixelFormats.Pbgra32, ...)</c> images, so
/// it also shows that the bitmaps arrive intact on the path the keyboard app will use.
/// </remarks>
internal static class ContactSheetStep
{
    private const int EmojiSize = 64;
    private const int Columns = 8;
    private const int Pitch = 96;
    private const int Margin = 16;
    private const int LabelHeight = 14;
    private const int CheckerSize = 8;

    /// <summary>At least this many of the supported samples must contain coloured pixels.</summary>
    private const int MinColouredSamples = 40;

    private static readonly int[] LadderSizes = [16, 20, 24, 32, 40, 48, 64, 96, 128];
    private static readonly Typeface LabelTypeface = new("Segoe UI");
    private static readonly Brush LightTile = Frozen(0xFF, 0xFF, 0xFF);
    private static readonly Brush LightTileAlternate = Frozen(0xE2, 0xE6, 0xEA);
    private static readonly Brush DarkTile = Frozen(0x20, 0x20, 0x20);
    private static readonly Brush DarkTileAlternate = Frozen(0x30, 0x30, 0x30);
    private static readonly Brush PageBrush = Frozen(0xF6, 0xF6, 0xF6);
    private static readonly Brush TextBrush = Frozen(0x20, 0x20, 0x20);
    private static readonly Brush UnsupportedTextBrush = Frozen(0xC0, 0x20, 0x20);

    /// <summary>Runs the step and writes <c>contact-sheet.png</c>.</summary>
    /// <returns><see langword="true"/> when every check passed.</returns>
    public static bool Run(string outputDirectory)
    {
        Console.WriteLine($"== Step 2: contact sheet, {Sample.All.Count} emoji at {EmojiSize} px through ColorEmojiRenderer ==");
        Console.WriteLine($"  {"label",-14} {"single",-6} {"expect",-8} {"coloured",8} {"inked",6}   margins L/T/R/B   code points");

        using ColorEmojiRenderer renderer = new();
        int rows = (Sample.All.Count + Columns - 1) / Columns;
        int ladderTop = Margin + (rows * Pitch);
        int darkTop = ladderTop + LadderSizes.Max() + LabelHeight + 24;
        int width = Margin + (Columns * Pitch);
        int height = darkTop + Pitch;

        int mismatches = 0;
        int cutOff = 0;
        int offCentre = 0;
        int colouredSamples = 0;

        DrawingVisual visual = new();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.NearestNeighbor);
        RenderOptions.SetEdgeMode(visual, EdgeMode.Aliased);
        using (DrawingContext context = visual.RenderOpen())
        {
            context.DrawRectangle(PageBrush, null, new Rect(0, 0, width, height));

            // The grid: every sample at 64 px on a light checkerboard, which shows the transparent parts.
            for (int index = 0; index < Sample.All.Count; index++)
            {
                Sample sample = Sample.All[index];
                bool single = renderer.IsSingleGlyph(sample.Text);
                EmojiBitmap bitmap = renderer.Render(sample.Text, EmojiSize);
                PixelStats stats = PixelStats.Measure(bitmap.Pixels, bitmap.Width, bitmap.Height, bitmap.Stride);

                bool asExpected = single == sample.ExpectSingleGlyph;
                mismatches += asExpected ? 0 : 1;
                cutOff += stats.TouchesEdge ? 1 : 0;
                offCentre += stats.IsCentred ? 0 : 1;
                colouredSamples += sample.ExpectSingleGlyph && stats.Coloured > 0 ? 1 : 0;

                string flags = (stats.TouchesEdge ? " CUT-OFF" : string.Empty) + (stats.IsCentred ? string.Empty : " OFF-CENTRE");
                Console.WriteLine(
                    $"  {sample.Label,-14} {(single ? "yes" : "no"),-6} {(asExpected ? "ok" : "MISMATCH"),-8} {stats.Coloured,8} {stats.Inked,6}   " +
                    $"{stats.Left,2}/{stats.Top,2}/{stats.Right,2}/{stats.Bottom,2}{flags,-20} {sample.CodePoints}");

                int x = Margin + ((index % Columns) * Pitch);
                int y = Margin + ((index / Columns) * Pitch);
                DrawCell(context, bitmap, x, y, LightTile, LightTileAlternate);
                DrawLabel(context, sample.Label, x, y + EmojiSize + 2, single ? TextBrush : UnsupportedTextBrush);
            }

            // The size ladder: one composed emoji (the ZWJ family) from 16 to 128 px.
            Sample ladderSample = Sample.All.First(sample => sample.Label == "family ZWJ");
            int ladderX = Margin;
            foreach (int size in LadderSizes)
            {
                EmojiBitmap bitmap = renderer.Render(ladderSample.Text, size);
                PixelStats stats = PixelStats.Measure(bitmap.Pixels, bitmap.Width, bitmap.Height, bitmap.Stride);
                cutOff += stats.TouchesEdge ? 1 : 0;
                offCentre += stats.IsCentred ? 0 : 1;
                Console.WriteLine(
                    $"  size ladder {size,4} px: coloured {stats.Coloured,6}, margins {stats.Left}/{stats.Top}/{stats.Right}/{stats.Bottom}" +
                    (stats.TouchesEdge ? " CUT-OFF" : string.Empty) + (stats.IsCentred ? string.Empty : " OFF-CENTRE"));

                DrawCell(context, bitmap, ladderX, ladderTop, LightTile, LightTileAlternate);
                DrawLabel(context, $"{size} px", ladderX, ladderTop + size + 2, TextBrush);
                ladderX += Math.Max(size, 40) + 12;
            }

            // The dark row: the first samples of the last grid row and a few others with a white foreground,
            // as a dark keyboard theme would draw glyphs that have no colour of their own.
            string[] darkLabels = ["unassigned", "private use", "flag DK", "heart no VS", "(c) VS16", "skull VS16", "keycap 1", "grinning"];
            for (int index = 0; index < darkLabels.Length; index++)
            {
                Sample sample = Sample.All.First(candidate => candidate.Label == darkLabels[index]);
                EmojiBitmap bitmap = renderer.Render(sample.Text, EmojiSize, 0xFFFFFFFF);
                int x = Margin + (index * Pitch);
                DrawCell(context, bitmap, x, darkTop, DarkTile, DarkTileAlternate);
                DrawLabel(context, sample.Label + " (white)", x, darkTop + EmojiSize + 2, TextBrush);
            }
        }

        Png.Save(Png.Rasterize(visual, width, height), Path.Combine(outputDirectory, "contact-sheet.png"));

        int supported = Sample.All.Count(sample => sample.ExpectSingleGlyph);
        Console.WriteLine($"  coloured: {colouredSamples} of the {supported} supported samples contain coloured pixels (need {MinColouredSamples})");
        Console.WriteLine($"  IsSingleGlyph mismatches: {mismatches}, cut off: {cutOff}, off-centre: {offCentre}");
        Console.WriteLine($"  -> contact-sheet.png ({width} x {height})");

        bool passed = mismatches == 0 && cutOff == 0 && offCentre == 0 && colouredSamples >= MinColouredSamples;
        Console.WriteLine(passed ? "  RESULT: PASS" : "  RESULT: FAIL");
        Console.WriteLine();
        return passed;
    }

    /// <summary>Draws a checkerboard the size of the bitmap with its top-left corner at (x, y), then the bitmap 1:1 on top.</summary>
    private static void DrawCell(DrawingContext context, EmojiBitmap bitmap, int x, int y, Brush tile, Brush alternateTile)
    {
        context.DrawRectangle(tile, null, new Rect(x, y, bitmap.Width, bitmap.Height));
        for (int tileY = 0; tileY < bitmap.Height; tileY += CheckerSize)
        {
            for (int tileX = (tileY / CheckerSize % 2) * CheckerSize; tileX < bitmap.Width; tileX += 2 * CheckerSize)
            {
                Rect square = new(x + tileX, y + tileY, Math.Min(CheckerSize, bitmap.Width - tileX), Math.Min(CheckerSize, bitmap.Height - tileY));
                context.DrawRectangle(alternateTile, null, square);
            }
        }

        context.DrawImage(Png.ToBitmapSource(bitmap), new Rect(x, y, bitmap.Width, bitmap.Height));
    }

    private static void DrawLabel(DrawingContext context, string text, int x, int y, Brush brush)
    {
        FormattedText label = new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, LabelTypeface, 10, brush, 1.0);
        context.DrawText(label, new Point(x, y));
    }

    private static SolidColorBrush Frozen(byte red, byte green, byte blue)
    {
        SolidColorBrush brush = new(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }
}
