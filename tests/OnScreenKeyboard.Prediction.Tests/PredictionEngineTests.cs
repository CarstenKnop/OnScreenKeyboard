using System.Globalization;
using static OnScreenKeyboard.Prediction.Tests.TestSupport;

namespace OnScreenKeyboard.Prediction.Tests;

public class PredictionEngineTests
{
    private static readonly WordList DanishWords = Words(
        ("og", 9000),
        ("det", 8000),
        ("der", 7000),
        ("den", 6500),
        ("de", 6000),
        ("dansk", 900),
        ("Danmark", 800),
        ("danske", 700),
        ("danser", 300),
        ("dag", 2000),
        ("dage", 600),
        ("dagen", 500),
        ("æble", 120),
        ("æbler", 60),
        ("øl", 150),
        ("år", 1500));

    private static readonly WordList EnglishWords = Words(
        ("the", 50000),
        ("I", 20000),
        ("in", 18000),
        ("is", 15000),
        ("it", 14000),
        ("if", 5000),
        ("into", 2500),
        ("Monday", 400),
        ("money", 900),
        ("month", 800),
        ("iPhone", 300),
        ("ice", 350),
        ("don't", 700),
        ("done", 650),
        ("USA", 500),
        ("use", 3000));

    private static PredictionEngine DanishEngine() => new(DanishWords, Danish);

    private static PredictionEngine EnglishEngine() => new(EnglishWords, AmericanEnglish);

    [Fact]
    public void Suggest_returns_completions_most_frequent_first()
    {
        IReadOnlyList<Suggestion> suggestions = DanishEngine().Suggest("d");

        Assert.Equal(["det", "der", "den", "de"], suggestions.Texts());
        Assert.All(suggestions, suggestion => Assert.Equal(SuggestionKind.Completion, suggestion.Kind));
    }

    [Fact]
    public void Suggest_returns_four_suggestions_unless_told_otherwise()
    {
        PredictionEngine engine = DanishEngine();

        Assert.Equal(4, engine.Suggest("d").Count);
        Assert.Equal(["det", "der"], engine.Suggest("d", 2).Texts());
        Assert.Equal(["det", "der", "den", "de", "dag"], engine.Suggest("d", 5).Texts());
    }

    [Fact]
    public void Suggest_narrows_as_the_prefix_grows()
    {
        PredictionEngine engine = DanishEngine();

        Assert.Equal(["dag", "dansk", "Danmark", "danske"], engine.Suggest("da").Texts());
        Assert.Equal(["dansk", "Danmark", "danske", "danser"], engine.Suggest("dan").Texts());
        Assert.Equal(["dansk", "danske", "danser"], engine.Suggest("dans").Texts());
    }

    [Fact]
    public void Suggest_orders_scores_from_high_to_low()
    {
        IReadOnlyList<Suggestion> suggestions = DanishEngine().Suggest("d", 10);

        Assert.Equal(10, suggestions.Count);
        for (int i = 1; i < suggestions.Count; i++)
        {
            Assert.True(suggestions[i - 1].Score > suggestions[i].Score, $"score {i - 1} is not above score {i}");
        }
    }

    [Fact]
    public void Suggest_returns_nothing_for_an_empty_prefix()
    {
        Assert.Empty(DanishEngine().Suggest(string.Empty));
    }

    [Fact]
    public void Suggest_returns_nothing_when_nothing_matches_or_nothing_is_wanted()
    {
        PredictionEngine engine = DanishEngine();

        Assert.Empty(engine.Suggest("x"));
        Assert.Empty(engine.Suggest("qqqqqq"));
        Assert.Empty(engine.Suggest("d", 0));
        Assert.Empty(engine.Suggest("d", -3));
        Assert.Empty(engine.Suggest(new string('d', 500)));
    }

    [Fact]
    public void Suggest_rejects_null()
    {
        Assert.Throws<ArgumentNullException>(() => DanishEngine().Suggest(null!));
    }

    [Fact]
    public void Constructor_rejects_null_arguments()
    {
        Assert.Throws<ArgumentNullException>(() => new PredictionEngine(null!, Danish));
        Assert.Throws<ArgumentNullException>(() => new PredictionEngine(DanishWords, null!));
    }

    [Fact]
    public void Lower_case_prefix_keeps_the_casing_of_the_word_list()
    {
        Assert.Equal(["dansk", "Danmark", "danske", "danser"], DanishEngine().Suggest("dan").Texts());
        Assert.Equal(["money", "month", "Monday"], EnglishEngine().Suggest("mon").Texts());
    }

    [Fact]
    public void Typing_i_offers_the_english_pronoun()
    {
        IReadOnlyList<Suggestion> suggestions = EnglishEngine().Suggest("i");

        Assert.Equal(["I", "in", "is", "it"], suggestions.Texts());
    }

    [Fact]
    public void Capitalised_prefix_capitalises_the_suggestions()
    {
        Assert.Equal(["Dansk", "Danmark", "Danske", "Danser"], DanishEngine().Suggest("Dan").Texts());
        Assert.Equal(["Money", "Month", "Monday"], EnglishEngine().Suggest("Mo").Texts());
    }

    [Fact]
    public void A_single_upper_case_letter_capitalises_instead_of_shouting()
    {
        Assert.Equal(["Det", "Der", "Den", "De"], DanishEngine().Suggest("D").Texts());
        Assert.Equal(["Æble", "Æbler"], DanishEngine().Suggest("Æ").Texts());
    }

    [Fact]
    public void Upper_case_prefix_of_two_letters_or_more_gives_upper_case_suggestions()
    {
        Assert.Equal(["DAG", "DANSK", "DANMARK", "DANSKE"], DanishEngine().Suggest("DA").Texts());
        Assert.Equal(["ÆBLE", "ÆBLER"], DanishEngine().Suggest("ÆB").Texts());
        Assert.Equal(["MONEY", "MONTH", "MONDAY"], EnglishEngine().Suggest("MON").Texts());
    }

    [Fact]
    public void Mixed_case_prefix_that_starts_upper_case_capitalises()
    {
        Assert.Equal(["Dansk", "Danmark", "Danske", "Danser"], DanishEngine().Suggest("DaN").Texts());
    }

    [Fact]
    public void Mixed_case_prefix_that_starts_lower_case_keeps_the_casing_of_the_word_list()
    {
        Assert.Equal(["dansk", "Danmark", "danske", "danser"], DanishEngine().Suggest("dAN").Texts());
    }

    [Fact]
    public void The_word_as_typed_is_not_suggested()
    {
        PredictionEngine engine = DanishEngine();

        Assert.Equal(["danske"], engine.Suggest("dansk").Texts());
        Assert.Equal(["Danske"], engine.Suggest("Dansk").Texts());
        Assert.Equal(["DANSKE"], engine.Suggest("DANSK").Texts());
        Assert.DoesNotContain("I", EnglishEngine().Suggest("I").Texts());
        Assert.DoesNotContain("USA", EnglishEngine().Suggest("USA").Texts());
    }

    [Fact]
    public void The_word_as_typed_is_suggested_in_its_dictionary_casing_when_that_differs()
    {
        Assert.Equal(["Danmark"], DanishEngine().Suggest("danmark").Texts());
        Assert.Equal(["Monday"], EnglishEngine().Suggest("monday").Texts());
        Assert.Contains("USA", EnglishEngine().Suggest("usa").Texts());
    }

    [Fact]
    public void Suggestions_that_become_equal_after_casing_are_offered_once()
    {
        var engine = new PredictionEngine(Words(("polish", 40), ("Polish", 70), ("police", 90)), AmericanEnglish);

        Assert.Equal(["police", "Polish", "polish"], engine.Suggest("pol").Texts());
        Assert.Equal(["Police", "Polish"], engine.Suggest("Pol").Texts());
        Assert.Equal(["POLICE", "POLISH"], engine.Suggest("POL").Texts());
    }

    [Fact]
    public void A_name_with_capitals_inside_keeps_its_spelling_unless_the_prefix_is_upper_case()
    {
        PredictionEngine engine = EnglishEngine();

        Assert.Contains("iPhone", engine.Suggest("ip").Texts());
        Assert.Equal(["iPhone"], engine.Suggest("Ip").Texts());
        Assert.Equal(["iPhone"], engine.Suggest("Iph").Texts());
        Assert.Equal(["IPHONE"], engine.Suggest("IP").Texts());
    }

    [Fact]
    public void An_apostrophe_is_part_of_the_prefix()
    {
        PredictionEngine engine = EnglishEngine();

        Assert.Equal(["don't", "done"], engine.Suggest("don").Texts());

        // "done" is still offered after the apostrophe, but only as a correction of it.
        Assert.Equal(
            [new Suggestion("don't", SuggestionKind.Completion, 0), new Suggestion("done", SuggestionKind.Correction, 0)],
            engine.Suggest("don'").Select(suggestion => suggestion with { Score = 0 }));
        Assert.Equal(["don't", "done"], engine.Suggest("don" + TypographicApostrophe).Texts());
        Assert.Equal(["Don't", "Done"], engine.Suggest("Don'").Texts());
    }

    [Fact]
    public void A_word_typed_in_full_with_a_typographic_apostrophe_is_not_offered_back()
    {
        Assert.Empty(EnglishEngine().Suggest("don" + TypographicApostrophe + "t"));
    }

    [Fact]
    public void Matching_uses_the_lower_casing_rules_of_the_culture()
    {
        // Turkish pairs I with dotless ı and İ with i; English pairs I with i.
        WordList words = Words(("ısı", 30), ("isim", 20), ("Isparta", 10));
        var turkish = new PredictionEngine(words, CultureInfo.GetCultureInfo("tr-TR"));
        var english = new PredictionEngine(words, AmericanEnglish);

        Assert.Equal(["ISI", "ISPARTA"], turkish.Suggest("IS").Texts());
        Assert.Equal(["İSİM"], turkish.Suggest("İS").Texts());
        Assert.Equal(["isim"], turkish.Suggest("is").Texts());
        Assert.Equal(["ISIM", "ISPARTA"], english.Suggest("IS").Texts());
    }

    [Fact]
    public void British_and_american_english_behave_alike()
    {
        var british = new PredictionEngine(EnglishWords, BritishEnglish);

        Assert.Equal(EnglishEngine().Suggest("i").Texts(), british.Suggest("i").Texts());
        Assert.Equal(["Money", "Month", "Monday"], british.Suggest("Mon").Texts());
    }

    [Fact]
    public void One_word_list_serves_several_engines()
    {
        var first = new PredictionEngine(DanishWords, Danish);
        var second = new PredictionEngine(DanishWords, Danish);
        first.Learn("danser");

        Assert.Equal("danser", first.Suggest("dan")[0].Text);
        Assert.Equal("dansk", second.Suggest("dan")[0].Text);
    }

    [Fact]
    public void Learn_makes_an_unknown_word_a_suggestion()
    {
        PredictionEngine engine = DanishEngine();
        Assert.Empty(engine.Suggest("kv"));

        engine.Learn("kvanteflux");

        Suggestion suggestion = Assert.Single(engine.Suggest("kv"));
        Assert.Equal("kvanteflux", suggestion.Text);
        Assert.Equal(SuggestionKind.Learned, suggestion.Kind);
    }

    [Fact]
    public void Learn_boosts_a_dictionary_word_above_more_frequent_ones()
    {
        PredictionEngine engine = DanishEngine();
        Assert.Equal(["dansk", "Danmark", "danske", "danser"], engine.Suggest("dan").Texts());

        engine.Learn("danser");

        IReadOnlyList<Suggestion> suggestions = engine.Suggest("dan");
        Assert.Equal(["danser", "dansk", "Danmark", "danske"], suggestions.Texts());
        Assert.Equal(SuggestionKind.Learned, suggestions[0].Kind);
        Assert.Equal(SuggestionKind.Completion, suggestions[1].Kind);
        Assert.True(suggestions[0].Score > suggestions[1].Score);
    }

    [Fact]
    public void Learn_brings_a_rare_word_into_the_top_suggestions()
    {
        PredictionEngine engine = DanishEngine();
        Assert.DoesNotContain("danser", engine.Suggest("d").Texts());

        engine.Learn("danser");

        Assert.Equal("danser", engine.Suggest("d")[0].Text);
    }

    [Fact]
    public void Learning_a_word_more_often_ranks_it_higher()
    {
        PredictionEngine engine = DanishEngine();
        engine.Learn("dagen");
        engine.Learn("danser");
        Assert.Equal(["dagen", "danser"], engine.Suggest("da", 2).Texts());

        engine.Learn("danser");

        Assert.Equal(["danser", "dagen"], engine.Suggest("da", 2).Texts());
    }

    [Fact]
    public void Learn_keeps_the_dictionary_casing_of_a_known_word()
    {
        PredictionEngine engine = DanishEngine();

        engine.Learn("DANMARK");

        Assert.Equal("Danmark", engine.Suggest("dan")[0].Text);
        Assert.Equal(SuggestionKind.Learned, engine.Suggest("dan")[0].Kind);
    }

    [Fact]
    public void Learn_remembers_an_unknown_word_in_its_least_capitalised_form()
    {
        PredictionEngine engine = DanishEngine();

        engine.Learn("Kvanteflux");
        Assert.Equal(["Kvanteflux"], engine.Suggest("kv").Texts());

        engine.Learn("kvanteflux");
        Assert.Equal(["kvanteflux"], engine.Suggest("kv").Texts());
        Assert.Equal(["Kvanteflux"], engine.Suggest("Kv").Texts());

        engine.Learn("KVANTEFLUX");
        Assert.Equal(["kvanteflux"], engine.Suggest("kv").Texts());
    }

    [Fact]
    public void Learn_does_not_offer_the_word_back_once_it_is_typed_in_full()
    {
        PredictionEngine engine = DanishEngine();
        engine.Learn("kvanteflux");

        Assert.Empty(engine.Suggest("kvanteflux"));
    }

    [Fact]
    public void Learn_ignores_text_without_letters()
    {
        PredictionEngine engine = DanishEngine();

        engine.Learn(string.Empty);
        engine.Learn("   ");
        engine.Learn("1234");
        engine.Learn("--");
        engine.Learn(new string('k', 500));

        Assert.Empty(engine.Suggest("1"));
        Assert.Empty(engine.Suggest("-"));
        Assert.Empty(engine.Suggest("k"));
        Assert.Throws<ArgumentNullException>(() => engine.Learn(null!));
    }

    [Fact]
    public void Learn_trims_surrounding_white_space()
    {
        PredictionEngine engine = DanishEngine();

        engine.Learn("  kvanteflux \n");

        Assert.Equal(["kvanteflux"], engine.Suggest("kva").Texts());
    }

    [Fact]
    public void ClearLearned_restores_the_ranking_of_the_word_list()
    {
        PredictionEngine engine = DanishEngine();
        engine.Learn("danser");
        engine.Learn("kvanteflux");

        engine.ClearLearned();

        Assert.Equal(["dansk", "Danmark", "danske", "danser"], engine.Suggest("dan").Texts());
        Assert.Empty(engine.Suggest("kv"));
    }

    [Fact]
    public void Suggest_gives_the_same_answer_every_time()
    {
        PredictionEngine engine = DanishEngine();
        engine.Learn("danser");

        IReadOnlyList<Suggestion> first = engine.Suggest("dan");
        engine.Suggest("æ");
        engine.Suggest("Dnask");
        IReadOnlyList<Suggestion> second = engine.Suggest("dan");

        Assert.Equal(first, second);
        Assert.NotSame(first, second);
    }
}
