using OnScreenKeyboard.Core.Input;

namespace OnScreenKeyboard.Core.Tests;

/// <summary><see cref="MousePresses"/>: the release of a mouse button goes the way of its press.</summary>
public class MousePressesTests
{
    private const bool Copy = true;
    private const bool Click = false;

    [Fact]
    public void A_finger_tap_is_ignored_from_press_to_release()
    {
        var presses = new MousePresses();
        Assert.True(presses.Press(Copy));
        Assert.True(presses.Release(Copy));
    }

    [Fact]
    public void A_mouse_click_counts_from_press_to_release()
    {
        var presses = new MousePresses();
        Assert.False(presses.Press(Click));
        Assert.False(presses.Release(Click));
    }

    [Fact]
    public void The_release_of_a_click_that_was_acted_on_is_never_ignored()
    {
        // A finger that reaches the keyboard as mouse input only presses a key; before it lifts, another finger
        // arrives as touch, and the release looks like that finger's copy. The key must still come up.
        var presses = new MousePresses();
        presses.Press(Click);
        Assert.False(presses.Release(Copy));

        // Only that one release: the next one stands by itself again.
        Assert.True(presses.Release(Copy));
    }

    [Fact]
    public void The_release_of_a_press_that_was_ignored_is_ignored_too()
    {
        // The finger rested for longer than a moment and WPF names no device for its lift.
        var presses = new MousePresses();
        presses.Press(Copy);
        Assert.True(presses.Release(Click));

        // Only that one release.
        Assert.False(presses.Release(Click));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_mouse_button_held_while_a_finger_taps(bool fingerLiftsFirst)
    {
        var presses = new MousePresses();
        presses.Press(Click);
        presses.Press(Copy);
        if (fingerLiftsFirst)
        {
            Assert.True(presses.Release(Copy));
            Assert.False(presses.Release(Click));
        }
        else
        {
            Assert.False(presses.Release(Click));
            Assert.True(presses.Release(Copy));
        }

        // Nothing is left open.
        Assert.True(presses.Release(Copy));
        Assert.False(presses.Release(Click));
    }

    [Fact]
    public void A_release_without_a_press_stands_by_itself()
    {
        // The button went down somewhere else.
        var presses = new MousePresses();
        Assert.False(presses.Release(Click));
        Assert.True(presses.Release(Copy));
    }

    [Fact]
    public void Taps_and_clicks_in_a_row_do_not_mix()
    {
        var presses = new MousePresses();
        for (int i = 0; i < 3; i++)
        {
            Assert.True(presses.Press(Copy));
            Assert.True(presses.Release(Copy));
            Assert.False(presses.Press(Click));
            Assert.False(presses.Release(Click));
        }
    }

    [Fact]
    public void A_tap_after_a_click_whose_release_went_elsewhere_is_still_ignored()
    {
        // The mouse button came up outside the keyboard: the click stays open, and must not turn the next tap
        // into a click.
        var presses = new MousePresses();
        presses.Press(Click);
        Assert.True(presses.Press(Copy));
        Assert.True(presses.Release(Copy));
    }
}
