using OnScreenKeyboard.EmojiRendering;

namespace EmojiProbe;

/// <summary>
/// Step 4: checks the thread rules the library documents. A renderer must work when it is created on a
/// thread-pool thread, on a plain background thread and on an STA thread without message loop, when it is
/// created, used and disposed on three different threads (in both directions between STA and MTA), and
/// when several threads share one instance or each use their own. Every render must give exactly the
/// pixels the main thread got.
/// </summary>
internal static class ThreadStep
{
    private const int ParallelThreads = 4;
    private const int ParallelRounds = 5;

    /// <summary>Two sizes, so that threads sharing a renderer make it switch surfaces under its lock.</summary>
    private static readonly int[] PixelSizes = [64, 40];

    private enum ThreadKind
    {
        Pool,
        Mta,
        Sta,
    }

    /// <summary>Runs the step.</summary>
    /// <returns><see langword="true"/> when every scenario produced the reference pixels.</returns>
    public static bool Run()
    {
        Console.WriteLine($"== Step 4: threads; every render compared byte for byte with the main thread's ({Sample.All.Count} samples at {string.Join(" and ", PixelSizes)} px) ==");
        Console.WriteLine($"  main thread: apartment={Thread.CurrentThread.GetApartmentState()}");

        byte[][] reference;
        using (ColorEmojiRenderer renderer = new())
        {
            reference = RenderAll(renderer);
        }

        bool passed = true;
        foreach (ThreadKind kind in Enum.GetValues<ThreadKind>())
        {
            passed &= Report($"created, used and disposed on {Describe(kind)}", () => On(kind, () => MatchesReference(reference)));
        }

        passed &= Report(
            $"created on {Describe(ThreadKind.Pool)}, used on {Describe(ThreadKind.Mta)}, disposed on {Describe(ThreadKind.Sta)}",
            () => HandedBetweenThreads(reference, ThreadKind.Pool, ThreadKind.Mta, ThreadKind.Sta));
        passed &= Report(
            $"created on {Describe(ThreadKind.Sta)}, used on {Describe(ThreadKind.Pool)}, disposed on {Describe(ThreadKind.Mta)}",
            () => HandedBetweenThreads(reference, ThreadKind.Sta, ThreadKind.Pool, ThreadKind.Mta));
        passed &= Report($"{ParallelThreads} threads, one renderer each, {ParallelRounds} rounds", () => InParallel(reference, shared: false));
        passed &= Report($"{ParallelThreads} threads sharing one renderer, {ParallelRounds} rounds", () => InParallel(reference, shared: true));

        Console.WriteLine(passed ? "  RESULT: PASS" : "  RESULT: FAIL");
        Console.WriteLine();
        return passed;
    }

    private static string Describe(ThreadKind kind) => kind switch
    {
        ThreadKind.Pool => "a thread-pool thread",
        ThreadKind.Mta => "a background MTA thread",
        _ => "an STA thread without message loop",
    };

    private static bool Report(string scenario, Func<bool> run)
    {
        string outcome;
        bool passed = false;
        try
        {
            passed = run();
            outcome = passed ? "ok" : "FAIL (pixels differ from the main thread's)";
        }
        catch (Exception exception)
        {
            outcome = $"FAIL ({exception.GetType().Name}: {exception.Message})";
        }

        Console.WriteLine($"  {scenario}: {outcome}");
        return passed;
    }

    private static byte[][] RenderAll(ColorEmojiRenderer renderer) =>
        [.. PixelSizes.SelectMany(size => Sample.All.Select(sample => renderer.Render(sample.Text, size).Pixels))];

    private static bool MatchesReference(byte[][] reference)
    {
        using ColorEmojiRenderer renderer = new();
        return MatchesReference(renderer, reference);
    }

    private static bool MatchesReference(ColorEmojiRenderer renderer, byte[][] reference)
    {
        byte[][] rendered = RenderAll(renderer);
        for (int index = 0; index < reference.Length; index++)
        {
            if (!rendered[index].AsSpan().SequenceEqual(reference[index]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool HandedBetweenThreads(byte[][] reference, ThreadKind create, ThreadKind use, ThreadKind dispose)
    {
        ColorEmojiRenderer renderer = On(create, () => new ColorEmojiRenderer());
        bool matches = On(use, () => MatchesReference(renderer, reference));
        On(dispose, () =>
        {
            renderer.Dispose();
            return true;
        });
        return matches;
    }

    private static bool InParallel(byte[][] reference, bool shared)
    {
        using ColorEmojiRenderer sharedRenderer = new();
        bool[] results = new bool[ParallelThreads];
        Exception?[] failures = new Exception?[ParallelThreads];
        using Barrier start = new(ParallelThreads);

        Thread[] threads = new Thread[ParallelThreads];
        for (int index = 0; index < ParallelThreads; index++)
        {
            int slot = index;
            threads[index] = new Thread(() =>
            {
                try
                {
                    using ColorEmojiRenderer? own = shared ? null : new ColorEmojiRenderer();
                    ColorEmojiRenderer renderer = own ?? sharedRenderer;
                    start.SignalAndWait();
                    bool matches = true;
                    for (int round = 0; round < ParallelRounds; round++)
                    {
                        matches &= MatchesReference(renderer, reference);
                    }

                    results[slot] = matches;
                }
                catch (Exception exception)
                {
                    failures[slot] = exception;
                }
            })
            {
                IsBackground = true,
            };
            threads[index].Start();
        }

        foreach (Thread thread in threads)
        {
            thread.Join();
        }

        if (failures.FirstOrDefault(failure => failure is not null) is { } first)
        {
            throw new InvalidOperationException($"{first.GetType().Name}: {first.Message}", first);
        }

        return results.All(result => result);
    }

    /// <summary>Runs <paramref name="work"/> on a thread of the given kind and waits for it.</summary>
    private static T On<T>(ThreadKind kind, Func<T> work)
    {
        if (kind == ThreadKind.Pool)
        {
            return Task.Run(work).GetAwaiter().GetResult();
        }

        T result = default!;
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try
            {
                result = work();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        })
        {
            IsBackground = true,
        };
        thread.SetApartmentState(kind == ThreadKind.Sta ? ApartmentState.STA : ApartmentState.MTA);
        thread.Start();
        thread.Join();

        return failure is null ? result : throw new InvalidOperationException($"{failure.GetType().Name}: {failure.Message}", failure);
    }
}
