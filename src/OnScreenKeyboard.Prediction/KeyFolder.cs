using System.Globalization;
using System.Runtime.CompilerServices;

namespace OnScreenKeyboard.Prediction;

/// <summary>
/// Turns words into the keys they are looked up by: lower-cased by the rules of one culture, with the
/// typographic apostrophe folded to the plain one. A key always has exactly as many UTF-16 code units as
/// its word.
/// </summary>
/// <remarks>
/// Lower-casing through the culture costs a call into the operating system's Unicode library for every word
/// that has a letter outside ASCII, which adds up over a few hundred thousand Danish words. The folder
/// therefore asks the culture once about every character of the Latin blocks and answers from that table;
/// only words with characters beyond those blocks go the long way. Instances are immutable and safe to share
/// between threads.
/// </remarks>
internal sealed class KeyFolder
{
    /// <summary>
    /// End of the tabulated range: Basic Latin, Latin-1 Supplement, Latin Extended-A and Latin Extended-B.
    /// A word made only of characters below this value is folded from the table.
    /// </summary>
    public const int TableSize = 0x0250;

    private readonly char[] _lower = new char[TableSize];

    /// <summary>Creates a folder for a culture.</summary>
    /// <param name="culture">The culture whose lower-casing rules apply.</param>
    public KeyFolder(CultureInfo culture)
    {
        Culture = culture;
        TextInfo casing = culture.TextInfo;
        for (int c = 0; c < TableSize; c++)
        {
            _lower[c] = casing.ToLower((char)c);
        }
    }

    /// <summary>The culture whose lower-casing rules apply.</summary>
    public CultureInfo Culture { get; }

    /// <summary>
    /// The key character of every character below <see cref="TableSize"/>, for callers that fold in bulk.
    /// It only describes words that have no character outside the table; any other word must go through
    /// <see cref="Fold"/> as a whole.
    /// </summary>
    public ReadOnlySpan<char> Table => _lower;

    /// <summary>Writes the key of <paramref name="word"/> into <paramref name="buffer"/> and returns the written part.</summary>
    /// <param name="word">The word in any casing.</param>
    /// <param name="buffer">Receives the key; must be at least as long as <paramref name="word"/>.</param>
    /// <exception cref="ArgumentException"><paramref name="buffer"/> is shorter than <paramref name="word"/>.</exception>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public Span<char> Fold(ReadOnlySpan<char> word, Span<char> buffer)
    {
        if (buffer.Length < word.Length)
        {
            throw new ArgumentException("The key buffer is shorter than the word.", nameof(buffer));
        }

        Span<char> key = buffer[..word.Length];
        char[] lower = _lower;
        for (int i = 0; i < word.Length; i++)
        {
            char c = word[i];
            if (c >= lower.Length)
            {
                return FoldThroughCulture(word, key);
            }

            key[i] = lower[c];
        }

        return key;
    }

    private Span<char> FoldThroughCulture(ReadOnlySpan<char> word, Span<char> key)
    {
        word.ToLower(key, Culture);
        key.Replace(WordKey.TypographicApostrophe, '\'');
        return key;
    }
}
