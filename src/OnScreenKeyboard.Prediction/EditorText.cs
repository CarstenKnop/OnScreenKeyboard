namespace OnScreenKeyboard.Prediction;

/// <summary>
/// The rules of the text editor for finding words and sentence starts in a text: what auto-correction, capital
/// letters and the marks under unknown words go by.
/// </summary>
public static class EditorText
{
    /// <summary>Abbreviations that end in a full stop without ending the sentence (those with a full stop inside need no entry).</summary>
    private static readonly HashSet<string> Abbreviations = new(StringComparer.OrdinalIgnoreCase)
    {
        "ca", "kl", "nr", "dr", "mr", "mrs", "ms", "prof", "tlf", "osv", "evt", "inkl", "ekskl", "max", "min", "mfl", "jf", "pga", "vs", "etc", "approx", "st", "no", "hr", "fr",
    };

    /// <summary>The word that ends right at <paramref name="caret"/>, as its start and length; length 0 when there is none.</summary>
    public static (int Start, int Length) WordBefore(string text, int caret)
    {
        ArgumentNullException.ThrowIfNull(text);
        int end = Math.Clamp(caret, 0, text.Length);
        int start = end;
        while (start > 0 && IsWordPart(text, start - 1, end))
        {
            start--;
        }

        return (start, end - start);
    }

    /// <summary>The whole word the caret is in or touches, as its start and length; length 0 when there is none.</summary>
    public static (int Start, int Length) WordAt(string text, int caret)
    {
        ArgumentNullException.ThrowIfNull(text);
        (int start, _) = WordBefore(text, caret);
        int end = Math.Clamp(caret, 0, text.Length);
        while (end < text.Length && IsWordPart(text, end, text.Length))
        {
            end++;
        }

        return (start, end - start);
    }

    /// <summary>The words between two places in a text, each as its start and length.</summary>
    public static IEnumerable<(int Start, int Length)> Words(string text, int from, int to)
    {
        ArgumentNullException.ThrowIfNull(text);
        int end = Math.Clamp(to, 0, text.Length);
        int at = Math.Clamp(from, 0, end);
        while (at < end)
        {
            if (!IsWordPart(text, at, text.Length))
            {
                at++;
                continue;
            }

            int start = at;
            while (at < end && IsWordPart(text, at, text.Length))
            {
                at++;
            }

            yield return (start, at - start);
        }
    }

    /// <summary>Says whether a letter typed at <paramref name="index"/> starts a sentence: the first of the text, of a line, or after . ! or ?</summary>
    public static bool IsSentenceStart(string text, int index)
    {
        ArgumentNullException.ThrowIfNull(text);
        int i = Math.Clamp(index, 0, text.Length) - 1;
        bool space = false;
        while (i >= 0 && (char.IsWhiteSpace(text[i]) || text[i] is '"' or '\'' or '(' or '»' or '“' or '”' or '’'))
        {
            if (text[i] is '\n' or '\r')
            {
                return true;
            }

            space |= char.IsWhiteSpace(text[i]);
            i--;
        }

        if (i < 0)
        {
            return true;
        }

        // "www.example" and "3.5" go on; a sentence needs a space after its end.
        if (!space || text[i] is not ('.' or '!' or '?'))
        {
            return false;
        }

        if (text[i] != '.')
        {
            return true;
        }

        if (i > 0 && text[i - 1] == '.')
        {
            // "Well ... maybe": may go either way; a lower-case letter is left as typed.
            return false;
        }

        // "f.eks.", "e.g.", "3." and "kl." do not end a sentence.
        int start = i;
        while (start > 0 && !char.IsWhiteSpace(text[start - 1]))
        {
            start--;
        }

        string last = text[start..i].TrimStart('(', '"', '“', '»');
        return last.Length > 0 && !last.Contains('.', StringComparison.Ordinal) && !last.All(char.IsDigit) && !Abbreviations.Contains(last);
    }

    /// <summary>True for a word the editor has an opinion on: letters, with no digit, not an address and not all capitals.</summary>
    public static bool IsPlainWord(string text, int start, int length)
    {
        ArgumentNullException.ThrowIfNull(text);
        ReadOnlySpan<char> word = text.AsSpan(start, length);
        int upper = 0;
        foreach (char c in word)
        {
            if (char.IsDigit(c))
            {
                return false;
            }

            upper += char.IsUpper(c) ? 1 : 0;
        }

        if (length > 1 && upper > 1)
        {
            return false;
        }

        // Part of an address: me@example.com, www.example.com, C:\folder, #tag.
        int end = start + length;
        bool joinedBefore = start > 0 && text[start - 1] is '@' or '\\' or '/' or '#' or '_' or ':'
            || (start > 1 && text[start - 1] == '.' && !char.IsWhiteSpace(text[start - 2]) && text[start - 2] != '.');
        bool joinedAfter = end < text.Length && text[end] is '@' or '\\' or '_'
            || (end + 1 < text.Length && text[end] is '.' or ':' && end + 1 < text.Length && (char.IsLetterOrDigit(text[end + 1]) || text[end + 1] is '/' or '\\'));
        return !joinedBefore && !joinedAfter;
    }

    /// <summary>Letters and digits, and an apostrophe or hyphen between two of them.</summary>
    private static bool IsWordPart(string text, int index, int end)
    {
        char c = text[index];
        if (char.IsLetterOrDigit(c) || char.IsSurrogate(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.NonSpacingMark)
        {
            return !char.IsSurrogate(c);
        }

        return c is '\'' or '’' or '-' && index > 0 && index + 1 < end && char.IsLetterOrDigit(text[index - 1]) && char.IsLetterOrDigit(text[index + 1]);
    }
}
