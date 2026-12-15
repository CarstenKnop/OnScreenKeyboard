using static OnScreenKeyboard.Touchpad.Tests.RecordingSink;

namespace OnScreenKeyboard.Touchpad.Tests;

public class TickTests
{
    [Fact]
    public void Tick_without_contacts_does_nothing()
    {
        var pad = new Pad();

        pad.Engine.Tick(0);
        pad.Engine.Tick(100_000);

        Assert.Empty(pad.Events);
        Assert.Null(pad.Engine.NextTickTimeMs);
    }

    [Fact]
    public void Tick_before_the_tap_duration_changes_nothing()
    {
        var pad = new Pad();

        pad.Down(1, 50, 50, 0);
        pad.Engine.Tick(100);
        pad.Engine.Tick(200);
        pad.Up(1, 200);

        pad.ShouldHaveEmitted(LeftDown, LeftUp);
    }

    [Fact]
    public void Tick_ends_the_hold_back_of_a_resting_finger()
    {
        var pad = new Pad();

        pad.Down(1, 50, 50, 0);
        pad.Engine.Tick(201);
        Assert.Empty(pad.Events);

        pad.MoveBy(1, 1, 0, 205);

        pad.ShouldHaveEmitted(Moved(1, 0));
    }

    [Fact]
    public void Tick_rules_out_a_two_finger_tap()
    {
        var pad = new Pad();

        pad.TwoFingersDown(0);
        pad.Engine.Tick(201);
        pad.MoveBy(1, 0, 20, 210);

        // No hold-back any more: this very movement scrolls.
        pad.ShouldHaveEmitted(WheelV(30));
    }

    [Fact]
    public void NextTickTimeMs_is_the_moment_a_new_touch_stops_being_a_tap()
    {
        var pad = new Pad();
        Assert.Null(pad.Engine.NextTickTimeMs);

        pad.Down(1, 50, 50, 1000);
        Assert.Equal(1201, pad.Engine.NextTickTimeMs);

        pad.Engine.Tick(1200);
        Assert.Equal(1201, pad.Engine.NextTickTimeMs);

        pad.Engine.Tick(1201);
        Assert.Null(pad.Engine.NextTickTimeMs);

        pad.Up(1, 1300);
        Assert.Null(pad.Engine.NextTickTimeMs);
        Assert.Empty(pad.Events);
    }

    [Fact]
    public void NextTickTimeMs_follows_the_tap_duration_setting()
    {
        var pad = new Pad(settings => settings.TapMaxDurationMs = 80);

        pad.Down(1, 50, 50, 1000);

        Assert.Equal(1081, pad.Engine.NextTickTimeMs);
    }

    [Fact]
    public void NextTickTimeMs_is_null_once_the_finger_has_moved_off()
    {
        var pad = new Pad();

        pad.Down(1, 50, 50, 0);
        pad.MoveBy(1, 10, 0, 20);

        Assert.Null(pad.Engine.NextTickTimeMs);
    }

    [Fact]
    public void A_Tick_at_NextTickTimeMs_starts_the_pending_drag()
    {
        var pad = new Pad();

        pad.Tap(0, 50);
        Assert.Null(pad.Engine.NextTickTimeMs);

        pad.Down(1, 50, 50, 150);
        long due = Assert.NotNull(pad.Engine.NextTickTimeMs);
        Assert.Equal(351, due);

        pad.Engine.Tick(due);

        pad.ShouldHaveEmitted(LeftDown, LeftUp, LeftDown);
        Assert.True(pad.Engine.IsDragging);
        Assert.Null(pad.Engine.NextTickTimeMs);
    }

    [Fact]
    public void NextTickTimeMs_with_two_fingers_is_the_earliest_moment_the_tap_is_ruled_out()
    {
        var pad = new Pad();

        pad.Down(1, 100, 100, 0);
        pad.Down(2, 200, 100, 100);
        Assert.Equal(201, pad.Engine.NextTickTimeMs);

        pad.Engine.Tick(201);

        // Scrolling does not depend on time any more.
        Assert.Null(pad.Engine.NextTickTimeMs);
    }

    [Fact]
    public void NextTickTimeMs_covers_the_fresh_hold_back_of_the_finger_that_remains_after_scrolling()
    {
        var pad = new Pad();
        long time = pad.ScrollingFingers();
        Assert.Null(pad.Engine.NextTickTimeMs);

        pad.Up(2, time + 50);
        Assert.Equal(time + 50 + 201, pad.Engine.NextTickTimeMs);

        pad.Engine.Tick(time + 50 + 201);
        Assert.Null(pad.Engine.NextTickTimeMs);

        pad.MoveBy(1, 1, 1, time + 300);
        pad.ShouldHaveEmitted(Moved(1, 1));
    }

    [Fact]
    public void NextTickTimeMs_is_null_while_three_fingers_are_down()
    {
        var pad = new Pad();

        pad.Down(1, 100, 100, 0);
        pad.Down(2, 200, 100, 5);
        pad.Down(3, 300, 100, 10);

        Assert.Null(pad.Engine.NextTickTimeMs);
    }

    [Fact]
    public void ContactCount_follows_the_contacts()
    {
        var pad = new Pad();
        Assert.Equal(0, pad.Engine.ContactCount);

        pad.Down(1, 100, 100, 0);
        pad.Down(2, 200, 100, 5);
        pad.Down(2, 210, 100, 6);
        Assert.Equal(2, pad.Engine.ContactCount);

        pad.Up(1, 10);
        Assert.Equal(1, pad.Engine.ContactCount);

        pad.Up(2, 20);
        Assert.Equal(0, pad.Engine.ContactCount);
    }
}
