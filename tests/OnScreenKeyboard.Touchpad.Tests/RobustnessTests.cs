using static OnScreenKeyboard.Touchpad.Tests.RecordingSink;

namespace OnScreenKeyboard.Touchpad.Tests;

public class RobustnessTests
{
    [Fact]
    public void The_constructor_rejects_null_arguments()
    {
        Assert.Throws<ArgumentNullException>(() => new TouchpadGestureEngine(null!, new TouchpadSettings()));
        Assert.Throws<ArgumentNullException>(() => new TouchpadGestureEngine(new RecordingSink(), null!));
    }

    [Fact]
    public void The_settings_have_the_documented_defaults()
    {
        var settings = new TouchpadSettings();

        Assert.Equal(1.0, settings.Speed);
        Assert.True(settings.Acceleration);
        Assert.True(settings.TapToClick);
        Assert.True(settings.NaturalScrolling);
        Assert.Equal(1.0, settings.ScrollSpeed);
        Assert.Equal(200, settings.TapMaxDurationMs);
        Assert.Equal(8.0, settings.TapMaxTravel);
        Assert.Equal(300, settings.DoubleTapWindowMs);
    }

    [Fact]
    public void Moves_and_lifts_of_unknown_contacts_are_ignored()
    {
        var pad = new Pad();

        pad.Engine.ContactMove(7, 10, 10, 0);
        pad.Engine.ContactUp(7, 10, 10, 5);
        pad.Engine.ContactMove(7, 90, 90, 500);

        Assert.Empty(pad.Events);
        Assert.Equal(0, pad.Engine.ContactCount);
        Assert.False(pad.Engine.IsDragging);
    }

    [Fact]
    public void An_unknown_contact_does_not_disturb_a_tap()
    {
        var pad = new Pad();

        pad.Down(1, 50, 50, 0);
        pad.Engine.ContactMove(9, 500, 500, 10);
        pad.Engine.ContactUp(9, 500, 500, 20);
        pad.Up(1, 30);

        pad.ShouldHaveEmitted(LeftDown, LeftUp);
    }

    [Fact]
    public void An_unknown_contact_does_not_disturb_pointer_movement_or_scrolling()
    {
        var pad = new Pad();
        long time = pad.MovingFinger();

        pad.Engine.ContactMove(9, 500, 500, time + 10);
        pad.MoveBy(1, 2, 0, time + 20);
        pad.Engine.ContactUp(9, 0, 0, time + 30);
        pad.MoveBy(1, 0, 3, time + 40);

        pad.ShouldHaveEmitted(Moved(2, 0), Moved(0, 3));
        Assert.Equal(1, pad.Engine.ContactCount);
    }

    [Fact]
    public void A_lift_reported_twice_counts_once()
    {
        var pad = new Pad();

        pad.Down(1, 50, 50, 0);
        pad.Engine.ContactUp(1, 50, 50, 30);
        pad.Engine.ContactUp(1, 50, 50, 40);

        pad.ShouldHaveEmitted(LeftDown, LeftUp);
    }

    [Fact]
    public void A_duplicate_ContactDown_re_baselines_the_contact()
    {
        var pad = new Pad();
        long time = pad.MovingFinger();

        pad.MoveBy(1, 5, 0, time + 10);
        pad.Down(1, 300, 300, time + 20);
        Assert.Equal(1, pad.Engine.ContactCount);

        // The pointer does not jump by the 245 units between the two positions.
        pad.MoveBy(1, 2, -1, time + 30);
        pad.Up(1, time + 40);

        pad.ShouldHaveEmitted(Moved(5, 0), Moved(2, -1));
        Assert.Equal(0, pad.Engine.ContactCount);
    }

    [Fact]
    public void A_duplicate_ContactDown_does_not_turn_one_finger_into_two()
    {
        var pad = new Pad();

        pad.Down(1, 50, 50, 0);
        pad.Down(1, 51, 50, 20);
        pad.Up(1, 40);

        pad.ShouldHaveEmitted(LeftDown, LeftUp);
    }

    [Fact]
    public void A_duplicate_ContactDown_does_not_restart_the_tap_duration()
    {
        var pad = new Pad();

        pad.Down(1, 50, 50, 0);
        pad.Down(1, 50, 50, 150);
        pad.Up(1, 250);

        Assert.Empty(pad.Events);
    }

    [Fact]
    public void A_duplicate_ContactDown_far_from_the_landing_point_ends_the_tap()
    {
        var pad = new Pad();

        pad.Down(1, 50, 50, 0);
        pad.Down(1, 150, 50, 20);
        pad.Up(1, 40);

        Assert.Empty(pad.Events);
    }

    [Fact]
    public void A_duplicate_ContactDown_while_scrolling_does_not_scroll()
    {
        var pad = new Pad();
        long time = pad.ScrollingFingers();

        pad.Down(1, 100, 400, time + 10);
        Assert.Empty(pad.Events);
        Assert.Equal(2, pad.Engine.ContactCount);

        pad.TwoFingerSwipe(0, 2, steps: 5, time + 10);

        pad.ShouldHaveEmitted(WheelV(30));
    }

    [Fact]
    public void Positions_that_are_not_finite_numbers_are_ignored()
    {
        var pad = new Pad();

        pad.Engine.ContactDown(1, double.NaN, 5, 0);
        pad.Engine.ContactDown(2, 5, double.PositiveInfinity, 0);
        Assert.Equal(0, pad.Engine.ContactCount);

        long time = pad.MovingFinger();
        pad.Engine.ContactMove(1, double.NaN, 50, time + 10);
        pad.Engine.ContactMove(1, 50, double.NegativeInfinity, time + 20);
        pad.MoveBy(1, 3, 0, time + 30);

        pad.ShouldHaveEmitted(Moved(3, 0));
    }

    [Fact]
    public void A_lift_without_a_usable_position_happens_where_the_finger_was()
    {
        var pad = new Pad();

        pad.Down(1, 50, 50, 0);
        pad.Engine.ContactUp(1, double.NaN, double.NaN, 40);

        pad.ShouldHaveEmitted(LeftDown, LeftUp);
        Assert.Equal(0, pad.Engine.ContactCount);
    }

    [Fact]
    public void An_enormous_movement_is_clamped_instead_of_overflowing()
    {
        var pad = new Pad(settings => settings.Speed = 1000);
        long time = pad.MovingFinger();

        pad.MoveBy(1, 9e8, -9e8, time + 10);
        pad.MoveBy(1, 2, 0, time + 20);

        pad.ShouldHaveEmitted(Moved(1_000_000, -1_000_000), Moved(2000, 0));
    }

    [Fact]
    public void Cancel_forgets_all_contacts()
    {
        var pad = new Pad();
        long time = pad.MovingFinger();
        pad.MoveBy(1, 4, 0, time + 10);

        pad.Engine.Cancel();

        Assert.Equal(0, pad.Engine.ContactCount);
        pad.Engine.ContactMove(1, 90, 90, time + 20);
        pad.Engine.ContactUp(1, 90, 90, time + 30);
        pad.ShouldHaveEmitted(Moved(4, 0));
    }

    [Fact]
    public void Cancel_in_the_middle_of_a_tap_prevents_the_click()
    {
        var pad = new Pad();

        pad.Down(1, 50, 50, 0);
        pad.Engine.Cancel();
        pad.Engine.ContactUp(1, 50, 50, 50);

        Assert.Empty(pad.Events);
    }

    [Fact]
    public void Cancel_while_scrolling_stops_the_scroll()
    {
        var pad = new Pad();
        long time = pad.ScrollingFingers();
        time = pad.TwoFingerSwipe(0, 2, steps: 9, time);

        pad.Engine.Cancel();
        pad.Engine.ContactMove(1, 100, 300, time + 10);
        pad.Engine.ContactMove(2, 200, 300, time + 10);
        pad.Engine.ContactUp(1, 100, 300, time + 20);
        pad.Engine.ContactUp(2, 200, 300, time + 30);

        pad.ShouldHaveEmitted(WheelV(30));
    }

    [Fact]
    public void Cancel_when_nothing_is_going_on_does_nothing()
    {
        var pad = new Pad();

        pad.Engine.Cancel();
        pad.Engine.Cancel();

        Assert.Empty(pad.Events);
    }

    [Fact]
    public void The_engine_works_normally_after_Cancel()
    {
        var pad = new Pad();
        pad.TwoFingersDown(0);
        pad.Engine.Cancel();

        pad.Tap(100, 150);
        pad.Down(1, 50, 50, 200);
        pad.MoveBy(1, 10, 0, 210);
        pad.MoveBy(1, 3, 0, 220);
        pad.Up(1, 230);

        pad.ShouldHaveEmitted(LeftDown, LeftUp, LeftDown, Moved(3, 0), LeftUp);
    }

    [Fact]
    public void A_contact_that_was_cancelled_and_lands_again_is_a_new_touch()
    {
        var pad = new Pad();
        pad.MovingFinger();
        pad.Engine.Cancel();

        pad.Tap(1000, 1040);

        pad.ShouldHaveEmitted(LeftDown, LeftUp);
    }

    [Fact]
    public void Time_running_backwards_does_not_leave_a_button_down_or_a_contact_behind()
    {
        var pad = new Pad();

        pad.Tap(1000, 900);
        pad.Down(1, 50, 50, 800);
        pad.MoveBy(1, 20, 0, 700);
        pad.MoveBy(1, 5, 0, 600);
        pad.Up(1, 500);
        pad.TwoFingersDown(400);
        pad.TwoFingerSwipe(0, 5, steps: 10, startTimeMs: 300, intervalMs: -5);
        pad.Up(1, 100);
        pad.Up(2, 0);

        Assert.False(pad.Sink.AnyButtonHeld);
        Assert.False(pad.Engine.IsDragging);
        Assert.Equal(0, pad.Engine.ContactCount);
    }

    [Fact]
    public void The_sink_is_never_called_before_there_is_something_to_report()
    {
        var pad = new Pad();

        pad.Down(1, 50, 50, 0);
        pad.Engine.Tick(1000);
        pad.Down(2, 150, 50, 1010);
        pad.Engine.Tick(2000);
        pad.Down(3, 250, 50, 2010);
        pad.Engine.Tick(3000);

        Assert.Empty(pad.Events);
        Assert.Equal(3, pad.Engine.ContactCount);
    }
}
