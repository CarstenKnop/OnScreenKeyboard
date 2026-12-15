using System.Text;

namespace EmojiProbe;

/// <summary>One test string of the probe.</summary>
/// <param name="Label">Short name, shown under the emoji on the contact sheet.</param>
/// <param name="Text">The emoji sequence.</param>
/// <param name="ExpectSingleGlyph">
/// What <c>IsSingleGlyph</c> has to answer for Segoe UI Emoji on Windows 11; the probe reports a mismatch.
/// </param>
internal sealed record Sample(string Label, string Text, bool ExpectSingleGlyph = true)
{
    /// <summary>The emoji the contact sheet, the benchmark and the thread test use: 56 strings, eight of them unsupported on purpose.</summary>
    public static IReadOnlyList<Sample> All { get; } =
    [
        new("grinning", "\U0001F600"),
        new("party popper", "\U0001F389"),
        new("heart VS16", "\u2764\uFE0F"),
        new("thumb tone", "\U0001F44D\U0001F3FD"),
        new("family ZWJ", "\U0001F468\u200D\U0001F469\u200D\U0001F467\u200D\U0001F466"),
        new("keycap 1", "1\uFE0F\u20E3"),
        new("(c) VS16", "\u00A9\uFE0F"),
        new("tears of joy", "\U0001F602"),

        new("smile VS16", "\u263A\uFE0F"),
        new("rocket", "\U0001F680"),
        new("rainbow", "\U0001F308"),
        new("pizza", "\U0001F355"),
        new("dog", "\U0001F436"),
        new("globe", "\U0001F30D"),
        new("fire", "\U0001F525"),
        new("hundred", "\U0001F4AF"),

        new("rainbow flag", "\U0001F3F3\uFE0F\u200D\U0001F308"),
        new("pirate flag", "\U0001F3F4\u200D\u2620\uFE0F"),
        new("trans flag", "\U0001F3F3\uFE0F\u200D\u26A7\uFE0F"),
        new("coder dark", "\U0001F469\U0001F3FF\u200D\U0001F4BB"),
        new("handshake 2t", "\U0001FAF1\U0001F3FB\u200D\U0001FAF2\U0001F3FF"),
        new("couple heart", "\U0001F469\u200D\u2764\uFE0F\u200D\U0001F468"),
        new("polar bear", "\U0001F43B\u200D\u2744\uFE0F"),
        new("phoenix", "\U0001F426\u200D\U0001F525"),

        new("eye bubble", "\U0001F441\uFE0F\u200D\U0001F5E8\uFE0F"),
        new("mermaid", "\U0001F9DC\u200D\u2640\uFE0F"),
        new("wave dark", "\U0001F44B\U0001F3FF"),
        new("walking", "\U0001F6B6"),
        new("arrow VS16", "\u2194\uFE0F"),
        new("check VS16", "\u2714\uFE0F"),
        new("warning VS16", "\u26A0\uFE0F"),
        new("sun VS16", "\u2600\uFE0F"),

        new("keycap #", "#\uFE0F\u20E3"),
        new("recycle VS16", "\u267B\uFE0F"),
        new("skull VS16", "\u2620\uFE0F"),
        new("wavy dash", "\u3030\uFE0F"),
        new("small square", "\u25AB\uFE0F"),
        new("large square", "\u2B1B"),
        new("football", "\u26BD"),
        new("note", "\U0001F3B5"),

        new("light bulb", "\U0001F4A1"),
        new("cake", "\U0001F370"),
        new("eye bags U16", "\U0001FAE9"),
        new("heart no VS", "\u2764"),
        new("flag DK", "\U0001F1E9\U0001F1F0", ExpectSingleGlyph: false),
        new("flag England", "\U0001F3F4\U000E0067\U000E0062\U000E0065\U000E006E\U000E0067\U000E007F", ExpectSingleGlyph: false),
        new("bogus ZWJ", "\U0001F600\u200D\U0001F389", ExpectSingleGlyph: false),
        new("bogus tone", "\U0001F389\U0001F3FD", ExpectSingleGlyph: false),

        new("unassigned", "\U0001FAFF", ExpectSingleGlyph: false),
        new("private use", "\uE000", ExpectSingleGlyph: false),
        new("two emoji", "\U0001F600\U0001F389", ExpectSingleGlyph: false),
        new("flag US", "\U0001F1FA\U0001F1F8", ExpectSingleGlyph: false),
        new("gear VS16", "\u2699\uFE0F"),
        new("keyboard VS16", "\u2328\uFE0F"),
        new("thumb down", "\U0001F44E"),
        new("clap light", "\U0001F44F\U0001F3FB"),
    ];

    /// <summary>The code points of <see cref="Text"/>, such as <c>U+1F44D U+1F3FD</c>.</summary>
    public string CodePoints
    {
        get
        {
            StringBuilder builder = new();
            foreach (Rune rune in Text.EnumerateRunes())
            {
                builder.Append(builder.Length == 0 ? "U+" : " U+").Append(rune.Value.ToString("X4"));
            }

            return builder.ToString();
        }
    }
}
