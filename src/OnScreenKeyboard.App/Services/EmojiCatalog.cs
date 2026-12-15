using System.IO;
using System.Text;
using System.Text.Json;

namespace OnScreenKeyboard.App.Services;

/// <summary>One emoji of the catalogue.</summary>
/// <param name="Emoji">The emoji sequence without a skin tone.</param>
/// <param name="Name">English name.</param>
/// <param name="Keywords">Search words, English and Danish.</param>
/// <param name="HasTone">True when a skin tone can be applied.</param>
internal sealed record EmojiEntry(string Emoji, string Name, IReadOnlyList<string> Keywords, bool HasTone);

/// <summary>A group of emoji with its tab icon.</summary>
internal sealed record EmojiCategory(string Id, string Icon, string Name, IReadOnlyList<EmojiEntry> Emoji);

/// <summary>Reads Assets/emoji.json (built by tools/emoji-data/build.py).</summary>
internal static class EmojiCatalog
{
    private const int FirstTone = 0x1F3FB;
    private const int VariationSelector16 = 0xFE0F;

    /// <summary>Loads the catalogue; a missing or damaged file gives an empty list.</summary>
    public static IReadOnlyList<EmojiCategory> Load(string path)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
            var categories = new List<EmojiCategory>();
            foreach (JsonElement category in document.RootElement.GetProperty("categories").EnumerateArray())
            {
                var entries = new List<EmojiEntry>();
                foreach (JsonElement e in category.GetProperty("emoji").EnumerateArray())
                {
                    string[] keywords = e.TryGetProperty("k", out JsonElement k)
                        ? [.. k.EnumerateArray().Select(x => x.GetString() ?? "")]
                        : [];
                    entries.Add(new EmojiEntry(
                        e.GetProperty("e").GetString() ?? "",
                        e.TryGetProperty("n", out JsonElement n) ? n.GetString() ?? "" : "",
                        keywords,
                        e.TryGetProperty("tone", out JsonElement tone) && tone.ValueKind == JsonValueKind.True));
                }

                entries.RemoveAll(e => e.Emoji.Length == 0);
                categories.Add(new EmojiCategory(
                    category.GetProperty("id").GetString() ?? "",
                    category.GetProperty("icon").GetString() ?? "",
                    category.GetProperty("name").GetProperty("en").GetString() ?? "",
                    entries));
            }

            return categories;
        }
        catch (Exception ex) when (ex is IOException or JsonException or KeyNotFoundException or InvalidOperationException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>
    /// Applies a skin tone (1 = light ... 5 = dark; 0 = none). The modifier goes directly after
    /// the first code point, and a variation selector in that place is dropped.
    /// </summary>
    public static string ApplyTone(EmojiEntry entry, int tone)
    {
        if (!entry.HasTone || tone is < 1 or > 5)
        {
            return entry.Emoji;
        }

        var result = new StringBuilder(entry.Emoji.Length + 2);
        bool first = true;
        bool afterFirst = false;
        foreach (Rune rune in entry.Emoji.EnumerateRunes())
        {
            if (afterFirst)
            {
                afterFirst = false;
                if (rune.Value == VariationSelector16)
                {
                    continue;
                }
            }

            result.Append(rune.ToString());
            if (first)
            {
                first = false;
                afterFirst = true;
                result.Append(new Rune(FirstTone + tone - 1).ToString());
            }
        }

        return result.ToString();
    }
}
