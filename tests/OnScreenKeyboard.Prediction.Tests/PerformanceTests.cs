using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using Xunit.Abstractions;
using static OnScreenKeyboard.Prediction.Tests.TestSupport;

namespace OnScreenKeyboard.Prediction.Tests;

/// <summary>
/// A test that measures speed. It only runs against a build of the library that the JIT compiler optimises,
/// as <c>dotnet test -c Release</c> makes: a Debug build tells the compiler not to optimise, which makes the
/// code several times slower than the keyboard as shipped, so its timings would prove nothing either way.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class PerformanceFactAttribute : FactAttribute
{
    public PerformanceFactAttribute()
    {
        if (typeof(WordList).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true)
        {
            Skip = "Timing needs an optimised build of OnScreenKeyboard.Prediction: run dotnet test -c Release.";
        }
    }
}

/// <summary>A 300 000-word list, built once for all timing tests.</summary>
public sealed class LargeWordListFixture
{
    public const int WordCount = 300_000;

    public LargeWordListFixture()
    {
        Entries = SyntheticWords.Generate(WordCount);
        Words = WordList.FromEntries(Entries);
    }

    internal List<(string Word, long Count)> Entries { get; }

    public WordList Words { get; }
}

/// <summary>
/// The timing tests run on their own, after the other tests of this project: tests that load the real
/// dictionaries beside them would slow them down and make the timings say nothing about the code.
/// </summary>
[CollectionDefinition(nameof(PerformanceTests), DisableParallelization = true)]
public sealed class PerformanceTestsCollection;

/// <summary>
/// Checks the speed the keyboard depends on: suggestions well inside one frame, a dictionary loaded without a
/// visible pause. The measured numbers are written to the test output. Skipped in Debug builds; see
/// <see cref="PerformanceFactAttribute"/>.
/// </summary>
[Collection(nameof(PerformanceTests))]
public class PerformanceTests(LargeWordListFixture fixture, ITestOutputHelper output) : IClassFixture<LargeWordListFixture>
{
    private const double SuggestBudgetMilliseconds = 1.0;
    private const double LoadBudgetMilliseconds = 1000.0;
    private const int QueriesPerKind = 4000;

    [PerformanceFact]
    public void Suggest_averages_under_one_millisecond_with_300_000_words()
    {
        Assert.Equal(LargeWordListFixture.WordCount, fixture.Words.Count);
        var engine = new PredictionEngine(fixture.Words, Danish);
        Queries queries = Queries.Create(fixture.Entries, QueriesPerKind);

        // First pass: lets the runtime compile and tier up the code, and checks that the work is real.
        Assert.Equal(QueriesPerKind, Run(engine, queries.Completions).WithSuggestions);
        Assert.True(Run(engine, queries.Typos).WithCorrections >= QueriesPerKind * 0.95, "typo queries must find corrections");
        Assert.True(Run(engine, queries.Digraphs).WithCorrections >= QueriesPerKind * 0.95, "digraph queries must find corrections");
        Run(engine, queries.Misses);

        Timing completions = Run(engine, queries.Completions, rounds: 5);
        Timing typos = Run(engine, queries.Typos, rounds: 5);
        Timing digraphs = Run(engine, queries.Digraphs, rounds: 5);
        Timing misses = Run(engine, queries.Misses, rounds: 5);

        Report("prefixes of 1-8 letters", completions);
        Report("words with one typing error", typos);
        Report("words typed with ae/oe/aa", digraphs);
        Report("text that matches nothing", misses);

        Assert.True(completions.AverageMilliseconds < SuggestBudgetMilliseconds, $"completions average {completions.AverageMilliseconds:F4} ms");
        Assert.True(typos.AverageMilliseconds < SuggestBudgetMilliseconds, $"corrections average {typos.AverageMilliseconds:F4} ms");
        Assert.True(digraphs.AverageMilliseconds < SuggestBudgetMilliseconds, $"digraph readings average {digraphs.AverageMilliseconds:F4} ms");
        Assert.True(misses.AverageMilliseconds < SuggestBudgetMilliseconds, $"misses average {misses.AverageMilliseconds:F4} ms");
    }

    [PerformanceFact]
    public void Suggest_stays_fast_after_a_long_session_of_learning()
    {
        var engine = new PredictionEngine(fixture.Words, Danish);
        Queries queries = Queries.Create(fixture.Entries, QueriesPerKind);

        // A long session: 2000 dictionary words used a few times each, and 500 words the list does not have.
        var random = new Random(99);
        for (int i = 0; i < 6000; i++)
        {
            engine.Learn(fixture.Entries[random.Next(2000) * 7].Word);
        }

        for (int i = 0; i < 500; i++)
        {
            engine.Learn("zq" + fixture.Entries[random.Next(fixture.Entries.Count)].Word);
        }

        Run(engine, queries.Completions);
        Run(engine, queries.Typos);

        Timing completions = Run(engine, queries.Completions, rounds: 5);
        Timing typos = Run(engine, queries.Typos, rounds: 5);
        Report("prefixes, 2500 learned words", completions);
        Report("typing errors, 2500 learned words", typos);

        Assert.True(completions.AverageMilliseconds < SuggestBudgetMilliseconds, $"completions average {completions.AverageMilliseconds:F4} ms");
        Assert.True(typos.AverageMilliseconds < SuggestBudgetMilliseconds, $"corrections average {typos.AverageMilliseconds:F4} ms");
    }

    [PerformanceFact]
    public void Load_reads_300_000_lines_in_well_under_a_second()
    {
        string path = Path.Combine(Path.GetTempPath(), $"osk-wordlist-{Guid.NewGuid():N}.txt");
        try
        {
            WriteWordList(path, fixture.Entries);
            long bytes = new FileInfo(path).Length;

            double[] milliseconds = new double[5];
            for (int i = 0; i < milliseconds.Length; i++)
            {
                // Start every load from a tidy heap, as an application does when it starts: the timing should
                // not include collecting what the test itself left behind (the text of the file, the previous list).
                GC.Collect();
                GC.WaitForPendingFinalizers();

                long started = Stopwatch.GetTimestamp();
                WordList loaded = WordList.Load(path);
                milliseconds[i] = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                Assert.Equal(LargeWordListFixture.WordCount, loaded.Count);
            }

            output.WriteLine(
                $"Load of {LargeWordListFixture.WordCount:N0} lines ({bytes / 1024.0 / 1024.0:F1} MB): " +
                $"first {milliseconds[0]:F0} ms, then {string.Join(", ", milliseconds.Skip(1).Select(value => value.ToString("F0", CultureInfo.InvariantCulture)))} ms");

            // The middle run, not the slowest: one busy moment of the PC says nothing about the code.
            double typical = milliseconds.Order().ElementAt(milliseconds.Length / 2);
            Assert.True(typical < LoadBudgetMilliseconds, $"a load typically took {typical:F0} ms");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [PerformanceFact]
    public void Creating_an_engine_over_300_000_words_is_quick()
    {
        double[] milliseconds = new double[5];
        for (int i = 0; i < milliseconds.Length; i++)
        {
            long started = Stopwatch.GetTimestamp();
            var engine = new PredictionEngine(fixture.Words, i % 2 == 0 ? Danish : BritishEnglish);
            milliseconds[i] = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            Assert.NotEmpty(engine.Suggest("s"));
        }

        output.WriteLine(
            $"new PredictionEngine over {LargeWordListFixture.WordCount:N0} words: " +
            $"{string.Join(", ", milliseconds.Select(value => value.ToString("F1", CultureInfo.InvariantCulture)))} ms");

        Assert.All(milliseconds, value => Assert.True(value < LoadBudgetMilliseconds, $"creating an engine took {value:F0} ms"));
    }

    private static void WriteWordList(string path, List<(string Word, long Count)> entries)
    {
        var text = new StringBuilder("# synthetic word list\n");
        foreach ((string word, long count) in entries)
        {
            text.Append(word).Append('\t').Append(count.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }

        File.WriteAllText(path, text.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static Timing Run(PredictionEngine engine, string[] queries, int rounds = 1)
    {
        long slowest = 0;
        int withSuggestions = 0;
        int withCorrections = 0;
        long started = Stopwatch.GetTimestamp();
        for (int round = 0; round < rounds; round++)
        {
            foreach (string query in queries)
            {
                long before = Stopwatch.GetTimestamp();
                IReadOnlyList<Suggestion> suggestions = engine.Suggest(query);
                slowest = Math.Max(slowest, Stopwatch.GetTimestamp() - before);

                if (round == 0 && suggestions.Count > 0)
                {
                    withSuggestions++;
                    if (suggestions.Any(suggestion => suggestion.Kind == SuggestionKind.Correction))
                    {
                        withCorrections++;
                    }
                }
            }
        }

        TimeSpan total = Stopwatch.GetElapsedTime(started);
        return new Timing(
            total.TotalMilliseconds / (queries.Length * rounds),
            slowest * 1000.0 / Stopwatch.Frequency,
            queries.Length * rounds,
            withSuggestions,
            withCorrections);
    }

    private void Report(string what, Timing timing) =>
        output.WriteLine(
            $"Suggest, {what}: average {timing.AverageMilliseconds * 1000:F1} us, slowest {timing.SlowestMilliseconds * 1000:F0} us " +
            $"over {timing.Calls:N0} calls");

    private readonly record struct Timing(double AverageMilliseconds, double SlowestMilliseconds, int Calls, int WithSuggestions, int WithCorrections);

    /// <summary>The kinds of input a typing session produces, derived from the word list itself.</summary>
    private sealed record Queries(string[] Completions, string[] Typos, string[] Digraphs, string[] Misses)
    {
        public static Queries Create(List<(string Word, long Count)> entries, int perKind)
        {
            var random = new Random(31337);
            const string Letters = "abdefghiklmnoprstuvy";

            // Every prefix length from one letter (tens of thousands of matching words) to eight. A prefix is
            // always shorter than the word it is cut from, so that word is among its completions.
            string[] completions = new string[perKind];
            for (int i = 0; i < perKind; i++)
            {
                string word;
                do
                {
                    word = entries[random.Next(entries.Count)].Word;
                }
                while (word.Length < 2);

                completions[i] = word[..Math.Min(word.Length - 1, 1 + (i % 8))];
            }

            // Whole words with one typing error, which rarely complete to anything and so reach the correction search.
            string[] typos = new string[perKind];
            for (int i = 0; i < perKind; i++)
            {
                string word;
                do
                {
                    word = entries[random.Next(entries.Count)].Word;
                }
                while (word.Length < 4);

                int position = random.Next(word.Length - 1);
                typos[i] = (i % 4) switch
                {
                    0 => word.Remove(position, 1),
                    1 => word.Insert(position, Letters[random.Next(Letters.Length)].ToString()),
                    2 => string.Concat(word.AsSpan(0, position), Letters[random.Next(Letters.Length)].ToString(), word.AsSpan(position + 1)),
                    _ => string.Concat(word.AsSpan(0, position), word[position + 1].ToString(), word[position].ToString(), word.AsSpan(position + 2)),
                };
            }

            // Danish words typed on a keyboard without the Danish letters.
            string[] digraphs = new string[perKind];
            for (int i = 0; i < perKind; i++)
            {
                string word;
                do
                {
                    word = entries[random.Next(entries.Count)].Word;
                }
                while (word.IndexOfAny(['æ', 'ø', 'å']) < 0);

                digraphs[i] = word.Replace("æ", "ae").Replace("ø", "oe").Replace("å", "aa");
            }

            // Text no word resembles: the search has to establish that there is nothing.
            string[] misses = new string[perKind];
            for (int i = 0; i < perKind; i++)
            {
                misses[i] = "qx" + entries[random.Next(entries.Count)].Word;
            }

            return new Queries(completions, typos, digraphs, misses);
        }
    }
}
