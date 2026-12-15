using static OnScreenKeyboard.Touchpad.Tests.RecordingSink;

namespace OnScreenKeyboard.Touchpad.Tests;

public class TapAndDragTests
{
    /// <summary>
    /// A tap from 0 to 50, then finger 1 down again at (50, 50) at 150 and moved ten units to
    /// the right at 160, which starts the drag.
    /// </summary>
    private static Pad Dragging()
    {
        var pad = new Pad();
        pad.Tap(0, 50);
        pad.Down(1, 50, 50, 150);
        pad.MoveBy(1, 10, 0, 160);
        pad.ShouldHaveEmitted(LeftDown, LeftUp, LeftDown);
        Assert.True(pad.Engine.IsDragging);
        return pad;
    }

    [Fact]
    public void A_tap_then_a_touch_that_moves_holds_the_left_button_until_the_finger_lifts()
    {
        var pad = new Pad();

        pad.Tap(0, 50);
        pad.Down(1, 50, 50, 150);
        pad.MoveBy(1, 5, 0, 160);
        pad.ShouldHaveEmitted(LeftDown, LeftUp);
        Assert.False(pad.Engine.IsDragging);

        // Ten units from the landing point: this is the moment the drag is detected.
        pad.MoveBy(1, 5, 0, 170);
        pad.ShouldHaveEmitted(LeftDown, LeftUp, LeftDown);
        Assert.True(pad.Engine.IsDragging);
        Assert.True(pad.Sink.IsHeld(MouseButton.Left));

        pad.MoveBy(1, 4, 3, 180);
        pad.MoveBy(1, 4, 3, 900);
        Assert.True(pad.Engine.IsDragging);

        pad.Up(1, 1000);

        pad.ShouldHaveEmitted(LeftDown, LeftUp, LeftDown, Moved(4, 3), Moved(4, 3), LeftUp);
        Assert.False(pad.Engine.IsDragging);
        Assert.False(pad.Sink.AnyButtonHeld);
    }

    [Fact]
    public void A_tap_then_a_touch_that_stays_down_becomes_a_drag_on_its_next_movement()
    {
        var pad = new Pad();

        pad.Tap(0, 50);
        pad.Down(1, 50, 50, 150);
        pad.MoveBy(1, 1, 0, 350);
        pad.ShouldHaveEmitted(LeftDown, LeftUp);

        // 201 ms after landing: the button goes down first, then this movement is passed on.
        pad.MoveBy(1, 1, 0, 351);
        pad.ShouldHaveEmitted(LeftDown, LeftUp, LeftDown, Moved(1, 0));
        Assert.True(pad.Engine.IsDragging);

        pad.Up(1, 400);
        pad.ShouldHaveEmitted(LeftDown, LeftUp, LeftDown, Moved(1, 0), LeftUp);
    }

    [Fact]
    public void Tick_turns_a_motionless_second_touch_into_a_drag()
    {
        var pad = new Pad();

        pad.Tap(0, 50);
        pad.Down(1, 50, 50, 150);
        pad.Engine.Tick(200);
        pad.Engine.Tick(350);
        pad.ShouldHaveEmitted(LeftDown, LeftUp);
        Assert.False(pad.Engine.IsDragging);

        pad.Engine.Tick(351);
        pad.ShouldHaveEmitted(LeftDown, LeftUp, LeftDown);
        Assert.True(pad.Engine.IsDragging);

        pad.Engine.Tick(352);
        pad.Engine.Tick(5000);
        pad.ShouldHaveEmitted(LeftDown, LeftUp, LeftDown);

        pad.MoveBy(1, 2, 0, 5010);
        pad.Up(1, 5020);

        pad.ShouldHaveEmitted(LeftDown, LeftUp, LeftDown, Moved(2, 0), LeftUp);
        Assert.False(pad.Engine.IsDragging);
    }

    [Fact]
    public void A_long_second_touch_without_Tick_or_movement_is_pressed_and_released_when_it_lifts()
    {
        var pad = new Pad();

        pad.Tap(0, 50);
        pad.Down(1, 50, 50, 150);
        pad.ShouldHaveEmitted(LeftDown, LeftUp);

        pad.Up(1, 400);

        pad.ShouldHaveEmitted(LeftDown, LeftUp, LeftDown, LeftUp);
        Assert.False(pad.Engine.IsDragging);
    }

    [Fact]
    public void A_quick_second_tap_is_a_second_click()
    {
        var pad = new Pad();

        pad.Tap(0, 50);
        pad.Down(1, 50, 50, 150);
        pad.ShouldHaveEmitted(LeftDown, LeftUp);
        Assert.False(pad.Engine.IsDragging);

        pad.Up(1, 200);

        pad.ShouldHaveEmitted(LeftDown, LeftUp, LeftDown, LeftUp);
        Assert.False(pad.Engine.IsDragging);
    }

    [Fact]
    public void A_second_touch_that_moves_exactly_the_tap_travel_is_a_second_click()
    {
        var pad = new Pad();

        pad.Tap(0, 50);
        pad.Down(1, 50, 50, 150);
        pad.MoveBy(1, 8, 0, 170);
        Assert.False(pad.Engine.IsDragging);

        pad.Up(1, 190);

        pad.ShouldHaveEmitted(LeftDown, LeftUp, LeftDown, LeftUp);
        Assert.False(pad.Engine.IsDragging);
    }

    [Fact]
    public void A_drag_can_follow_a_double_tap()
    {
        var pad = new Pad();

        pad.Tap(0, 50);
        pad.Tap(150, 200);
        pad.Down(1, 50, 50, 300);
        pad.MoveBy(1, 10, 0, 320);
        Assert.True(pad.Engine.IsDragging);
        pad.MoveBy(1, 2, 2, 330);
        pad.Up(1, 340);

        pad.ShouldHaveEmitted(LeftDown, LeftUp, LeftDown, LeftUp, LeftDown, Moved(2, 2), LeftUp);
    }

    [Fact]
    public void A_touch_after_the_double_tap_window_only_moves_the_pointer()
    {
        var pad = new Pad();

        pad.Tap(0, 50);
        pad.Down(1, 50, 50, 351);
        pad.MoveBy(1, 10, 0, 360);
        pad.MoveBy(1, 5, 0, 370);
        Assert.False(pad.Engine.IsDragging);
        pad.Up(1, 380);

        pad.ShouldHaveEmitted(LeftDown, LeftUp, Moved(5, 0));
    }

    [Fact]
    public void A_touch_at_the_very_end_of_the_double_tap_window_still_drags()
    {
        var pad = new Pad();

        pad.Tap(0, 50);
        pad.Down(1, 50, 50, 350);
        pad.MoveBy(1, 10, 0, 360);

        pad.ShouldHaveEmitted(LeftDown, LeftUp, LeftDown);
    }

    [Fact]
    public void The_double_tap_window_starts_when_the_tap_lifts()
    {
        var pad = new Pad();

        pad.Tap(0, 200);
        pad.Down(1, 50, 50, 500);
        pad.MoveBy(1, 10, 0, 510);

        pad.ShouldHaveEmitted(LeftDown, LeftUp, LeftDown);
    }

    [Theory]
    [InlineData(150, true)]
    [InlineData(151, false)]
    public void A_custom_double_tap_window_is_honoured(long secondTouchTimeMs, bool expectDrag)
    {
        var pad = new Pad(settings => settings.DoubleTapWindowMs = 100);

        pad.Tap(0, 50);
        pad.Down(1, 50, 50, secondTouchTimeMs);
        pad.MoveBy(1, 10, 0, secondTouchTimeMs + 10);

        Assert.Equal(expectDrag, pad.Engine.IsDragging);
    }

    [Fact]
    public void The_touch_after_a_drag_does_not_drag_again()
    {
        Pad pad = Dragging();
        pad.Up(1, 300);

        pad.Down(1, 50, 50, 350);
        pad.MoveBy(1, 10, 0, 360);
        pad.MoveBy(1, 5, 0, 370);
        pad.Up(1, 380);

        pad.ShouldHaveEmitted(LeftDown, LeftUp, LeftDown, LeftUp, Moved(5, 0));
    }

    [Fact]
    public void A_slow_press_does_not_prepare_a_drag()
    {
        var pad = new Pad();

        pad.Tap(0, 300);
        pad.Down(1, 50, 50, 350);
        pad.MoveBy(1, 10, 0, 360);
        pad.MoveBy(1, 5, 0, 370);
        pad.Up(1, 380);

        pad.ShouldHaveEmitted(Moved(5, 0));
    }

    [Fact]
    public void A_second_finger_that_lands_before_the_drag_is_detected_prevents_it()
    {
        var pad = new Pad();

        pad.Tap(0, 50);
        pad.Down(1, 50, 50, 150);
        pad.Down(2, 150, 50, 160);
        pad.Engine.Tick(600);
        pad.MoveBy(1, 0, 6, 610);
        pad.Up(2, 620);
        pad.MoveBy(1, 20, 0, 630);
        pad.MoveBy(1, 3, 0, 640);
        pad.Up(1, 650);

        pad.ShouldHaveEmitted(LeftDown, LeftUp, Moved(3, 0));
        Assert.False(pad.Engine.IsDragging);
    }

    [Fact]
    public void A_tap_followed_by_a_two_finger_tap_is_a_left_click_and_a_right_click()
    {
        var pad = new Pad();

        pad.Tap(0, 50);
        pad.TwoFingersDown(150);
        pad.Up(1, 200);
        pad.Up(2, 210);

        pad.ShouldHaveEmitted(LeftDown, LeftUp, RightDown, RightUp);
    }

    [Fact]
    public void A_second_finger_during_a_drag_keeps_the_button_down_and_stops_the_pointer()
    {
        Pad pad = Dragging();

        pad.Down(2, 150, 50, 200);
        pad.MoveBy(1, 0, 6, 210);
        pad.MoveBy(2, 0, 6, 220);
        Assert.True(pad.Engine.IsDragging);

        pad.Up(2, 230);
        Assert.True(pad.Engine.IsDragging);
        pad.ShouldHaveEmitted(LeftDown, LeftUp, LeftDown);

        // The dragging finger carries on after a fresh hold-back, without a jump.
        pad.MoveBy(1, 10, 0, 240);
        pad.MoveBy(1, 2, 0, 250);
        pad.Up(1, 260);

        pad.ShouldHaveEmitted(LeftDown, LeftUp, LeftDown, Moved(2, 0), LeftUp);
        Assert.False(pad.Engine.IsDragging);
    }

    [Fact]
    public void Lifting_the_dragging_finger_releases_the_button_even_when_another_finger_stays_down()
    {
        Pad pad = Dragging();

        pad.Down(2, 150, 50, 200);
        pad.Up(1, 210);

        pad.ShouldHaveEmitted(LeftDown, LeftUp, LeftDown, LeftUp);
        Assert.False(pad.Engine.IsDragging);

        pad.Up(2, 220);

        pad.ShouldHaveEmitted(LeftDown, LeftUp, LeftDown, LeftUp);
    }

    [Fact]
    public void Cancel_during_a_drag_releases_the_button_exactly_once()
    {
        Pad pad = Dragging();

        pad.Engine.Cancel();

        pad.ShouldHaveEmitted(LeftDown, LeftUp, LeftDown, LeftUp);
        Assert.False(pad.Engine.IsDragging);
        Assert.False(pad.Sink.AnyButtonHeld);

        pad.Engine.Cancel();
        pad.Engine.ContactMove(1, 80, 50, 300);
        pad.Engine.ContactUp(1, 80, 50, 310);
        pad.Engine.Tick(1000);

        pad.ShouldHaveEmitted(LeftDown, LeftUp, LeftDown, LeftUp);
    }

    [Fact]
    public void Cancel_during_a_drag_with_two_fingers_down_releases_the_button_exactly_once()
    {
        Pad pad = Dragging();
        pad.Down(2, 150, 50, 200);

        pad.Engine.Cancel();
        pad.Engine.ContactUp(1, 60, 50, 300);
        pad.Engine.ContactUp(2, 150, 50, 310);

        pad.ShouldHaveEmitted(LeftDown, LeftUp, LeftDown, LeftUp);
        Assert.Equal(0, pad.Engine.ContactCount);
    }

    [Fact]
    public void Cancel_forgets_the_tap_that_could_have_started_a_drag()
    {
        var pad = new Pad();

        pad.Tap(0, 50);
        pad.Engine.Cancel();
        pad.Down(1, 50, 50, 150);
        pad.MoveBy(1, 10, 0, 160);
        pad.MoveBy(1, 5, 0, 170);

        pad.ShouldHaveEmitted(LeftDown, LeftUp, Moved(5, 0));
        Assert.False(pad.Engine.IsDragging);
    }

    [Fact]
    public void Without_tap_to_click_there_is_no_drag()
    {
        var pad = new Pad(settings => settings.TapToClick = false);

        pad.Tap(0, 50);
        pad.Down(1, 50, 50, 150);
        pad.MoveBy(1, 10, 0, 160);
        pad.MoveBy(1, 5, 0, 170);
        pad.Up(1, 500);

        pad.ShouldHaveEmitted(Moved(5, 0));
    }

    [Fact]
    public void Turning_tap_to_click_off_before_the_drag_is_detected_prevents_it()
    {
        var pad = new Pad();

        pad.Tap(0, 50);
        pad.Down(1, 50, 50, 150);
        pad.Settings.TapToClick = false;
        pad.MoveBy(1, 10, 0, 160);
        pad.MoveBy(1, 5, 0, 170);
        pad.Engine.Tick(600);
        pad.Up(1, 700);

        pad.ShouldHaveEmitted(LeftDown, LeftUp, Moved(5, 0));
        Assert.False(pad.Engine.IsDragging);
    }

    [Fact]
    public void Turning_tap_to_click_off_during_a_drag_still_releases_the_button()
    {
        Pad pad = Dragging();

        pad.Settings.TapToClick = false;
        pad.MoveBy(1, 3, 0, 200);
        pad.Up(1, 300);

        pad.ShouldHaveEmitted(LeftDown, LeftUp, LeftDown, Moved(3, 0), LeftUp);
        Assert.False(pad.Sink.AnyButtonHeld);
    }

    [Fact]
    public void A_duplicate_ContactDown_during_a_drag_keeps_dragging_without_a_jump()
    {
        Pad pad = Dragging();

        pad.Down(1, 200, 200, 200);
        Assert.True(pad.Engine.IsDragging);
        pad.MoveBy(1, 1, 1, 210);
        pad.Up(1, 220);

        pad.ShouldHaveEmitted(LeftDown, LeftUp, LeftDown, Moved(1, 1), LeftUp);
    }

    [Fact]
    public void A_drag_moves_the_pointer_at_the_configured_speed()
    {
        var pad = new Pad(settings => settings.Speed = 2);

        pad.Tap(0, 50);
        pad.Down(1, 50, 50, 150);
        pad.MoveBy(1, 10, 0, 160);
        pad.MoveBy(1, 3, -1, 170);
        pad.Up(1, 180);

        pad.ShouldHaveEmitted(LeftDown, LeftUp, LeftDown, Moved(6, -2), LeftUp);
    }
}
