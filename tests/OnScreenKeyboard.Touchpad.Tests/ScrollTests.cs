using static OnScreenKeyboard.Touchpad.Tests.RecordingSink;

namespace OnScreenKeyboard.Touchpad.Tests;

/// <summary>
/// Two-finger scrolling. At the default scroll speed one unit of averaged finger travel is 3 wheel
/// units, and every contact event carries half of one finger's movement.
/// </summary>
public class ScrollTests
{
    [Fact]
    public void Natural_scrolling_turns_fingers_moving_down_into_a_positive_vertical_delta()
    {
        var pad = new Pad();
        long time = pad.ScrollingFingers();

        // 30 steps of 2 units for both fingers: 60 units of average travel, 180 wheel units.
        pad.TwoFingerSwipe(0, 2, steps: 30, time);

        pad.ShouldHaveEmitted(Pad.Times(6, WheelV(30)));
    }

    [Fact]
    public void Natural_scrolling_turns_fingers_moving_up_into_a_negative_vertical_delta()
    {
        var pad = new Pad();
        long time = pad.ScrollingFingers();

        pad.TwoFingerSwipe(0, -2, steps: 30, time);

        pad.ShouldHaveEmitted(Pad.Times(6, WheelV(-30)));
    }

    [Fact]
    public void Traditional_scrolling_reverses_the_vertical_sign()
    {
        var down = new Pad(settings => settings.NaturalScrolling = false);
        down.TwoFingerSwipe(0, 2, steps: 30, down.ScrollingFingers());

        var up = new Pad(settings => settings.NaturalScrolling = false);
        up.TwoFingerSwipe(0, -2, steps: 30, up.ScrollingFingers());

        down.ShouldHaveEmitted(Pad.Times(6, WheelV(-30)));
        up.ShouldHaveEmitted(Pad.Times(6, WheelV(30)));
    }

    [Fact]
    public void Natural_scrolling_turns_fingers_moving_right_into_a_negative_horizontal_delta()
    {
        var right = new Pad();
        right.TwoFingerSwipe(2, 0, steps: 30, right.ScrollingFingers());

        var left = new Pad();
        left.TwoFingerSwipe(-2, 0, steps: 30, left.ScrollingFingers());

        // The content follows the fingers to the right, which is scrolling to the left.
        right.ShouldHaveEmitted(Pad.Times(6, WheelH(-30)));
        left.ShouldHaveEmitted(Pad.Times(6, WheelH(30)));
    }

    [Fact]
    public void Traditional_scrolling_reverses_the_horizontal_sign()
    {
        var right = new Pad(settings => settings.NaturalScrolling = false);
        right.TwoFingerSwipe(2, 0, steps: 30, right.ScrollingFingers());

        var left = new Pad(settings => settings.NaturalScrolling = false);
        left.TwoFingerSwipe(-2, 0, steps: 30, left.ScrollingFingers());

        right.ShouldHaveEmitted(Pad.Times(6, WheelH(30)));
        left.ShouldHaveEmitted(Pad.Times(6, WheelH(-30)));
    }

    [Fact]
    public void Wheel_steps_are_at_least_thirty_units_and_the_remainder_is_carried()
    {
        var pad = new Pad();
        long time = pad.ScrollingFingers();

        // Every event adds 2.25 wheel units: the 14th reaches 31.5, of which 31 is sent and 0.5
        // kept; the 28th reaches 32.0, and so on.
        time = pad.TwoFingerSwipe(0, 1.5, steps: 40, time);

        pad.ShouldHaveEmitted(WheelV(31), WheelV(32), WheelV(31), WheelV(32), WheelV(31));

        // 23 units are still waiting; nine more make the next step.
        pad.TwoFingerSwipe(0, 1.5, steps: 2, time);

        pad.ShouldHaveEmitted(WheelV(31), WheelV(32), WheelV(31), WheelV(32), WheelV(31), WheelV(32));
        Assert.Equal(189, pad.Sink.WheelSteps.Sum(step => step.Delta));
    }

    [Fact]
    public void Nothing_is_sent_before_thirty_units_have_accumulated()
    {
        var pad = new Pad();
        long time = pad.ScrollingFingers();

        // Nine events of 3 wheel units.
        time = pad.TwoFingerSwipe(0, 2, steps: 4, time);
        pad.MoveBy(1, 0, 2, time + 5);
        Assert.Empty(pad.Events);

        pad.MoveBy(2, 0, 2, time + 5);
        pad.ShouldHaveEmitted(WheelV(30));
    }

    [Fact]
    public void A_big_movement_gives_one_big_wheel_step()
    {
        var pad = new Pad();
        long time = pad.ScrollingFingers();

        pad.MoveBy(1, 0, 40, time + 10);
        pad.MoveBy(2, 0, 40, time + 10);

        pad.ShouldHaveEmitted(WheelV(60), WheelV(60));
    }

    [Theory]
    [InlineData(2.0, 12)]
    [InlineData(1.0, 6)]
    [InlineData(0.5, 3)]
    [InlineData(0.0, 0)]
    [InlineData(-1.0, 0)]
    public void Scroll_speed_multiplies_the_wheel_delta(double scrollSpeed, int expectedSteps)
    {
        var pad = new Pad(settings => settings.ScrollSpeed = scrollSpeed);
        long time = pad.ScrollingFingers();

        pad.TwoFingerSwipe(0, 2, steps: 30, time);

        pad.ShouldHaveEmitted(Pad.Times(expectedSteps, WheelV(30)));
    }

    [Fact]
    public void Two_fingers_never_move_the_pointer()
    {
        var pad = new Pad();

        pad.TwoFingersDown(0);
        long time = pad.TwoFingerSwipe(3, 4, steps: 20, 0);
        time = pad.TwoFingerSwipe(-6, 1, steps: 20, time, intervalMs: 20);
        pad.TwoFingerSwipe(0, -5, steps: 20, time);

        Assert.NotEmpty(pad.Sink.WheelSteps);
        Assert.Empty(pad.Sink.Moves);
        Assert.Equal(pad.Sink.WheelSteps.Count, pad.Events.Count);
    }

    [Fact]
    public void Scrolling_waits_until_a_two_finger_tap_is_ruled_out()
    {
        var pad = new Pad();

        pad.TwoFingersDown(0);
        long time = pad.TwoFingerSwipe(0, 2, steps: 3, 0);
        Assert.Empty(pad.Events);

        // Both fingers are exactly at the tap travel after the next step, which is still a tap.
        // Finger 1 goes beyond it in the step after; scrolling starts with the movement after
        // that, so 51 of the 60 events scroll: 153 wheel units.
        pad.TwoFingerSwipe(0, 2, steps: 27, time);

        pad.ShouldHaveEmitted(Pad.Times(5, WheelV(30)));
    }

    [Fact]
    public void Resting_fingers_scroll_from_their_first_movement_once_the_tap_duration_has_passed()
    {
        var pad = new Pad();

        // No Tick here: the time on the first movement is enough.
        pad.TwoFingersDown(0);
        pad.TwoFingerSwipe(0, 2, steps: 5, startTimeMs: 300);

        pad.ShouldHaveEmitted(WheelV(30));
    }

    [Fact]
    public void One_resting_and_one_moving_finger_scroll_at_half_the_speed()
    {
        var pad = new Pad();
        long time = pad.ScrollingFingers();

        for (int i = 0; i < 20; i++)
        {
            pad.MoveBy(1, 0, 2, time += 5);
        }

        pad.ShouldHaveEmitted(WheelV(30), WheelV(30));
    }

    [Fact]
    public void Fingers_moving_apart_do_not_scroll_or_click()
    {
        var pad = new Pad();
        long time = pad.ScrollingFingers();

        for (int i = 0; i < 20; i++)
        {
            time += 5;
            pad.MoveBy(1, -5, 0, time);
            pad.MoveBy(2, 5, 0, time);
        }

        pad.Up(1, time + 10);
        pad.Up(2, time + 20);

        Assert.Empty(pad.Events);
    }

    [Fact]
    public void A_mostly_vertical_swipe_scrolls_only_vertically()
    {
        var pad = new Pad();
        long time = pad.ScrollingFingers();

        // 4.5 wheel units per event along the vertical axis; the sideways part is dropped.
        pad.TwoFingerSwipe(1, 3, steps: 30, time);

        Assert.All(pad.Sink.WheelSteps, step => Assert.False(step.Horizontal));
        Assert.All(pad.Sink.WheelSteps, step => Assert.InRange(step.Delta, 30, 59));
        Assert.Equal(252, pad.Sink.WheelSteps.Sum(step => step.Delta));
    }

    [Fact]
    public void A_mostly_horizontal_swipe_scrolls_only_horizontally()
    {
        var pad = new Pad();
        long time = pad.ScrollingFingers();

        pad.TwoFingerSwipe(3, -1, steps: 30, time);

        Assert.All(pad.Sink.WheelSteps, step => Assert.True(step.Horizontal));
        Assert.All(pad.Sink.WheelSteps, step => Assert.InRange(step.Delta, -59, -30));
        Assert.Equal(-252, pad.Sink.WheelSteps.Sum(step => step.Delta));
    }

    [Fact]
    public void An_exact_diagonal_waits_for_fifteen_units_and_then_scrolls_vertically()
    {
        var pad = new Pad();
        long time = pad.ScrollingFingers();

        // One unit per event on each axis: no axis is clearly dominant.
        time = pad.TwoFingerSwipe(2, 2, steps: 7, time);
        Assert.Empty(pad.Events);

        // The 15th event forces the decision; what accumulated meanwhile is sent in one step.
        pad.MoveBy(1, 2, 2, time + 5);
        pad.ShouldHaveEmitted(WheelV(45));

        pad.MoveBy(2, 2, 2, time + 5);
        pad.TwoFingerSwipe(2, 2, steps: 20, time + 5);

        Assert.All(pad.Sink.WheelSteps, step => Assert.False(step.Horizontal));
        Assert.Equal(45 + (4 * 30), pad.Sink.WheelSteps.Sum(step => step.Delta));
    }

    [Fact]
    public void Brief_sideways_movement_does_not_change_the_locked_axis()
    {
        var pad = new Pad();
        long time = pad.ScrollingFingers();

        time = pad.TwoFingerSwipe(0, 2, steps: 10, time);
        pad.ShouldHaveEmitted(Pad.Times(2, WheelV(30)));

        // 18 units across the axis: not enough to switch, and nothing is scrolled sideways.
        time = pad.TwoFingerSwipe(3, 0, steps: 6, time);
        pad.ShouldHaveEmitted(Pad.Times(2, WheelV(30)));

        time = pad.TwoFingerSwipe(0, 2, steps: 10, time);
        pad.ShouldHaveEmitted(Pad.Times(4, WheelV(30)));

        // Movement along the axis has drained the sideways count, so the same wobble again
        // still does not switch.
        time = pad.TwoFingerSwipe(3, 0, steps: 6, time);
        pad.TwoFingerSwipe(0, 2, steps: 10, time);

        pad.ShouldHaveEmitted(Pad.Times(6, WheelV(30)));
    }

    [Fact]
    public void Sustained_movement_across_the_locked_axis_switches_it()
    {
        var pad = new Pad();
        long time = pad.ScrollingFingers();

        time = pad.TwoFingerSwipe(0, 2, steps: 10, time);

        // Two units across the axis per event: the 10th event switches to horizontal and is the
        // first to scroll that way. 31 events of 6 wheel units follow.
        pad.TwoFingerSwipe(4, 0, steps: 20, time);

        pad.ShouldHaveEmitted([.. Pad.Times(2, WheelV(30)), .. Pad.Times(6, WheelH(-30))]);
    }

    [Fact]
    public void The_axis_can_switch_back()
    {
        var pad = new Pad();
        long time = pad.ScrollingFingers();

        time = pad.TwoFingerSwipe(0, 2, steps: 10, time);
        time = pad.TwoFingerSwipe(4, 0, steps: 20, time);
        pad.TwoFingerSwipe(0, 4, steps: 20, time);

        pad.ShouldHaveEmitted(
        [
            .. Pad.Times(2, WheelV(30)),
            .. Pad.Times(6, WheelH(-30)),
            .. Pad.Times(6, WheelV(30)),
        ]);
    }

    [Fact]
    public void A_diagonal_drift_does_not_switch_the_locked_axis()
    {
        var pad = new Pad();
        long time = pad.ScrollingFingers();

        time = pad.TwoFingerSwipe(0, 2, steps: 10, time);
        pad.TwoFingerSwipe(2, 2, steps: 50, time);

        pad.ShouldHaveEmitted(Pad.Times(12, WheelV(30)));
    }

    [Fact]
    public void A_change_of_scroll_direction_uses_up_the_remainder_first()
    {
        var pad = new Pad();
        long time = pad.ScrollingFingers();

        // 24 wheel units down, then back up: 24 - 54 = -30.
        time = pad.TwoFingerSwipe(0, 2, steps: 4, time);
        pad.TwoFingerSwipe(0, -2, steps: 9, time);

        pad.ShouldHaveEmitted(WheelV(-30));
    }

    [Fact]
    public void A_new_two_finger_touch_does_not_inherit_the_remainder_of_the_last_one()
    {
        var pad = new Pad();
        long time = pad.ScrollingFingers();

        // 27 wheel units stay behind.
        time = pad.TwoFingerSwipe(0, 2, steps: 4, time);
        pad.MoveBy(1, 0, 2, time + 5);
        pad.Up(1, time + 10);
        pad.Up(2, time + 20);
        Assert.Empty(pad.Events);

        pad.TwoFingersDown(1000);
        pad.Engine.Tick(1250);
        time = pad.TwoFingerSwipe(0, 2, steps: 4, 1250);
        pad.MoveBy(1, 0, 2, time + 5);
        Assert.Empty(pad.Events);

        pad.MoveBy(2, 0, 2, time + 5);
        pad.ShouldHaveEmitted(WheelV(30));
    }

    [Fact]
    public void A_change_of_scroll_settings_takes_effect_at_once()
    {
        var pad = new Pad();
        long time = pad.ScrollingFingers();

        time = pad.TwoFingerSwipe(0, 2, steps: 5, time);
        pad.Settings.NaturalScrolling = false;
        pad.Settings.ScrollSpeed = 2;
        pad.TwoFingerSwipe(0, 2, steps: 5, time);

        pad.ShouldHaveEmitted(WheelV(30), WheelV(-30), WheelV(-30));
    }
}
