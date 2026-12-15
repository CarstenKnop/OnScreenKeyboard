using System.Globalization;
using System.Text;

// Timing tests share the machine with every other test; running one class at a time keeps their numbers honest.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace OnScreenKeyboard.Prediction.Tests;

/// <summary>Cultures and small helpers shared by the tests.</summary>
internal static class TestSupport
{
    public static readonly CultureInfo Danish = CultureInfo.GetCultureInfo("da-DK");

    public static readonly CultureInfo AmericanEnglish = CultureInfo.GetCultureInfo("en-US");

    public static readonly CultureInfo BritishEnglish = CultureInfo.GetCultureInfo("en-GB");

    /// <summary>The byte order mark as it appears in decoded text.</summary>
    public static readonly string ByteOrderMark = ((char)0xFEFF).ToString();

    /// <summary>The right single quotation mark that word processors put in place of an apostrophe.</summary>
    public static readonly string TypographicApostrophe = ((char)0x2019).ToString();

    public static WordList Words(params (string Word, long Count)[] entries) => WordList.FromEntries(entries);

    public static WordList Parse(string text)
    {
        using var reader = new StringReader(text);
        return WordList.Parse(reader);
    }

    public static string[] Texts(this IReadOnlyList<Suggestion> suggestions) =>
        [.. suggestions.Select(suggestion => suggestion.Text)];

    /// <summary>The suggestions for a prefix as text, asking for more than any small test list can hold.</summary>
    public static string[] AllTexts(this PredictionEngine engine, string prefix) => engine.Suggest(prefix, 1000).Texts();
}

/// <summary>Builds a large, repeatable word list that looks roughly like a natural language.</summary>
internal static class SyntheticWords
{
    private static readonly string[] Onsets =
    [
        "b", "d", "f", "g", "h", "j", "k", "l", "m", "n", "p", "r", "s", "t", "v",
        "bl", "br", "dr", "fl", "fr", "gr", "kl", "kr", "pl", "pr", "sk", "sp", "st", "tr", string.Empty,
    ];

    private static readonly string[] Vowels = ["a", "e", "i", "o", "u", "y", "æ", "ø", "å", "ei", "ou"];

    private static readonly string[] Codas = [string.Empty, string.Empty, "n", "r", "s", "t", "l", "nd", "ng", "st", "rt", "k"];

    private static readonly int[] SyllableCounts = [1, 2, 2, 2, 3, 3, 3, 3, 4, 4, 5];

    /// <summary>
    /// Returns <paramref name="count"/> distinct words, most frequent first, with counts that fall off the way
    /// word frequencies do in real text. Every fiftieth word is capitalised like a name.
    /// </summary>
    public static List<(string Word, long Count)> Generate(int count, int seed = 20261211)
    {
        var random = new Random(seed);
        var seen = new HashSet<string>(count, StringComparer.Ordinal);
        var words = new List<(string Word, long Count)>(count);
        var builder = new StringBuilder();

        while (words.Count < count)
        {
            builder.Clear();
            int syllables = SyllableCounts[random.Next(SyllableCounts.Length)];
            for (int i = 0; i < syllables; i++)
            {
                builder.Append(Onsets[random.Next(Onsets.Length)]);
                builder.Append(Vowels[random.Next(Vowels.Length)]);
                builder.Append(Codas[random.Next(Codas.Length)]);
            }

            string word = builder.ToString();
            if (!seen.Add(word))
            {
                continue;
            }

            if (words.Count % 50 == 49)
            {
                word = char.ToUpperInvariant(word[0]) + word[1..];
            }

            words.Add((word, Math.Max(1, 1_000_000_000L / (words.Count + 1))));
        }

        return words;
    }
}
