using OnScreenKeyboard.Core.Engine;
using static OnScreenKeyboard.Core.Tests.RecordingSink;
using static OnScreenKeyboard.Core.Tests.TestKeys;

namespace OnScreenKeyboard.Core.Tests;

/// <summary>Keys go down when a pointer lands and up when the last pointer leaves.</summary>
public class EnginePointerTests
{
    [Fact]
    public void A_key_goes_down_when_a_finger_lands_and_up_when_it_lifts()
    {
        var kb = new TestKeyboard();

        kb.Press(1, A);
        kb.ShouldHaveSent(Down(A));
        Assert.True(kb.Engine.IsPressed(A));

        kb.Release(1);
        kb.ShouldHaveSent(Down(A), Up(A));
        Assert.False(kb.Engine.IsPressed(A));
        kb.ShouldHaveNothingDown();
    }

    [Fact]
    public void Several_keys_can_be_held_at_once_by_different_fingers()
    {
        var kb = new TestKeyboard();

        kb.Press(1, A);
        kb.Press(2, B);
        kb.Press(3, C);
        Assert.True(kb.Engine.IsPressed(A));
        Assert.True(kb.Engine.IsPressed(B));
        Assert.True(kb.Engine.IsPressed(C));

        kb.Release(2);
        Assert.True(kb.Engine.IsPressed(A));
        Assert.False(kb.Engine.IsPressed(B));
        Assert.True(kb.Engine.IsPressed(C));

        kb.Release(1);
        kb.Release(3);
        kb.ShouldHaveSent(Down(A), Down(B), Down(C), Up(B), Up(A), Up(C));
        kb.ShouldHaveNothingDown();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Two_fingers_on_one_key_send_one_down_and_the_up_comes_with_the_last_finger(bool firstFingerLiftsFirst)
    {
        var kb = new TestKeyboard();

        kb.Press(1, A);
        kb.Press(2, A);
        kb.ShouldHaveSent(Down(A));

        kb.Release(firstFingerLiftsFirst ? 1 : 2);
        kb.ShouldHaveSent(Down(A));
        Assert.True(kb.Engine.IsPressed(A));

        kb.Release(firstFingerLiftsFirst ? 2 : 1);
        kb.ShouldHaveSent(Down(A), Up(A));
        Assert.False(kb.Engine.IsPressed(A));
    }

    [Fact]
    public void A_second_finger_on_a_key_that_is_already_down_types_nothing()
    {
        var kb = new TestKeyboard();

        kb.Press(1, A);
        kb.Press(2, A);
        kb.Release(1);
        kb.Release(2);

        Assert.Equal(["KeyA"], kb.Typed);
    }

    [Fact]
    public void A_finger_that_slides_off_releases_the_key_and_its_later_lift_changes_nothing()
    {
        var kb = new TestKeyboard();

        kb.Press(1, A);
        kb.Release(1); // The finger slid off the key.
        int stateChanges = kb.StateChanges;
        kb.Release(1); // The same finger lifts somewhere else.

        kb.ShouldHaveSent(Down(A), Up(A));
        Assert.Equal(stateChanges, kb.StateChanges);
    }

    [Fact]
    public void One_of_two_fingers_sliding_off_leaves_the_key_down_for_the_other()
    {
        var kb = new TestKeyboard();

        kb.Press(1, A);
        kb.Press(2, A);
        kb.Release(2); // Slid off.

        kb.ShouldHaveSent(Down(A));
        Assert.True(kb.Engine.IsPressed(A));

        kb.Release(1);
        kb.ShouldHaveSent(Down(A), Up(A));
    }

    [Fact]
    public void Releasing_a_pointer_that_is_not_down_does_nothing()
    {
        var kb = new TestKeyboard();

        kb.Release(7);

        Assert.Empty(kb.Log);
    }

    [Fact]
    public void Press_with_a_pointer_that_is_already_down_first_releases_its_previous_key()
    {
        var kb = new TestKeyboard();

        kb.Press(1, A);
        kb.Press(1, B);

        kb.ShouldHaveSent(Down(A), Up(A), Down(B));
        Assert.False(kb.Engine.IsPressed(A));
        Assert.True(kb.Engine.IsPressed(B));

        kb.Release(1);
        kb.ShouldHaveSent(Down(A), Up(A), Down(B), Up(B));
        kb.ShouldHaveNothingDown();
    }

    [Fact]
    public void Press_again_with_the_same_pointer_on_the_same_key_presses_it_again()
    {
        var kb = new TestKeyboard();

        kb.Press(1, A);
        kb.Press(1, A);
        kb.Release(1);

        kb.ShouldHaveSent(Down(A), Up(A), Down(A), Up(A));
        Assert.Equal(["KeyA", "KeyA"], kb.Typed);
    }

    [Fact]
    public void Press_with_a_reused_pointer_onto_a_key_another_finger_holds_only_releases_the_old_key()
    {
        var kb = new TestKeyboard();

        kb.Press(1, A);
        kb.Press(2, B);
        kb.Press(2, A);
        kb.ShouldHaveSent(Down(A), Down(B), Up(B));

        kb.Release(1);
        Assert.True(kb.Engine.IsPressed(A));
        kb.ShouldHaveSent(Down(A), Down(B), Up(B));

        kb.Release(2);
        kb.ShouldHaveSent(Down(A), Down(B), Up(B), Up(A));
    }

    [Fact]
    public void Press_with_a_reused_pointer_that_was_on_a_modifier_counts_as_a_tap_of_that_modifier()
    {
        var kb = new TestKeyboard();

        kb.Press(1, ShiftLeft);
        kb.Press(1, A);
        Assert.Equal(ModifierState.Latched, kb.StateOf(ShiftLeft));

        kb.Release(1);
        kb.ShouldHaveSent(Down(ShiftLeft), Down(A), Up(A), Up(ShiftLeft));
        Assert.Equal(ModifierState.Up, kb.StateOf(ShiftLeft));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Two_definitions_of_one_key_with_the_same_id_are_one_key(bool compactFingerLiftsFirst)
    {
        // CompactArrows lists ArrowUp twice: in the navigation block and inside the main block.
        var kb = new TestKeyboard();

        kb.Press(1, ArrowUp);
        kb.Press(2, ArrowUpCompact);
        Assert.True(kb.Engine.IsPressed(ArrowUp));
        Assert.True(kb.Engine.IsPressed(ArrowUpCompact));

        kb.Release(compactFingerLiftsFirst ? 2 : 1);
        Assert.True(kb.Engine.IsPressed(ArrowUp));
        kb.Release(compactFingerLiftsFirst ? 1 : 2);

        kb.ShouldHaveSent(Down(ArrowUp), Up(ArrowUp));
        Assert.False(kb.Engine.IsPressed(ArrowUp));
        Assert.Null(kb.Engine.RepeatKey);
        Assert.Null(kb.RepeatChanges[^1]);
    }

    [Fact]
    public void The_engine_needs_a_sink()
    {
        Assert.Throws<ArgumentNullException>(() => new KeyboardEngine(null!));
    }

    [Fact]
    public void Press_needs_a_key()
    {
        var kb = new TestKeyboard();

        Assert.Throws<ArgumentNullException>(() => kb.Engine.Press(1, null!));
        Assert.Empty(kb.Log);
    }
}
