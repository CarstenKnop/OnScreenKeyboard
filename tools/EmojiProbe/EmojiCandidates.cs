using OnScreenKeyboard.EmojiRendering;

namespace EmojiProbe;

/// <summary>
/// Builds long lists of different emoji the font supports, for the steps that need many more than the
/// hand-picked <see cref="Sample"/> strings.
/// </summary>
internal static class EmojiCandidates
{
    private static readonly string[] SkinTones = ["\U0001F3FB", "\U0001F3FC", "\U0001F3FD", "\U0001F3FE", "\U0001F3FF"];

    /// <summary>The blocks in which every assigned code point is an emoji with emoji presentation or a pictograph.</summary>
    private static readonly (int First, int Last)[] PictographBlocks =
    [
        (0x1F300, 0x1F5FF), (0x1F600, 0x1F64F), (0x1F680, 0x1F6FF), (0x1F900, 0x1F9FF), (0x1FA70, 0x1FAFF),
    ];

    /// <summary>Miscellaneous Symbols and Dingbats: mostly text-default symbols that need U+FE0F to become emoji.</summary>
    private static readonly (int First, int Last) SymbolBlocks = (0x2600, 0x27BF);

    /// <summary>
    /// Collects up to <paramref name="count"/> different strings the renderer reports as a single glyph:
    /// single pictographs first, then symbols followed by U+FE0F, then pictographs with each of the five
    /// skin tones, skipping everything in <paramref name="exclude"/>.
    /// </summary>
    public static Found Find(ColorEmojiRenderer renderer, int count, IReadOnlySet<string>? exclude = null)
    {
        List<string> found = [];
        int examined = 0;

        void TryAdd(string candidate)
        {
            if (found.Count >= count || exclude?.Contains(candidate) == true)
            {
                return;
            }

            examined++;
            if (renderer.IsSingleGlyph(candidate))
            {
                found.Add(candidate);
            }
        }

        foreach ((int first, int last) in PictographBlocks)
        {
            for (int codePoint = first; codePoint <= last; codePoint++)
            {
                TryAdd(char.ConvertFromUtf32(codePoint));
            }
        }

        int pictographs = found.Count;
        for (int codePoint = SymbolBlocks.First; codePoint <= SymbolBlocks.Last; codePoint++)
        {
            TryAdd(char.ConvertFromUtf32(codePoint) + "\uFE0F");
        }

        int symbols = found.Count - pictographs;
        for (int index = 0; index < pictographs && found.Count < count; index++)
        {
            foreach (string tone in SkinTones)
            {
                TryAdd(found[index] + tone);
            }
        }

        return new Found(found, pictographs, symbols, found.Count - pictographs - symbols, examined);
    }

    /// <summary>The result of <see cref="Find"/>.</summary>
    /// <param name="Emoji">The emoji found, in the order described at <see cref="Find"/>.</param>
    /// <param name="Pictographs">How many of them are single pictographs.</param>
    /// <param name="Symbols">How many are a symbol followed by U+FE0F.</param>
    /// <param name="Toned">How many are a pictograph with a skin tone.</param>
    /// <param name="Examined">How many candidates were tested with <c>IsSingleGlyph</c>.</param>
    public sealed record Found(IReadOnlyList<string> Emoji, int Pictographs, int Symbols, int Toned, int Examined)
    {
        /// <summary>A one-line description of where the emoji came from.</summary>
        public override string ToString() =>
            $"{Emoji.Count} emoji: {Pictographs} pictographs, {Symbols} symbols with U+FE0F, {Toned} with a skin tone ({Examined} candidates examined)";
    }
}
