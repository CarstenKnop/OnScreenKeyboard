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

        Assert.True(words.Count > 300_000, $"only {words.Count} words");
        Assert.True(words.Contains("og"));
        Assert.True(words.Contains("københavn"));
        Assert.True(words.Contains("KØBENHAVN"));
        Assert.True(words.Contains("e-mail"));
        Assert.True(words.Contains("mcdonald" + TypographicApostrophe + "s"));
        Assert.False(words.Contains("#"));
        Assert.False(words.Contains("Danish"));
    }

    [Theory]
    [InlineData("hel", new[] { "helt", "hele", "heller", "held" })]
    [InlineData("tak", new[] { "takke", "takket", "takker", "taknemmelig" })]
    [InlineData("mor", new[] { "morgen", "morges", "morgenmad", "morgenen" })]
    [InlineData("dan", new[] { "danske", "dansk", "Daniel", "Danmark" })]
    [InlineData("køb", new[] { "købe", "købt", "køber", "købte" })]
    [InlineData("i", new[] { "ikke", "ind", "igen", "ingen" })]
    public void Completions_come_most_frequent_first(string typed, string[] expected)
    {
        IReadOnlyList<Suggestion> suggestions = Engine().Suggest(typed);

        Assert.Equal(expected, suggestions.Texts());
        Assert.All(suggestions, suggestion => Assert.Equal(SuggestionKind.Completion, suggestion.Kind));
    }

    [Theory]
    [InlineData("Hel", new[] { "Helt", "Hele", "Heller", "Held" })]
    [InlineData("KØB", new[] { "KØBE", "KØBT", "KØBER", "KØBTE" })]
    [InlineData("Ta", new[] { "Tak", "Tage", "Tager", "Tale" })]
    public void Completions_follow_the_casing_of_what_was_typed(string typed, string[] expected)
    {
        Assert.Equal(expected, Engine().Suggest(typed).Texts());
    }

    [Theory]
    [InlineData("mrogen", "morgen")]
    [InlineData("skrvie", "skrive")]
    [InlineData("frodi", "fordi")]
    [InlineData("tka", "tak")]
    public void Typing_errors_are_corrected_also_when_rare_words_start_like_them(string typed, string expected)
    {
        // "frodi" begins "frodig", but someone who types it meant "fordi".
        Suggestion first = Engine().Suggest(typed)[0];

        Assert.Equal(expected, first.Text);
        Assert.Equal(SuggestionKind.Correction, first.Kind);
    }

    [Theory]
    [InlineData("frodi", "fordi")]
    [InlineData("Frodi", "Fordi")]
    [InlineData("foerste", "første")]
    [InlineData("danmark", "Danmark")]
    [InlineData("mrogen", "morgen")]
    public void A_clear_mistake_is_put_right(string typed, string expected) =>
        Assert.Equal(expected, Engine().AutoCorrect(typed));

    [Theory]
    [InlineData("morgen")]
    [InlineData("hans")]
    [InlineData("husets")]
    [InlineData("Danmark")]
    [InlineData("Danmarks")]
    [InlineData("sommerhusets")]
    [InlineData("sommerhusnøgle")]
    [InlineData("iPhone")]
    [InlineData("NATO")]
    [InlineData("xq")]
    [InlineData("Qvistgaardsen")]
    public void A_word_that_may_be_meant_is_left_alone(string typed) => Assert.Null(Engine().AutoCorrect(typed));

    [Fact]
    public void A_word_the_user_taught_is_left_alone()
    {
        PredictionEngine engine = Engine();
        engine.Learn("frodi");

        Assert.Null(engine.AutoCorrect("frodi"));
        Assert.True(engine.Knows("Frodi"));
    }

    [Fact]
    public void Learned_words_can_be_saved_and_put_back()
    {
        PredictionEngine first = Engine();
        first.Learn("Knopstrup");
        first.Learn("Knopstrup");
        first.Learn("æble");

        PredictionEngine second = Engine();
        foreach ((string word, int uses) in first.LearnedWords)
        {
            second.Restore(word, uses);
        }

        Assert.Equal(first.LearnedWords, second.LearnedWords);
        Assert.Equal(first.Suggest("knop"), second.Suggest("knop"));
        Assert.Equal("æble", second.Suggest("æ")[0].Text);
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
    public void A_common_word_spelled_with_a_digraph_goes_before_rare_names()
    {
        // "aar" is "år", one of the most common words, more often than it begins Aarhus.
        IReadOnlyList<Suggestion> suggestions = Engine().Suggest("aar");

        Assert.Equal(["år", "Aarhus"], suggestions.Texts()[..2]);
        Assert.Equal(
            [SuggestionKind.Correction, SuggestionKind.Completion],
            suggestions.Take(2).Select(suggestion => suggestion.Kind));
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
