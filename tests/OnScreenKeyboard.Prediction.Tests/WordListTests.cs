using System.Text;
using static OnScreenKeyboard.Prediction.Tests.TestSupport;

namespace OnScreenKeyboard.Prediction.Tests;

public class WordListTests
{
    [Fact]
    public void Parse_reads_word_tab_count_lines()
    {
        WordList words = Parse("og\t900\nhus\t50\nhund\t70\n");

        Assert.Equal(3, words.Count);
        Assert.True(words.Contains("og"));
        Assert.True(words.Contains("hus"));
        Assert.True(words.Contains("hund"));
        Assert.Equal(["hund", "hus"], new PredictionEngine(words, Danish).AllTexts("hu"));
    }

    [Fact]
    public void Parse_ignores_comments_and_blank_lines()
    {
        WordList words = Parse("# Danish word list\n\nhus\t50\n   \n  # indented comment\t7\nhund\t70\n\n#hest\t10\n");

        Assert.Equal(2, words.Count);
        Assert.False(words.Contains("hest"));
        Assert.False(words.Contains("#hest"));
        Assert.False(words.Contains("#"));
    }

    [Fact]
    public void Parse_ranks_lines_without_counts_in_file_order()
    {
        WordList words = Parse("bil\nbille\nbillede\nbillig\n");

        Assert.Equal(4, words.Count);
        Assert.Equal(["bil", "bille", "billede", "billig"], new PredictionEngine(words, Danish).AllTexts("b"));
    }

    [Fact]
    public void Parse_places_a_line_without_count_directly_below_the_lines_before_it()
    {
        // "bold" has no count: it ranks below "bil" and "bord", which come before it, and above "bog",
        // which comes after it with a lower count than anything before.
        WordList words = Parse("bil\t500\nbord\t300\nbold\nbog\t200\nby\t400\n");

        Assert.Equal(["bil", "by", "bord", "bold", "bog"], new PredictionEngine(words, Danish).AllTexts("b"));
    }

    [Fact]
    public void Parse_treats_a_count_that_is_not_a_number_as_missing()
    {
        WordList words = Parse("bil\t500\nbord\tmange\nbog\t200\n");

        Assert.Equal(["bil", "bord", "bog"], new PredictionEngine(words, Danish).AllTexts("b"));
    }

    [Fact]
    public void Parse_accepts_crlf_line_ends()
    {
        WordList words = Parse("# header\r\nhus\t50\r\n\r\nhund\t70\r\nhest\r\n");

        Assert.Equal(3, words.Count);
        Assert.True(words.Contains("hest"));
        Assert.Equal(["hund", "hus", "hest"], new PredictionEngine(words, Danish).AllTexts("h"));
    }

    [Fact]
    public void Parse_skips_a_byte_order_mark()
    {
        WordList words = Parse(ByteOrderMark + "hus\t50\nhund\t70\n");

        Assert.Equal(2, words.Count);
        Assert.True(words.Contains("hus"));
        Assert.Equal(["hund", "hus"], new PredictionEngine(words, Danish).AllTexts("h"));
    }

    [Fact]
    public void Parse_skips_a_byte_order_mark_in_front_of_a_comment()
    {
        WordList words = Parse(ByteOrderMark + "# comment\nhus\t50\n");

        Assert.Equal(1, words.Count);
        Assert.True(words.Contains("hus"));
    }

    [Fact]
    public void Parse_keeps_the_highest_count_of_a_duplicated_word()
    {
        // "hat" appears three times; with its best count of 90 it must rank above "hav" (60).
        WordList words = Parse("hat\t10\nhav\t60\nhat\t90\nhat\t30\n");

        Assert.Equal(2, words.Count);
        Assert.Equal(["hat", "hav"], new PredictionEngine(words, Danish).AllTexts("ha"));
    }

    [Fact]
    public void Parse_keeps_the_first_position_of_a_duplicated_word_without_counts()
    {
        WordList words = Parse("hat\nhav\nhat\nhane\n");

        Assert.Equal(3, words.Count);
        Assert.Equal(["hat", "hav", "hane"], new PredictionEngine(words, Danish).AllTexts("ha"));
    }

    [Fact]
    public void Parse_keeps_spellings_that_differ_only_in_casing_apart()
    {
        WordList words = Parse("polish\t40\nPolish\t70\n");

        Assert.Equal(2, words.Count);
        Assert.Equal(["Polish", "polish"], new PredictionEngine(words, AmericanEnglish).AllTexts("pol"));
    }

    [Fact]
    public void Parse_ignores_columns_after_the_count_and_space_around_fields()
    {
        WordList words = Parse("  hus \t 50 \tnoun\nhund\t70\textra\tcolumns\n");

        Assert.Equal(2, words.Count);
        Assert.True(words.Contains("hus"));
        Assert.Equal(["hund", "hus"], new PredictionEngine(words, Danish).AllTexts("h"));
    }

    [Fact]
    public void Parse_of_empty_text_gives_an_empty_list()
    {
        WordList words = Parse(string.Empty);

        Assert.Equal(0, words.Count);
        Assert.False(words.Contains("hus"));
        Assert.Empty(new PredictionEngine(words, Danish).Suggest("h"));
    }

    [Fact]
    public void Parse_rejects_null()
    {
        Assert.Throws<ArgumentNullException>(() => WordList.Parse(null!));
    }

    [Fact]
    public void Contains_ignores_casing()
    {
        WordList words = Words(("Danmark", 10), ("æble", 5), ("I", 100), ("Monday", 3));

        Assert.True(words.Contains("Danmark"));
        Assert.True(words.Contains("danmark"));
        Assert.True(words.Contains("DANMARK"));
        Assert.True(words.Contains("ÆBLE"));
        Assert.True(words.Contains("Æble"));
        Assert.True(words.Contains("i"));
        Assert.True(words.Contains("monday"));
        Assert.False(words.Contains("Dan"));
        Assert.False(words.Contains("Danmarks"));
        Assert.False(words.Contains(string.Empty));
    }

    [Fact]
    public void Contains_treats_the_typographic_apostrophe_as_the_plain_one()
    {
        WordList words = Words(("don't", 10));

        Assert.True(words.Contains("don" + TypographicApostrophe + "t"));
        Assert.True(words.Contains("DON'T"));
    }

    [Fact]
    public void FromEntries_builds_a_list_and_keeps_the_highest_count_of_duplicates()
    {
        WordList words = Words(("hat", 10), ("hav", 60), ("hat", 90), ("  hane  ", 5), (string.Empty, 1000));

        Assert.Equal(3, words.Count);
        Assert.True(words.Contains("hane"));
        Assert.Equal(["hat", "hav", "hane"], new PredictionEngine(words, Danish).AllTexts("ha"));
    }

    [Fact]
    public void FromEntries_ranks_equal_counts_in_the_order_given()
    {
        WordList words = Words(("sol", 7), ("sommer", 7), ("sne", 7));

        Assert.Equal(["sol", "sommer", "sne"], new PredictionEngine(words, Danish).AllTexts("s"));
    }

    [Fact]
    public void FromEntries_rejects_null()
    {
        Assert.Throws<ArgumentNullException>(() => WordList.FromEntries(null!));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Load_reads_a_utf8_file_with_or_without_byte_order_mark(bool withByteOrderMark)
    {
        string path = Path.Combine(Path.GetTempPath(), $"osk-wordlist-{Guid.NewGuid():N}.txt");
        try
        {
            File.WriteAllText(
                path,
                "# Dansk\r\nrød\t120\r\nrødgrød\t15\r\nfløde\t40\r\nDanmark\t300\r\nå\r\n",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: withByteOrderMark));

            WordList words = WordList.Load(path);

            Assert.Equal(5, words.Count);
            Assert.True(words.Contains("RØD"));
            Assert.True(words.Contains("danmark"));
            Assert.True(words.Contains("Å"));
            Assert.Equal(["rød", "rødgrød"], new PredictionEngine(words, Danish).AllTexts("rø"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Load_reads_a_utf16_file_that_starts_with_a_byte_order_mark(bool bigEndian)
    {
        string path = Path.Combine(Path.GetTempPath(), $"osk-wordlist-{Guid.NewGuid():N}.txt");
        try
        {
            File.WriteAllText(path, "rød\t120\nrødgrød\t15\n", new UnicodeEncoding(bigEndian, byteOrderMark: true));

            WordList words = WordList.Load(path);

            Assert.Equal(2, words.Count);
            Assert.Equal(["rød", "rødgrød"], new PredictionEngine(words, Danish).AllTexts("r"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Load_does_not_stop_at_invalid_utf8()
    {
        string path = Path.Combine(Path.GetTempPath(), $"osk-wordlist-{Guid.NewGuid():N}.txt");
        try
        {
            byte[] valid = Encoding.UTF8.GetBytes("hus\t50\n");
            byte[] broken = [(byte)'h', 0xC3, (byte)'s', (byte)'t', (byte)'\t', (byte)'9', (byte)'\n'];
            byte[] after = Encoding.UTF8.GetBytes("hund\t70\n");
            File.WriteAllBytes(path, [.. valid, .. broken, .. after]);

            WordList words = WordList.Load(path);

            Assert.Equal(3, words.Count);
            Assert.True(words.Contains("hus"));
            Assert.True(words.Contains("hund"));
            Assert.True(words.Contains("h�st"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Load_reports_a_missing_file()
    {
        string path = Path.Combine(Path.GetTempPath(), $"osk-missing-{Guid.NewGuid():N}.txt");

        Assert.Throws<FileNotFoundException>(() => WordList.Load(path));
    }
}
