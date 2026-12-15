namespace OnScreenKeyboard.Prediction;

/// <summary>Damerau-Levenshtein distance checks on word keys.</summary>
internal static class EditDistance
{
    /// <summary>
    /// Says whether <paramref name="a"/> and <paramref name="b"/> are exactly one edit apart: one character
    /// inserted, deleted or replaced, or two neighbouring characters swapped. Equal words are not.
    /// </summary>
    /// <param name="a">The first word.</param>
    /// <param name="b">The second word.</param>
    /// <param name="sharedPrefix">Number of leading characters the caller already knows to be equal.</param>
    public static bool IsOne(ReadOnlySpan<char> a, ReadOnlySpan<char> b, int sharedPrefix = 0)
    {
        int extra = a.Length - b.Length;
        if (extra is < -1 or > 1)
        {
            return false;
        }

        a = a[sharedPrefix..];
        b = b[sharedPrefix..];
        int common = a.CommonPrefixLength(b);
        a = a[common..];
        b = b[common..];

        if (extra > 0)
        {
            return a[1..].SequenceEqual(b);
        }

        if (extra < 0)
        {
            return a.SequenceEqual(b[1..]);
        }

        if (a.IsEmpty)
        {
            return false;
        }

        if (a[1..].SequenceEqual(b[1..]))
        {
            return true;
        }

        return a.Length >= 2 && a[0] == b[1] && a[1] == b[0] && a[2..].SequenceEqual(b[2..]);
    }
}
