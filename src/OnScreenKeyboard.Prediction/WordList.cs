using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace OnScreenKeyboard.Prediction;

/// <summary>
/// A dictionary of words with their relative frequencies, loaded from a plain text file or built in memory.
/// </summary>
/// <remarks>
/// <para>
/// File format: UTF-8 text (a byte order mark is accepted), one entry per line, written as the word, a TAB and
/// the number of times the word occurs in the source corpus. Lines whose first non-blank character is
/// <c>#</c> are comments and blank lines are ignored. Any column after the count is ignored. Both LF and
/// CRLF line ends are accepted. A file that starts with a UTF-16 byte order mark is read as UTF-16.
/// </para>
/// <para>
/// The count may be left out; such a line ranks directly below every line before it, so a file without any
/// counts is simply read as "most frequent word first". A count that is not a non-negative whole number is
/// treated as missing. As a convenience, a count separated from the word by spaces instead of a TAB is
/// recognised too.
/// </para>
/// <para>
/// Words keep the casing they have in the file (<c>Danmark</c>, <c>I</c>, <c>Monday</c>). Two spellings that
/// differ only in casing (<c>polish</c>, <c>Polish</c>) are separate entries; when exactly the same word
/// occurs more than once the highest count wins. Words longer than 128 UTF-16 code units are skipped.
/// </para>
/// <para>
/// A word list is immutable once created and may be shared freely, also between threads and between
/// several <see cref="PredictionEngine"/> instances.
/// </para>
/// </remarks>
public sealed class WordList
{
    private const char ByteOrderMark = '\uFEFF';

    /// <summary>
    /// Word lists are keyed with the invariant culture, which lower-cases Danish and English words exactly as
    /// those cultures do; see <see cref="IndexFor"/> for the cultures that differ.
    /// </summary>
    private static readonly KeyFolder InvariantFolder = new(CultureInfo.InvariantCulture);

    private readonly WordIndex _index;

    private WordList(WordIndex index)
    {
        _index = index;
    }

    /// <summary>Number of entries. Spellings that differ only in casing count separately.</summary>
    public int Count => _index.Count;

    /// <summary>Reads a word list file.</summary>
    /// <param name="path">Path of a UTF-8 text file in the format described on <see cref="WordList"/>.</param>
    /// <returns>The loaded word list.</returns>
    /// <remarks>
    /// Invalid UTF-8 does not stop the load: each malformed byte sequence becomes U+FFFD, so at worst the
    /// affected words are never suggested. Loading 300 000 lines takes a few hundred milliseconds.
    /// </remarks>
    /// <exception cref="ArgumentException"><paramref name="path"/> is null or empty.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The file may not be read by this process.</exception>
    public static WordList Load(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return ParseText(Decode(File.ReadAllBytes(path)));
    }

    /// <summary>Reads a word list from text in the format described on <see cref="WordList"/>.</summary>
    /// <param name="reader">The text to read; it is read to its end but not disposed.</param>
    /// <returns>The parsed word list.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="reader"/> is null.</exception>
    public static WordList Parse(TextReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return ParseText(reader.ReadToEnd());
    }

    /// <summary>Builds a word list from words and counts held in memory.</summary>
    /// <param name="entries">
    /// The words with their counts. Words are trimmed; empty words and words longer than 128 UTF-16 code units
    /// are skipped. Negative counts are read as 0. Entries with equal counts rank in the order they are given.
    /// </param>
    /// <returns>The word list.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="entries"/> is null.</exception>
    public static WordList FromEntries(IEnumerable<(string Word, long Count)> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        var builder = new WordIndexBuilder(0, entries.TryGetNonEnumeratedCount(out int count) ? count : 0);
        foreach ((string word, long occurrences) in entries)
        {
            if (word is not null)
            {
                AddWord(builder, word.AsSpan().Trim(), Math.Max(occurrences, 0));
            }
        }

        return new WordList(builder.Build(InvariantFolder));
    }

    /// <summary>Says whether the list has an entry for <paramref name="word"/>, ignoring casing.</summary>
    /// <param name="word">The word to look for.</param>
    /// <returns><see langword="true"/> when the word is in the list in any casing.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="word"/> is null.</exception>
    public bool Contains(string word)
    {
        ArgumentNullException.ThrowIfNull(word);

        string normalized = WordKey.Normalize(word);
        if (normalized.Length == 0 || normalized.Length > WordKey.MaxLength)
        {
            return false;
        }

        Span<char> buffer = stackalloc char[WordKey.MaxLength];
        (int start, int end) = _index.ExactRange(_index.Folder.Fold(normalized, buffer));
        return end > start;
    }

    /// <summary>
    /// Returns the search index for an engine that folds with <paramref name="folder"/>. The list's own index
    /// is reused whenever that folder gives every word the key it already has, which is the case for Danish
    /// and English; otherwise (Turkish dotted and dotless i, for example) a re-keyed copy is built.
    /// </summary>
    internal WordIndex IndexFor(KeyFolder folder) =>
        _index.HasKeysOf(folder) ? _index : _index.Rekey(folder);

    /// <summary>
    /// Turns the bytes of a word list file into text in one pass: UTF-8 without or with a byte order mark, or
    /// UTF-16 when the file starts with the UTF-16 byte order mark of either byte order.
    /// </summary>
    private static string Decode(ReadOnlySpan<byte> bytes) => bytes switch
    {
        [0xEF, 0xBB, 0xBF, ..] => Encoding.UTF8.GetString(bytes[3..]),
        [0xFF, 0xFE, ..] => Encoding.Unicode.GetString(bytes[2..]),
        [0xFE, 0xFF, ..] => Encoding.BigEndianUnicode.GetString(bytes[2..]),
        _ => Encoding.UTF8.GetString(bytes),
    };

    // The methods that run once per line are compiled fully optimised on their first call: a word list is
    // loaded once, while the keyboard starts, and the runtime would otherwise spend most of that load in its
    // quickly compiled, unoptimised first version of this code.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static WordList ParseText(string text)
    {
        ReadOnlySpan<char> content = text;
        if (content.Length > 0 && content[0] == ByteOrderMark)
        {
            content = content[1..];
        }

        var builder = new WordIndexBuilder(content.Length, content.Length / 12);

        // The lowest count seen so far: a line without a count takes it and so ranks below all earlier lines.
        long floor = long.MaxValue;
        foreach (ReadOnlySpan<char> rawLine in content.EnumerateLines())
        {
            ReadOnlySpan<char> line = rawLine.Trim();
            if (line.IsEmpty || line[0] == '#')
            {
                continue;
            }

            long count = SplitLine(line, out ReadOnlySpan<char> word) ?? floor;
            if (AddWord(builder, word, count))
            {
                floor = Math.Min(floor, count);
            }
        }

        return new WordList(builder.Build(InvariantFolder));
    }

    /// <summary>Separates a trimmed, non-empty line into its word and, when present and valid, its count.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static long? SplitLine(ReadOnlySpan<char> line, out ReadOnlySpan<char> word)
    {
        int tab = line.IndexOf('\t');
        if (tab >= 0)
        {
            word = line[..tab].TrimEnd();
            ReadOnlySpan<char> rest = line[(tab + 1)..].TrimStart();
            int columnEnd = rest.IndexOfAny('\t', ' ');
            return ParseCount(columnEnd >= 0 ? rest[..columnEnd] : rest);
        }

        int space = line.LastIndexOf(' ');
        if (space > 0 && ParseCount(line[(space + 1)..]) is long count)
        {
            word = line[..space].TrimEnd();
            return count;
        }

        word = line;
        return null;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static long? ParseCount(ReadOnlySpan<char> text) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out long count) ? count : null;

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static bool AddWord(WordIndexBuilder builder, ReadOnlySpan<char> word, long count)
    {
        if (word.IsEmpty || word.Length > WordKey.MaxLength)
        {
            return false;
        }

        if (WordKey.NeedsNormalization(word))
        {
            word = word.ToString().Normalize(NormalizationForm.FormC);
            if (word.IsEmpty || word.Length > WordKey.MaxLength)
            {
                return false;
            }
        }

        builder.Add(word, count);
        return true;
    }
}
