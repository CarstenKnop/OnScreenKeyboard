using OnScreenKeyboard.Core.Engine;
using OnScreenKeyboard.Core.Layout;
using static OnScreenKeyboard.Core.Tests.RecordingSink;
using static OnScreenKeyboard.Core.Tests.TestKeys;

namespace OnScreenKeyboard.Core.Tests;

/// <summary><see cref="KeyboardEngine.ReleaseAll"/> lets go of everything and leaves no state behind.</summary>
public class ReleaseAllTests
{
    /// <summary>
    /// Two keys held by fingers (pressed before any modifier), a locked Shift, a latched Ctrl and a held Alt.
    /// </summary>
    private static TestKeyboard HoldingKeysAndModifiersInEveryState()
    {
        var kb = new TestKeyboard();
        kb.Press(1, A);
        kb.Press(2, B);
        kb.Tap(ShiftLeft, ShiftLeft, ControlLeft);
        kb.Press(3, AltLeft);

        kb.ShouldHaveSent(Down(A), Down(B), Down(ShiftLeft), Down(ControlLeft), Down(AltLeft));
        Assert.Equal(ModifierState.Locked, kb.StateOf(ShiftLeft));
        Assert.Equal(ModifierState.Latched, kb.StateOf(ControlLeft));
        Assert.Equal(ModifierState.Held, kb.StateOf(AltLeft));
        return kb;
    }

    [Fact]
    public void ReleaseAll_lets_go_of_the_held_keys_first_and_then_of_every_modifier()
    {
        TestKeyboard kb = HoldingKeysAndModifiersInEveryState();

        kb.Engine.ReleaseAll();

        List<string> released = kb.Sink.Events.Skip(5).ToList();
        Assert.Equal(5, released.Count);
        Assert.Equal(new[] { Up(A), Up(B) }.Order(), released.Take(2).Order());
        Assert.Equal(new[] { Up(AltLeft), Up(ControlLeft), Up(ShiftLeft) }.Order(), released.Skip(2).Order());
        kb.ShouldHaveNothingDown();
    }

    [Fact]
    public void ReleaseAll_leaves_no_state_behind()
    {
        TestKeyboard kb = HoldingKeysAndModifiersInEveryState();

        kb.Engine.ReleaseAll();

        foreach (KeyDefinition key in new[] { A, B, ShiftLeft, ControlLeft, AltLeft })
        {
            Assert.False(kb.Engine.IsPressed(key));
            Assert.Equal(ModifierState.Up, kb.StateOf(key));
        }

        Assert.Empty(kb.Engine.ActiveModifiers);
        foreach (ModifierKind kind in Enum.GetValues<ModifierKind>())
        {
            Assert.False(kb.Engine.IsModifierActive(kind));
        }

        Assert.Null(kb.Engine.RepeatKey);
    }

    [Fact]
    public void ReleaseAll_stops_the_repeat_and_says_so()
    {
        TestKeyboard kb = HoldingKeysAndModifiersInEveryState();

        kb.Engine.ReleaseAll();
        kb.Engine.RepeatTick();

        Assert.Equal(["KeyA", "KeyB", null], kb.RepeatChanges);
        Assert.Equal(10, kb.Sink.Events.Count);
    }

    [Fact]
    public void ReleaseAll_raises_StateChanged_once_after_the_key_events()
    {
        TestKeyboard kb = HoldingKeysAndModifiersInEveryState();
        int stateChanges = kb.StateChanges;

        kb.Engine.ReleaseAll();

        Assert.Equal(stateChanges + 1, kb.StateChanges);
        Assert.Equal(TestKeyboard.StateEntry, kb.Log[^1]);
    }

    [Fact]
    public void Fingers_lifted_after_ReleaseAll_are_ignored()
    {
        TestKeyboard kb = HoldingKeysAndModifiersInEveryState();
        kb.Engine.ReleaseAll();
        int logLength = kb.Log.Count;

        kb.Release(1);
        kb.Release(2);
        kb.Release(3);

        Assert.Equal(logLength, kb.Log.Count);
    }

    [Fact]
    public void After_ReleaseAll_a_modifier_tap_latches_from_scratch()
    {
        TestKeyboard kb = HoldingKeysAndModifiersInEveryState();
        kb.Engine.ReleaseAll();

        kb.Tap(ShiftLeft);

        Assert.Equal(ModifierState.Latched, kb.StateOf(ShiftLeft));
        Assert.Equal(Down(ShiftLeft), kb.Sink.Events[^1]);
    }

    [Fact]
    public void After_ReleaseAll_the_next_key_is_typed_without_the_modifiers_that_were_latched()
    {
        var kb = new TestKeyboard();
        kb.Tap(ShiftLeft);

        kb.Engine.ReleaseAll();
        kb.Tap(A);

        kb.ShouldHaveSent(Down(ShiftLeft), Up(ShiftLeft), Down(A), Up(A));
    }

    [Fact]
    public void ReleaseAll_with_nothing_held_sends_nothing()
    {
        var kb = new TestKeyboard();
        kb.Tap(A);

        kb.Engine.ReleaseAll();

        kb.ShouldHaveSent(Down(A), Up(A));
        Assert.Equal(["KeyA", null], kb.RepeatChanges);
    }

    [Fact]
    public void ReleaseAll_sends_one_up_for_a_key_under_two_fingers()
    {
        var kb = new TestKeyboard();
        kb.Press(1, A);
        kb.Press(2, A);

        kb.Engine.ReleaseAll();

        kb.ShouldHaveSent(Down(A), Up(A));
    }

    [Fact]
    public void ReleaseAll_does_not_release_a_modifier_that_its_third_tap_already_released()
    {
        var kb = new TestKeyboard();
        kb.Tap(ShiftLeft, ShiftLeft);
        kb.Press(1, ShiftLeft);

        kb.Engine.ReleaseAll();

        kb.ShouldHaveSent(Down(ShiftLeft), Up(ShiftLeft));
    }

    [Fact]
    public void ReleaseAll_releases_held_modifiers_without_sticky_modifiers()
    {
        var kb = new TestKeyboard(stickyModifiers: false);
        kb.Press(1, ControlLeft);
        kb.Press(2, C);

        kb.Engine.ReleaseAll();

        kb.ShouldHaveSent(Down(ControlLeft), Down(C), Up(C), Up(ControlLeft));
    }

    [Fact]
    public void ReleaseAll_releases_a_latched_Win_key()
    {
        var kb = new TestKeyboard();
        kb.Tap(MetaLeft);

        kb.Engine.ReleaseAll();

        kb.ShouldHaveSent(Down(MetaLeft), Up(MetaLeft));
        kb.ShouldHaveNothingDown();
    }
}
