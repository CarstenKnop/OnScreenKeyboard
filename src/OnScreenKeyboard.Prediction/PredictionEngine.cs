using System.Buffers;
using System.Globalization;
using System.Text;

namespace OnScreenKeyboard.Prediction;

/// <summary>
/// Suggests words for the characters the user has typed so far: completions from a <see cref="WordList"/>,
/// words learned during the session, and corrections for likely typing errors.
/// </summary>
/// <remarks>
/// <para>
/// Matching ignores casing, using the lower-casing rules of the engine's culture, and treats the typographic
/// apostrophe (U+2019) as the plain one.
/// </para>
/// <para>
/// Ranking: a dictionary word's strength falls from 1 for the most frequent word towards 0 for the rarest, by
/// the logarithm of its position in the frequency order. A learned word gains 0.5 the first time it is
/// learned and progressively less for each further time (0.5 x log2(1 + uses)), so one use lifts an unknown
/// word to about the level of the list's few hundred most common words and three uses put it level with
/// the most common one.
/// </para>
/// <para>
/// Thread-safety: an engine keeps per-call working storage and the learned words, so it must be used from one
/// thread at a time (in the keyboard: the UI thread). The <see cref="WordList"/> it reads is immutable and can
/// be shared with other engines.
/// </para>
/// </remarks>
public sealed class PredictionEngine
{
    /// <summary>Corrections for typing errors are only looked for once this many letters are typed.</summary>
    private const int MinLettersForCorrection = 3;

    /// <summary>
    /// When even the best completion is rarer than this, the input is more likely a typing error than the
    /// beginning of that word (about the 4 000th most common word of a full dictionary).
    /// </summary>
    private const double RareCompletion = 0.35;

    /// <summary>How much more common a correction must be than the best completion to go ahead of it.</summary>
    private const double PromotionMargin = 0.12;

    /// <summary>At most this many corrections go ahead of the completions.</summary>
    private const int MaxPromoted = 2;

    /// <summary>Corrections this much rarer than the best one are noise: a full dictionary has a word one letter away from nearly everything.</summary>
    private const double CorrectionSpread = 0.35;

    /// <summary>Only words rarer than this are ever left out as noise (about the 25 000th of a full dictionary).</summary>
    private const double RareCorrection = 0.2;

    /// <summary>A word is only put right by itself when the intended one is at least this common ...</summary>
    private const double AutoCorrectMinStrength = 0.25;

    /// <summary>... and this much more common than the next word it could be.</summary>
    private const double AutoCorrectMargin = 0.08;

    private readonly WordIndex _index;
    private readonly CultureInfo _culture;
    private readonly KeyFolder _folder;
    private readonly bool _readsDanishDigraphs;

    // Learned words in ordinal key order, and the same objects by the dictionary entries they boost.
    private readonly List<LearnedWord> _learned = [];
    private readonly Dictionary<int, LearnedWord> _learnedByEntry = [];

    // Working storage for one Suggest call.
    private readonly PriorityQueue<Segment, int> _frontier = new();
    private readonly List<Candidate> _candidates = [];
    private readonly List<int> _neighbours = [];
    private readonly List<string> _readings = [];

    /// <summary>Creates an engine over a word list.</summary>
    /// <param name="words">The dictionary to suggest from.</param>
    /// <param name="culture">
    /// The language being typed. It decides the casing rules and, for Danish, enables reading
    /// <c>ae</c>, <c>oe</c>, <c>aa</c> as <c>æ</c>, <c>ø</c>, <c>å</c>.
    /// </param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public PredictionEngine(WordList words, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(words);
        ArgumentNullException.ThrowIfNull(culture);

        _culture = culture;
        _folder = new KeyFolder(culture);
        _index = words.IndexFor(_folder);
        _readsDanishDigraphs = culture.TwoLetterISOLanguageName == "da";
    }

    private enum Casing
    {
        /// <summary>Keep the casing of the word list.</summary>
        Dictionary,

        /// <summary>Upper-case the first letter.</summary>
        Capitalised,

        /// <summary>Upper-case every letter.</summary>
        Upper,
    }

    private enum Band
    {
        /// <summary>Corrections so much more common than every completion that they come first.</summary>
        Promoted,

        /// <summary>Words that start with what was typed.</summary>
        Completion,

        /// <summary>Words that are what was typed once its digraphs are read as Danish letters.</summary>
        Transliteration,

        /// <summary>Every other correction.</summary>
        Correction,
    }

    /// <summary>Returns the best suggestions for the word being typed, best first.</summary>
    /// <param name="currentWord">The characters of the word typed so far, as typed.</param>
    /// <param name="max">The largest number of suggestions wanted.</param>
    /// <returns>
    /// At most <paramref name="max"/> suggestions without duplicates; empty when nothing is typed, nothing
    /// matches or <paramref name="max"/> is not positive. The caller owns the returned list.
    /// </returns>
    /// <remarks>
    /// <para>
    /// Completions (and learned words) that start with the typed characters come first, most likely first; only
    /// when all of them are rare words may up to two corrections that are clearly more common precede them
    /// (<c>frodi</c> offers <c>fordi</c> before <c>frodig</c>).
    /// When they do not fill the list it is topped up with corrections: for Danish, the words the input spells
    /// when <c>ae</c>, <c>oe</c>, <c>aa</c> are read as <c>æ</c>, <c>ø</c>, <c>å</c> and the completions of that
    /// reading; and, once three letters are typed, words one typing error away from the input (one character
    /// missing, extra or wrong, or two neighbours swapped).
    /// </para>
    /// <para>
    /// Casing follows the input: a leading upper-case letter capitalises the suggestions, an input of two or
    /// more letters that are all upper-case makes them upper-case, anything else leaves them as the word list
    /// has them (so <c>dan</c> can offer <c>Danmark</c> and <c>i</c> offers <c>I</c>). One exception: a word
    /// the list spells with capitals inside but none in front, such as <c>iPhone</c>, is not capitalised; it
    /// keeps that spelling unless the input is all upper-case. The word exactly as typed is never offered
    /// back, and no two suggestions have the same text.
    /// </para>
    /// <para>The call takes a few microseconds for completions and well under a millisecond when corrections are searched.</para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="currentWord"/> is null.</exception>
    public IReadOnlyList<Suggestion> Suggest(string currentWord, int max = 4)
    {
        ArgumentNullException.ThrowIfNull(currentWord);
        if (max <= 0 || currentWord.Length == 0)
        {
            return [];
        }

        // The plain apostrophe stands in for the typographic one, so that don't is recognised as typed in full
        // whichever of the two the application sent.
        string typed = WordKey.Normalize(currentWord).Replace(WordKey.TypographicApostrophe, '\'');
        if (typed.Length > WordKey.MaxLength)
        {
            return [];
        }

        Span<char> keyBuffer = stackalloc char[WordKey.MaxLength];
        ReadOnlySpan<char> key = _folder.Fold(typed, keyBuffer);
        Casing casing = CasingOf(typed);
        var results = new List<Suggestion>(Math.Min(max, 8));

        _readings.Clear();
        if (_readsDanishDigraphs)
        {
            DanishDigraphs.Expand(key, _readings);
        }

        bool searchErrors = CountLetters(typed) >= MinLettersForCorrection;

        ResetWorkingStorage();
        AddPrefixMatches(key);
        double best = StrongestQueued();
        if (best is > 0.0 and < RareCompletion && (searchErrors || _readings.Count > 0))
        {
            ResetWorkingStorage();
            foreach (string reading in _readings)
            {
                AddExactMatches(reading);
            }

            // What the input spells with ae, oe, aa read as Danish letters goes before guesses at a typing error.
            if (searchErrors && StrongestQueued() < best + PromotionMargin)
            {
                ResetWorkingStorage();
                AddOneEditAway(key);
            }

            Fill(results, Math.Min(max, MaxPromoted), typed, casing, Band.Promoted, best + PromotionMargin);

            ResetWorkingStorage();
            AddPrefixMatches(key);
        }

        Fill(results, max, typed, casing, Band.Completion);

        if (results.Count < max && _readings.Count > 0)
        {
            ResetWorkingStorage();
            foreach (string reading in _readings)
            {
                AddExactMatches(reading);
            }

            Fill(results, max, typed, casing, Band.Transliteration);
        }

        if (results.Count < max)
        {
            ResetWorkingStorage();
            foreach (string reading in _readings)
            {
                AddPrefixMatches(reading);
            }

            if (searchErrors)
            {
                AddOneEditAway(key);
            }

            Fill(results, max, typed, casing, Band.Correction, Math.Min(StrongestQueued() - CorrectionSpread, RareCorrection));
        }

        return results.Count > 0 ? results : [];
    }

    /// <summary>Says whether a word is spelled as the word list or the user's own words have it, ignoring casing.</summary>
    /// <param name="word">The word as typed.</param>
    /// <returns><see langword="true"/> when the word is known. A genitive s after a known Danish word counts as known.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="word"/> is null.</exception>
    public bool Knows(string word)
    {
        ArgumentNullException.ThrowIfNull(word);

        string text = WordKey.Normalize(word.Trim()).Replace(WordKey.TypographicApostrophe, '\'');
        if (text.Length == 0 || text.Length > WordKey.MaxLength)
        {
            return false;
        }

        Span<char> keyBuffer = stackalloc char[WordKey.MaxLength];
        ReadOnlySpan<char> key = _folder.Fold(text, keyBuffer);
        if (KnowsKey(key))
        {
            return true;
        }

        if (key.EndsWith("'s"))
        {
            return KnowsKey(key[..^2]);
        }

        if (!_readsDanishDigraphs)
        {
            return false;
        }

        return (key.Length > 3 && key[^1] == 's' && KnowsKey(key[..^1])) || IsCompound(key);
    }

    /// <summary>
    /// Danish joins words freely ("havelågenøgle"), so no list has them all: two known words of some length, perhaps
    /// with an s or e between them, make a word too.
    /// </summary>
    private bool IsCompound(ReadOnlySpan<char> key)
    {
        const int MinPart = 4;
        for (int split = MinPart; split <= key.Length - MinPart; split++)
        {
            ReadOnlySpan<char> second = key[split..];
            if (!IsUsedWord(second) && !(second[^1] == 's' && second.Length > MinPart && IsUsedWord(second[..^1])))
            {
                continue;
            }

            ReadOnlySpan<char> first = key[..split];
            if (IsUsedWord(first) || (first.Length > MinPart && first[^1] is 's' or 'e' && IsUsedWord(first[..^1])))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>A word of the list that is not among its rarest.</summary>
    private bool IsUsedWord(ReadOnlySpan<char> key)
    {
        (int start, int end) = _index.ExactRange(key);
        return end > start && _index.Frequency(_index.MostFrequent(start, end)) > 0.1;
    }

    /// <summary>
    /// The word that was surely meant by <paramref name="word"/>, for putting a finished word right without asking;
    /// null when the word is known or it is not clear which word was meant.
    /// </summary>
    /// <param name="word">A finished word as typed.</param>
    /// <returns>
    /// A known word in its own casing when only the casing is wrong (<c>danmark</c>, <c>i</c>); otherwise the word
    /// one typing error away, or spelled with ae, oe, aa for æ, ø, å, if it is common and clearly the most likely
    /// one. Words with a capital after the first letter and short words are left alone.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="word"/> is null.</exception>
    public string? AutoCorrect(string word)
    {
        ArgumentNullException.ThrowIfNull(word);

        string typed = WordKey.Normalize(word.Trim()).Replace(WordKey.TypographicApostrophe, '\'');
        if (typed.Length is 0 or > WordKey.MaxLength || CountUpperCase(typed.AsSpan(1)) > 0)
        {
            return null;
        }

        Span<char> keyBuffer = stackalloc char[WordKey.MaxLength];
        Span<char> caseBuffer = stackalloc char[WordKey.MaxLength + 1];
        ReadOnlySpan<char> key = _folder.Fold(typed, keyBuffer);
        Casing casing = CasingOf(typed);

        (int start, int end) = _index.ExactRange(key);
        if (end > start)
        {
            // In the list, perhaps with capitals only: "danmark" is Danmark, but "bo" is a word beside Bo.
            int common = _index.MostFrequent(start, end);
            for (int entry = start; entry < end; entry++)
            {
                if (CountUpperCase(_index.Word(entry)) == 0)
                {
                    return null;
                }
            }

            ReadOnlySpan<char> cased = _index.Word(common);
            return casing == Casing.Dictionary && !cased.SequenceEqual(typed) ? cased.ToString() : null;
        }

        if (Knows(typed))
        {
            return null;
        }

        _readings.Clear();
        ResetWorkingStorage();
        if (_readsDanishDigraphs)
        {
            DanishDigraphs.Expand(key, _readings);
            foreach (string reading in _readings)
            {
                AddExactMatches(reading);
            }
        }

        // A word written with ae, oe or aa that becomes a known word is no guess.
        bool spelledOut = _candidates.Count > 0;
        if (!spelledOut)
        {
            if (CountLetters(typed) < MinLettersForCorrection)
            {
                return null;
            }

            AddOneEditAway(key);
        }

        if (_candidates.Count == 0)
        {
            return null;
        }

        _candidates.Sort(Candidate.StrongestFirst);
        Candidate best = _candidates[0];
        ReadOnlySpan<char> meant = best.Entry >= 0 ? _index.Word(best.Entry) : best.Text.AsSpan();
        if (!spelledOut)
        {
            if (best.Strength < AutoCorrectMinStrength)
            {
                return null;
            }

            foreach (Candidate other in _candidates)
            {
                // The same word in another casing is no rival.
                ReadOnlySpan<char> rival = other.Entry >= 0 ? _index.Word(other.Entry) : other.Text.AsSpan();
                if (!rival.Equals(meant, StringComparison.OrdinalIgnoreCase))
                {
                    if (best.Strength - other.Strength < AutoCorrectMargin)
                    {
                        return null;
                    }

                    break;
                }
            }
        }

        return ApplyCasing(meant, casing, caseBuffer).ToString();
    }

    /// <summary>The words learned so far with how often each was used, so that they can be saved; see <see cref="Restore"/>.</summary>
    public IReadOnlyList<(string Word, int Uses)> LearnedWords => [.. _learned.Select(learned => (learned.Text, learned.Uses))];

    /// <summary>Puts back a word learned in an earlier session (see <see cref="LearnedWords"/>).</summary>
    /// <param name="word">The word; ignored like in <see cref="Learn"/> when it is no word.</param>
    /// <param name="uses">How often it was used; values below 1 are ignored.</param>
    /// <exception cref="ArgumentNullException"><paramref name="word"/> is null.</exception>
    public void Restore(string word, int uses)
    {
        ArgumentNullException.ThrowIfNull(word);
        if (uses < 1)
        {
            return;
        }

        Learn(word);

        Span<char> keyBuffer = stackalloc char[WordKey.MaxLength];
        string text = WordKey.Normalize(word.Trim());
        if (text.Length is > 0 and <= WordKey.MaxLength)
        {
            ReadOnlySpan<char> key = _folder.Fold(text, keyBuffer);
            int position = LearnedLowerBound(key);
            if (position < _learned.Count && key.SequenceEqual(_learned[position].Key))
            {
                LearnedWord known = _learned[position];
                known.Uses = (int)Math.Min(int.MaxValue - 1L, known.Uses - 1L + uses);
            }
        }
    }

    /// <summary>
    /// Records that the user typed or accepted a word, so that it ranks higher from now on. Words that are not in
    /// the word list are added to the suggestions. The engine itself writes nothing to disk; see <see cref="LearnedWords"/>.
    /// </summary>
    /// <param name="word">
    /// The word as it was typed. Surrounding white space is ignored, as are words without any letter and words
    /// longer than 128 UTF-16 code units.
    /// </param>
    /// <remarks>
    /// A word from the word list keeps the casing of the list whatever casing it is learned in. A word that is
    /// not in the list is remembered in the least capitalised form it has been learned in, so a new word first
    /// met at the start of a sentence loses its capital once it is seen in the middle of one. Do not call this
    /// for text typed into password fields.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="word"/> is null.</exception>
    public void Learn(string word)
    {
        ArgumentNullException.ThrowIfNull(word);

        string text = WordKey.Normalize(word.Trim());
        if (text.Length == 0 || text.Length > WordKey.MaxLength || CountLetters(text) == 0)
        {
            return;
        }

        Span<char> keyBuffer = stackalloc char[WordKey.MaxLength];
        ReadOnlySpan<char> key = _folder.Fold(text, keyBuffer);

        int position = LearnedLowerBound(key);
        if (position < _learned.Count && key.SequenceEqual(_learned[position].Key))
        {
            LearnedWord known = _learned[position];
            known.Uses = Math.Min(known.Uses, int.MaxValue - 1) + 1;
            if (CountUpperCase(text) < CountUpperCase(known.Text))
            {
                known.Text = text;
            }

            return;
        }

        (int start, int end) = _index.ExactRange(key);
        var learned = new LearnedWord(key.ToString(), text, start, end);
        _learned.Insert(position, learned);
        for (int entry = start; entry < end; entry++)
        {
            _learnedByEntry[entry] = learned;
        }
    }

    /// <summary>Forgets every word learned so far; suggestions go back to the plain word list ranking.</summary>
    public void ClearLearned()
    {
        _learned.Clear();
        _learnedByEntry.Clear();
    }

    private static double Boost(int uses) => 0.5 * Math.Log2(1.0 + uses);

    private static Casing CasingOf(string typed)
    {
        bool first = true;
        bool startsUpper = false;
        bool allUpper = true;
        int letters = 0;
        foreach (Rune rune in typed.EnumerateRunes())
        {
            bool upper = Rune.IsUpper(rune);
            if (first)
            {
                startsUpper = upper;
                first = false;
            }

            if (Rune.IsLetter(rune))
            {
                letters++;
                allUpper &= upper;
            }
        }

        if (allUpper && letters >= 2)
        {
            return Casing.Upper;
        }

        return startsUpper ? Casing.Capitalised : Casing.Dictionary;
    }

    private static int CountLetters(string text)
    {
        int letters = 0;
        foreach (Rune rune in text.EnumerateRunes())
        {
            if (Rune.IsLetter(rune))
            {
                letters++;
            }
        }

        return letters;
    }

    private static int CountUpperCase(ReadOnlySpan<char> text)
    {
        int upper = 0;
        foreach (Rune rune in text.EnumerateRunes())
        {
            if (Rune.IsUpper(rune))
            {
                upper++;
            }
        }

        return upper;
    }

    private static bool Contains(List<Suggestion> results, ReadOnlySpan<char> text)
    {
        foreach (Suggestion suggestion in results)
        {
            if (text.SequenceEqual(suggestion.Text))
            {
                return true;
            }
        }

        return false;
    }

    private static double ScoreIn(Band band, double strength) => band switch
    {
        Band.Promoted or Band.Completion => 1.0 + strength,
        Band.Transliteration => 0.5 + (0.5 * strength / (1.0 + strength)),
        _ => 0.5 * strength / (1.0 + strength),
    };

    private bool KnowsKey(ReadOnlySpan<char> key)
    {
        (int start, int end) = _index.ExactRange(key);
        int position = LearnedLowerBound(key);
        return end > start || (position < _learned.Count && key.SequenceEqual(_learned[position].Key));
    }

    /// <summary>The strength of the best word queued by the Add methods; 0 when there is none.</summary>
    private double StrongestQueued()
    {
        int entry = NextOnFrontier();
        double strongest = entry >= 0 ? _index.Frequency(entry) : 0.0;
        foreach (Candidate candidate in _candidates)
        {
            strongest = Math.Max(strongest, candidate.Strength);
        }

        return strongest;
    }

    private void ResetWorkingStorage()
    {
        _frontier.Clear();
        _candidates.Clear();
    }

    /// <summary>
    /// Queues everything that starts with <paramref name="prefix"/>: the dictionary range goes on the frontier,
    /// to be read in frequency order, and the learned words, whose boost puts them out of that order, are
    /// listed as individual candidates.
    /// </summary>
    private void AddPrefixMatches(ReadOnlySpan<char> prefix)
    {
        (int start, int end) = _index.PrefixRange(prefix);
        PushSegment(start, end);

        for (int i = LearnedLowerBound(prefix); i < _learned.Count && _learned[i].Key.AsSpan().StartsWith(prefix); i++)
        {
            AddLearned(_learned[i]);
        }
    }

    /// <summary>Lists the dictionary entries and the learned word whose key is exactly <paramref name="key"/>.</summary>
    private void AddExactMatches(ReadOnlySpan<char> key)
    {
        (int start, int end) = _index.ExactRange(key);
        for (int entry = start; entry < end; entry++)
        {
            AddEntry(entry);
        }

        int position = LearnedLowerBound(key);
        if (start == end && position < _learned.Count && key.SequenceEqual(_learned[position].Key))
        {
            AddLearned(_learned[position]);
        }
    }

    /// <summary>Lists the dictionary entries and learned words one typing error away from <paramref name="key"/>.</summary>
    private void AddOneEditAway(ReadOnlySpan<char> key)
    {
        _neighbours.Clear();
        _index.FindOneEditAway(key, _neighbours);
        foreach (int entry in _neighbours)
        {
            AddEntry(entry);
        }

        // A learned word that merely continues the input is a completion and has been offered as one.
        foreach (LearnedWord learned in _learned)
        {
            if (!learned.IsInDictionary && EditDistance.IsOne(key, learned.Key) && !learned.Key.AsSpan().StartsWith(key))
            {
                AddLearned(learned);
            }
        }
    }

    private void AddEntry(int entry)
    {
        bool isLearned = _learnedByEntry.TryGetValue(entry, out LearnedWord? learned);
        double strength = _index.Frequency(entry) + (isLearned ? Boost(learned!.Uses) : 0.0);
        _candidates.Add(new Candidate(strength, entry, null, isLearned));
    }

    private void AddLearned(LearnedWord learned)
    {
        if (!learned.IsInDictionary)
        {
            _candidates.Add(new Candidate(Boost(learned.Uses), -1, learned.Text, true));
            return;
        }

        for (int entry = learned.Start; entry < learned.End; entry++)
        {
            AddEntry(entry);
        }
    }

    /// <summary>
    /// Appends suggestions to <paramref name="results"/> until it holds <paramref name="max"/> or the queued
    /// material runs out, taking the stronger of the next listed candidate and the next entry on the frontier
    /// each time. Words that come out identical to the input or to an earlier suggestion are dropped, and words
    /// weaker than <paramref name="atLeast"/> are left out.
    /// </summary>
    private void Fill(List<Suggestion> results, int max, ReadOnlySpan<char> typed, Casing casing, Band band, double atLeast = double.MinValue)
    {
        _candidates.Sort(Candidate.StrongestFirst);
        int listed = 0;
        Span<char> buffer = stackalloc char[WordKey.MaxLength + 1];

        while (results.Count < max)
        {
            int entry = NextOnFrontier();
            bool fromList;
            if (listed < _candidates.Count)
            {
                fromList = entry < 0 || _candidates[listed].Strength >= _index.Frequency(entry);
            }
            else if (entry >= 0)
            {
                fromList = false;
            }
            else
            {
                return;
            }

            ReadOnlySpan<char> word;
            double strength;
            bool isLearned;
            if (fromList)
            {
                Candidate candidate = _candidates[listed++];
                word = candidate.Entry >= 0 ? _index.Word(candidate.Entry) : candidate.Text.AsSpan();
                strength = candidate.Strength;
                isLearned = candidate.IsLearned;
            }
            else
            {
                TakeFromFrontier();
                word = _index.Word(entry);
                strength = _index.Frequency(entry);
                isLearned = false;
            }

            if (strength < atLeast)
            {
                return;
            }

            ReadOnlySpan<char> text = ApplyCasing(word, casing, buffer);
            if (text.SequenceEqual(typed) || Contains(results, text))
            {
                continue;
            }

            SuggestionKind kind = band != Band.Completion ? SuggestionKind.Correction
                : isLearned ? SuggestionKind.Learned
                : SuggestionKind.Completion;
            results.Add(new Suggestion(text.ToString(), kind, ScoreIn(band, strength)));
        }
    }

    private ReadOnlySpan<char> ApplyCasing(ReadOnlySpan<char> word, Casing casing, Span<char> buffer)
    {
        switch (casing)
        {
            case Casing.Upper:
                return buffer[..word.ToUpper(buffer, _culture)];

            case Casing.Capitalised:
                if (Rune.DecodeFromUtf16(word, out Rune first, out int consumed) != OperationStatus.Done)
                {
                    return word;
                }

                // A word spelled with capitals inside but none in front (iPhone, eBay) is a name with fixed casing.
                Rune upper = Rune.ToUpper(first, _culture);
                if (upper == first || CountUpperCase(word[consumed..]) > 0)
                {
                    return word;
                }

                int written = upper.EncodeToUtf16(buffer);
                word[consumed..].CopyTo(buffer[written..]);
                return buffer[..(written + word.Length - consumed)];

            default:
                return word;
        }
    }

    private void PushSegment(int start, int end)
    {
        int best = _index.MostFrequent(start, end);
        if (best >= 0)
        {
            _frontier.Enqueue(new Segment(best, start, end), _index.Rank(best));
        }
    }

    /// <summary>
    /// The most frequent dictionary entry still on the frontier, or -1 when it is exhausted. Entries of learned
    /// words are passed over: they are listed as candidates with their boosted strength instead.
    /// </summary>
    private int NextOnFrontier()
    {
        while (_frontier.TryPeek(out Segment segment, out _))
        {
            if (!_learnedByEntry.ContainsKey(segment.Best))
            {
                return segment.Best;
            }

            TakeFromFrontier();
        }

        return -1;
    }

    /// <summary>Removes the frontier's best entry, leaving the two parts of its range on either side of it.</summary>
    private void TakeFromFrontier()
    {
        Segment segment = _frontier.Dequeue();
        PushSegment(segment.Start, segment.Best);
        PushSegment(segment.Best + 1, segment.End);
    }

    private int LearnedLowerBound(ReadOnlySpan<char> key)
    {
        int low = 0;
        int high = _learned.Count;
        while (low < high)
        {
            int middle = (low + high) >> 1;
            if (_learned[middle].Key.AsSpan().SequenceCompareTo(key) < 0)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }

    /// <summary>A contiguous range of dictionary entries together with its most frequent member.</summary>
    private readonly record struct Segment(int Best, int Start, int End);

    /// <summary>A word considered for the result: a dictionary entry, or the text of a learned word that is in no entry.</summary>
    private readonly record struct Candidate(double Strength, int Entry, string? Text, bool IsLearned)
    {
        public static readonly Comparison<Candidate> StrongestFirst = static (a, b) =>
        {
            int result = b.Strength.CompareTo(a.Strength);
            if (result != 0)
            {
                return result;
            }

            result = a.Entry.CompareTo(b.Entry);
            return result != 0 ? result : string.CompareOrdinal(a.Text, b.Text);
        };
    }

    /// <summary>A word the user has typed or accepted.</summary>
    /// <param name="key">The lookup key.</param>
    /// <param name="text">The word as it was learned; only used when the word is not in the dictionary.</param>
    /// <param name="start">First dictionary entry with this key.</param>
    /// <param name="end">One past the last dictionary entry with this key; equal to <paramref name="start"/> when there is none.</param>
    private sealed class LearnedWord(string key, string text, int start, int end)
    {
        public string Key { get; } = key;

        public string Text { get; set; } = text;

        public int Start { get; } = start;

        public int End { get; } = end;

        public int Uses { get; set; } = 1;

        public bool IsInDictionary => End > Start;
    }
}
