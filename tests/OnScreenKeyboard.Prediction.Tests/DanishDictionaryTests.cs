using static OnScreenKeyboard.Prediction.Tests.TestSupport;

namespace OnScreenKeyboard.Prediction.Tests;

/// <summary>The Danish word list the keyboard ships with, loaded once for every test that reads it.</summary>
public sealed class DanishDictionaryFixture
{
    public DanishDictionaryFixture()
    {
        // Copied next to the tests from src/OnScreenKeyboard.App/Dictionaries by the test project.
        Words = WordList.Load(Path.Combine(AppContext.BaseDirectory, "Dictionaries", "da.txt"));
    }

    public WordList Words { get; }
}

/// <summary>
/// Suggestions from the real Danish word list rather than a hand-made one: what a user of the keyboard sees.
/// The expected lists follow from the counts in the file.
/// </summary>
public class DanishDictionaryTests(DanishDictionaryFixture fixture) : IClassFixture<DanishDictionaryFixture>
{
    private PredictionEngine Engine() => new(fixture.Words, Danish);

    [Fact]
    public void The_word_list_loads_with_its_natural_casing_and_punctuation()
    {
        WordList words = fixture.Words;

        Assert.True(words.Count > 10_000, $"only {words.Count} words");
        Assert.True(words.Contains("og"));
        Assert.True(words.Contains("københavn"));
        Assert.True(words.Contains("KØBENHAVN"));
        Assert.True(words.Contains("e-mail"));
        Assert.True(words.Contains("mcdonald" + TypographicApostrophe + "s"));
        Assert.False(words.Contains("#"));
        Assert.False(words.Contains("Danish"));
    }

    [Theory]
    [InlineData("hel", new[] { "helt", "hele", "heller", "heldig" })]
    [InlineData("tak", new[] { "takke", "takker", "takkede", "takket" })]
    [InlineData("mor", new[] { "morgen", "morgenmad", "morges", "mormor" })]
    [InlineData("dan", new[] { "dansk", "danske", "Danmark", "Daniel" })]
    [InlineData("køb", new[] { "købe", "købt", "København", "køber" })]
    [InlineData("i", new[] { "ikke", "ind", "igen", "ingen" })]
    public void Completions_come_most_frequent_first(string typed, string[] expected)
    {
        IReadOnlyList<Suggestion> suggestions = Engine().Suggest(typed);

        Assert.Equal(expected, suggestions.Texts());
        Assert.All(suggestions, suggestion => Assert.Equal(SuggestionKind.Completion, suggestion.Kind));
    }

    [Theory]
    [InlineData("Hel", new[] { "Helt", "Hele", "Heller", "Heldig" })]
    [InlineData("KØB", new[] { "KØBE", "KØBT", "KØBENHAVN", "KØBER" })]
    [InlineData("Ta", new[] { "Tak", "Tage", "Tager", "Tale" })]
    public void Completions_follow_the_casing_of_what_was_typed(string typed, string[] expected)
    {
        Assert.Equal(expected, Engine().Suggest(typed).Texts());
    }

    [Theory]
    [InlineData("mrogen", new[] { "morgen" })]
    [InlineData("skrvie", new[] { "skrive" })]
    [InlineData("søstre", new[] { "søster" })]
    [InlineData("frodi", new[] { "fordi" })]
    [InlineData("tka", new[] { "tak", "tja" })]
    public void Typing_errors_are_corrected(string typed, string[] expected)
    {
        IReadOnlyList<Suggestion> suggestions = Engine().Suggest(typed);

        Assert.Equal(expected, suggestions.Texts());
        Assert.All(suggestions, suggestion => Assert.Equal(SuggestionKind.Correction, suggestion.Kind));
    }

    [Theory]
    [InlineData("aeble", "æble")]
    [InlineData("Aeble", "Æble")]
    [InlineData("roed", "rød")]
    [InlineData("soester", "søster")]
    [InlineData("blaabaer", "blåbær")]
    [InlineData("koebenhavn", "København")]
    [InlineData("foerste", "første")]
    public void Words_typed_without_danish_letters_are_offered_with_them(string typed, string expected)
    {
        Suggestion first = Engine().Suggest(typed)[0];

        Assert.Equal(expected, first.Text);
        Assert.Equal(SuggestionKind.Correction, first.Kind);
    }

    [Fact]
    public void Real_words_that_start_like_a_digraph_reading_come_first()
    {
        // "aar" begins two town names; the reading "år" follows them.
        IReadOnlyList<Suggestion> suggestions = Engine().Suggest("aar");

        Assert.Equal(["Aarhus", "Aars", "år"], suggestions.Texts()[..3]);
        Assert.Equal(
            [SuggestionKind.Completion, SuggestionKind.Completion, SuggestionKind.Correction],
            suggestions.Take(3).Select(suggestion => suggestion.Kind));
    }

    [Fact]
    public void A_typing_session()
    {
        PredictionEngine engine = Engine();
        var context = new TypingContext();
        string application = string.Empty;

        Type("Je");
        Pick("Jeg", new TextEdit(0, "g "));
        Type("spi");
        Pick("spiser", new TextEdit(0, "ser "));
        Type("aeb");
        Pick("æble", new TextEdit(3, "æble "));
        Type("til ");
        Type("morg");
        Pick("morgenmad", new TextEdit(0, "enmad "));

        Assert.Equal("Jeg spiser æble til morgenmad ", application);
        Assert.Equal("morgenmad", context.PreviousWord);
        Assert.Equal(string.Empty, context.CurrentWord);

        // The accepted words now rank above more common words with the same beginning.
        Suggestion learned = engine.Suggest("æ")[0];
        Assert.Equal("æble", learned.Text);
        Assert.Equal(SuggestionKind.Learned, learned.Kind);

        void Type(string text)
        {
            context.OnText(text);
            application += text;
        }

        void Pick(string word, TextEdit expected)
        {
            Suggestion suggestion = Assert.Single(engine.Suggest(context.CurrentWord), candidate => candidate.Text == word);
            TextEdit edit = context.Accept(suggestion);
            engine.Learn(suggestion.Text);
            Assert.Equal(expected, edit);
            application = application[..^edit.Backspaces] + edit.Insert;
        }
    }
}
