using OnScreenKeyboard.Core.Engine;
using OnScreenKeyboard.Core.Layout;
using static OnScreenKeyboard.Core.Tests.RecordingSink;
using static OnScreenKeyboard.Core.Tests.TestKeys;

namespace OnScreenKeyboard.Core.Tests;

/// <summary><see cref="KeyboardEngine.StateChanged"/> and <see cref="KeyboardEngine.KeyTyped"/>.</summary>
public class EngineEventTests
{
    [Fact]
    public void StateChanged_is_raised_once_per_change_with_the_new_state_already_visible()
    {
        var kb = new TestKeyboard();
        var seen = new List<(bool APressed, ModifierState Shift, int SinkEvents)>();
        kb.Engine.StateChanged += () => seen.Add((kb.Engine.IsPressed(A), kb.StateOf(ShiftLeft), kb.Sink.Events.Count));

        kb.Press(1, ShiftLeft);
        kb.Release(1);
        kb.Press(2, A);
        kb.Release(2);

        Assert.Equal(
            [
                (false, ModifierState.Held, 1),
                (false, ModifierState.Latched, 1),
                (true, ModifierState.Latched, 2),
                (false, ModifierState.Up, 4),
            ],
            seen);
    }

    [Fact]
    public void StateChanged_comes_after_the_key_events_of_each_change()
    {
        var kb = new TestKeyboard();

        kb.Press(1, A);
        Assert.Equal(TestKeyboard.StateEntry, kb.Log[^1]);
        Assert.True(kb.Log.IndexOf(Down(A)) < kb.Log.IndexOf(TestKeyboard.StateEntry));

        kb.Tap(ShiftLeft, ShiftLeft, ShiftLeft);
        Assert.Equal(TestKeyboard.StateEntry, kb.Log[^1]);

        int beforeRelease = kb.Log.Count;
        kb.Release(1);
        Assert.Equal(TestKeyboard.StateEntry, kb.Log[^1]);
        Assert.Equal(1, kb.Log.Skip(beforeRelease).Count(e => e == TestKeyboard.StateEntry));
        Assert.Contains(Up(A), kb.Log.Skip(beforeRelease));
    }

    [Fact]
    public void Press_with_a_pointer_that_is_already_down_reports_the_release_and_the_press_as_two_changes()
    {
        var kb = new TestKeyboard();
        kb.Press(1, A);
        int beforeMove = kb.Log.Count;

        kb.Press(1, B);

        List<string> log = kb.Log.Skip(beforeMove).ToList();
        int releaseEnd = log.IndexOf(TestKeyboard.StateEntry);
        Assert.Equal([Up(A), "Repeat(-)", TestKeyboard.StateEntry], log.Take(releaseEnd + 1));
        Assert.Equal(Down(B), log[releaseEnd + 1]);
        Assert.Equal(["Repeat(KeyB)", "Typed(KeyB)"], log.Skip(releaseEnd + 2).SkipLast(1).Order(StringComparer.Ordinal));
        Assert.Equal(TestKeyboard.StateEntry, log[^1]);
    }

    [Fact]
    public void Every_press_and_every_release_of_a_known_pointer_raises_StateChanged()
    {
        var kb = new TestKeyboard();

        kb.Press(1, A);
        kb.Press(2, A);
        kb.Release(1);
        kb.Release(2);
        Assert.Equal(4, kb.StateChanges);

        kb.Tap(ShiftLeft, ShiftLeft, ShiftLeft);
        Assert.Equal(10, kb.StateChanges);
    }

    [Fact]
    public void Calls_that_change_nothing_raise_nothing()
    {
        var kb = new TestKeyboard();

        kb.Release(5);
        kb.Engine.RepeatTick();
        kb.Engine.ReleaseLatchedModifiers();
        kb.Engine.StickyModifiers = false;
        kb.Engine.StickyModifiers = true;

        Assert.Empty(kb.Log);
    }

    [Fact]
    public void KeyTyped_is_raised_for_every_non_modifier_key_down_including_repeats()
    {
        var kb = new TestKeyboard();

        kb.Tap(ShiftLeft);
        kb.Press(1, H);
        kb.Engine.RepeatTick();
        kb.Press(2, E);
        kb.Press(3, E);
        kb.Engine.RepeatTick();
        kb.Release(1);
        kb.Release(2);
        kb.Release(3);
        kb.Tap(CapsLock, Escape, ControlLeft, Space);
        kb.Press(4, Backspace);
        kb.Press(4, Backspace);
        kb.Engine.RepeatTick();
        kb.Engine.ReleaseAll();

        List<string> nonModifierDowns = kb.Sink.Events
            .Where(IsDown)
            .Select(IdOf)
            .Where(id => ById(id).Type != KeyType.Modifier)
            .ToList();
        Assert.Equal(nonModifierDowns, kb.Typed);
        Assert.Equal(
            ["KeyH", "KeyH", "KeyE", "KeyE", "CapsLock", "Escape", "Space", "Backspace", "Backspace", "Backspace"],
            kb.Typed);
    }

    [Fact]
    public void KeyTyped_is_raised_after_the_key_down_was_sent()
    {
        var kb = new TestKeyboard();
        var lastSent = new List<string>();
        kb.Engine.KeyTyped += _ => lastSent.Add(kb.Sink.Events[^1]);

        kb.Press(1, A);
        kb.Engine.RepeatTick();
        kb.Press(2, B);

        Assert.Equal([Down(A), Down(A), Down(B)], lastSent);
    }

    [Fact]
    public void KeyTyped_sees_the_modifiers_that_apply_to_the_key()
    {
        var kb = new TestKeyboard();
        var context = new List<(string Key, bool Shift, bool Ctrl)>();
        kb.Engine.KeyTyped += key => context.Add((
            key.Id,
            kb.Engine.IsModifierActive(ModifierKind.Shift),
            kb.Engine.IsModifierActive(ModifierKind.Ctrl)));

        kb.Tap(ShiftLeft, A, B);
        kb.Press(1, ControlLeft);
        kb.Tap(C);
        kb.Release(1);
        kb.Tap(D);

        Assert.Equal(
            [("KeyA", true, false), ("KeyB", false, false), ("KeyC", false, true), ("KeyD", false, false)],
            context);
    }
}
