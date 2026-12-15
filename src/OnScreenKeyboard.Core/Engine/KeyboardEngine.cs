using OnScreenKeyboard.Core.Layout;

namespace OnScreenKeyboard.Core.Engine;

/// <summary>Receives the key events the engine decides to send. The app implements it with SendInput.</summary>
public interface IKeySink
{
    void KeyDown(KeyDefinition key);

    void KeyUp(KeyDefinition key);
}

/// <summary>State of a modifier key.</summary>
public enum ModifierState
{
    /// <summary>Not active.</summary>
    Up,

    /// <summary>A finger is holding it down.</summary>
    Held,

    /// <summary>Tapped once: active for the next key only.</summary>
    Latched,

    /// <summary>Tapped twice: active until tapped again.</summary>
    Locked,
}

/// <summary>
/// The keyboard's state machine: which keys are down, sticky modifiers and which key repeats.
/// It knows nothing about windows, touch or Win32, so it can be unit tested.
/// Not thread-safe: call it from one thread (the UI thread).
/// </summary>
/// <remarks>
/// Rules, as in the specification:
/// <list type="bullet">
/// <item>A key goes down when a pointer lands on it and up when the last pointer leaves it.</item>
/// <item>A modifier that is tapped alone latches for the next key; a second tap locks it; a third releases it.</item>
/// <item>A modifier that is held while another key is pressed works as a chord and does not latch.</item>
/// <item>Latched modifiers are released when the key that used them goes up, or as soon as another key goes down.</item>
/// <item>Only the most recently pressed key repeats, like real hardware: pressing any other key, a modifier too, ends the repeat.</item>
/// </list>
/// </remarks>
public sealed class KeyboardEngine
{
    private readonly IKeySink _sink;
    private readonly Dictionary<int, KeyDefinition> _pointers = [];
    private readonly Dictionary<string, KeyState> _keys = new(StringComparer.Ordinal);
    private KeyDefinition? _repeatKey;

    // Id of the key that is down and uses the latched modifiers marked Used; null when there is none.
    private string? _latchConsumer;

    public KeyboardEngine(IKeySink sink)
    {
        _sink = sink ?? throw new ArgumentNullException(nameof(sink));
    }

    /// <summary>When false, modifiers behave like plain keys: down while touched, up when released.</summary>
    public bool StickyModifiers { get; set; } = true;

    /// <summary>Raised after anything changed that a key cap might show.</summary>
    public event Action? StateChanged;

    /// <summary>Raised when the repeating key changes. Null means: stop repeating.</summary>
    public event Action<KeyDefinition?>? RepeatKeyChanged;

    /// <summary>Raised for every key-down of a non-modifier key, including repeats.</summary>
    public event Action<KeyDefinition>? KeyTyped;

    /// <summary>The key that repeats while it is held, or null.</summary>
    public KeyDefinition? RepeatKey => _repeatKey;

    /// <summary>A pointer (finger, pen or mouse button) went down on a key.</summary>
    public void Press(int pointerId, KeyDefinition key)
    {
        ArgumentNullException.ThrowIfNull(key);

        if (_pointers.ContainsKey(pointerId))
        {
            Release(pointerId);
        }

        KeyState state = GetState(key);
        if (key.Type == KeyType.Modifier && StickyModifiers)
        {
            // Another finger on a modifier that is already pressed is not another tap.
            if (state.Pointers == 0)
            {
                // Like hardware, a key that goes down ends the repeat of the key held before it;
                // otherwise the repeats would pick up this modifier (Backspace becoming Ctrl+Backspace).
                SetRepeatKey(null);
                PressStickyModifier(state);
            }
        }
        else if (key.Type == KeyType.Modifier)
        {
            if (state.Pointers == 0)
            {
                SetRepeatKey(null);
                _sink.KeyDown(key);
                state.Modifier = ModifierState.Held;
            }
        }
        else
        {
            PressPlain(state);
        }

        _pointers[pointerId] = key;
        state.Pointers++;
        StateChanged?.Invoke();
    }

    /// <summary>A pointer was lifted, slid off its key or was lost.</summary>
    public void Release(int pointerId)
    {
        if (!_pointers.Remove(pointerId, out KeyDefinition? key))
        {
            return;
        }

        KeyState state = GetState(key);
        state.Pointers--;
        if (state.Pointers > 0)
        {
            StateChanged?.Invoke();
            return;
        }

        if (key.Type == KeyType.Modifier)
        {
            if (state.Modifier == ModifierState.Held)
            {
                if (StickyModifiers && !state.Chorded)
                {
                    state.Modifier = ModifierState.Latched;
                    state.Used = false;
                }
                else
                {
                    _sink.KeyUp(key);
                    state.Modifier = ModifierState.Up;
                }
            }
        }
        else
        {
            _sink.KeyUp(key);

            // By id: a layout may list one key twice (see CompactArrows), and both are the same key.
            if (_repeatKey?.Id == key.Id)
            {
                SetRepeatKey(null);
            }

            if (_latchConsumer == key.Id)
            {
                ReleaseLatched(usedOnly: true);
            }
        }

        StateChanged?.Invoke();
    }

    /// <summary>Sends another key-down for the repeating key. Call it from the repeat timer.</summary>
    public void RepeatTick()
    {
        if (_repeatKey is { } key && GetState(key).Pointers > 0)
        {
            _sink.KeyDown(key);
            KeyTyped?.Invoke(key);
        }
    }

    /// <summary>Releases one-shot (latched) modifiers now, for example before text is injected.</summary>
    public void ReleaseLatchedModifiers()
    {
        if (_keys.Values.Any(s => s.Modifier == ModifierState.Latched))
        {
            ReleaseLatched(usedOnly: false);
            StateChanged?.Invoke();
        }
    }

    /// <summary>
    /// Releases every key the engine holds down, including latched and locked modifiers.
    /// Call it when the keyboard hides, closes, changes layout or crashes.
    /// </summary>
    public void ReleaseAll()
    {
        // Ordinary keys first, modifiers last: the same order a person lifts their hands in.
        foreach (KeyState state in _keys.Values.Where(s => s.Key.Type != KeyType.Modifier && s.Pointers > 0))
        {
            _sink.KeyUp(state.Key);
        }

        foreach (KeyState state in _keys.Values.Where(s => s.Key.Type == KeyType.Modifier && s.Modifier != ModifierState.Up))
        {
            _sink.KeyUp(state.Key);
        }

        _keys.Clear();
        _pointers.Clear();
        _latchConsumer = null;
        SetRepeatKey(null);
        StateChanged?.Invoke();
    }

    /// <summary>True while at least one pointer is on the key.</summary>
    public bool IsPressed(KeyDefinition key) => _keys.TryGetValue(key.Id, out KeyState? state) && state.Pointers > 0;

    /// <summary>The sticky state of a modifier key.</summary>
    public ModifierState GetModifierState(KeyDefinition key) =>
        _keys.TryGetValue(key.Id, out KeyState? state) ? state.Modifier : ModifierState.Up;

    /// <summary>True when any key of that modifier kind is held, latched or locked.</summary>
    public bool IsModifierActive(ModifierKind kind) =>
        _keys.Values.Any(s => s.Key.Modifier == kind && s.Modifier != ModifierState.Up);

    /// <summary>All modifier keys that are not up, with their state.</summary>
    public IEnumerable<(KeyDefinition Key, ModifierState State)> ActiveModifiers =>
        _keys.Values.Where(s => s.Modifier != ModifierState.Up).Select(s => (s.Key, s.Modifier));

    private void PressStickyModifier(KeyState state)
    {
        switch (state.Modifier)
        {
            case ModifierState.Up:
                _sink.KeyDown(state.Key);
                state.Modifier = ModifierState.Held;
                state.Chorded = false;
                break;

            case ModifierState.Latched when state.Key.Lockable:
                state.Modifier = ModifierState.Locked;
                break;

            case ModifierState.Latched:
            case ModifierState.Locked:
                _sink.KeyUp(state.Key);
                state.Modifier = ModifierState.Up;
                break;
        }
    }

    private void PressPlain(KeyState state)
    {
        foreach (KeyState held in _keys.Values)
        {
            if (held.Modifier == ModifierState.Held)
            {
                held.Chorded = true;
            }
        }

        // Another finger on a key that is already down sends and types nothing; it only restarts the repeat delay.
        bool goesDown = state.Pointers == 0;
        if (goesDown)
        {
            // An earlier key that is still down already used the one-shot modifiers:
            // release them before this key, so fast typing gives "He" and not "HE".
            if (_latchConsumer is not null)
            {
                ReleaseLatched(usedOnly: true);
            }

            _sink.KeyDown(state.Key);
            UseLatched(state.Key);
        }

        SetRepeatKey(state.Key.Repeat ? state.Key : null);
        if (goesDown)
        {
            KeyTyped?.Invoke(state.Key);
        }
    }

    /// <summary>
    /// Releases the latched modifiers. With <paramref name="usedOnly"/>, only those the latch consumer used:
    /// a modifier latched after that key went down is kept for the next key.
    /// </summary>
    private void ReleaseLatched(bool usedOnly)
    {
        foreach (KeyState state in _keys.Values)
        {
            if (state.Modifier == ModifierState.Latched && (state.Used || !usedOnly))
            {
                _sink.KeyUp(state.Key);
                state.Modifier = ModifierState.Up;
            }
        }

        _latchConsumer = null;
    }

    /// <summary>The key that just went down uses every latched modifier no key has used yet.</summary>
    private void UseLatched(KeyDefinition key)
    {
        foreach (KeyState state in _keys.Values)
        {
            if (state.Modifier == ModifierState.Latched && !state.Used)
            {
                state.Used = true;
                _latchConsumer = key.Id;
            }
        }
    }

    private void SetRepeatKey(KeyDefinition? key)
    {
        if (ReferenceEquals(_repeatKey, key))
        {
            // The same key pressed again by another finger restarts the delay.
            if (key is not null)
            {
                RepeatKeyChanged?.Invoke(key);
            }

            return;
        }

        _repeatKey = key;
        RepeatKeyChanged?.Invoke(key);
    }

    private KeyState GetState(KeyDefinition key)
    {
        if (!_keys.TryGetValue(key.Id, out KeyState? state))
        {
            state = new KeyState(key);
            _keys.Add(key.Id, state);
        }

        return state;
    }

    private sealed class KeyState(KeyDefinition key)
    {
        public KeyDefinition Key { get; } = key;

        public int Pointers { get; set; }

        public ModifierState Modifier { get; set; }

        /// <summary>True when another key was pressed while this modifier was held.</summary>
        public bool Chorded { get; set; }

        /// <summary>True when this latched modifier was used by a key that went down after it latched.</summary>
        public bool Used { get; set; }
    }
}
