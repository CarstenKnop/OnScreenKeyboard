namespace OnScreenKeyboard.Prediction;

/// <summary>
/// The two-letter spellings Danes use for their three extra letters on a keyboard that lacks them:
/// <c>ae</c> for <c>æ</c>, <c>oe</c> for <c>ø</c> and <c>aa</c> for <c>å</c>.
/// </summary>
internal static class DanishDigraphs
{
    /// <summary>
    /// Upper limit on the readings produced for one word. Each digraph doubles the number of readings, and a
    /// word with more than three of them is not worth an exhaustive search.
    /// </summary>
    private const int MaxReadings = 8;

    /// <summary>
    /// Replaces the content of <paramref name="readings"/> with the ways <paramref name="key"/> can be read when
    /// some or all of its digraphs stand for Danish letters. The reading that replaces every digraph comes
    /// first; the key itself is never included, so the list is empty when the key has no digraph.
    /// </summary>
    /// <param name="key">A lower-case word key.</param>
    /// <param name="readings">Receives the alternative readings.</param>
    public static void Expand(ReadOnlySpan<char> key, List<string> readings)
    {
        readings.Clear();
        Span<char> buffer = key.Length <= WordKey.MaxLength ? stackalloc char[key.Length] : new char[key.Length];
        Expand(key, 0, buffer, 0, replaced: false, readings);
    }

    private static void Expand(ReadOnlySpan<char> key, int read, Span<char> buffer, int written, bool replaced, List<string> readings)
    {
        while (read < key.Length)
        {
            char letter = LetterAt(key, read);
            if (letter != '\0' && readings.Count < MaxReadings)
            {
                buffer[written] = letter;
                Expand(key, read + 2, buffer, written + 1, replaced: true, readings);
            }

            buffer[written++] = key[read++];
        }

        if (replaced && readings.Count < MaxReadings)
        {
            readings.Add(new string(buffer[..written]));
        }
    }

    private static char LetterAt(ReadOnlySpan<char> key, int index)
    {
        if (index + 1 >= key.Length)
        {
            return '\0';
        }

        return (key[index], key[index + 1]) switch
        {
            ('a', 'e') => 'æ',
            ('o', 'e') => 'ø',
            ('a', 'a') => 'å',
            _ => '\0',
        };
    }
}
