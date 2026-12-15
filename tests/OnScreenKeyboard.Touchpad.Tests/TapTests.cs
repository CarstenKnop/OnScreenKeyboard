using static OnScreenKeyboard.Touchpad.Tests.RecordingSink;

namespace OnScreenKeyboard.Touchpad.Tests;

public class TapTests
{
    [Fact]
    public void A_quick_touch_is_a_left_click_at_the_moment_the_finger_lifts()
    {
        var pad = new Pad();

        pad.Down(1, 50, 50, 0);
        Assert.Empty(pad.Events);

        pad.Up(1, 80);

        pad.ShouldHaveEmitted(LeftDown, LeftUp);
        Assert.False(pad.Sink.AnyButtonHeld);
        Assert.False(pad.Engine.IsDragging);
    }

    [Fact]
    public void A_tap_may_last_exactly_the_maximum_duration()
    {
        var pad = new Pad();

        pad.Tap(0, 200);

        pad.ShouldHaveEmitted(LeftDown, LeftUp);
    }

    [Fact]
    public void A_slow_press_is_not_a_tap()
    {
        var pad = new Pad();

        pad.Tap(0, 201);

        Assert.Empty(pad.Events);
    }

    [Fact]
    public void A_slow_press_is_not_a_tap_when_Tick_was_called_meanwhile()
    {
        var pad = new Pad();

        pad.Down(1, 50, 50, 0);
        pad.Engine.Tick(100);
        pad.Engine.Tick(300);
        pad.Up(1, 320);

        Assert.Empty(pad.Events);
    }

    [Fact]
    public void A_tap_may_wander_less_than_the_maximum_travel_and_does_not_nudge_the_pointer()
    {
        var pad = new Pad();

        pad.Down(1, 50, 50, 0);
        pad.MoveBy(1, 4, 0, 20);
        pad.MoveBy(1, 3.9, 0, 40);
        pad.Up(1, 60);

        pad.ShouldHaveEmitted(LeftDown, LeftUp);
    }

    [Theory]
    [InlineData(8, 0)]
    [InlineData(0, -8)]
    [InlineData(-8, 0)]
    public void A_tap_may_travel_exactly_the_maximum_distance(double dx, double dy)
    {
        var pad = new Pad();

        pad.Down(1, 50, 50, 0);
        pad.MoveBy(1, dx, dy, 20);
        pad.Up(1, 40);

        pad.ShouldHaveEmitted(LeftDown, LeftUp);
    }

    [Theory]
    [InlineData(8.01, 0)]
    [InlineData(0, -9)]
    [InlineData(6, 6)]
    public void A_touch_that_travels_farther_than_the_maximum_distance_is_not_a_tap(double dx, double dy)
    {
        var pad = new Pad();

        pad.Down(1, 50, 50, 0);
        pad.MoveBy(1, dx, dy, 20);
        pad.Up(1, 40);

        Assert.Empty(pad.Events);
    }

    [Fact]
    public void A_touch_that_wandered_off_and_came_back_is_not_a_tap()
    {
        var pad = new Pad();

        pad.Down(1, 50, 50, 0);
        pad.MoveBy(1, 10, 0, 20);
        pad.MoveBy(1, -10, 0, 40);
        pad.Up(1, 60);

        pad.ShouldHaveEmitted(Moved(-10, 0));
    }

    [Fact]
    public void A_touch_that_lifts_far_from_where_it_landed_is_not_a_tap()
    {
        var pad = new Pad();

        pad.Down(1, 50, 50, 0);
        pad.Engine.ContactUp(1, 90, 50, 40);

        Assert.Empty(pad.Events);
    }

    [Fact]
    public void A_lift_position_within_the_tap_travel_is_still_a_tap_and_does_not_move_the_pointer()
    {
        var pad = new Pad();

        pad.Down(1, 50, 50, 0);
        pad.Engine.ContactUp(1, 53, 52, 40);

        pad.ShouldHaveEmitted(LeftDown, LeftUp);
    }

    [Fact]
    public void Without_tap_to_click_a_tap_does_nothing()
    {
        var pad = new Pad(settings => settings.TapToClick = false);

        pad.Tap(0, 50);

        Assert.Empty(pad.Events);
    }

    [Fact]
    public void Taps_far_apart_in_time_are_separate_clicks()
    {
        var pad = new Pad();

        pad.Tap(0, 50);
        pad.Tap(2000, 2050);
        pad.Tap(4000, 4050);

        pad.ShouldHaveEmitted(LeftDown, LeftUp, LeftDown, LeftUp, LeftDown, LeftUp);
    }

    [Theory]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public void A_custom_tap_duration_is_honoured(long liftTimeMs, bool expectClick)
    {
        var pad = new Pad(settings => settings.TapMaxDurationMs = 100);

        pad.Tap(0, liftTimeMs);

        Assert.Equal(expectClick ? 1 : 0, pad.Sink.Count(LeftDown));
    }

    [Theory]
    [InlineData(20, true)]
    [InlineData(20.5, false)]
    public void A_custom_tap_travel_is_honoured(double travel, bool expectClick)
    {
        var pad = new Pad(settings => settings.TapMaxTravel = 20);

        pad.Down(1, 50, 50, 0);
        pad.MoveBy(1, travel, 0, 20);
        pad.Up(1, 40);

        if (expectClick)
        {
            pad.ShouldHaveEmitted(LeftDown, LeftUp);
        }
        else
        {
            Assert.Empty(pad.Events);
        }
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-5.0)]
    [InlineData(double.NaN)]
    public void With_a_tap_travel_of_zero_only_a_motionless_touch_is_a_tap(double tapMaxTravel)
    {
        var pad = new Pad(settings => settings.TapMaxTravel = tapMaxTravel);

        pad.Tap(0, 50);

        // The slightest movement ends the hold-back; that movement itself is swallowed.
        pad.Down(1, 50, 50, 1000);
        pad.MoveBy(1, 0.01, 0, 1010);
        pad.MoveBy(1, 1, 0, 1020);
        pad.MoveBy(1, 2, 0, 1030);
        pad.Up(1, 1040);

        pad.ShouldHaveEmitted(LeftDown, LeftUp, Moved(1, 0), Moved(2, 0));
    }
}
