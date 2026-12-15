using System.Runtime.CompilerServices;
using System.Text;

namespace OnScreenKeyboard.Prediction;

/// <summary>Limits and text normalisation shared by everything that stores or looks up words.</summary>
internal static class WordKey
{
    /// <summary>Longest word, in UTF-16 code units, that is stored, learned or looked up.</summary>
    public const int MaxLength = 128;

    /// <summary>The right single quotation mark, which word processors substitute for the apostrophe.</summary>
    public const char TypographicApostrophe = '\u2019';

    /// <summary>Returns <paramref name="text"/> in Unicode normalisation form C, allocating only when it is not already.</summary>
    public static string Normalize(string text) =>
        NeedsNormalization(text) ? text.Normalize(NormalizationForm.FormC) : text;

    /// <summary>Says whether <paramref name="text"/> differs from its normalisation form C.</summary>
    /// <remarks>
    /// Text with an unpaired surrogate cannot be normalised and is reported as not needing it. Runs once per
    /// line while a word list loads, so it is compiled fully optimised from its first call.
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static bool NeedsNormalization(ReadOnlySpan<char> text)
    {
        // Every character below U+0300 is stable under form C, which covers nearly every Danish and English word.
        if (!text.ContainsAnyInRange('\u0300', '\uFFFF'))
        {
            return false;
        }

        try
        {
            return !text.IsNormalized(NormalizationForm.FormC);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
