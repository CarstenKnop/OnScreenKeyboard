using System.Diagnostics;
using OnScreenKeyboard.App.Native;
using OnScreenKeyboard.Core.Layout;
using OnScreenKeyboard.Prediction;

namespace OnScreenKeyboard.App.Services;

/// <summary>The modifier and lock state at the moment a key was pressed.</summary>
internal readonly record struct KeyContext(bool Shift, bool AltGr, bool Ctrl, bool Alt, bool Win, bool CapsLock, bool NumLock, nint Hkl);

/// <summary>
/// Keeps track of the word being typed on the on-screen keyboard and asks the prediction engine
/// for suggestions. It only knows what was typed here: it cannot see the text field, so anything
/// that may have moved the caret (a shortcut, an arrow key, a tap in the application, another
/// window) makes it forget and start over. Reports of such moves arrive a moment late; a word typed
/// in between began where the tracker cannot see it, and gets no suggestions.
/// </summary>
internal sealed class TypingTracker
{
    private const int MaxSuggestions = 4;

    /// <summary>The virtual key of the letter A (Ctrl+A selects everything).</summary>
    private const uint VirtualKeyA = 0x41;

    /// <summary>
    /// How much earlier than the watcher saw it focus may really have moved: UI Automation delivers
    /// its focus events a little late, more so on a busy system.
    /// </summary>
    private static readonly long FocusReportDelay = Stopwatch.Frequency * 3 / 10;

    private readonly TypingContext _context = new();
    private readonly Dictionary<string, int> _unknownWords = new(StringComparer.OrdinalIgnoreCase);
    private PredictionEngine? _engine;
    private WordList? _words;
    private bool _enabled = true;
    private bool _private;

    /// <summary>
    /// An accent (dead key) that waits in Windows for the next key. It does not depend on where the
    /// caret is, so it outlives caret moves; keys that type nothing (arrows, Delete) keep it waiting.
    /// </summary>
    private string _pendingAccent = "";

    /// <summary>When the keyboard last typed something, followed or not (a Stopwatch timestamp).</summary>
    private long _lastInput;

    /// <summary>
    /// When the keyboard itself last moved the caret (an arrow, Tab, Enter, a shortcut, a click of its
    /// touchpad) or started afresh: the context holds nothing typed before then.
    /// </summary>
    private long _lastOwnMove;

    /// <summary>When the tracker stopped following the keys (switched off, a password field, no dictionary yet).</summary>
    private long _pausedSince;

    /// <summary>The word being typed began before what the tracker knows: no suggestions until the next word.</summary>
    private bool _wordUnknown;

    /// <summary>The last key was Ctrl+A: a Backspace now deletes the selection, not text the tracker missed.</summary>
    private bool _allSelected;

    /// <summary>Nothing that may have moved the caret was seen since the last suggestion was inserted.</summary>
    private bool _autoSpaceArmed;

    public event Action? SuggestionsChanged;

    /// <summary>A word was learned: there is something new to save.</summary>
    public event Action? Learned;

    /// <summary>False where passwords may be typed like any other text (a terminal): words are suggested, none is learned.</summary>
    public bool Learns { get; set; } = true;

    public IReadOnlyList<Suggestion> Suggestions { get; private set; } = [];

    /// <summary>
    /// True right after a suggestion was inserted, while nothing seems to have moved the caret and no
    /// accent waits for the next key: the character before the caret is the space the suggestion added.
    /// </summary>
    public bool AutoSpacePending => AutoSpaceArmed && _pendingAccent.Length == 0;

    /// <summary>
    /// The space the last suggestion added is still taken to be before the caret, also while an accent
    /// waits (a Backspace that cancels the accent makes it pending again): anything that may move the
    /// caret meanwhile has to be watched for.
    /// </summary>
    public bool AutoSpaceArmed => _autoSpaceArmed && _context.AutoSpacePending;

    /// <summary>Switches suggestions on or off (the user's setting).</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled != value)
            {
                ChangeActive(() => _enabled = value);
            }
        }
    }

    /// <summary>
    /// Private mode, for password fields: nothing typed is remembered, learned or suggested.
    /// </summary>
    public bool Private
    {
        get => _private;
        set
        {
            if (_private != value)
            {
                ChangeActive(() => _private = value);
            }
        }
    }

    /// <summary>
    /// Sets the dictionary of the selected layout and the engine that suggests from it (the engine
    /// keeps the words learned this session, so the caller keeps one per dictionary); null for none,
    /// for example while the next one loads.
    /// </summary>
    public void SetDictionary(WordList? words, PredictionEngine? engine) =>
        ChangeActive(() =>
        {
            _words = words;
            _engine = words is null ? null : engine;
        });

    /// <summary>Forgets what was typed: the caret may be anywhere now, and is taken to be at the start of a word.</summary>
    public void Reset()
    {
        _context.Reset();
        _wordUnknown = false;
        _allSelected = false;
        _autoSpaceArmed = false;
        Publish([]);
    }

    /// <summary>
    /// Starts afresh by the keyboard's own doing (it hid, it recovered from an error, its touchpad
    /// clicked): the caret may be anywhere, and only what is typed from now on counts.
    /// </summary>
    public void StartAfresh()
    {
        Reset();
        _lastOwnMove = Stopwatch.GetTimestamp();
    }

    /// <summary>
    /// Something outside the keyboard may have moved the caret (a tap in the text field, another
    /// window), no earlier than <paramref name="since"/> (a Stopwatch timestamp; null when unknown):
    /// starts afresh. Such reports come a moment late, though. Keys typed after <paramref name="since"/>
    /// may already have gone to the new place, where their word began before what the tracker knows:
    /// that word gets no suggestions.
    /// </summary>
    public void OnCaretMoved(long? since)
    {
        bool typedSince = since is { } moved && TypedSince(moved);
        Reset();
        _wordUnknown = typedSince;
    }

    /// <summary>
    /// Focus moved to another text field; <paramref name="seenAt"/> is when the watcher saw it (a
    /// Stopwatch timestamp), null when unknown. Focus really moved a little earlier than that.
    /// </summary>
    public void OnFocusMoved(long? seenAt) => OnCaretMoved(seenAt - FocusReportDelay);

    /// <summary>
    /// A touch or a click outside the keyboard may have moved the caret: the space after the last
    /// suggestion is no longer known to be in front of it.
    /// </summary>
    public void CancelAutoSpace() => _autoSpaceArmed = false;

    /// <summary>Records a key press of the on-screen keyboard (also each auto-repeat).</summary>
    public void OnKey(KeyDefinition key, in KeyContext state)
    {
        if (key.Type is KeyType.Modifier or KeyType.Toggle)
        {
            return;
        }

        _lastInput = Stopwatch.GetTimestamp();
        bool allSelected = _allSelected;
        _allSelected = false;
        if (!Active)
        {
            // Not followed (switched off, a password field, no dictionary yet): what the key typed is not
            // kept, only whether it moved the caret. The space after the last suggestion may be gone.
            _autoSpaceArmed = false;
            if (state.Ctrl || state.Alt || state.Win || MovesCaret(key, state))
            {
                MovedByKeyboard();
            }

            return;
        }

        // Ctrl, Alt or Win make it a shortcut: the text may have changed in ways we cannot follow.
        if (state.Ctrl || state.Alt || state.Win)
        {
            Reset();
            _pendingAccent = "";
            MovedByKeyboard();
            _allSelected = state.Ctrl && !state.Alt && !state.Win && !state.AltGr && !state.Shift && IsLetterA(key, state.Hkl);
            return;
        }

        if (key.Type == KeyType.Char)
        {
            OnCharacterKey(key, state);
        }
        else
        {
            OnOtherKey(key, state, allSelected);
        }

        Refresh();
    }

    /// <summary>Records text the keyboard inserted by other means (an emoji).</summary>
    public void OnInserted(string text)
    {
        _lastInput = Stopwatch.GetTimestamp();
        _allSelected = false;
        if (!Active)
        {
            _autoSpaceArmed = false;
            return;
        }

        FlushAccent();
        _context.OnText(text);
        Refresh();
    }

    /// <summary>Records a Backspace the keyboard sent by itself.</summary>
    public void OnBackspaceSent()
    {
        _lastInput = Stopwatch.GetTimestamp();
        bool allSelected = _allSelected;
        _allSelected = false;
        if (!Active)
        {
            _autoSpaceArmed = false;
            return;
        }

        Backspace(allSelected);
        Refresh();
    }

    /// <summary>
    /// Records a Space the keyboard sent by itself; <paramref name="hkl"/> is the Windows layout of
    /// the window it went to (a waiting accent combines with it the way that layout says).
    /// </summary>
    public void OnSpaceSent(nint hkl)
    {
        _lastInput = Stopwatch.GetTimestamp();
        _allSelected = false;
        if (!Active)
        {
            _autoSpaceArmed = false;
            return;
        }

        Space(hkl);
        Refresh();
    }

    /// <summary>Records an Enter the keyboard sent by itself.</summary>
    public void OnEnterSent()
    {
        _lastInput = Stopwatch.GetTimestamp();
        _allSelected = false;
        if (!Active)
        {
            // A line break or a sent form: the caret is somewhere else either way.
            _autoSpaceArmed = false;
            MovedByKeyboard();
            return;
        }

        FlushAccent();
        LineBreak();
        Refresh();
    }

    /// <summary>
    /// The user picked a suggestion. Returns what has to be typed to turn the current word into it.
    /// </summary>
    public TextEdit Accept(Suggestion suggestion)
    {
        _lastInput = Stopwatch.GetTimestamp();
        _allSelected = false;
        _pendingAccent = "";
        TextEdit edit = _context.Accept(suggestion);
        _engine?.Learn(suggestion.Text);
        Learned?.Invoke();
        _autoSpaceArmed = true;
        Publish([]);
        return edit;
    }

    private bool Active => _enabled && !_private && _engine is not null;

    /// <summary>Keys typed after <paramref name="since"/> that the context may hold (or held until a late reset).</summary>
    private bool TypedSince(long since) => _lastInput > since && _lastInput > _lastOwnMove;

    /// <summary>The key just recorded moved the caret itself: nothing typed before it is in the context any more.</summary>
    private void MovedByKeyboard() => _lastOwnMove = _lastInput;

    /// <summary>
    /// Stops or resumes following the keys (suggestions switched off or on, a password field, a
    /// dictionary that is still loading). The caret does not move, so what is known stays valid;
    /// unless keys went by unfollowed meanwhile: then the context is out of date, and the word at the
    /// caret is unknown, except when the last of those keys moved the caret (Tab, Enter, an arrow).
    /// </summary>
    private void ChangeActive(Action change)
    {
        bool wasActive = Active;
        change();
        if (wasActive && !Active)
        {
            _pausedSince = Stopwatch.GetTimestamp();
        }
        else if (!wasActive && Active && _lastInput > _pausedSince)
        {
            bool typed = TypedSince(_pausedSince);
            Reset();
            _pendingAccent = "";
            _wordUnknown = typed;
        }

        Refresh();
    }

    private void OnCharacterKey(KeyDefinition key, in KeyContext state)
    {
        KeyTranslation typed = InputLanguage.Translate(key.ScanCode, state.Hkl, state.Shift, state.AltGr, state.CapsLock);
        if (typed.Text.Length == 0 && state.Hkl == 0)
        {
            typed = FromLegends(key, state);
        }

        if (typed.Text.Length == 0)
        {
            return;
        }

        if (_pendingAccent.Length > 0)
        {
            // The waiting accent and this key together (a second accent too: Windows types both,
            // unless the layout combines the two).
            Combine(typed.Text, state.Hkl);
        }
        else if (typed.IsDead)
        {
            // An accent waits for the next key.
            _pendingAccent = typed.Text;
        }
        else
        {
            Type(typed.Text);
        }
    }

    /// <summary>Types the waiting accent combined with <paramref name="next"/>, the way the layout combines them.</summary>
    private void Combine(string next, nint hkl)
    {
        KeyTranslation combined = InputLanguage.ComposeDeadKey(_pendingAccent, next, hkl);
        _pendingAccent = "";
        if (combined.IsDead)
        {
            // Layouts with stacked accents (Vietnamese, for example): the pair waits for the next key.
            _pendingAccent = combined.Text;
        }
        else
        {
            Type(combined.Text);
        }
    }

    private void OnOtherKey(KeyDefinition key, in KeyContext state, bool allSelected)
    {
        switch (key.Id)
        {
            case "Backspace":
                Backspace(allSelected);
                break;

            case "Space":
                Space(state.Hkl);
                break;

            case "Enter" or "NumpadEnter":
                FlushAccent();
                LineBreak();
                break;

            default:
                if (TypesNumpadText(key, state))
                {
                    FlushAccent();
                    Type(key.Label);
                }
                else
                {
                    // Arrows, Home, Delete, Tab, Escape, function keys: the caret is somewhere else now.
                    _context.Reset();
                    MovedByKeyboard();

                    // A waiting accent stays for keys that type nothing; Tab and Escape type a character.
                    if (key.Id is "Tab" or "Escape")
                    {
                        _pendingAccent = "";
                    }
                }

                break;
        }
    }

    /// <summary>A space; an accent that waits combines with it (on most layouts that gives the accent itself).</summary>
    private void Space(nint hkl)
    {
        if (_pendingAccent.Length > 0)
        {
            Combine(" ", hkl);
        }
        else
        {
            Type(" ");
        }
    }

    /// <summary>Numpad digits and the decimal separator are text only while Num Lock is on; + - * / always are.</summary>
    private static bool TypesNumpadText(KeyDefinition key, in KeyContext state)
    {
        bool needsNumLock = key.Label.Length == 1 && (char.IsAsciiDigit(key.Label[0]) || key.Id == "NumpadDecimal");
        return key.Block == KeyBlock.Numpad && key.Label.Length == 1 && (state.NumLock || !needsNumLock);
    }

    /// <summary>
    /// Whether a key moves the caret instead of typing: Enter, and keys other than character keys,
    /// Space and Backspace that type no text (arrows, Home, Delete, Tab, Escape, function keys).
    /// </summary>
    private static bool MovesCaret(KeyDefinition key, in KeyContext state) => key.Id switch
    {
        "Backspace" or "Space" => false,
        "Enter" or "NumpadEnter" => true,
        _ => key.Type != KeyType.Char && !TypesNumpadText(key, state),
    };

    /// <summary>Fallback when the Windows layout of the target is unknown: trust what the key cap shows.</summary>
    private static KeyTranslation FromLegends(KeyDefinition key, in KeyContext state)
    {
        if (state.AltGr)
        {
            return key.AltGr is { Length: > 0 } altGr ? new KeyTranslation(altGr, key.Dead.HasFlag(DeadLevels.AltGr)) : KeyTranslation.None;
        }

        bool upper = key.IsLetter ? state.Shift ^ state.CapsLock : state.Shift;
        return upper && key.Shift is { Length: > 0 } shift
            ? new KeyTranslation(shift, key.Dead.HasFlag(DeadLevels.Shift))
            : new KeyTranslation(key.Label, key.Dead.HasFlag(DeadLevels.Label));
    }

    /// <summary>Whether the key is A in the target's layout, wherever that layout puts it.</summary>
    private static bool IsLetterA(KeyDefinition key, nint hkl) =>
        hkl != 0 ? InputLanguage.VirtualKeyOf(key.ScanCode, hkl) == VirtualKeyA : key.Id == "KeyA";

    private void Type(string text)
    {
        // A word is finished when something that is not part of a word follows it.
        string before = _context.CurrentWord;
        _context.OnText(text);
        if (_context.CurrentWord.Length == 0)
        {
            if (_wordUnknown)
            {
                // Only part of a word whose start was missed is known: it is not learned, and it is
                // forgotten, so that Backspace cannot bring it back as a word to complete.
                _wordUnknown = false;
                _context.Reset();
            }
            else if (before.Length > 1)
            {
                Learn(before);
            }
        }
    }

    /// <summary>
    /// Enter: a line break, and a boundary. The application may not have kept it (a single-line field
    /// sends its form, a chat sends the message), so a later Backspace must not bring back the word
    /// before it as the word to complete.
    /// </summary>
    private void LineBreak()
    {
        Type("\n");
        _context.Reset();
        MovedByKeyboard();
    }

    /// <summary>A Backspace: removes the last character the tracker knows of.</summary>
    /// <param name="allSelected">The key before it was Ctrl+A, so the Backspace deletes the selection.</param>
    private void Backspace(bool allSelected)
    {
        if (_pendingAccent.Length > 0)
        {
            // Windows emits the waiting accent and Backspace removes it again.
            _pendingAccent = "";
        }
        else if (!_context.IsEmpty)
        {
            _context.OnBackspace();
        }
        else if (!allSelected)
        {
            // More Backspaces than the tracker saw typed: the caret is now after text it never saw,
            // perhaps in the middle of a word. That word gets no suggestions.
            _wordUnknown = true;
        }
    }

    /// <summary>Learns the words of a text written in the text editor.</summary>
    public void LearnWords(IEnumerable<string> words)
    {
        foreach (string word in words)
        {
            Learn(word);
        }
    }

    /// <summary>Forgets how often unknown words were typed; the engine's own words are the caller's.</summary>
    public void ForgetWords() => _unknownWords.Clear();

    private void Learn(string word)
    {
        if (_engine is null || !Learns)
        {
            return;
        }

        word = word.TrimEnd('\'', '’', '-');
        if (word.Length < 2 || !word.Any(char.IsLetter))
        {
            return;
        }

        // Words that are not in the dictionary are only learned the second time they are typed,
        // so a single typing error is not offered back as a suggestion.
        _unknownWords.TryGetValue(word, out int seen);
        _unknownWords[word] = seen + 1;
        if (seen >= 1 || (_words?.Contains(word) ?? false))
        {
            _engine.Learn(word);
            Learned?.Invoke();
        }
    }

    private void FlushAccent()
    {
        if (_pendingAccent.Length > 0)
        {
            string accent = _pendingAccent;
            _pendingAccent = "";
            Type(accent);
        }
    }

    private void Refresh()
    {
        string word = _context.CurrentWord;
        Publish(Active && !_wordUnknown && word.Length > 0 && _pendingAccent.Length == 0 ? _engine!.Suggest(word, MaxSuggestions) : []);
    }

    private void Publish(IReadOnlyList<Suggestion> suggestions)
    {
        if (suggestions.Count == 0 && Suggestions.Count == 0)
        {
            return;
        }

        Suggestions = suggestions;
        SuggestionsChanged?.Invoke();
    }
}
