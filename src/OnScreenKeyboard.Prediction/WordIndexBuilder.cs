using System.Numerics;
using System.Runtime.CompilerServices;

namespace OnScreenKeyboard.Prediction;

/// <summary>Collects word list entries in the order they are read and turns them into a <see cref="WordIndex"/>.</summary>
/// <remarks>
/// <para>
/// Words are appended to one growing character array instead of becoming strings, so that building an index
/// over hundreds of thousands of words allocates a handful of arrays rather than one object per word.
/// </para>
/// <para>
/// Building is what the user waits for when a word list is loaded, and it runs once, before the runtime has
/// had any reason to optimise it. The methods on that path are therefore compiled fully optimised from their
/// first call, and they avoid jumping around in memory: a word list arrives in frequency order and leaves in
/// alphabetical order, so every stage that follows a word to where its characters are stored pays for a
/// cache miss. The build does that exactly once per word.
/// </para>
/// </remarks>
internal sealed class WordIndexBuilder
{
    /// <summary>Number of words whose characters are fetched ahead of the copy loop in one go.</summary>
    private const int FetchAhead = 64;

    private char[] _chars;
    private int[] _starts;
    private long[] _counts;
    private int _length;
    private int _count;

    /// <summary>Creates a builder with room for the expected amount of data; both figures are only hints.</summary>
    /// <param name="charCapacity">Expected total number of characters in all words.</param>
    /// <param name="wordCapacity">Expected number of words.</param>
    public WordIndexBuilder(int charCapacity, int wordCapacity)
    {
        _chars = GC.AllocateUninitializedArray<char>(Math.Max(charCapacity, 256));
        _starts = new int[Math.Max(wordCapacity, 16) + 1];
        _counts = new long[Math.Max(wordCapacity, 16)];
    }

    /// <summary>Adds one entry. When the same word is added more than once, the highest count is kept.</summary>
    /// <param name="word">The word in its natural casing; 1 to <see cref="WordKey.MaxLength"/> UTF-16 code units.</param>
    /// <param name="count">How often the word occurs. Entries with equal counts rank in the order they were added.</param>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Add(ReadOnlySpan<char> word, long count)
    {
        if (word.IsEmpty || word.Length > WordKey.MaxLength)
        {
            throw new ArgumentException($"A word must have 1 to {WordKey.MaxLength} characters.", nameof(word));
        }

        if (_count == _counts.Length)
        {
            Array.Resize(ref _counts, _count * 2);
            Array.Resize(ref _starts, (_count * 2) + 1);
        }

        if (_length + word.Length > _chars.Length)
        {
            Array.Resize(ref _chars, Math.Max(_chars.Length * 2, _length + word.Length));
        }

        word.CopyTo(_chars.AsSpan(_length));
        _length += word.Length;
        _counts[_count++] = count;
        _starts[_count] = _length;
    }

    /// <summary>Sorts, de-duplicates and ranks the collected entries.</summary>
    /// <param name="folder">Produces the lookup keys.</param>
    /// <remarks>
    /// <para>
    /// A comparison sort over packed character data spends its time on cache misses and comparer calls.
    /// Instead, the start of every key is packed into one 64-bit code whose numeric order is the order of the
    /// keys, and a radix sort of the codes does nearly all the work. Because a code holds the rank of each
    /// character among the characters that actually occur, not its UTF-16 value, it covers the first ten or
    /// so characters of a Danish or English word.
    /// </para>
    /// <para>
    /// Words then move to their final place in code order. Words that agree on everything a code holds
    /// (inflections of a long word, the same word in two casings, a word listed twice) arrive together; such
    /// a run is put in order, and stripped of repeated words, in a small buffer before it is written out.
    /// </para>
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public WordIndex Build(KeyFolder folder)
    {
        int total = _count;
        ulong[] codes = new ulong[total];
        int[] order = new int[total];
        ComputeCodes(folder, codes);
        for (int i = 0; i < total; i++)
        {
            order[i] = i;
        }

        SortByCode(ref codes, ref order);

        char[] keys = GC.AllocateUninitializedArray<char>(_length);
        char[] words = GC.AllocateUninitializedArray<char>(_length);
        int[] offsets = new int[total + 1];
        var ties = new TieRun(this, folder);
        int unique = 0;
        int written = 0;
        int fetched = 0;
        int runStart = 0;
        while (runStart < total)
        {
            if (runStart >= fetched)
            {
                fetched = Math.Min(total, runStart + FetchAhead);
                Fetch(order.AsSpan(runStart, fetched - runStart));
            }

            ulong code = codes[runStart];
            int runEnd = runStart + 1;
            while (runEnd < total && codes[runEnd] == code)
            {
                runEnd++;
            }

            // From here on the front of the order array is reused to record which entries were kept. It is
            // never written beyond the run being handled, and a run is read in full before any of it is written.
            if (runEnd - runStart == 1)
            {
                int source = order[runStart];
                ReadOnlySpan<char> word = Slice(source);
                Span<char> copy = words.AsSpan(written, word.Length);
                word.CopyTo(copy);
                folder.Fold(copy, keys.AsSpan(written, word.Length));
                written += word.Length;
                order[unique++] = source;
                offsets[unique] = written;
            }
            else
            {
                ties.Load(order.AsSpan(runStart, runEnd - runStart));
                for (int position = 0; position < ties.Count; position++)
                {
                    // Equal words are neighbours and the first of them has the highest count.
                    ReadOnlySpan<char> word = ties.Word(position);
                    if (position > 0 && word.SequenceEqual(ties.Word(position - 1)))
                    {
                        continue;
                    }

                    word.CopyTo(words.AsSpan(written));
                    ties.Key(position).CopyTo(keys.AsSpan(written));
                    written += word.Length;
                    order[unique++] = ties.Source(position);
                    offsets[unique] = written;
                }
            }

            runStart = runEnd;
        }

        if (unique < total)
        {
            Array.Resize(ref keys, written);
            Array.Resize(ref words, written);
            Array.Resize(ref offsets, unique + 1);
        }

        return new WordIndex(folder, keys, words, offsets, RankByFrequency(order.AsSpan(0, unique)));
    }

    /// <summary>
    /// Fills <paramref name="codes"/> with one number per entry such that a smaller code means an earlier key
    /// in ordinal order. Entries with equal codes are not ordered by them: their keys agree on as many leading
    /// characters as a code has room for.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void ComputeCodes(KeyFolder folder, ulong[] codes)
    {
        // Mark the key characters that occur. Characters of the folder's table are folded right here; words
        // with any other character are folded whole, which is the only way their keys are defined.
        ushort[] symbols = new ushort[char.MaxValue + 1];
        ReadOnlySpan<char> table = folder.Table;
        bool beyondTable = false;
        foreach (char c in _chars.AsSpan(0, _length))
        {
            if (c < table.Length)
            {
                symbols[table[c]] = 1;
            }
            else
            {
                beyondTable = true;
            }
        }

        char firstBeyondTable = (char)table.Length;
        Span<char> buffer = stackalloc char[WordKey.MaxLength];
        if (beyondTable)
        {
            for (int i = 0; i < _count; i++)
            {
                ReadOnlySpan<char> word = Slice(i);
                if (word.ContainsAnyInRange(firstBeyondTable, char.MaxValue))
                {
                    foreach (char c in folder.Fold(word, buffer))
                    {
                        symbols[c] = 1;
                    }
                }
            }
        }

        // Number the marked characters in code unit order, starting at 1. 0 stands for "past the end", and
        // for U+0000 should a key contain it: keys that differ only in that way get equal codes.
        int distinct = 0;
        for (int c = 1; c < symbols.Length; c++)
        {
            if (symbols[c] != 0)
            {
                symbols[c] = (ushort)++distinct;
            }
        }

        int bits = Math.Max(1, BitOperations.Log2((uint)distinct) + 1);
        int symbolsPerCode = 64 / bits;

        Span<ushort> tableSymbols = stackalloc ushort[table.Length];
        for (int c = 0; c < table.Length; c++)
        {
            tableSymbols[c] = symbols[table[c]];
        }

        for (int i = 0; i < codes.Length; i++)
        {
            ReadOnlySpan<char> word = Slice(i);
            int taken = Math.Min(word.Length, symbolsPerCode);
            ulong code = 0;
            if (beyondTable && word.ContainsAnyInRange(firstBeyondTable, char.MaxValue))
            {
                ReadOnlySpan<char> key = folder.Fold(word, buffer);
                for (int c = 0; c < taken; c++)
                {
                    code = (code << bits) | symbols[key[c]];
                }
            }
            else
            {
                for (int c = 0; c < taken; c++)
                {
                    code = (code << bits) | tableSymbols[word[c]];
                }
            }

            codes[i] = code << (bits * (symbolsPerCode - taken));
        }
    }

    /// <summary>
    /// Sorts <paramref name="codes"/> ascending and moves the elements of <paramref name="order"/> along with
    /// them. Elements with equal codes keep their relative order. Either array may be replaced by another one.
    /// </summary>
    /// <remarks>
    /// A radix sort from the least significant byte up: eight passes that each read the data front to back
    /// and write it to 256 places that advance front to back, which suits the processor cache far better
    /// than the partitioning of a comparison sort. A pass in which every code has the same byte is skipped.
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void SortByCode(ref ulong[] codes, ref int[] order)
    {
        const int Passes = sizeof(ulong);
        const int Buckets = 256;

        int count = codes.Length;
        if (count < 2)
        {
            return;
        }

        int[] starts = new int[Passes * Buckets];
        foreach (ulong code in codes)
        {
            starts[(int)(code & 0xFF)]++;
            starts[(1 * Buckets) + (int)((code >> 8) & 0xFF)]++;
            starts[(2 * Buckets) + (int)((code >> 16) & 0xFF)]++;
            starts[(3 * Buckets) + (int)((code >> 24) & 0xFF)]++;
            starts[(4 * Buckets) + (int)((code >> 32) & 0xFF)]++;
            starts[(5 * Buckets) + (int)((code >> 40) & 0xFF)]++;
            starts[(6 * Buckets) + (int)((code >> 48) & 0xFF)]++;
            starts[(7 * Buckets) + (int)(code >> 56)]++;
        }

        ulong[] codeBuffer = GC.AllocateUninitializedArray<ulong>(count);
        int[] orderBuffer = GC.AllocateUninitializedArray<int>(count);
        for (int pass = 0; pass < Passes; pass++)
        {
            int shift = pass * 8;
            Span<int> next = starts.AsSpan(pass * Buckets, Buckets);
            if (next[(int)((codes[0] >> shift) & 0xFF)] == count)
            {
                continue;
            }

            int position = 0;
            for (int bucket = 0; bucket < Buckets; bucket++)
            {
                int size = next[bucket];
                next[bucket] = position;
                position += size;
            }

            ReadOnlySpan<ulong> sourceCodes = codes;
            ReadOnlySpan<int> sourceOrder = order.AsSpan(0, sourceCodes.Length);
            for (int i = 0; i < sourceCodes.Length; i++)
            {
                ulong code = sourceCodes[i];
                int target = next[(int)((code >> shift) & 0xFF)]++;
                codeBuffer[target] = code;
                orderBuffer[target] = sourceOrder[i];
            }

            (codes, codeBuffer) = (codeBuffer, codes);
            (order, orderBuffer) = (orderBuffer, order);
        }
    }

    /// <summary>
    /// Ranks the entries by descending count, entries with equal counts in the order they were added.
    /// </summary>
    /// <param name="sources">For each entry, in key order, the number it was added under.</param>
    /// <returns>The rank of each entry; 0 is the most frequent and no two entries share a rank.</returns>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private int[] RankByFrequency(ReadOnlySpan<int> sources)
    {
        int[] entryOf = new int[_count];
        if (sources.Length < _count)
        {
            Array.Fill(entryOf, -1);
        }

        for (int entry = 0; entry < sources.Length; entry++)
        {
            entryOf[sources[entry]] = entry;
        }

        // A frequency list normally comes most frequent first; then the order of arrival is the ranking.
        int[] ranks = new int[sources.Length];
        int rank = 0;
        long previous = long.MaxValue;
        for (int source = 0; source < _count; source++)
        {
            int entry = entryOf[source];
            if (entry < 0)
            {
                continue;
            }

            if (_counts[source] > previous)
            {
                break;
            }

            previous = _counts[source];
            ranks[entry] = rank++;
        }

        if (rank == sources.Length)
        {
            return ranks;
        }

        // Any other order: sort by count with the primitive sort, then put each run of equal counts back
        // into the order of arrival. The complement turns "highest count first" into ascending order.
        long[] descending = new long[sources.Length];
        int[] byFrequency = sources.ToArray();
        for (int entry = 0; entry < byFrequency.Length; entry++)
        {
            descending[entry] = ~_counts[byFrequency[entry]];
        }

        Array.Sort(descending, byFrequency);

        int runStart = 0;
        while (runStart < byFrequency.Length)
        {
            int runEnd = runStart + 1;
            while (runEnd < byFrequency.Length && descending[runEnd] == descending[runStart])
            {
                runEnd++;
            }

            if (runEnd - runStart > 1)
            {
                Array.Sort(byFrequency, runStart, runEnd - runStart);
            }

            runStart = runEnd;
        }

        for (rank = 0; rank < byFrequency.Length; rank++)
        {
            ranks[entryOf[byFrequency[rank]]] = rank;
        }

        return ranks;
    }

    /// <summary>
    /// Reads the first character of each of the given entries, so that the processor has their cache lines on
    /// the way, several at a time, before the copy loop needs them one after the other.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Fetch(ReadOnlySpan<int> sources)
    {
        char[] chars = _chars;
        int[] starts = _starts;
        foreach (int source in sources)
        {
            Volatile.Read(ref Unsafe.As<char, ushort>(ref chars[starts[source]]));
        }
    }

    private ReadOnlySpan<char> Slice(int index) =>
        _chars.AsSpan(_starts[index], _starts[index + 1] - _starts[index]);

    /// <summary>
    /// The entries of one run of equal codes, copied next to each other and put in their final order:
    /// by key, then word, then descending count, then order of arrival.
    /// </summary>
    private sealed class TieRun(WordIndexBuilder builder, KeyFolder folder) : IComparer<int>
    {
        /// <summary>Runs up to this size are sorted by straight insertion, without leaving this class.</summary>
        private const int InsertionSortLimit = 24;

        private char[] _words = new char[512];
        private char[] _keys = new char[512];
        private int[] _starts = new int[33];
        private int[] _sources = new int[32];
        private int[] _sorted = new int[32];

        /// <summary>Number of entries in the run.</summary>
        public int Count { get; private set; }

        /// <summary>Replaces the content with the entries added under the given numbers and sorts them.</summary>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public void Load(ReadOnlySpan<int> sources)
        {
            if (sources.Length > _sources.Length)
            {
                int size = Math.Max(sources.Length, _sources.Length * 2);
                _sources = new int[size];
                _sorted = new int[size];
                _starts = new int[size + 1];
            }

            int length = 0;
            for (int i = 0; i < sources.Length; i++)
            {
                ReadOnlySpan<char> word = builder.Slice(sources[i]);
                if (length + word.Length > _words.Length)
                {
                    int size = Math.Max(_words.Length * 2, length + word.Length);
                    Array.Resize(ref _words, size);
                    Array.Resize(ref _keys, size);
                }

                Span<char> copy = _words.AsSpan(length, word.Length);
                word.CopyTo(copy);
                folder.Fold(copy, _keys.AsSpan(length, word.Length));
                _sources[i] = sources[i];
                _starts[i] = length;
                length += word.Length;
            }

            _starts[sources.Length] = length;
            Count = sources.Length;
            Sort();
        }

        /// <summary>The word at a position of the sorted run.</summary>
        public ReadOnlySpan<char> Word(int position) => WordOf(_sorted[position]);

        /// <summary>The key of the word at a position of the sorted run.</summary>
        public ReadOnlySpan<char> Key(int position) => KeyOf(_sorted[position]);

        /// <summary>The number under which the word at a position of the sorted run was added to the builder.</summary>
        public int Source(int position) => _sources[_sorted[position]];

        /// <summary>Compares two entries of the run, given by the order they were loaded in.</summary>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public int Compare(int x, int y)
        {
            int result = KeyOf(x).SequenceCompareTo(KeyOf(y));
            if (result != 0)
            {
                return result;
            }

            result = WordOf(x).SequenceCompareTo(WordOf(y));
            if (result != 0)
            {
                return result;
            }

            int sourceX = _sources[x];
            int sourceY = _sources[y];
            result = builder._counts[sourceY].CompareTo(builder._counts[sourceX]);
            return result != 0 ? result : sourceX.CompareTo(sourceY);
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private void Sort()
        {
            int count = Count;
            int[] sorted = _sorted;
            if (count > InsertionSortLimit)
            {
                for (int i = 0; i < count; i++)
                {
                    sorted[i] = i;
                }

                Array.Sort(sorted, 0, count, this);
                return;
            }

            for (int i = 0; i < count; i++)
            {
                int position = i;
                while (position > 0 && Compare(sorted[position - 1], i) > 0)
                {
                    sorted[position] = sorted[position - 1];
                    position--;
                }

                sorted[position] = i;
            }
        }

        private ReadOnlySpan<char> WordOf(int item) => _words.AsSpan(_starts[item], _starts[item + 1] - _starts[item]);

        private ReadOnlySpan<char> KeyOf(int item) => _keys.AsSpan(_starts[item], _starts[item + 1] - _starts[item]);
    }
}
