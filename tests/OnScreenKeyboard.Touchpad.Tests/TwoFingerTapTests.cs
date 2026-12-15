using static OnScreenKeyboard.Touchpad.Tests.RecordingSink;

namespace OnScreenKeyboard.Touchpad.Tests;

public class TwoFingerTapTests
{
    [Fact]
    public void A_two_finger_tap_is_a_right_click_when_the_last_finger_lifts()
    {
        var pad = new Pad();

        pad.TwoFingersDown(0);
        pad.Up(1, 60);
        Assert.Empty(pad.Events);

        pad.Up(2, 70);

        pad.ShouldHaveEmitted(RightDown, RightUp);
        Assert.False(pad.Sink.AnyButtonHeld);
    }

    [Fact]
    public void The_fingers_of_a_two_finger_tap_may_lift_in_either_order()
    {
        var pad = new Pad();

        pad.TwoFingersDown(0);
        pad.Up(2, 60);
        pad.Up(1, 70);

        pad.ShouldHaveEmitted(RightDown, RightUp);
    }

    [Fact]
    public void The_fingers_of_a_two_finger_tap_need_not_land_or_lift_together()
    {
        var pad = new Pad();

        pad.Down(1, 100, 100, 0);
        pad.Down(2, 200, 100, 80);
        pad.Up(1, 120);
        pad.Up(2, 160);

        pad.ShouldHaveEmitted(RightDown, RightUp);
    }

    [Fact]
    public void A_two_finger_tap_may_wander_less_than_the_tap_travel()
    {
        var pad = new Pad();

        pad.TwoFingersDown(0);
        pad.MoveBy(1, 3, 3, 20);
        pad.MoveBy(2, -4, 2, 20);
        pad.Up(1, 60);
        pad.Up(2, 70);

        pad.ShouldHaveEmitted(RightDown, RightUp);
    }

    [Fact]
    public void A_two_finger_press_longer_than_the_tap_duration_is_not_a_click()
    {
        var pad = new Pad();

        pad.TwoFingersDown(0);
        pad.Up(1, 250);
        pad.Up(2, 260);

        Assert.Empty(pad.Events);
    }

    [Theory]
    [InlineData(350, true)]
    [InlineData(351, false)]
    public void Each_finger_of_a_two_finger_tap_has_its_own_time_limit(long secondLiftTimeMs, bool expectClick)
    {
        var pad = new Pad();

        // The second finger lands at 150, so it may stay until 350.
        pad.Down(1, 100, 100, 0);
        pad.Down(2, 200, 100, 150);
        pad.Up(1, 180);
        pad.Up(2, secondLiftTimeMs);

        if (expectClick)
        {
            pad.ShouldHaveEmitted(RightDown, RightUp);
        }
        else
        {
            Assert.Empty(pad.Events);
        }
    }

    [Fact]
    public void A_first_finger_that_stays_too_long_rules_out_the_two_finger_tap()
    {
        var pad = new Pad();

        pad.Down(1, 100, 100, 0);
        pad.Down(2, 200, 100, 150);
        pad.Up(2, 190);
        pad.Up(1, 201);

        Assert.Empty(pad.Events);
    }

    [Fact]
    public void A_finger_joining_a_resting_finger_is_not_a_right_click()
    {
        var pad = new Pad();

        pad.Down(1, 100, 100, 0);
        pad.Down(2, 200, 100, 500);
        pad.Up(2, 550);
        pad.Up(1, 560);

        Assert.Empty(pad.Events);
    }

    [Fact]
    public void Two_fingers_that_move_are_not_a_click()
    {
        var pad = new Pad();

        pad.TwoFingersDown(0);
        pad.TwoFingerSwipe(0, 3, steps: 5, startTimeMs: 0);
        pad.Up(1, 40);
        pad.Up(2, 50);

        Assert.DoesNotContain(RightDown, pad.Events);
        Assert.DoesNotContain(LeftDown, pad.Events);
    }

    [Fact]
    public void One_of_two_fingers_moving_beyond_the_tap_travel_rules_out_the_click()
    {
        var pad = new Pad();

        pad.TwoFingersDown(0);
        pad.MoveBy(2, 10, 0, 20);
        pad.Up(1, 40);
        pad.Up(2, 50);

        Assert.Empty(pad.Events);
    }

    [Fact]
    public void A_two_finger_tap_is_never_a_left_click_and_does_not_prepare_a_drag()
    {
        var pad = new Pad();

        pad.TwoFingersDown(0);
        pad.Up(1, 50);
        pad.Up(2, 60);
        pad.Down(1, 100, 100, 100);
        pad.MoveBy(1, 10, 0, 110);
        pad.MoveBy(1, 4, 0, 120);
        pad.Up(1, 130);

        pad.ShouldHaveEmitted(RightDown, RightUp, Moved(4, 0));
        Assert.False(pad.Engine.IsDragging);
    }

    [Fact]
    public void Two_one_finger_taps_that_overlap_are_a_right_click()
    {
        var pad = new Pad();

        pad.Down(1, 100, 100, 0);
        pad.Down(2, 200, 100, 40);
        pad.Up(1, 50);
        pad.Up(2, 90);

        pad.ShouldHaveEmitted(RightDown, RightUp);
    }

    [Fact]
    public void Without_tap_to_click_a_two_finger_tap_does_nothing()
    {
        var pad = new Pad(settings => settings.TapToClick = false);

        pad.TwoFingersDown(0);
        pad.Up(1, 60);
        pad.Up(2, 70);

        Assert.Empty(pad.Events);
    }

    [Fact]
    public void After_a_two_finger_tap_candidate_the_remaining_finger_can_move_the_pointer_but_not_click()
    {
        var pad = new Pad();

        pad.TwoFingersDown(0);
        pad.Up(2, 50);
        pad.MoveBy(1, 1, 0, 260);
        pad.MoveBy(1, 2, 0, 270);
        pad.Up(1, 300);

        pad.ShouldHaveEmitted(Moved(1, 0), Moved(2, 0));
    }
}
