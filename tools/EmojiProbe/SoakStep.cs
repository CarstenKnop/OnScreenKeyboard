using System.Diagnostics;
using OnScreenKeyboard.EmojiRendering;

namespace EmojiProbe;

/// <summary>
/// Step 5: the soak. On a thread-pool thread one renderer draws 1500 different emoji twice at 64 px, 3000
/// renders in all; the private bytes of the process are reported before and after, and the second pass must
/// not add to them. Two more leak checks follow, the same renderer drawing a fixed set of emoji over and
/// over and many renderers being created, used and disposed, and the sample emoji must still come out byte
/// for byte as they did before all this.
/// </summary>
/// <remarks>
/// Private bytes of a process that renders emoji breathe: Direct2D's software renderer and the heaps take
/// and give back several megabytes at a time. A leak shows as a floor that keeps rising, so the checks
/// that take a series of measurements compare the lowest value of the later half with the lowest value of
/// the earlier half. For scale: a renderer that has drawn holds six to nine megabytes and two dozen
/// handles, a text layout that has been measured about 20 KB.
/// </remarks>
internal static class SoakStep
{
    private const int DistinctEmoji = 1500;
    private const int SoakPasses = 2;
    private const int PixelSize = 64;
    private const int AllowedHandleGrowth = 8;

    /// <summary>
    /// The second soak pass draws the same emoji as the first, so the caches are as full as they get. Direct2D
    /// factories that were not released when the renderer replaces them (every 128 emoji) would each keep
    /// their software device and cache, about 16 MB apiece.
    /// </summary>
    private const long SecondPassAllowedGrowthBytes = 16 * 1024 * 1024;

    private const int SteadyEmoji = 100;
    private const int SteadyWarmUpPasses = 10;
    private const int SteadyBlocks = 6;
    private const int SteadyPassesPerBlock = 5;

    /// <summary>
    /// A text layout leaked on every render, about 20 KB each, would raise the floor by about 30 MB
    /// between the halves of the series, whose lowest values lie 1500 renders apart.
    /// </summary>
    private const long SteadyAllowedGrowthBytes = 4 * 1024 * 1024;

    private const int LifecycleWarmUp = 30;
    private const int LifecycleBlocks = 6;
    private const int LifecyclesPerBlock = 50;

    /// <summary>A renderer leaked on every lifecycle would raise the floor by more than a gigabyte.</summary>
    private const long LifecycleAllowedGrowthBytes = 8 * 1024 * 1024;

    /// <summary>Runs the step.</summary>
    /// <returns><see langword="true"/> when every leak check passed.</returns>
    public static bool Run()
    {
        Console.WriteLine($"== Step 5: soak on a thread-pool thread, {DistinctEmoji} different emoji x {SoakPasses} = {DistinctEmoji * SoakPasses} renders at {PixelSize} px ==");
        bool passed = Task.Run(RunOnBackgroundThread).GetAwaiter().GetResult();
        Console.WriteLine(passed ? "  RESULT: PASS" : "  RESULT: FAIL");
        Console.WriteLine();
        return passed;
    }

    private static bool RunOnBackgroundThread()
    {
        Console.WriteLine($"  thread: pool={Thread.CurrentThread.IsThreadPoolThread}, apartment={Thread.CurrentThread.GetApartmentState()}");

        bool passed = true;
        using (ColorEmojiRenderer renderer = new())
        {
            byte[][] reference = RenderSamples(renderer);

            Stopwatch watch = Stopwatch.StartNew();
            EmojiCandidates.Found found = EmojiCandidates.Find(renderer, DistinctEmoji);
            Console.WriteLine($"  found {found} in {watch.Elapsed.TotalMilliseconds:F0} ms");
            if (found.Emoji.Count < DistinctEmoji)
            {
                Console.WriteLine($"  FAIL: the font supports fewer than {DistinctEmoji} of the candidates.");
                return false;
            }

            passed &= Soak(renderer, found.Emoji);
            passed &= SteadyState(renderer, [.. found.Emoji.Take(SteadyEmoji)]);

            bool unchanged = RenderSamples(renderer).Zip(reference).All(pair => pair.First.AsSpan().SequenceEqual(pair.Second));
            Console.WriteLine(
                $"  the {Sample.All.Count} samples after all this, with many Direct2D factory replacements in between: " +
                (unchanged ? "byte for byte as at the start" : "DIFFERENT from the start (FAIL)"));
            passed &= unchanged;
        }

        Console.WriteLine($"  renderer disposed:     {Snapshot.Take()}");
        passed &= Lifecycles();
        return passed;
    }

    /// <summary>The soak proper: every emoji drawn <see cref="SoakPasses"/> times, with private bytes before and after.</summary>
    private static bool Soak(ColorEmojiRenderer renderer, IReadOnlyList<string> emoji)
    {
        Snapshot before = Snapshot.Take();
        Console.WriteLine($"  before the soak:       {before}");

        List<Snapshot> afterPass = [];
        for (int pass = 1; pass <= SoakPasses; pass++)
        {
            Stopwatch watch = Stopwatch.StartNew();
            int coloured = RenderAll(renderer, emoji);
            double elapsed = watch.Elapsed.TotalMilliseconds;
            afterPass.Add(Snapshot.Take());
            Console.WriteLine(
                $"  after renders {((pass - 1) * emoji.Count) + 1,4}-{pass * emoji.Count,4}: {afterPass[^1]}; {elapsed / 1000:F1} s, " +
                $"{elapsed / emoji.Count:F2} ms per emoji, {coloured} of {emoji.Count} with coloured pixels");
        }

        Snapshot after = afterPass[^1];
        Console.WriteLine(
            $"  PRIVATE BYTES before {before.PrivateBytes / 1024} KB, after {SoakPasses * emoji.Count} renders {after.PrivateBytes / 1024} KB " +
            $"({(after.PrivateBytes - before.PrivateBytes) / 1024:+0;-0} KB)");
        Console.WriteLine("  (the first pass draws each emoji for the first time and fills the caches; the second pass shows whether anything keeps growing)");

        long growth = after.PrivateBytes - afterPass[0].PrivateBytes;
        int handles = after.Handles - afterPass[0].Handles;
        return Verdict("second pass, the same emoji again", growth, handles, SecondPassAllowedGrowthBytes);
    }

    /// <summary>Draws a fixed set of emoji many times, so nothing new needs to be cached, and checks that memory stays put.</summary>
    private static bool SteadyState(ColorEmojiRenderer renderer, List<string> emoji)
    {
        for (int pass = 0; pass < SteadyWarmUpPasses; pass++)
        {
            RenderAll(renderer, emoji);
        }

        Stopwatch watch = Stopwatch.StartNew();
        List<Snapshot> marks = [Snapshot.Take()];
        for (int block = 0; block < SteadyBlocks; block++)
        {
            for (int pass = 0; pass < SteadyPassesPerBlock; pass++)
            {
                RenderAll(renderer, emoji);
            }

            marks.Add(Snapshot.Take());
        }

        int renders = SteadyBlocks * SteadyPassesPerBlock * emoji.Count;
        Console.WriteLine($"  steady state: {emoji.Count} emoji drawn {SteadyBlocks * SteadyPassesPerBlock} times after {SteadyWarmUpPasses} untimed passes, {watch.Elapsed.TotalMilliseconds / renders:F2} ms per render");
        return JudgeSeries($"{renders} renders of emoji drawn before", $"{SteadyPassesPerBlock * emoji.Count} renders", marks, SteadyAllowedGrowthBytes);
    }

    /// <summary>Creates, uses and disposes many renderers.</summary>
    private static bool Lifecycles()
    {
        RunLifecycles(LifecycleWarmUp);
        Stopwatch watch = Stopwatch.StartNew();
        List<Snapshot> marks = [Snapshot.Take()];
        for (int block = 0; block < LifecycleBlocks; block++)
        {
            RunLifecycles(LifecyclesPerBlock);
            marks.Add(Snapshot.Take());
        }

        int lifecycles = LifecycleBlocks * LifecyclesPerBlock;
        Console.WriteLine($"  lifecycles: {watch.Elapsed.TotalMilliseconds / lifecycles:F1} ms per renderer created, used for one render and disposed");
        return JudgeSeries($"{lifecycles} renderers created, used and disposed", $"{LifecyclesPerBlock} renderers", marks, LifecycleAllowedGrowthBytes);
    }

    private static void RunLifecycles(int count)
    {
        for (int cycle = 0; cycle < count; cycle++)
        {
            using ColorEmojiRenderer renderer = new();
            renderer.Render(Sample.All[cycle % Sample.All.Count].Text, PixelSize);
        }
    }

    private static byte[][] RenderSamples(ColorEmojiRenderer renderer) =>
        [.. Sample.All.Select(sample => renderer.Render(sample.Text, PixelSize).Pixels)];

    /// <summary>Renders every emoji once and returns how many of the bitmaps contain coloured pixels.</summary>
    private static int RenderAll(ColorEmojiRenderer renderer, IReadOnlyList<string> emoji)
    {
        int coloured = 0;
        foreach (string text in emoji)
        {
            EmojiBitmap bitmap = renderer.Render(text, PixelSize);
            if (PixelStats.Measure(bitmap.Pixels, bitmap.Width, bitmap.Height, bitmap.Stride).Coloured > 0)
            {
                coloured++;
            }
        }

        return coloured;
    }

    /// <summary>
    /// Judges a series of measurements taken after equal blocks of work, the first one before any: memory by
    /// the rise of the lowest value from the earlier half to the later half, handles from first to last.
    /// </summary>
    private static bool JudgeSeries(string what, string block, IReadOnlyList<Snapshot> marks, long allowedGrowthBytes)
    {
        long start = marks[0].PrivateBytes;
        Console.WriteLine($"  private bytes after every {block}, relative to the start: {string.Join(", ", marks.Skip(1).Select(mark => $"{(mark.PrivateBytes - start) / 1024:+0;-0} KB"))}");

        int half = marks.Count / 2;
        long growth = marks.Skip(half).Min(mark => mark.PrivateBytes) - marks.Take(half).Min(mark => mark.PrivateBytes);
        return Verdict(what, growth, marks[^1].Handles - marks[0].Handles, allowedGrowthBytes);
    }

    private static bool Verdict(string what, long growthBytes, int handleGrowth, long allowedGrowthBytes)
    {
        bool passed = growthBytes <= allowedGrowthBytes && handleGrowth <= AllowedHandleGrowth;
        Console.WriteLine(
            $"  leak check, {what}: private bytes {growthBytes / 1024:+0;-0} KB, handles {handleGrowth:+0;-0;0} " +
            $"(allowed: {allowedGrowthBytes / 1024} KB, {AllowedHandleGrowth} handles) -> {(passed ? "no leak" : "LEAK")}");
        return passed;
    }

    /// <summary>Memory and handle use of the process after a full garbage collection.</summary>
    /// <param name="PrivateBytes">Private bytes of the process.</param>
    /// <param name="NativeBytes">Private bytes minus what the garbage collector has committed: memory held by native code.</param>
    /// <param name="Handles">Open kernel handles.</param>
    private readonly record struct Snapshot(long PrivateBytes, long NativeBytes, int Handles)
    {
        public static Snapshot Take()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            using Process process = Process.GetCurrentProcess();
            long privateBytes = process.PrivateMemorySize64;
            return new Snapshot(privateBytes, privateBytes - GC.GetGCMemoryInfo().TotalCommittedBytes, process.HandleCount);
        }

        public override string ToString() =>
            $"private {PrivateBytes / 1024} KB, native {NativeBytes / 1024} KB, handles {Handles}";
    }
}
