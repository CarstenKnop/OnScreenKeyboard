using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EmojiProbe;

/// <summary>
/// Step 1: measures what plain WPF text rendering does with Segoe UI Emoji. A <see cref="TextBlock"/> is
/// laid out and drawn off-screen with <see cref="RenderTargetBitmap"/>, and the coloured pixels are counted.
/// </summary>
internal static class WpfPlainStep
{
    /// <summary>Grinning face, party popper, red heart, flag of Denmark, thumbs up with skin tone, rainbow.</summary>
    private const string Text = "\U0001F600\U0001F389\u2764\uFE0F\U0001F1E9\U0001F1F0\U0001F44D\U0001F3FD\U0001F308";

    /// <summary>Runs the step and writes <c>wpf-plain.png</c> and <c>wpf-plain-red-control.png</c>.</summary>
    /// <returns><see langword="true"/>: the measurement itself always succeeds; its outcome is printed.</returns>
    public static bool Run(string outputDirectory)
    {
        Console.WriteLine("== Step 1: plain WPF TextBlock, Segoe UI Emoji, FontSize 48, RenderTargetBitmap ==");

        // The default black foreground is the measurement. The red foreground is the control: it proves
        // that the counter does see colour when WPF draws some.
        int coloured = Measure(Brushes.Black, Path.Combine(outputDirectory, "wpf-plain.png"));
        int control = Measure(Brushes.Red, Path.Combine(outputDirectory, "wpf-plain-red-control.png"));

        Console.WriteLine($"  black foreground: {coloured} coloured pixels  -> wpf-plain.png");
        Console.WriteLine($"  red foreground (control): {control} coloured pixels  -> wpf-plain-red-control.png");
        Console.WriteLine(coloured == 0
            ? "  RESULT: plain WPF renders the emoji font MONOCHROME (no coloured pixel at all)."
            : "  RESULT: plain WPF renders the emoji font IN COLOUR.");
        Console.WriteLine();
        return true;
    }

    private static int Measure(Brush foreground, string path)
    {
        TextBlock block = new()
        {
            Text = Text,
            FontFamily = new FontFamily("Segoe UI Emoji"),
            FontSize = 48,
            Foreground = foreground,
            Background = Brushes.White,
            Padding = new Thickness(8),
        };

        block.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        block.Arrange(new Rect(block.DesiredSize));
        block.UpdateLayout();

        int width = (int)Math.Ceiling(block.DesiredSize.Width);
        int height = (int)Math.Ceiling(block.DesiredSize.Height);
        RenderTargetBitmap bitmap = Png.Rasterize(block, width, height);
        Png.Save(bitmap, path);

        return PixelStats.Measure(Png.CopyPixels(bitmap), width, height, width * 4).Coloured;
    }
}
