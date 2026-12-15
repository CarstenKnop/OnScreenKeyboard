using System.Diagnostics;
using OnScreenKeyboard.EmojiRendering;

namespace EmojiProbe;

/// <summary>
/// Step 3: measures how long the renderer takes per emoji, both for emoji it has drawn before (the
/// samples in turn) and for emoji it draws for the first time, which is what an emoji picker mostly does.
/// </summary>
internal static class BenchmarkStep
{
    private const int Renders = 500;
    private const int HeadlineSize = 64;
    private const int FirstTimeEmoji = 100;
    private static readonly int[] OtherSizes = [24, 32, 48, 128];

    /// <summary>Runs the step and prints the timings.</summary>
    /// <returns><see langword="true"/>: timings are reported, not judged.</returns>
    public static bool Run()
    {
        Console.WriteLine($"== Step 3: render time; {Renders} renders cycling through the {Sample.All.Count} samples, and {FirstTimeEmoji} first-time renders ==");

        Stopwatch watch = Stopwatch.StartNew();
        using ColorEmojiRenderer renderer = new();
        double construction = watch.Elapsed.TotalMilliseconds;

        watch.Restart();
        renderer.Render(Sample.All[0].Text, HeadlineSize);
        double firstRender = watch.Elapsed.TotalMilliseconds;
        Console.WriteLine($"  constructor: {construction:F2} ms, very first render (Direct2D start-up included): {firstRender:F2} ms");

        double headline = AverageRenderMilliseconds(renderer, HeadlineSize);
        Console.WriteLine($"  AVERAGE at {HeadlineSize} px over {Renders} renders: {headline:F3} ms per emoji (each sample drawn before)");
        foreach (int size in OtherSizes)
        {
            Console.WriteLine($"  average at {size,3} px over {Renders} renders: {AverageRenderMilliseconds(renderer, size):F3} ms per emoji");
        }

        HashSet<string> samples = [.. Sample.All.Select(sample => sample.Text)];
        IReadOnlyList<string> unseen = EmojiCandidates.Find(renderer, FirstTimeEmoji, samples).Emoji;
        watch.Restart();
        foreach (string emoji in unseen)
        {
            renderer.Render(emoji, HeadlineSize);
        }

        Console.WriteLine(
            $"  FIRST-TIME renders at {HeadlineSize} px: {watch.Elapsed.TotalMilliseconds / unseen.Count:F2} ms per emoji " +
            $"(average over {unseen.Count} emoji this renderer had not drawn)");

        watch.Restart();
        for (int index = 0; index < Renders; index++)
        {
            renderer.IsSingleGlyph(Sample.All[index % Sample.All.Count].Text);
        }

        Console.WriteLine($"  IsSingleGlyph: {watch.Elapsed.TotalMilliseconds / Renders:F4} ms per call");
        Console.WriteLine();
        return true;
    }

    private static double AverageRenderMilliseconds(ColorEmojiRenderer renderer, int pixelSize)
    {
        // Untimed passes first, so that surface creation, JIT compilation and Direct2D's cache are out of the
        // way. Two of them: the renderer may start a new Direct2D factory during the first (it does so every
        // 128 different emoji and sizes), and the second puts every sample in the new factory's cache.
        for (int pass = 0; pass < 2; pass++)
        {
            foreach (Sample sample in Sample.All)
            {
                renderer.Render(sample.Text, pixelSize);
            }
        }

        Stopwatch watch = Stopwatch.StartNew();
        for (int index = 0; index < Renders; index++)
        {
            renderer.Render(Sample.All[index % Sample.All.Count].Text, pixelSize);
        }

        return watch.Elapsed.TotalMilliseconds / Renders;
    }
}
