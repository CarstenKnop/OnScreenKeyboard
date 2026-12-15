namespace OnScreenKeyboard.Prediction;

/// <summary>
/// The search structure behind a word list: every entry's key and display form packed into two character
/// arrays in key order, each entry's frequency rank, and a tournament tree over the ranks.
/// </summary>
/// <remarks>
/// <para>
/// Entries are numbered 0 to <see cref="Count"/> - 1 in ordinal key order, so the entries sharing a prefix
/// form one contiguous range that two binary searches find. The tournament tree answers "which entry in
/// this range is the most frequent" in logarithmic time; splitting the range around the answer and asking
/// again enumerates a range in frequency order without ever sorting it.
/// </para>
/// <para>Instances are immutable and safe to share between threads.</para>
/// </remarks>
internal sealed class WordIndex
{
    /// <summary>
    /// Range size below which the one-edit search compares every entry directly instead of probing
    /// the range once per candidate spelling.
    /// </summary>
    private const int ScanThreshold = 512;

    /// <summary>
    /// List size the frequency scale is laid out for. Smaller lists use the same scale, so that a word's
    /// strength depends on its rank and not on how many rarer words happen to follow it; larger lists
    /// stretch the scale to keep every strength above zero.
    /// </summary>
    private const int ReferenceCount = 100_000;

    private readonly char[] _keys;
    private readonly char[] _words;
    private readonly int[] _offsets;
    private readonly int[] _ranks;
    private readonly int[] _winners;
    private readonly double _rankScale;

    /// <summary>Creates an index over entries that are already sorted by key and free of duplicates.</summary>
    /// <param name="folder">The folder that produced the keys.</param>
    /// <param name="keys">All keys, concatenated in entry order.</param>
    /// <param name="words">All display forms, concatenated in entry order; same layout as <paramref name="keys"/>.</param>
    /// <param name="offsets">Start of each entry in the character arrays, plus one final element holding the total length.</param>
    /// <param name="ranks">Frequency rank of each entry; 0 is the most frequent and no two entries share a rank.</param>
    public WordIndex(KeyFolder folder, char[] keys, char[] words, int[] offsets, int[] ranks)
    {
        Folder = folder;
        _keys = keys;
        _words = words;
        _offsets = offsets;
        _ranks = ranks;
        _rankScale = 1.0 / Math.Log(1.0 + Math.Max(ranks.Length, ReferenceCount));

        int count = ranks.Length;
        _winners = new int[2 * count];
        for (int entry = 0; entry < count; entry++)
        {
            _winners[count + entry] = entry;
        }

        for (int node = count - 1; node >= 1; node--)
        {
            _winners[node] = MoreFrequent(_winners[2 * node], _winners[(2 * node) + 1]);
        }
    }

    /// <summary>The folder that produced the keys; use it to turn a word into the key to look up.</summary>
    public KeyFolder Folder { get; }

    /// <summary>Number of entries.</summary>
    public int Count => _ranks.Length;

    /// <summary>The lookup key of an entry.</summary>
    public ReadOnlySpan<char> Key(int entry) => _keys.AsSpan(_offsets[entry], _offsets[entry + 1] - _offsets[entry]);

    /// <summary>The entry as it is written in the word list.</summary>
    public ReadOnlySpan<char> Word(int entry) => _words.AsSpan(_offsets[entry], _offsets[entry + 1] - _offsets[entry]);

    /// <summary>
    /// How common an entry is, on a logarithmic scale: 1 for the most frequent entry, falling towards 0 at
    /// rank 100 000 (or at the end of the list when it is longer). Every tenfold step down the frequency
    /// ranking costs the same amount.
    /// </summary>
    public double Frequency(int entry) => 1.0 - (Math.Log(1.0 + _ranks[entry]) * _rankScale);

    /// <summary>Frequency rank of an entry; 0 is the most frequent.</summary>
    public int Rank(int entry) => _ranks[entry];

    /// <summary>The range of entries whose key starts with <paramref name="prefix"/>.</summary>
    public (int Start, int End) PrefixRange(ReadOnlySpan<char> prefix)
    {
        int start = LowerBound(0, Count, 0, prefix);
        int low = start;
        int high = Count;
        while (low < high)
        {
            int middle = (int)(((uint)low + (uint)high) >> 1);
            if (Key(middle).StartsWith(prefix))
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return (start, low);
    }

    /// <summary>The range of entries whose key equals <paramref name="key"/> (several when only the casing differs).</summary>
    public (int Start, int End) ExactRange(ReadOnlySpan<char> key) => ExactRange(0, Count, 0, key);

    /// <summary>The most frequent entry in <c>[start, end)</c>, or -1 when the range is empty.</summary>
    public int MostFrequent(int start, int end)
    {
        int best = -1;
        int count = Count;
        for (int low = start + count, high = end + count; low < high; low >>= 1, high >>= 1)
        {
            if ((low & 1) != 0)
            {
                best = MoreFrequent(best, _winners[low++]);
            }

            if ((high & 1) != 0)
            {
                best = MoreFrequent(best, _winners[--high]);
            }
        }

        return best;
    }

    /// <summary>
    /// Adds every entry whose key is exactly one edit away from <paramref name="key"/> (one character inserted,
    /// deleted or replaced, or two neighbours swapped) to <paramref name="results"/>, each entry once. Entries
    /// that only append a character to the key are left out: they are completions of it, which
    /// <see cref="PrefixRange"/> already finds.
    /// </summary>
    /// <remarks>
    /// Walks the key one position at a time, keeping the range of entries that agree with it so far. While that
    /// range is large, the edits at the current position are looked up by binary search, one probe per character
    /// that actually occurs there; once it is small, the remaining entries are simply compared one by one.
    /// </remarks>
    public void FindOneEditAway(ReadOnlySpan<char> key, List<int> results)
    {
        Span<char> swapped = key.Length <= WordKey.MaxLength ? stackalloc char[key.Length] : new char[key.Length];
        int start = 0;
        int end = Count;

        for (int position = 0; position < key.Length; position++)
        {
            if (end - start <= ScanThreshold)
            {
                for (int entry = start; entry < end; entry++)
                {
                    ReadOnlySpan<char> candidate = Key(entry);
                    if (EditDistance.IsOne(key, candidate, position) && !candidate.StartsWith(key))
                    {
                        AddOnce(results, entry);
                    }
                }

                return;
            }

            // Deletion: the entry continues with what follows the typed character.
            AddExact(results, start, end, position, key[(position + 1)..]);

            // Transposition: the entry has this character and the next one the other way round.
            if (position + 1 < key.Length && key[position] != key[position + 1])
            {
                key.CopyTo(swapped);
                (swapped[position], swapped[position + 1]) = (key[position + 1], key[position]);
                AddExact(results, start, end, position, swapped[position..]);
            }

            // Entries that end here cannot have a character at this position; they sort first.
            int group = start;
            while (group < end && _offsets[group + 1] - _offsets[group] == position)
            {
                group++;
            }

            int nextStart = start;
            int nextEnd = start;
            while (group < end)
            {
                char letter = _keys[_offsets[group] + position];
                int groupEnd = GroupEnd(group, end, position, letter);

                // Insertion: the entry has one extra character before the typed one. When the rest of the key
                // is a run of that same character, the result is the key with a character appended instead.
                if (key[position..].ContainsAnyExcept(letter))
                {
                    AddExact(results, group, groupEnd, position + 1, key[position..]);
                }

                if (letter == key[position])
                {
                    nextStart = group;
                    nextEnd = groupEnd;
                }
                else
                {
                    // Substitution: the entry has a different character in this place.
                    AddExact(results, group, groupEnd, position + 1, key[(position + 1)..]);
                }

                group = groupEnd;
            }

            start = nextStart;
            end = nextEnd;
            if (start == end)
            {
                return;
            }
        }
    }

    /// <summary>Says whether folding every word with <paramref name="folder"/> would give the keys this index already has.</summary>
    public bool HasKeysOf(KeyFolder folder)
    {
        if (folder.Culture.Equals(Folder.Culture))
        {
            return true;
        }

        Span<char> buffer = stackalloc char[WordKey.MaxLength];
        for (int entry = 0; entry < Count; entry++)
        {
            if (!folder.Fold(Word(entry), buffer).SequenceEqual(Key(entry)))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Builds an index over the same words and frequency ranking with keys made by <paramref name="folder"/>.</summary>
    public WordIndex Rekey(KeyFolder folder)
    {
        var builder = new WordIndexBuilder(_words.Length, Count);
        for (int entry = 0; entry < Count; entry++)
        {
            builder.Add(Word(entry), Count - _ranks[entry]);
        }

        return builder.Build(folder);
    }

    private static void AddOnce(List<int> results, int entry)
    {
        if (!results.Contains(entry))
        {
            results.Add(entry);
        }
    }

    private int MoreFrequent(int a, int b)
    {
        if (a < 0)
        {
            return b;
        }

        return _ranks[a] < _ranks[b] ? a : b;
    }

    /// <summary>
    /// First entry in <c>[start, end)</c> whose key, read from <paramref name="offset"/>, does not sort before
    /// <paramref name="remainder"/>. Every key in the range must share its first <paramref name="offset"/> characters.
    /// </summary>
    private int LowerBound(int start, int end, int offset, ReadOnlySpan<char> remainder)
    {
        while (start < end)
        {
            int middle = (int)(((uint)start + (uint)end) >> 1);
            if (Key(middle)[offset..].SequenceCompareTo(remainder) < 0)
            {
                start = middle + 1;
            }
            else
            {
                end = middle;
            }
        }

        return start;
    }

    private (int Start, int End) ExactRange(int start, int end, int offset, ReadOnlySpan<char> remainder)
    {
        int first = LowerBound(start, end, offset, remainder);
        int last = first;
        while (last < end && Key(last)[offset..].SequenceEqual(remainder))
        {
            last++;
        }

        return (first, last);
    }

    private void AddExact(List<int> results, int start, int end, int offset, ReadOnlySpan<char> remainder)
    {
        (int first, int last) = ExactRange(start, end, offset, remainder);
        for (int entry = first; entry < last; entry++)
        {
            AddOnce(results, entry);
        }
    }

    /// <summary>
    /// End of the run of entries, starting at <paramref name="start"/>, that have <paramref name="letter"/> at
    /// <paramref name="position"/>. Every key in <c>[start, end)</c> must be longer than <paramref name="position"/>.
    /// </summary>
    private int GroupEnd(int start, int end, int position, char letter)
    {
        int low = start + 1;
        while (low < end)
        {
            int middle = (int)(((uint)low + (uint)end) >> 1);
            if (_keys[_offsets[middle] + position] == letter)
            {
                low = middle + 1;
            }
            else
            {
                end = middle;
            }
        }

        return low;
    }
}
