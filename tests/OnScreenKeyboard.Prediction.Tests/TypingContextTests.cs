using static OnScreenKeyboard.Prediction.Tests.TestSupport;

namespace OnScreenKeyboard.Prediction.Tests;

public class TypingContextTests
{
    private static TypingContext After(string text)
    {
        var context = new TypingContext();
        context.OnText(text);
        return context;
    }

    private static Suggestion Completion(string text) => new(text, SuggestionKind.Completion, 1.5);

    private static Suggestion Correction(string text) => new(text, SuggestionKind.Correction, 0.4);

    [Fact]
    public void A_new_context_is_empty_and_at_the_start_of_a_sentence()
    {
        var context = new TypingContext();

        Assert.Equal(string.Empty, context.CurrentWord);
        Assert.Null(context.PreviousWord);
        Assert.True(context.AtSentenceStart);
        Assert.True(context.CurrentWordStartsSentence);
        Assert.True(context.IsEmpty);
        Assert.False(context.AutoSpacePending);
    }

    [Fact]
    public void Typing_letters_one_at_a_time_builds_the_current_word()
    {
        var context = new TypingContext();

        context.OnText("h");
        Assert.Equal("h", context.CurrentWord);
        context.OnText("e");
        context.OnText("j");

        Assert.Equal("hej", context.CurrentWord);
        Assert.Null(context.PreviousWord);
        Assert.False(context.IsEmpty);
    }

    [Fact]
    public void A_space_ends_the_word_and_makes_it_the_previous_word()
    {
        TypingContext context = After("hej");

        context.OnText(" ");

        Assert.Equal(string.Empty, context.CurrentWord);
        Assert.Equal("hej", context.PreviousWord);

        context.OnText("m");
        context.OnText("e");
        context.OnText("d");

        Assert.Equal("med", context.CurrentWord);
        Assert.Equal("hej", context.PreviousWord);

        context.OnText(" ");
        context.OnText("d");

        Assert.Equal("d", context.CurrentWord);
        Assert.Equal("med", context.PreviousWord);
    }

    [Fact]
    public void Several_characters_can_arrive_in_one_call()
    {
        TypingContext context = After("Hello big wor");

        Assert.Equal("wor", context.CurrentWord);
        Assert.Equal("big", context.PreviousWord);
    }

    [Theory]
    [InlineData("hello,", "", "hello")]
    [InlineData("hello, wor", "wor", "hello")]
    [InlineData("hello;world", "world", "hello")]
    [InlineData("(hello", "hello", null)]
    [InlineData("hello)", "", "hello")]
    [InlineData("one two - thr", "thr", "two")]
    [InlineData("name@example.co", "co", "example")]
    [InlineData("3 æbler og 12 pær", "pær", "12")]
    [InlineData("abc123", "abc123", null)]
    [InlineData("smørrebrød", "smørrebrød", null)]
    public void Punctuation_and_white_space_separate_words(string typed, string currentWord, string? previousWord)
    {
        TypingContext context = After(typed);

        Assert.Equal(currentWord, context.CurrentWord);
        Assert.Equal(previousWord, context.PreviousWord);
    }

    [Theory]
    [InlineData("don't", "don't")]
    [InlineData("don'", "don'")]
    [InlineData("e-mail", "e-mail")]
    [InlineData("e-", "e-")]
    [InlineData("mother-in-law", "mother-in-law")]
    [InlineData("rock'n'roll", "rock'n'roll")]
    [InlineData("'hello", "hello")]
    [InlineData("say 'hello", "hello")]
    [InlineData("-5", "5")]
    [InlineData("well--", "")]
    [InlineData("well--then", "then")]
    [InlineData("'", "")]
    [InlineData("- ", "")]
    public void Apostrophes_and_hyphens_belong_to_a_word_only_inside_it(string typed, string currentWord)
    {
        Assert.Equal(currentWord, After(typed).CurrentWord);
    }

    [Fact]
    public void A_typographic_apostrophe_is_an_apostrophe()
    {
        string word = "don" + TypographicApostrophe + "t";

        Assert.Equal(word, After("I " + word).CurrentWord);
    }

    [Fact]
    public void The_previous_word_loses_a_trailing_apostrophe_or_hyphen()
    {
        Assert.Equal("dogs", After("the dogs' bo").PreviousWord);
        Assert.Equal("well", After("well- kn").PreviousWord);
        Assert.Equal("don't", After("don't st").PreviousWord);
    }

    [Theory]
    [InlineData(".")]
    [InlineData("!")]
    [InlineData("?")]
    public void A_sentence_starts_after_a_full_stop_and_white_space(string mark)
    {
        TypingContext context = After("Hello");
        Assert.False(context.AtSentenceStart);

        context.OnText(mark);
        Assert.False(context.AtSentenceStart);

        context.OnText(" ");
        Assert.True(context.AtSentenceStart);
        Assert.True(context.CurrentWordStartsSentence);
        Assert.Equal("Hello", context.PreviousWord);

        context.OnText("W");
        Assert.False(context.AtSentenceStart);
        Assert.True(context.CurrentWordStartsSentence);
        Assert.Equal("W", context.CurrentWord);

        context.OnText("orld ");
        Assert.False(context.AtSentenceStart);
        Assert.False(context.CurrentWordStartsSentence);
    }

    [Theory]
    [InlineData("Hello.\n")]
    [InlineData("Hello\n")]
    [InlineData("Hello\r\n")]
    [InlineData("Hello\r")]
    [InlineData("Hello,\n   ")]
    [InlineData("Hello.  ")]
    [InlineData("Hello.\t")]
    [InlineData("Hello...  ")]
    [InlineData("Really?! ")]
    [InlineData("He said \"Stop!\" ")]
    [InlineData("(See below.) ")]
    [InlineData("Hello. \"")]
    [InlineData("Hello. (")]
    [InlineData("   ")]
    [InlineData("\"")]
    public void These_texts_end_at_the_start_of_a_sentence(string typed)
    {
        Assert.True(After(typed).AtSentenceStart);
    }

    [Theory]
    [InlineData("Hello ")]
    [InlineData("Hello, ")]
    [InlineData("Hello.")]
    [InlineData("Hello: ")]
    [InlineData("Hello - ")]
    [InlineData("3.5")]
    [InlineData("example.com")]
    [InlineData("Hello. W")]
    [InlineData("Hello.\nW")]
    [InlineData("don'")]
    [InlineData("Hello \"")]
    public void These_texts_do_not_end_at_the_start_of_a_sentence(string typed)
    {
        Assert.False(After(typed).AtSentenceStart);
    }

    [Theory]
    [InlineData("Hel", true)]
    [InlineData("Hello. Wor", true)]
    [InlineData("Hello.\nwor", true)]
    [InlineData("Hello. \"Wor", true)]
    [InlineData("Hello wor", false)]
    [InlineData("Hello, wor", false)]
    [InlineData("Hello.wor", false)]
    public void The_current_word_knows_whether_it_starts_a_sentence(string typed, bool expected)
    {
        Assert.Equal(expected, After(typed).CurrentWordStartsSentence);
    }

    [Fact]
    public void Backspace_shortens_the_current_word()
    {
        TypingContext context = After("hello");

        context.OnBackspace();
        Assert.Equal("hell", context.CurrentWord);

        context.OnBackspace();
        context.OnBackspace();
        Assert.Equal("he", context.CurrentWord);
    }

    [Fact]
    public void Backspace_through_a_word_boundary_returns_to_the_word_before()
    {
        TypingContext context = After("hello wo");
        Assert.Equal("wo", context.CurrentWord);
        Assert.Equal("hello", context.PreviousWord);

        context.OnBackspace();
        context.OnBackspace();
        Assert.Equal(string.Empty, context.CurrentWord);
        Assert.Equal("hello", context.PreviousWord);

        context.OnBackspace();
        Assert.Equal("hello", context.CurrentWord);
        Assert.Null(context.PreviousWord);

        context.OnBackspace();
        Assert.Equal("hell", context.CurrentWord);
    }

    [Fact]
    public void Backspace_through_the_end_of_a_sentence_undoes_the_sentence_start()
    {
        TypingContext context = After("Hi. ");
        Assert.True(context.AtSentenceStart);

        context.OnBackspace();
        Assert.False(context.AtSentenceStart);

        context.OnBackspace();
        Assert.Equal("Hi", context.CurrentWord);
    }

    [Fact]
    public void Backspace_past_everything_typed_leaves_an_empty_context_and_never_throws()
    {
        TypingContext context = After("ab");

        for (int i = 0; i < 10; i++)
        {
            context.OnBackspace();
        }

        Assert.Equal(string.Empty, context.CurrentWord);
        Assert.Null(context.PreviousWord);
        Assert.True(context.AtSentenceStart);
        Assert.True(context.IsEmpty);

        context.OnText("ny");
        Assert.Equal("ny", context.CurrentWord);
    }

    [Fact]
    public void Backspace_on_a_new_context_does_nothing()
    {
        var context = new TypingContext();

        context.OnBackspace();

        Assert.True(context.IsEmpty);
        Assert.Equal(string.Empty, context.CurrentWord);
    }

    [Fact]
    public void Backspace_removes_an_emoji_in_one_step()
    {
        TypingContext context = After("hi" + char.ConvertFromUtf32(0x1F600));
        Assert.Equal(string.Empty, context.CurrentWord);
        Assert.Equal("hi", context.PreviousWord);

        context.OnBackspace();

        Assert.Equal("hi", context.CurrentWord);
    }

    [Fact]
    public void Backspace_removes_a_windows_line_break_in_one_step()
    {
        TypingContext context = After("hi\r\n");
        Assert.True(context.AtSentenceStart);

        context.OnBackspace();

        Assert.Equal("hi", context.CurrentWord);
        Assert.False(context.AtSentenceStart);
    }

    [Fact]
    public void A_backspace_character_in_the_text_deletes()
    {
        TypingContext context = After("helo\blo w\b\b, wor");

        Assert.Equal("wor", context.CurrentWord);
        Assert.Equal("hello", context.PreviousWord);

        context.OnText("\b\b\b\b\b\b\b\b\b\b\b\b\b\b\b\b");
        Assert.True(context.IsEmpty);
    }

    [Fact]
    public void Empty_text_changes_nothing_and_null_is_rejected()
    {
        TypingContext context = After("hel");

        context.OnText(string.Empty);

        Assert.Equal("hel", context.CurrentWord);
        Assert.Throws<ArgumentNullException>(() => context.OnText(null!));
        Assert.Throws<ArgumentNullException>(() => context.Accept(null!));
    }

    [Fact]
    public void Reset_forgets_everything()
    {
        TypingContext context = After("Hello big wor");

        context.Reset();

        Assert.Equal(string.Empty, context.CurrentWord);
        Assert.Null(context.PreviousWord);
        Assert.True(context.AtSentenceStart);
        Assert.True(context.IsEmpty);

        context.OnText("ld");
        Assert.Equal("ld", context.CurrentWord);
        Assert.Null(context.PreviousWord);
    }

    [Fact]
    public void Accepting_a_completion_inserts_the_rest_of_the_word_and_a_space()
    {
        TypingContext context = After("say hel");

        TextEdit edit = context.Accept(Completion("hello"));

        Assert.Equal(new TextEdit(0, "lo "), edit);
        Assert.Equal(string.Empty, context.CurrentWord);
        Assert.Equal("hello", context.PreviousWord);
        Assert.True(context.AutoSpacePending);
    }

    [Fact]
    public void Accepting_a_correction_replaces_the_whole_word()
    {
        TypingContext context = After("hello wrold");

        TextEdit edit = context.Accept(Correction("world"));

        Assert.Equal(new TextEdit(5, "world "), edit);
        Assert.Equal(string.Empty, context.CurrentWord);
        Assert.Equal("world", context.PreviousWord);

        context.OnBackspace();
        Assert.Equal("world", context.CurrentWord);
        Assert.Equal("hello", context.PreviousWord);
    }

    [Fact]
    public void Accepting_a_suggestion_with_different_casing_replaces_the_whole_word()
    {
        TypingContext context = After("dan");

        TextEdit edit = context.Accept(Completion("Danmark"));

        Assert.Equal(new TextEdit(3, "Danmark "), edit);
        Assert.Equal("Danmark", context.PreviousWord);
    }

    [Fact]
    public void Accepting_a_danish_reading_replaces_the_digraphs()
    {
        TypingContext context = After("en roed");

        TextEdit edit = context.Accept(Correction("rød"));

        Assert.Equal(new TextEdit(4, "rød "), edit);
        Assert.Equal("rød", context.PreviousWord);
    }

    [Fact]
    public void Accepting_the_word_exactly_as_typed_only_adds_the_space()
    {
        TypingContext context = After("hello");

        Assert.Equal(new TextEdit(0, " "), context.Accept(Completion("hello")));
        Assert.Equal("hello", context.PreviousWord);
    }

    [Fact]
    public void Accepting_with_no_word_typed_inserts_the_whole_suggestion()
    {
        TypingContext context = After("hello ");

        TextEdit edit = context.Accept(Completion("world"));

        Assert.Equal(new TextEdit(0, "world "), edit);
        Assert.Equal("world", context.PreviousWord);
        Assert.Equal(string.Empty, context.CurrentWord);
    }

    [Fact]
    public void Accepting_a_word_with_an_apostrophe_continues_after_it()
    {
        TypingContext context = After("I don'");

        Assert.Equal(new TextEdit(0, "t "), context.Accept(Completion("don't")));
        Assert.Equal("don't", context.PreviousWord);
    }

    [Fact]
    public void Typing_continues_normally_after_accepting()
    {
        TypingContext context = After("Hello. wor");
        context.Accept(Completion("World"));

        Assert.False(context.AtSentenceStart);

        context.OnText("is");

        Assert.Equal("is", context.CurrentWord);
        Assert.Equal("World", context.PreviousWord);
        Assert.False(context.AutoSpacePending);
    }

    [Fact]
    public void The_pending_space_is_cleared_by_anything_that_follows()
    {
        var context = new TypingContext();

        context.OnText("hel");
        context.Accept(Completion("hello"));
        Assert.True(context.AutoSpacePending);
        context.OnBackspace();
        Assert.False(context.AutoSpacePending);
        Assert.Equal("hello", context.CurrentWord);

        context.Accept(Completion("hello"));
        Assert.True(context.AutoSpacePending);
        context.OnText(".");
        Assert.False(context.AutoSpacePending);

        context.Reset();
        context.OnText("hel");
        context.Accept(Completion("hello"));
        context.Reset();
        Assert.False(context.AutoSpacePending);
    }

    [Fact]
    public void The_edit_from_accept_reproduces_the_tracked_text()
    {
        // Replays each edit against a plain string the way the application would see it.
        string application = "Jeg bor i dan";
        TypingContext context = After(application);

        foreach (string accepted in new[] { "Danmark", "og", "spiser" })
        {
            TextEdit edit = context.Accept(Completion(accepted));
            application = application[..^edit.Backspaces] + edit.Insert;
            context.OnText("s");
            application += "s";
        }

        Assert.Equal("Jeg bor i Danmark og spiser s", application);
        Assert.Equal("s", context.CurrentWord);
        Assert.Equal("spiser", context.PreviousWord);
    }

    [Fact]
    public void Only_recent_text_is_remembered()
    {
        var context = new TypingContext();
        for (int i = 0; i < 3000; i++)
        {
            context.OnText("ord ");
        }

        context.OnText("Sidste. ny");

        Assert.Equal("ny", context.CurrentWord);
        Assert.Equal("Sidste", context.PreviousWord);
        Assert.True(context.CurrentWordStartsSentence);

        // Far more Backspaces than are remembered: the context just runs empty.
        for (int i = 0; i < 20000; i++)
        {
            context.OnBackspace();
        }

        Assert.True(context.IsEmpty);
    }

    [Fact]
    public void Very_long_text_in_one_call_keeps_its_end()
    {
        var context = new TypingContext();

        context.OnText(new string('x', 5000) + " slut. Ny sætn");

        Assert.Equal("sætn", context.CurrentWord);
        Assert.Equal("Ny", context.PreviousWord);
    }

    [Fact]
    public void Engine_and_context_work_together()
    {
        var engine = new PredictionEngine(
            Words(("Danmark", 800), ("dansk", 900), ("danske", 700), ("rød", 500), ("og", 9000)),
            Danish);
        var context = new TypingContext();

        context.OnText("Dan");
        IReadOnlyList<Suggestion> suggestions = engine.Suggest(context.CurrentWord);
        Assert.Equal(["Dansk", "Danmark", "Danske"], suggestions.Texts());
        Assert.Equal(new TextEdit(0, "mark "), context.Accept(suggestions[1]));

        context.OnText("er roed");
        suggestions = engine.Suggest(context.CurrentWord);
        Assert.Equal("rød", suggestions[0].Text);
        Assert.Equal(new TextEdit(4, "rød "), context.Accept(suggestions[0]));

        context.OnText("o");
        Assert.Equal(new TextEdit(0, "g "), context.Accept(engine.Suggest(context.CurrentWord)[0]));
        Assert.Equal("og", context.PreviousWord);
        Assert.Empty(engine.Suggest(context.CurrentWord));
    }
}
