using OnScreenKeyboard.Core.Engine;
using OnScreenKeyboard.Core.Layout;

namespace OnScreenKeyboard.Core.Tests;

/// <summary>
/// A <see cref="KeyboardEngine"/> wired to a <see cref="RecordingSink"/>, with every engine event written
/// down: the sink's events, <see cref="KeyboardEngine.KeyTyped"/>, <see cref="KeyboardEngine.RepeatKeyChanged"/>
/// and <see cref="KeyboardEngine.StateChanged"/>.
/// </summary>
internal sealed class TestKeyboard
{
    /// <summary>The pointer id <see cref="Tap(KeyDefinition[])"/> uses; the tests use small ids for held fingers.</summary>
    public const int TapPointer = 1000;

    /// <summary>The notation of a <see cref="KeyboardEngine.StateChanged"/> event in <see cref="Log"/>.</summary>
    public const string StateEntry = "State";

    public TestKeyboard(bool stickyModifiers = true)
    {
        Sink = new RecordingSink(Log.Add);
        Engine = new KeyboardEngine(Sink) { StickyModifiers = stickyModifiers };
        Engine.KeyTyped += key =>
        {
            Typed.Add(key.Id);
            Log.Add($"Typed({key.Id})");
        };
        Engine.RepeatKeyChanged += key =>
        {
            RepeatChanges.Add(key?.Id);
            Log.Add($"Repeat({key?.Id ?? "-"})");
        };
        Engine.StateChanged += () =>
        {
            StateChanges++;
            Log.Add(StateEntry);
        };
    }

    public KeyboardEngine Engine { get; }

    public RecordingSink Sink { get; }

    /// <summary>Ids of the keys <see cref="KeyboardEngine.KeyTyped"/> reported, in order.</summary>
    public List<string> Typed { get; } = [];

    /// <summary>Ids <see cref="KeyboardEngine.RepeatKeyChanged"/> reported, in order; null means "stop repeating".</summary>
    public List<string?> RepeatChanges { get; } = [];

    /// <summary>How often <see cref="KeyboardEngine.StateChanged"/> was raised.</summary>
    public int StateChanges { get; private set; }

    /// <summary>Sink events and engine events in the order they happened.</summary>
    public List<string> Log { get; } = [];

    public void Press(int pointer, KeyDefinition key) => Engine.Press(pointer, key);

    public void Release(int pointer) => Engine.Release(pointer);

    /// <summary>Touches and lifts each key in turn with a finger that touches nothing else.</summary>
    public void Tap(params KeyDefinition[] keys)
    {
        foreach (KeyDefinition key in keys)
        {
            Engine.Press(TapPointer, key);
            Engine.Release(TapPointer);
        }
    }

    /// <summary>Touches a key with two fingers at once, then lifts the first and the second.</summary>
    public void TwoFingerTap(KeyDefinition key, int first = 1, int second = 2)
    {
        Engine.Press(first, key);
        Engine.Press(second, key);
        Engine.Release(first);
        Engine.Release(second);
    }

    public ModifierState StateOf(KeyDefinition key) => Engine.GetModifierState(key);

    /// <summary>Asserts the exact sequence of key events the sink received since the start.</summary>
    public void ShouldHaveSent(params string[] expected) => Assert.Equal(expected, Sink.Events);

    /// <summary>Asserts that every key is up as far as the receiving application can tell.</summary>
    public void ShouldHaveNothingDown() => Assert.Empty(Sink.KeysDown);
}
