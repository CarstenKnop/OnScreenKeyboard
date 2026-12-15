using static OnScreenKeyboard.Prediction.Tests.TestSupport;

namespace OnScreenKeyboard.Prediction.Tests;

public class CorrectionTests
{
    private static readonly WordList EnglishWords = Words(
        ("the", 50000),
        ("world", 900),
        ("word", 800),
        ("work", 700),
        ("hello", 600),
        ("help", 500),
        ("held", 400),
        ("heal", 300),
        ("on", 20000),
        ("friend", 250),
        ("because", 1200));

    private static readonly WordList DanishWords = Words(
        ("rød", 500),
        ("røde", 300),
        ("roer", 900),
        ("æble", 200),
        ("æbler", 100),
        ("blå", 400),
        ("får", 350),
        ("år", 2000),
        ("året", 800),
        ("ærø", 20),
        ("aero", 5),
        ("hus", 1000));

    private static PredictionEngine EnglishEngine() => new(EnglishWords, AmericanEnglish);

    private static PredictionEngine DanishEngine() => new(DanishWords, Danish);

    [Theory]
    [InlineData("wrold", "world")] // two neighbours swapped
    [InlineData("worlld", "world")] // one character too many
    [InlineData("wrld", "world")] // one character missing
    [InlineData("workd", "world")] // one character wrong
    [InlineData("frend", "friend")]
    [InlineData("freind", "friend")]
    [InlineData("becuase", "because")]
    [InlineData("xhe", "the")] // wrong first character
    [InlineData("hte", "the")] // swap at the start
    public void A_word_one_typing_error_away_is_offered_as_a_correction(string typed, string expected)
    {
        IReadOnlyList<Suggestion> suggestions = EnglishEngine().Suggest(typed);

        Suggestion correction = Assert.Single(suggestions, suggestion => suggestion.Text == expected);
        Assert.Equal(SuggestionKind.Correction, correction.Kind);
    }

    [Fact]
    public void Corrections_fill_up_after_the_completions()
    {
        IReadOnlyList<Suggestion> suggestions = EnglishEngine().Suggest("hel");

        Assert.Equal(["hello", "help", "held", "heal"], suggestions.Texts());
        Assert.Equal(
            [SuggestionKind.Completion, SuggestionKind.Completion, SuggestionKind.Completion, SuggestionKind.Correction],
            suggestions.Select(suggestion => suggestion.Kind));
    }

    [Fact]
    public void Corrections_score_below_every_completion()
    {
        // "wod" completes to nothing and is one edit from "word"; "wor" completes to three words.
        PredictionEngine engine = EnglishEngine();
        double lowestCompletion = engine.Suggest("wor")
            .Where(suggestion => suggestion.Kind == SuggestionKind.Completion)
            .Min(suggestion => suggestion.Score);
        IReadOnlyList<Suggestion> corrections = engine.Suggest("wod");

        Assert.NotEmpty(corrections);
        Assert.All(corrections, suggestion => Assert.Equal(SuggestionKind.Correction, suggestion.Kind));
        Assert.All(corrections, suggestion => Assert.True(suggestion.Score < lowestCompletion));

        IReadOnlyList<Suggestion> mixed = engine.Suggest("hel");
        Assert.True(mixed[2].Score > mixed[3].Score);
    }

    [Fact]
    public void Corrections_are_ranked_by_frequency()
    {
        // Every word here is one edit from "wold" except "words", which is two edits away.
        var engine = new PredictionEngine(
            Words(("wild", 10), ("world", 900), ("old", 5000), ("words", 9000), ("word", 800), ("bold", 40)),
            AmericanEnglish);

        Assert.Equal(["old", "world", "word", "bold", "wild"], engine.Suggest("wold", 10).Texts());
        Assert.Equal(["old", "world", "word", "bold"], engine.Suggest("wold").Texts());
    }

    [Fact]
    public void No_corrections_when_the_completions_fill_the_list()
    {
        IReadOnlyList<Suggestion> suggestions = EnglishEngine().Suggest("hel", 3);

        Assert.Equal(["hello", "help", "held"], suggestions.Texts());
        Assert.All(suggestions, suggestion => Assert.Equal(SuggestionKind.Completion, suggestion.Kind));
    }

    [Fact]
    public void No_corrections_before_three_letters_are_typed()
    {
        PredictionEngine engine = EnglishEngine();

        Assert.Empty(engine.Suggest("om")); // one edit from "on"
        Assert.Empty(engine.Suggest("n")); // one edit from "on"
        Assert.Empty(engine.Suggest("o2n")); // three characters, but only two letters
        Assert.Equal(["on"], engine.Suggest("onn").Texts());
    }

    [Fact]
    public void Words_two_edits_away_are_not_offered()
    {
        PredictionEngine engine = EnglishEngine();

        Assert.Empty(engine.Suggest("wxyld"));
        Assert.DoesNotContain("friend", engine.Suggest("frnd").Texts());
    }

    [Fact]
    public void A_correction_takes_the_casing_of_what_was_typed()
    {
        PredictionEngine engine = EnglishEngine();

        Assert.Contains("World", engine.Suggest("Wrold").Texts());
        Assert.Contains("WORLD", engine.Suggest("WROLD").Texts());
        Assert.Contains("world", engine.Suggest("wROLD").Texts());
    }

    [Fact]
    public void A_completion_is_not_repeated_as_a_correction()
    {
        // "held" both starts with "hel" and is one edit away from it (one character appended).
        IReadOnlyList<Suggestion> suggestions = EnglishEngine().Suggest("hel", 10);

        Assert.Equal(suggestions.Count, suggestions.Select(suggestion => suggestion.Text).Distinct().Count());
        Assert.Equal(SuggestionKind.Completion, Assert.Single(suggestions, suggestion => suggestion.Text == "held").Kind);
    }

    [Fact]
    public void A_learned_word_that_is_not_in_the_list_can_be_a_correction()
    {
        PredictionEngine engine = EnglishEngine();
        engine.Learn("Thyra");

        Suggestion suggestion = Assert.Single(engine.Suggest("thrya"));
        Assert.Equal("Thyra", suggestion.Text);
        Assert.Equal(SuggestionKind.Correction, suggestion.Kind);
    }

    [Theory]
    [InlineData("roed", "rød")]
    [InlineData("aeble", "æble")]
    [InlineData("blaa", "blå")]
    [InlineData("faar", "får")]
    [InlineData("aar", "år")]
    [InlineData("aeroe", "ærø")]
    public void Danish_digraphs_are_read_as_danish_letters(string typed, string expected)
    {
        IReadOnlyList<Suggestion> suggestions = DanishEngine().Suggest(typed);

        Assert.Equal(expected, suggestions[0].Text);
        Assert.Equal(SuggestionKind.Correction, suggestions[0].Kind);
    }

    [Fact]
    public void Danish_digraphs_also_complete_the_word_being_typed()
    {
        PredictionEngine engine = DanishEngine();

        Assert.Equal(["æble", "æbler"], engine.Suggest("aeb").Texts());
        Assert.Equal(["roer", "rød", "røde"], engine.Suggest("roe").Texts());
        Assert.All(engine.Suggest("aeb"), suggestion => Assert.Equal(SuggestionKind.Correction, suggestion.Kind));
    }

    [Fact]
    public void Danish_digraphs_work_from_the_first_two_letters()
    {
        // A digraph stands for one letter, so its readings are offered without waiting for a third letter.
        Assert.Equal(["år", "året"], DanishEngine().Suggest("aa").Texts());
    }

    [Fact]
    public void The_exact_digraph_reading_comes_before_other_corrections()
    {
        // "roed" is one edit from "roer", which is the more frequent word, but it spells "rød" exactly.
        // After that, the typing error and the longer words that begin with "rød" compete on frequency.
        IReadOnlyList<Suggestion> suggestions = DanishEngine().Suggest("roed");

        Assert.Equal(["rød", "roer", "røde"], suggestions.Texts());
        Assert.True(suggestions[0].Score > suggestions[1].Score);
        Assert.True(suggestions[1].Score > suggestions[2].Score);
    }

    [Fact]
    public void Real_completions_come_before_digraph_readings()
    {
        IReadOnlyList<Suggestion> suggestions = DanishEngine().Suggest("aer");

        Assert.Equal(["aero", "ærø"], suggestions.Texts());
        Assert.Equal([SuggestionKind.Completion, SuggestionKind.Correction], suggestions.Select(suggestion => suggestion.Kind));
    }

    [Fact]
    public void Danish_digraph_readings_take_the_casing_of_what_was_typed()
    {
        PredictionEngine engine = DanishEngine();

        Assert.Equal("Rød", engine.Suggest("Roed")[0].Text);
        Assert.Equal("RØD", engine.Suggest("ROED")[0].Text);
        Assert.Equal("Æble", engine.Suggest("Aeble")[0].Text);
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("en-GB")]
    public void English_does_not_read_digraphs_as_danish_letters(string cultureName)
    {
        var engine = new PredictionEngine(DanishWords, System.Globalization.CultureInfo.GetCultureInfo(cultureName));

        Assert.DoesNotContain("rød", engine.Suggest("roed").Texts());
        Assert.DoesNotContain("æble", engine.Suggest("aeble").Texts());
        Assert.Empty(engine.Suggest("aa"));
    }

    [Fact]
    public void Every_word_one_edit_away_is_found_and_nothing_else()
    {
        // A small alphabet makes the list dense: thousands of words share each first letter, which sends the
        // search through both of its strategies (probing large ranges, scanning small ones).
        var random = new Random(4711);
        const string Alphabet = "abcd";
        var unique = new HashSet<string>(StringComparer.Ordinal);
        while (unique.Count < 6000)
        {
            unique.Add(RandomWord(random, Alphabet, 1, 8));
        }

        string[] list = [.. unique];
        var engine = new PredictionEngine(
            WordList.FromEntries(list.Select((word, index) => (word, (long)(list.Length - index)))),
            AmericanEnglish);

        for (int round = 0; round < 400; round++)
        {
            string typed = RandomWord(random, Alphabet, 3, 9);
            IReadOnlyList<Suggestion> suggestions = engine.Suggest(typed, int.MaxValue);

            string[] expectedCompletions = [.. list.Where(word => word != typed && word.StartsWith(typed, StringComparison.Ordinal)).Order(StringComparer.Ordinal)];
            string[] expectedCorrections = [.. list.Where(word => !word.StartsWith(typed, StringComparison.Ordinal) && Distance(typed, word) == 1).Order(StringComparer.Ordinal)];

            string[] completions = [.. suggestions.Where(suggestion => suggestion.Kind == SuggestionKind.Completion).Select(suggestion => suggestion.Text).Order(StringComparer.Ordinal)];
            string[] corrections = [.. suggestions.Where(suggestion => suggestion.Kind == SuggestionKind.Correction).Select(suggestion => suggestion.Text).Order(StringComparer.Ordinal)];

            Assert.Equal(expectedCompletions, completions);
            Assert.Equal(expectedCorrections, corrections);
        }
    }

    private static string RandomWord(Random random, string alphabet, int minLength, int maxLength)
    {
        char[] letters = new char[random.Next(minLength, maxLength + 1)];
        for (int i = 0; i < letters.Length; i++)
        {
            letters[i] = alphabet[random.Next(alphabet.Length)];
        }

        return new string(letters);
    }

    /// <summary>
    /// Damerau-Levenshtein distance by the textbook dynamic programme, written independently of the
    /// library so that the two can be compared.
    /// </summary>
    private static int Distance(string a, string b)
    {
        int[,] cost = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++)
        {
            cost[i, 0] = i;
        }

        for (int j = 0; j <= b.Length; j++)
        {
            cost[0, j] = j;
        }

        for (int i = 1; i <= a.Length; i++)
        {
            for (int j = 1; j <= b.Length; j++)
            {
                int substitution = a[i - 1] == b[j - 1] ? 0 : 1;
                int best = Math.Min(Math.Min(cost[i - 1, j] + 1, cost[i, j - 1] + 1), cost[i - 1, j - 1] + substitution);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                {
                    best = Math.Min(best, cost[i - 2, j - 2] + 1);
                }

                cost[i, j] = best;
            }
        }

        return cost[a.Length, b.Length];
    }
}
