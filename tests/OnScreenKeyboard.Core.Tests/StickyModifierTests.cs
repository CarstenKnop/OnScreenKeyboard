using OnScreenKeyboard.Core.Engine;
using OnScreenKeyboard.Core.Layout;
using static OnScreenKeyboard.Core.Tests.RecordingSink;
using static OnScreenKeyboard.Core.Tests.TestKeys;

namespace OnScreenKeyboard.Core.Tests;

/// <summary>Sticky modifiers: latch on a tap, lock on a second tap, chords while held, fast typing.</summary>
public class StickyModifierTests
{
    [Fact]
    public void A_modifier_is_held_while_a_finger_is_on_it()
    {
        var kb = new TestKeyboard();

        kb.Press(1, ShiftLeft);

        kb.ShouldHaveSent(Down(ShiftLeft));
        Assert.Equal(ModifierState.Held, kb.StateOf(ShiftLeft));
        Assert.True(kb.Engine.IsPressed(ShiftLeft));
        Assert.True(kb.Engine.IsModifierActive(ModifierKind.Shift));
    }

    [Fact]
    public void Tapping_a_modifier_alone_latches_it_down()
    {
        var kb = new TestKeyboard();

        kb.Tap(ShiftLeft);

        kb.ShouldHaveSent(Down(ShiftLeft));
        Assert.Equal(ModifierState.Latched, kb.StateOf(ShiftLeft));
        Assert.False(kb.Engine.IsPressed(ShiftLeft));
        Assert.True(kb.Engine.IsModifierActive(ModifierKind.Shift));
    }

    [Fact]
    public void A_latched_modifier_stays_down_for_the_next_key_and_goes_up_after_that_key()
    {
        var kb = new TestKeyboard();

        kb.Tap(ShiftLeft);
        kb.Press(1, A);
        Assert.Equal(ModifierState.Latched, kb.StateOf(ShiftLeft));
        kb.ShouldHaveSent(Down(ShiftLeft), Down(A));

        kb.Release(1);
        kb.ShouldHaveSent(Down(ShiftLeft), Down(A), Up(A), Up(ShiftLeft));
        Assert.Equal(ModifierState.Up, kb.StateOf(ShiftLeft));
        kb.ShouldHaveNothingDown();
    }

    [Fact]
    public void A_latched_modifier_is_used_by_one_key_only()
    {
        var kb = new TestKeyboard();

        kb.Tap(ShiftLeft, A, B);

        kb.ShouldHaveSent(Down(ShiftLeft), Down(A), Up(A), Up(ShiftLeft), Down(B), Up(B));
    }

    [Theory]
    [InlineData("ShiftLeft")]
    [InlineData("ShiftRight")]
    [InlineData("ControlLeft")]
    [InlineData("AltLeft")]
    [InlineData("AltRight")]
    public void Tapping_a_latched_modifier_again_locks_it(string id)
    {
        KeyDefinition modifier = ById(id);
        var kb = new TestKeyboard();

        kb.Tap(modifier, modifier);

        kb.ShouldHaveSent(Down(modifier));
        Assert.Equal(ModifierState.Locked, kb.StateOf(modifier));
    }

    [Fact]
    public void Latch_then_lock_then_release()
    {
        var kb = new TestKeyboard();

        kb.Tap(ShiftLeft);
        Assert.Equal(ModifierState.Latched, kb.StateOf(ShiftLeft));
        kb.Tap(ShiftLeft);
        Assert.Equal(ModifierState.Locked, kb.StateOf(ShiftLeft));

        kb.Tap(A, B);
        Assert.Equal(ModifierState.Locked, kb.StateOf(ShiftLeft));
        kb.ShouldHaveSent(Down(ShiftLeft), Down(A), Up(A), Down(B), Up(B));

        // The third tap lets go as soon as the finger lands.
        kb.Press(1, ShiftLeft);
        kb.ShouldHaveSent(Down(ShiftLeft), Down(A), Up(A), Down(B), Up(B), Up(ShiftLeft));
        Assert.Equal(ModifierState.Up, kb.StateOf(ShiftLeft));

        kb.Release(1);
        kb.ShouldHaveSent(Down(ShiftLeft), Down(A), Up(A), Down(B), Up(B), Up(ShiftLeft));
        Assert.Equal(ModifierState.Up, kb.StateOf(ShiftLeft));
        kb.ShouldHaveNothingDown();
    }

    [Fact]
    public void After_a_lock_was_released_the_next_tap_latches_again()
    {
        var kb = new TestKeyboard();

        kb.Tap(ShiftLeft, ShiftLeft, ShiftLeft, ShiftLeft);

        kb.ShouldHaveSent(Down(ShiftLeft), Up(ShiftLeft), Down(ShiftLeft));
        Assert.Equal(ModifierState.Latched, kb.StateOf(ShiftLeft));
    }

    [Theory]
    [InlineData("MetaLeft")]
    [InlineData("MetaRight")]
    public void A_Win_key_does_not_lock_the_second_tap_releases_it(string id)
    {
        KeyDefinition win = ById(id);
        var kb = new TestKeyboard();

        kb.Tap(win);
        Assert.Equal(ModifierState.Latched, kb.StateOf(win));

        kb.Tap(win);
        kb.ShouldHaveSent(Down(win), Up(win));
        Assert.Equal(ModifierState.Up, kb.StateOf(win));

        kb.Tap(win);
        kb.ShouldHaveSent(Down(win), Up(win), Down(win));
        Assert.Equal(ModifierState.Latched, kb.StateOf(win));
    }

    [Fact]
    public void A_latched_Win_key_applies_to_the_next_key()
    {
        var kb = new TestKeyboard();

        kb.Tap(MetaLeft, D);

        kb.ShouldHaveSent(Down(MetaLeft), Down(D), Up(D), Up(MetaLeft));
        Assert.Equal(ModifierState.Up, kb.StateOf(MetaLeft));
    }

    [Fact]
    public void A_Win_key_held_while_another_key_is_pressed_is_a_chord()
    {
        var kb = new TestKeyboard();

        kb.Press(1, MetaLeft);
        kb.Tap(D);
        kb.Release(1);

        kb.ShouldHaveSent(Down(MetaLeft), Down(D), Up(D), Up(MetaLeft));
        Assert.Equal(ModifierState.Up, kb.StateOf(MetaLeft));
    }

    [Fact]
    public void A_modifier_held_while_another_key_is_pressed_is_a_chord_and_goes_up_when_lifted()
    {
        var kb = new TestKeyboard();

        kb.Press(1, ControlLeft);
        kb.Tap(C);
        Assert.Equal(ModifierState.Held, kb.StateOf(ControlLeft));
        kb.Release(1);

        kb.ShouldHaveSent(Down(ControlLeft), Down(C), Up(C), Up(ControlLeft));
        Assert.Equal(ModifierState.Up, kb.StateOf(ControlLeft));
        kb.ShouldHaveNothingDown();
    }

    [Fact]
    public void A_chord_modifier_lifted_before_its_key_goes_up_at_once()
    {
        var kb = new TestKeyboard();

        kb.Press(1, ControlLeft);
        kb.Press(2, C);
        kb.Release(1);
        kb.ShouldHaveSent(Down(ControlLeft), Down(C), Up(ControlLeft));
        Assert.Equal(ModifierState.Up, kb.StateOf(ControlLeft));

        kb.Release(2);
        kb.ShouldHaveSent(Down(ControlLeft), Down(C), Up(ControlLeft), Up(C));
    }

    [Fact]
    public void A_held_modifier_stays_down_for_every_key_pressed_meanwhile()
    {
        var kb = new TestKeyboard();

        kb.Press(1, ControlLeft);
        kb.Tap(C, V);
        kb.ShouldHaveSent(Down(ControlLeft), Down(C), Up(C), Down(V), Up(V));
        Assert.Equal(ModifierState.Held, kb.StateOf(ControlLeft));

        kb.Release(1);
        kb.ShouldHaveSent(Down(ControlLeft), Down(C), Up(C), Down(V), Up(V), Up(ControlLeft));
    }

    [Fact]
    public void After_a_chord_the_same_modifier_tapped_alone_latches()
    {
        var kb = new TestKeyboard();

        kb.Press(1, ControlLeft);
        kb.Tap(C);
        kb.Release(1);
        kb.Tap(ControlLeft);
        Assert.Equal(ModifierState.Latched, kb.StateOf(ControlLeft));
        kb.Tap(V);

        kb.ShouldHaveSent(
            Down(ControlLeft), Down(C), Up(C), Up(ControlLeft),
            Down(ControlLeft), Down(V), Up(V), Up(ControlLeft));
    }

    [Fact]
    public void A_key_held_since_before_the_modifier_does_not_make_it_a_chord()
    {
        var kb = new TestKeyboard();

        kb.Press(1, A);
        kb.Press(2, ShiftLeft);
        kb.Release(2);
        Assert.Equal(ModifierState.Latched, kb.StateOf(ShiftLeft));

        // A went down before the Shift, so it did not use it: the Shift waits for the next key.
        kb.Release(1);
        Assert.Equal(ModifierState.Latched, kb.StateOf(ShiftLeft));

        kb.Tap(B);
        kb.ShouldHaveSent(Down(A), Down(ShiftLeft), Up(A), Down(B), Up(B), Up(ShiftLeft));
    }

    [Fact]
    public void Fast_typing_releases_a_latched_modifier_as_soon_as_a_second_key_goes_down()
    {
        var kb = new TestKeyboard();

        kb.Tap(ShiftLeft);
        kb.Press(1, H);
        kb.Press(2, E);
        kb.ShouldHaveSent(Down(ShiftLeft), Down(H), Up(ShiftLeft), Down(E));
        Assert.Equal(ModifierState.Up, kb.StateOf(ShiftLeft));

        kb.Release(1);
        kb.Release(2);
        kb.ShouldHaveSent(Down(ShiftLeft), Down(H), Up(ShiftLeft), Down(E), Up(H), Up(E));
        kb.ShouldHaveNothingDown();
    }

    [Fact]
    public void Fast_typing_with_the_second_key_lifted_first_releases_the_modifier_only_once()
    {
        var kb = new TestKeyboard();

        kb.Tap(ShiftLeft);
        kb.Press(1, H);
        kb.Press(2, E);
        kb.Release(2);
        kb.Release(1);

        kb.ShouldHaveSent(Down(ShiftLeft), Down(H), Up(ShiftLeft), Down(E), Up(E), Up(H));
    }

    [Fact]
    public void Rolling_Shift_h_e_l_l_o_types_Hello()
    {
        var kb = new TestKeyboard();
        var shifted = new List<bool>();
        kb.Engine.KeyTyped += _ => shifted.Add(kb.Engine.IsModifierActive(ModifierKind.Shift));

        kb.Tap(ShiftLeft);
        kb.Press(1, H);
        kb.Press(2, E);
        kb.Release(1);
        kb.Press(1, L);
        kb.Release(2);
        kb.Release(1);
        kb.Press(2, L);
        kb.Press(1, O);
        kb.Release(2);
        kb.Release(1);

        Assert.Equal(["KeyH", "KeyE", "KeyL", "KeyL", "KeyO"], kb.Typed);
        Assert.Equal([true, false, false, false, false], shifted);
        kb.ShouldHaveSent(
            Down(ShiftLeft), Down(H), Up(ShiftLeft), Down(E), Up(H), Down(L), Up(E), Up(L),
            Down(L), Down(O), Up(L), Up(O));
    }

    [Fact]
    public void Several_latched_modifiers_all_apply_to_the_next_key()
    {
        var kb = new TestKeyboard();

        kb.Tap(ControlLeft, ShiftLeft, T);

        Assert.Equal([Down(ControlLeft), Down(ShiftLeft), Down(T), Up(T)], kb.Sink.Events.Take(4));
        Assert.Equal(
            new[] { Up(ControlLeft), Up(ShiftLeft) }.Order(),
            kb.Sink.Events.Skip(4).Order());
        Assert.Empty(kb.Engine.ActiveModifiers);
    }

    [Fact]
    public void A_locked_modifier_is_not_released_together_with_a_latched_one()
    {
        var kb = new TestKeyboard();

        kb.Tap(ShiftLeft, ShiftLeft, ControlLeft, A);
        kb.ShouldHaveSent(Down(ShiftLeft), Down(ControlLeft), Down(A), Up(A), Up(ControlLeft));
        Assert.Equal(ModifierState.Locked, kb.StateOf(ShiftLeft));

        kb.Tap(B);
        kb.ShouldHaveSent(Down(ShiftLeft), Down(ControlLeft), Down(A), Up(A), Up(ControlLeft), Down(B), Up(B));
        Assert.Equal(ModifierState.Locked, kb.StateOf(ShiftLeft));
    }

    [Fact]
    public void Tapping_a_latched_modifier_while_its_key_is_held_locks_it()
    {
        var kb = new TestKeyboard();

        kb.Tap(ShiftLeft);
        kb.Press(1, H);
        kb.Tap(ShiftLeft);
        Assert.Equal(ModifierState.Locked, kb.StateOf(ShiftLeft));

        kb.Release(1);
        kb.ShouldHaveSent(Down(ShiftLeft), Down(H), Up(H));
        Assert.Equal(ModifierState.Locked, kb.StateOf(ShiftLeft));
    }

    [Fact]
    public void A_modifier_latched_while_a_key_is_held_waits_for_the_next_key()
    {
        var kb = new TestKeyboard();

        kb.Press(1, H);
        kb.Tap(ControlLeft);
        kb.Release(1);
        Assert.Equal(ModifierState.Latched, kb.StateOf(ControlLeft));

        kb.Tap(C);
        kb.ShouldHaveSent(Down(H), Down(ControlLeft), Up(H), Down(C), Up(C), Up(ControlLeft));
    }

    [Fact]
    public void A_modifier_latched_while_the_key_using_another_latch_is_held_waits_for_the_next_key()
    {
        var kb = new TestKeyboard();

        kb.Tap(ShiftLeft);
        kb.Press(1, H);
        kb.Tap(ControlLeft);

        // H used the Shift; the Ctrl was tapped after H went down, so it belongs to the next key.
        kb.Release(1);
        kb.ShouldHaveSent(Down(ShiftLeft), Down(H), Down(ControlLeft), Up(H), Up(ShiftLeft));
        Assert.Equal(ModifierState.Up, kb.StateOf(ShiftLeft));
        Assert.Equal(ModifierState.Latched, kb.StateOf(ControlLeft));

        kb.Tap(C);
        kb.ShouldHaveSent(
            Down(ShiftLeft), Down(H), Down(ControlLeft), Up(H), Up(ShiftLeft),
            Down(C), Up(C), Up(ControlLeft));
    }

    [Fact]
    public void A_modifier_latched_while_the_key_using_another_latch_is_held_applies_to_an_overlapping_next_key()
    {
        var kb = new TestKeyboard();

        kb.Tap(ShiftLeft);
        kb.Press(1, H);
        kb.Tap(ControlLeft);
        kb.Press(2, C);

        // C is the second key while H is held: the Shift H used goes up first, the Ctrl stays for C.
        kb.ShouldHaveSent(Down(ShiftLeft), Down(H), Down(ControlLeft), Up(ShiftLeft), Down(C));
        Assert.Equal(ModifierState.Latched, kb.StateOf(ControlLeft));

        kb.Release(1);
        Assert.Equal(ModifierState.Latched, kb.StateOf(ControlLeft));
        kb.Release(2);
        kb.ShouldHaveSent(
            Down(ShiftLeft), Down(H), Down(ControlLeft), Up(ShiftLeft), Down(C),
            Up(H), Up(C), Up(ControlLeft));
        kb.ShouldHaveNothingDown();
    }

    [Fact]
    public void Two_fingers_on_a_modifier_count_as_one_tap()
    {
        var kb = new TestKeyboard();

        kb.TwoFingerTap(ShiftLeft);
        kb.ShouldHaveSent(Down(ShiftLeft));
        Assert.Equal(ModifierState.Latched, kb.StateOf(ShiftLeft));

        kb.TwoFingerTap(ShiftLeft);
        kb.ShouldHaveSent(Down(ShiftLeft));
        Assert.Equal(ModifierState.Locked, kb.StateOf(ShiftLeft));

        kb.TwoFingerTap(ShiftLeft);
        kb.ShouldHaveSent(Down(ShiftLeft), Up(ShiftLeft));
        Assert.Equal(ModifierState.Up, kb.StateOf(ShiftLeft));
    }

    [Fact]
    public void A_held_modifier_under_two_fingers_goes_up_with_the_last_finger_after_a_chord()
    {
        var kb = new TestKeyboard();

        kb.Press(1, ShiftLeft);
        kb.Press(2, ShiftLeft);
        kb.Tap(A);
        kb.Release(1);
        kb.ShouldHaveSent(Down(ShiftLeft), Down(A), Up(A));
        Assert.Equal(ModifierState.Held, kb.StateOf(ShiftLeft));

        kb.Release(2);
        kb.ShouldHaveSent(Down(ShiftLeft), Down(A), Up(A), Up(ShiftLeft));
        Assert.Equal(ModifierState.Up, kb.StateOf(ShiftLeft));
    }

    [Fact]
    public void Left_and_right_modifiers_of_one_kind_are_separate_keys()
    {
        var kb = new TestKeyboard();

        kb.Tap(ShiftLeft);
        kb.Tap(ShiftRight);

        kb.ShouldHaveSent(Down(ShiftLeft), Down(ShiftRight));
        Assert.Equal(ModifierState.Latched, kb.StateOf(ShiftLeft));
        Assert.Equal(ModifierState.Latched, kb.StateOf(ShiftRight));

        kb.Tap(A);
        Assert.Equal([Down(ShiftLeft), Down(ShiftRight), Down(A), Up(A)], kb.Sink.Events.Take(4));
        Assert.Equal(new[] { Up(ShiftLeft), Up(ShiftRight) }.Order(), kb.Sink.Events.Skip(4).Order());
    }

    [Fact]
    public void Modifiers_never_type_and_never_become_the_repeat_key()
    {
        var kb = new TestKeyboard();

        kb.Press(1, A);
        kb.Press(2, ShiftLeft);
        kb.Release(2);
        kb.Tap(ControlLeft, ControlLeft, MetaLeft);

        // The first modifier ends A's repeat (like hardware); none of them repeats or types.
        Assert.Equal(["KeyA"], kb.Typed);
        Assert.Null(kb.Engine.RepeatKey);
        Assert.Equal(["KeyA", null], kb.RepeatChanges);
    }

    [Fact]
    public void ActiveModifiers_and_IsModifierActive_report_held_latched_and_locked_modifiers()
    {
        var kb = new TestKeyboard();

        kb.Press(1, AltLeft);
        kb.Tap(ShiftLeft);
        kb.Tap(ControlLeft, ControlLeft);

        Assert.Equal(
            new[] { ("AltLeft", ModifierState.Held), ("ControlLeft", ModifierState.Locked), ("ShiftLeft", ModifierState.Latched) },
            kb.Engine.ActiveModifiers.Select(m => (m.Key.Id, m.State)).OrderBy(m => m.Id, StringComparer.Ordinal));
        Assert.True(kb.Engine.IsModifierActive(ModifierKind.Alt));
        Assert.True(kb.Engine.IsModifierActive(ModifierKind.Shift));
        Assert.True(kb.Engine.IsModifierActive(ModifierKind.Ctrl));
        Assert.False(kb.Engine.IsModifierActive(ModifierKind.AltGr));
        Assert.False(kb.Engine.IsModifierActive(ModifierKind.Win));
    }

    [Fact]
    public void AltGr_and_Alt_are_different_kinds()
    {
        var kb = new TestKeyboard();

        kb.Tap(AltGr);

        Assert.True(kb.Engine.IsModifierActive(ModifierKind.AltGr));
        Assert.False(kb.Engine.IsModifierActive(ModifierKind.Alt));
    }

    [Fact]
    public void A_key_that_was_never_touched_is_up()
    {
        var kb = new TestKeyboard();

        Assert.Equal(ModifierState.Up, kb.StateOf(ShiftLeft));
        Assert.Equal(ModifierState.Up, kb.StateOf(A));
        Assert.False(kb.Engine.IsPressed(A));
        Assert.Empty(kb.Engine.ActiveModifiers);
        Assert.Null(kb.Engine.RepeatKey);
    }

    [Fact]
    public void ReleaseLatchedModifiers_releases_latched_modifiers_but_not_locked_or_held_ones()
    {
        var kb = new TestKeyboard();

        kb.Press(1, AltLeft);
        kb.Tap(ShiftLeft, ShiftLeft, ControlLeft);
        int stateChanges = kb.StateChanges;

        kb.Engine.ReleaseLatchedModifiers();

        kb.ShouldHaveSent(Down(AltLeft), Down(ShiftLeft), Down(ControlLeft), Up(ControlLeft));
        Assert.Equal(ModifierState.Held, kb.StateOf(AltLeft));
        Assert.Equal(ModifierState.Locked, kb.StateOf(ShiftLeft));
        Assert.Equal(ModifierState.Up, kb.StateOf(ControlLeft));
        Assert.Equal(stateChanges + 1, kb.StateChanges);
    }

    [Fact]
    public void ReleaseLatchedModifiers_with_nothing_latched_does_nothing()
    {
        var kb = new TestKeyboard();

        kb.Tap(ShiftLeft, ShiftLeft);
        kb.Press(1, A);
        int logLength = kb.Log.Count;

        kb.Engine.ReleaseLatchedModifiers();

        Assert.Equal(logLength, kb.Log.Count);
    }

    [Fact]
    public void After_ReleaseLatchedModifiers_the_key_that_used_the_latch_goes_up_alone()
    {
        var kb = new TestKeyboard();

        kb.Tap(ShiftLeft);
        kb.Press(1, A);
        kb.Engine.ReleaseLatchedModifiers();
        kb.Release(1);
        kb.Tap(B);

        kb.ShouldHaveSent(Down(ShiftLeft), Down(A), Up(ShiftLeft), Up(A), Down(B), Up(B));
    }

    [Fact]
    public void Without_sticky_modifiers_a_tapped_modifier_goes_down_and_up()
    {
        var kb = new TestKeyboard(stickyModifiers: false);

        kb.Tap(ShiftLeft, A);

        kb.ShouldHaveSent(Down(ShiftLeft), Up(ShiftLeft), Down(A), Up(A));
        Assert.Equal(ModifierState.Up, kb.StateOf(ShiftLeft));
    }

    [Fact]
    public void Without_sticky_modifiers_a_held_modifier_works_as_a_chord()
    {
        var kb = new TestKeyboard(stickyModifiers: false);

        kb.Press(1, ControlLeft);
        Assert.Equal(ModifierState.Held, kb.StateOf(ControlLeft));
        kb.Tap(C);
        kb.Release(1);

        kb.ShouldHaveSent(Down(ControlLeft), Down(C), Up(C), Up(ControlLeft));
        Assert.Equal(ModifierState.Up, kb.StateOf(ControlLeft));
    }

    [Fact]
    public void Without_sticky_modifiers_repeated_taps_never_latch_or_lock()
    {
        var kb = new TestKeyboard(stickyModifiers: false);

        kb.Tap(ShiftLeft, ShiftLeft, MetaLeft, MetaLeft);

        kb.ShouldHaveSent(
            Down(ShiftLeft), Up(ShiftLeft), Down(ShiftLeft), Up(ShiftLeft),
            Down(MetaLeft), Up(MetaLeft), Down(MetaLeft), Up(MetaLeft));
        Assert.Empty(kb.Engine.ActiveModifiers);
    }

    [Fact]
    public void Without_sticky_modifiers_two_fingers_on_a_modifier_send_one_down_and_one_up()
    {
        var kb = new TestKeyboard(stickyModifiers: false);

        kb.Press(1, ShiftLeft);
        kb.Press(2, ShiftLeft);
        kb.Release(1);
        kb.ShouldHaveSent(Down(ShiftLeft));

        kb.Release(2);
        kb.ShouldHaveSent(Down(ShiftLeft), Up(ShiftLeft));
    }
}
