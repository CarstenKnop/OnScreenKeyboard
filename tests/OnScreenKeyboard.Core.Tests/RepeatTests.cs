using OnScreenKeyboard.Core.Engine;
using OnScreenKeyboard.Core.Layout;
using static OnScreenKeyboard.Core.Tests.RecordingSink;
using static OnScreenKeyboard.Core.Tests.TestKeys;

namespace OnScreenKeyboard.Core.Tests;

/// <summary>Auto-repeat: only the most recently pressed key repeats, and only while it is held.</summary>
public class RepeatTests
{
    [Fact]
    public void Pressing_a_repeating_key_makes_it_the_repeat_key()
    {
        var kb = new TestKeyboard();

        kb.Press(1, A);

        Assert.Same(A, kb.Engine.RepeatKey);
        Assert.Equal(["KeyA"], kb.RepeatChanges);
    }

    [Fact]
    public void RepeatTick_sends_another_key_down_while_the_key_is_held()
    {
        var kb = new TestKeyboard();

        kb.Press(1, A);
        kb.Engine.RepeatTick();
        kb.Engine.RepeatTick();
        kb.Engine.RepeatTick();

        kb.ShouldHaveSent(Down(A), Down(A), Down(A), Down(A));
        Assert.Equal(["KeyA", "KeyA", "KeyA", "KeyA"], kb.Typed);

        kb.Release(1);
        kb.ShouldHaveSent(Down(A), Down(A), Down(A), Down(A), Up(A));
    }

    [Fact]
    public void Releasing_the_repeating_key_stops_the_repeat()
    {
        var kb = new TestKeyboard();

        kb.Press(1, Backspace);
        kb.Release(1);
        kb.Engine.RepeatTick();

        Assert.Null(kb.Engine.RepeatKey);
        Assert.Equal(["Backspace", null], kb.RepeatChanges);
        kb.ShouldHaveSent(Down(Backspace), Up(Backspace));
    }

    [Theory]
    [InlineData("Escape")]
    [InlineData("CapsLock")]
    public void Keys_with_Repeat_false_never_repeat(string id)
    {
        KeyDefinition key = ById(id);
        var kb = new TestKeyboard();

        kb.Press(1, key);
        kb.Engine.RepeatTick();
        kb.Engine.RepeatTick();

        Assert.Null(kb.Engine.RepeatKey);
        Assert.Empty(kb.RepeatChanges);
        kb.ShouldHaveSent(Down(key));
        Assert.Equal([id], kb.Typed);
    }

    [Fact]
    public void Only_the_most_recently_pressed_key_repeats()
    {
        var kb = new TestKeyboard();

        kb.Press(1, A);
        kb.Press(2, B);
        Assert.Same(B, kb.Engine.RepeatKey);
        Assert.Equal(["KeyA", "KeyB"], kb.RepeatChanges);

        kb.Engine.RepeatTick();
        kb.ShouldHaveSent(Down(A), Down(B), Down(B));

        // Releasing the repeating key stops the repeat: A does not take over again.
        kb.Release(2);
        Assert.Null(kb.Engine.RepeatKey);
        kb.Engine.RepeatTick();
        kb.ShouldHaveSent(Down(A), Down(B), Down(B), Up(B));

        kb.Release(1);
        Assert.Equal(["KeyA", "KeyB", null], kb.RepeatChanges);
        kb.ShouldHaveSent(Down(A), Down(B), Down(B), Up(B), Up(A));
    }

    [Fact]
    public void Releasing_an_earlier_key_does_not_stop_the_latest_key_from_repeating()
    {
        var kb = new TestKeyboard();

        kb.Press(1, A);
        kb.Press(2, B);
        kb.Release(1);
        kb.Engine.RepeatTick();

        Assert.Same(B, kb.Engine.RepeatKey);
        Assert.Equal(["KeyA", "KeyB"], kb.RepeatChanges);
        kb.ShouldHaveSent(Down(A), Down(B), Up(A), Down(B));
    }

    [Fact]
    public void A_key_that_does_not_repeat_ends_the_repeat_of_the_key_held_before_it()
    {
        var kb = new TestKeyboard();

        kb.Press(1, A);
        kb.Press(2, Escape);
        kb.Engine.RepeatTick();

        Assert.Null(kb.Engine.RepeatKey);
        Assert.Equal(["KeyA", null], kb.RepeatChanges);
        kb.ShouldHaveSent(Down(A), Down(Escape));
    }

    [Fact]
    public void A_modifier_pressed_while_a_key_repeats_stops_the_repeat()
    {
        var kb = new TestKeyboard();

        kb.Press(1, A);
        kb.Press(2, ShiftLeft);
        kb.Engine.RepeatTick();

        // Like hardware: the key that went down last ends the repeat, so no repeat picks up Shift.
        Assert.Null(kb.Engine.RepeatKey);
        Assert.Equal(["KeyA", null], kb.RepeatChanges);
        kb.ShouldHaveSent(Down(A), Down(ShiftLeft));

        // No key used Shift, so lifting it latches it for the next key.
        kb.Release(2);
        Assert.Equal(ModifierState.Latched, kb.StateOf(ShiftLeft));
    }

    [Fact]
    public void Without_sticky_modifiers_a_modifier_pressed_while_a_key_repeats_also_stops_the_repeat()
    {
        var kb = new TestKeyboard(stickyModifiers: false);

        kb.Press(1, Backspace);
        kb.Press(2, ControlLeft);
        kb.Engine.RepeatTick();

        Assert.Null(kb.Engine.RepeatKey);
        Assert.Equal(["Backspace", null], kb.RepeatChanges);
        kb.ShouldHaveSent(Down(Backspace), Down(ControlLeft));
    }

    [Fact]
    public void A_second_finger_on_a_modifier_that_is_already_down_does_not_stop_the_repeat()
    {
        var kb = new TestKeyboard();

        kb.Press(1, ShiftLeft);
        kb.Press(2, A);
        kb.Press(3, ShiftLeft);
        kb.Engine.RepeatTick();

        Assert.Same(A, kb.Engine.RepeatKey);
        kb.ShouldHaveSent(Down(ShiftLeft), Down(A), Down(A));
    }

    [Fact]
    public void Pressing_the_same_key_with_a_second_finger_restarts_the_delay()
    {
        var kb = new TestKeyboard();

        kb.Press(1, A);
        kb.Press(2, A);
        Assert.Equal(["KeyA", "KeyA"], kb.RepeatChanges);
        Assert.Same(A, kb.Engine.RepeatKey);

        kb.Release(1);
        Assert.Equal(["KeyA", "KeyA"], kb.RepeatChanges);
        kb.Engine.RepeatTick();
        kb.ShouldHaveSent(Down(A), Down(A));

        kb.Release(2);
        Assert.Equal(["KeyA", "KeyA", null], kb.RepeatChanges);
        kb.ShouldHaveSent(Down(A), Down(A), Up(A));
    }

    [Fact]
    public void A_pointer_moved_to_another_key_hands_the_repeat_over()
    {
        var kb = new TestKeyboard();

        kb.Press(1, A);
        kb.Press(1, B);
        kb.Engine.RepeatTick();

        Assert.Same(B, kb.Engine.RepeatKey);
        Assert.Equal(["KeyA", null, "KeyB"], kb.RepeatChanges);
        kb.ShouldHaveSent(Down(A), Up(A), Down(B), Down(B));
    }

    [Fact]
    public void RepeatTick_with_nothing_held_does_nothing()
    {
        var kb = new TestKeyboard();

        kb.Engine.RepeatTick();
        kb.Tap(A);
        kb.Engine.RepeatTick();

        kb.ShouldHaveSent(Down(A), Up(A));
        Assert.Equal(["KeyA"], kb.Typed);
    }

    [Fact]
    public void Repeats_raise_KeyTyped_but_not_StateChanged()
    {
        var kb = new TestKeyboard();

        kb.Press(1, A);
        int stateChanges = kb.StateChanges;
        kb.Engine.RepeatTick();
        kb.Engine.RepeatTick();

        Assert.Equal(stateChanges, kb.StateChanges);
        Assert.Equal(["KeyA", "KeyA", "KeyA"], kb.Typed);
    }

    [Fact]
    public void A_repeating_key_keeps_the_latched_modifier_it_uses_until_it_is_released()
    {
        var kb = new TestKeyboard();

        kb.Tap(ShiftLeft);
        kb.Press(1, A);
        kb.Engine.RepeatTick();
        kb.Engine.RepeatTick();
        kb.Release(1);

        kb.ShouldHaveSent(Down(ShiftLeft), Down(A), Down(A), Down(A), Up(A), Up(ShiftLeft));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_key_listed_twice_stops_repeating_when_its_last_finger_lifts(bool compactFingerLiftsFirst)
    {
        var kb = new TestKeyboard();

        kb.Press(1, ArrowUp);
        kb.Press(2, ArrowUpCompact);
        kb.Release(compactFingerLiftsFirst ? 2 : 1);
        kb.Engine.RepeatTick();
        kb.Release(compactFingerLiftsFirst ? 1 : 2);
        kb.Engine.RepeatTick();

        Assert.Null(kb.Engine.RepeatKey);
        Assert.Equal(["ArrowUp", "ArrowUp", null], kb.RepeatChanges);
        kb.ShouldHaveSent(Down(ArrowUp), Down(ArrowUp), Up(ArrowUp));
    }
}
