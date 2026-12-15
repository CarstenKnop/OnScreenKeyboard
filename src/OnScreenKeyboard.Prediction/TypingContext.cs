using System.Globalization;

namespace OnScreenKeyboard.Prediction;

/// <summary>
/// Follows the text the keyboard types into the focused application, so that the word being typed can be
/// completed and an accepted suggestion can be turned into key presses.
/// </summary>
/// <remarks>
/// <para>
/// The keyboard cannot read the application's text; it only knows what it has sent. Tell the context about
/// every character with <see cref="OnText"/> and every Backspace with <see cref="OnBackspace"/>, and call
/// <see cref="Reset"/> whenever the caret may have moved without the keyboard typing: arrow keys, mouse or
/// touch in the application, a change of focus, a shortcut such as Ctrl+Z, or typing over a selection.
/// </para>
/// <para>
/// A word is a run of letters, digits and combining marks. An apostrophe (<c>'</c> or <c>’</c>) or a hyphen
/// directly after such a character belongs to the word too, so <c>don't</c> and <c>e-mail</c> are single
/// words and <c>don'</c> is still the word being typed; an apostrophe or hyphen in front of a word does not.
/// Letters outside the Basic Multilingual Plane are not treated as word characters, so every character of
/// a word is one UTF-16 code unit and one Backspace.
/// </para>
/// <para>
/// Only the most recent 1024 UTF-16 code units are remembered. The context holds plain text in memory and
/// nothing else; do not feed it what is typed into password fields.
/// </para>
/// <para>Thread-safety: none. Use an instance from one thread at a time (in the keyboard: the UI thread).</para>
/// </remarks>
public sealed class TypingContext
{
    private const int Capacity = 1024;

    private readonly char[] _buffer = new char[Capacity];
    private int _length;

    // Derived from the buffer on demand; _analysed says whether they are up to date.
    private bool _analysed;
    private string _currentWord = string.Empty;
    private string? _previousWord;
    private bool _atSentenceStart;
    private bool _currentWordStartsSentence;

    /// <summary>
    /// The word being typed: the word characters directly in front of the caret, or an empty string when the
    /// caret does not follow a word.
    /// </summary>
    public string CurrentWord
    {
        get
        {
            Analyse();
            return _currentWord;
        }
    }

    /// <summary>
    /// The nearest complete word in front of <see cref="CurrentWord"/>, without any trailing apostrophe or
    /// hyphen, or <see langword="null"/> when no such word is remembered. Punctuation in between, including
    /// the end of a sentence, does not hide it.
    /// </summary>
    public string? PreviousWord
    {
        get
        {
            Analyse();
            return _previousWord;
        }
    }

    /// <summary>
    /// Says whether the next character typed begins a sentence: nothing has been typed, or the caret follows
    /// a line break, or it follows <c>.</c>, <c>!</c> or <c>?</c> and at least one white-space character.
    /// Closing quotes and brackets after the full stop and opening ones at the caret are looked through.
    /// It turns false as soon as the first character of the sentence is typed.
    /// </summary>
    /// <remarks>
    /// Also true when <see cref="IsEmpty"/> is, which after <see cref="Reset"/> only means that nothing is known.
    /// </remarks>
    public bool AtSentenceStart
    {
        get
        {
            Analyse();
            return _atSentenceStart;
        }
    }

    /// <summary>
    /// Says whether <see cref="CurrentWord"/> is the first word of its sentence, by the rules of
    /// <see cref="AtSentenceStart"/> applied to where the word begins. Equal to <see cref="AtSentenceStart"/>
    /// while no word is being typed.
    /// </summary>
    public bool CurrentWordStartsSentence
    {
        get
        {
            Analyse();
            return _currentWordStartsSentence;
        }
    }

    /// <summary>
    /// Says whether nothing is remembered: before anything is typed, after <see cref="Reset"/>, and after
    /// more Backspaces than there was text to follow.
    /// </summary>
    public bool IsEmpty => _length == 0;

    /// <summary>
    /// Says whether the last thing that happened was <see cref="Accept"/>, so that the character in front of
    /// the caret is the space it appended. A keyboard can use this to drop that space again when the next key
    /// is a punctuation mark that attaches to the word, by sending Backspace before the mark.
    /// </summary>
    public bool AutoSpacePending { get; private set; }

    /// <summary>Records characters that were typed at the caret.</summary>
    /// <param name="text">
    /// The characters, in the order they were typed: letters, white space, punctuation, emoji, line breaks
    /// (<c>\n</c>, <c>\r</c> or <c>\r\n</c>). A backspace character (U+0008) in the text counts as one call
    /// of <see cref="OnBackspace"/>. An empty string changes nothing.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    public void OnText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length == 0)
        {
            return;
        }

        ReadOnlySpan<char> rest = text;
        while (!rest.IsEmpty)
        {
            int backspace = rest.IndexOf('\b');
            if (backspace < 0)
            {
                Append(rest);
                break;
            }

            Append(rest[..backspace]);
            RemoveLast();
            rest = rest[(backspace + 1)..];
        }

        Changed();
    }

    /// <summary>
    /// Records that Backspace deleted the character in front of the caret. When there is nothing left to
    /// delete the context stays empty; this method never throws.
    /// </summary>
    /// <remarks>
    /// One Backspace is taken to delete one Unicode code point (both halves of a surrogate pair) or a whole
    /// <c>\r\n</c> line break. Applications differ in how much of an emoji sequence one Backspace removes;
    /// because such characters are never part of a word, a difference there can leave
    /// <see cref="CurrentWord"/> shorter than the real word but never longer.
    /// </remarks>
    public void OnBackspace()
    {
        RemoveLast();
        Changed();
    }

    /// <summary>
    /// Forgets everything. Call this when the caret moved, the focus changed or a shortcut was used, because
    /// the text in front of the caret is then no longer what was typed.
    /// </summary>
    public void Reset()
    {
        _length = 0;
        Changed();
    }

    /// <summary>
    /// Works out what to send to the application to turn <see cref="CurrentWord"/> into a suggestion followed
    /// by one space, and updates the context as if exactly that had been typed.
    /// </summary>
    /// <param name="suggestion">The suggestion the user picked.</param>
    /// <returns>
    /// When the suggestion starts with exactly the characters of <see cref="CurrentWord"/> (ordinal
    /// comparison, so casing counts): no Backspaces, and the missing characters plus a space to insert.
    /// Otherwise: one Backspace for each UTF-16 code unit of <see cref="CurrentWord"/>, and the whole
    /// suggestion plus a space to insert.
    /// </returns>
    /// <remarks>
    /// Afterwards <see cref="CurrentWord"/> is empty, <see cref="PreviousWord"/> is the accepted word and
    /// <see cref="AutoSpacePending"/> is true.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="suggestion"/> is null.</exception>
    public TextEdit Accept(Suggestion suggestion)
    {
        ArgumentNullException.ThrowIfNull(suggestion);

        string current = CurrentWord;
        string text = suggestion.Text;
        TextEdit edit = text.StartsWith(current, StringComparison.Ordinal)
            ? new TextEdit(0, string.Concat(text.AsSpan(current.Length), " "))
            : new TextEdit(current.Length, text + " ");

        _length -= edit.Backspaces;
        Append(edit.Insert);
        Changed();
        AutoSpacePending = true;
        return edit;
    }

    private static bool IsWordCharacter(char c) =>
        char.IsLetterOrDigit(c)
        || CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark
            or UnicodeCategory.SpacingCombiningMark
            or UnicodeCategory.EnclosingMark;

    /// <summary>Apostrophes and hyphens, which belong to a word only when a word character precedes them.</summary>
    private static bool IsJoiner(char c) => c is '\'' or '\u2019' or '-' or '\u2010' or '\u2011';

    private static bool IsLineBreak(char c) => c is '\n' or '\r' or '\v' or '\f' or '\u0085' or '\u2028' or '\u2029';

    private static bool IsSentenceEnd(char c) => c is '.' or '!' or '?';

    /// <summary>
    /// Quotation marks of any kind (Danish and English disagree on which ones open and which ones close).
    /// </summary>
    private static bool IsQuote(char c) =>
        c is '"' or '\''
        || CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.InitialQuotePunctuation
            or UnicodeCategory.FinalQuotePunctuation;

    private static bool IsOpening(char c) =>
        IsQuote(c) || c is '\u00BF' or '\u00A1' || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.OpenPunctuation;

    private static bool IsClosing(char c) =>
        IsQuote(c) || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.ClosePunctuation;

    /// <summary>Start of the word that ends at <paramref name="end"/>; equal to <paramref name="end"/> when no word ends there.</summary>
    private static int WordStart(ReadOnlySpan<char> text, int end)
    {
        int start = end;
        while (start > 0)
        {
            char c = text[start - 1];
            bool inWord = IsWordCharacter(c) || (IsJoiner(c) && start >= 2 && IsWordCharacter(text[start - 2]));
            if (!inWord)
            {
                break;
            }

            start--;
        }

        return start;
    }

    /// <summary>Says whether a word that begins at <paramref name="index"/> would be the first of a sentence.</summary>
    private static bool SentenceStartsAt(ReadOnlySpan<char> text, int index)
    {
        int i = index;
        while (i > 0 && IsOpening(text[i - 1]))
        {
            i--;
        }

        if (i == 0)
        {
            return true;
        }

        if (!char.IsWhiteSpace(text[i - 1]))
        {
            return false;
        }

        while (i > 0 && char.IsWhiteSpace(text[i - 1]))
        {
            if (IsLineBreak(text[i - 1]))
            {
                return true;
            }

            i--;
        }

        if (i == 0)
        {
            return true;
        }

        while (i > 0 && IsClosing(text[i - 1]))
        {
            i--;
        }

        return i > 0 && IsSentenceEnd(text[i - 1]);
    }

    private void Changed()
    {
        _analysed = false;
        AutoSpacePending = false;
    }

    private void Analyse()
    {
        if (_analysed)
        {
            return;
        }

        ReadOnlySpan<char> text = _buffer.AsSpan(0, _length);
        int wordStart = WordStart(text, text.Length);
        _currentWord = wordStart < text.Length ? new string(text[wordStart..]) : string.Empty;

        // The previous word ends at the last word character in front of the current word: whatever lies in
        // between is punctuation or white space, or an apostrophe or hyphen left hanging at the word's end.
        int previousEnd = wordStart;
        while (previousEnd > 0 && !IsWordCharacter(text[previousEnd - 1]))
        {
            previousEnd--;
        }

        int previousStart = WordStart(text, previousEnd);
        _previousWord = previousStart < previousEnd ? new string(text[previousStart..previousEnd]) : null;

        _atSentenceStart = SentenceStartsAt(text, text.Length);
        _currentWordStartsSentence = SentenceStartsAt(text, wordStart);
        _analysed = true;
    }

    /// <summary>
    /// Adds text at the end, dropping the oldest half of the buffer when it is full. Text longer than the
    /// buffer keeps only its end.
    /// </summary>
    private void Append(ReadOnlySpan<char> text)
    {
        if (text.Length > Capacity)
        {
            text = text[^Capacity..];
        }

        if (_length + text.Length > Capacity)
        {
            int keep = Math.Min(_length, Math.Min(Capacity / 2, Capacity - text.Length));
            _buffer.AsSpan(_length - keep, keep).CopyTo(_buffer);
            _length = keep;
        }

        text.CopyTo(_buffer.AsSpan(_length));
        _length += text.Length;
    }

    /// <summary>Removes the last code point, or the last line break when it is <c>\r\n</c>; does nothing when empty.</summary>
    private void RemoveLast()
    {
        if (_length == 0)
        {
            return;
        }

        if (_length >= 2)
        {
            char last = _buffer[_length - 1];
            char before = _buffer[_length - 2];
            if ((char.IsLowSurrogate(last) && char.IsHighSurrogate(before)) || (last == '\n' && before == '\r'))
            {
                _length -= 2;
                return;
            }
        }

        _length--;
    }
}
