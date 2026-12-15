using static OnScreenKeyboard.Touchpad.Tests.RecordingSink;

namespace OnScreenKeyboard.Touchpad.Tests;

/// <summary>What happens when fingers join or leave in the middle of a gesture.</summary>
public class FingerCountChangeTests
{
    /// <summary>Two fingers that have scrolled 60 wheel units; the last event is at time 300.</summary>
    private static Pad AfterScrolling()
    {
        var pad = new Pad();
        long time = pad.ScrollingFingers();
        time = pad.TwoFingerSwipe(0, 2, steps: 10, time);
        Assert.Equal(300, time);
        pad.ShouldHaveEmitted(WheelV(30), WheelV(30));
        return pad;
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(1, 2)]
    public void When_one_scrolling_finger_lifts_the_other_neither_jumps_nor_taps(int firstUp, int remaining)
    {
        Pad pad = AfterScrolling();

        pad.Up(firstUp, 310);

        // The remaining finger is held back afresh from where it is now.
        pad.MoveBy(remaining, 3, 0, 320);
        pad.MoveBy(remaining, 3, 0, 330);
        pad.MoveBy(remaining, 3, 0, 340);
        pad.ShouldHaveEmitted(WheelV(30), WheelV(30));

        pad.MoveBy(remaining, 3, 0, 350);
        pad.MoveBy(remaining, 0, -2, 360);
        pad.Up(remaining, 370);

        pad.ShouldHaveEmitted(WheelV(30), WheelV(30), Moved(3, 0), Moved(0, -2));
        Assert.Equal(0, pad.Engine.ContactCount);
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(1, 2)]
    public void Scrolling_fingers_that_lift_one_right_after_the_other_do_not_click(int firstUp, int secondUp)
    {
        Pad pad = AfterScrolling();

        pad.Up(firstUp, 310);
        pad.Up(secondUp, 320);

        pad.ShouldHaveEmitted(WheelV(30), WheelV(30));
    }

    [Fact]
    public void The_remaining_finger_moves_the_pointer_after_resting_for_the_tap_duration()
    {
        Pad pad = AfterScrolling();

        pad.Up(2, 310);
        pad.MoveBy(1, 1, 0, 400);
        pad.MoveBy(1, 1, 0, 510);
        pad.ShouldHaveEmitted(WheelV(30), WheelV(30));

        pad.MoveBy(1, 1, 0, 511);
        pad.Up(1, 520);

        pad.ShouldHaveEmitted(WheelV(30), WheelV(30), Moved(1, 0));
    }

    [Fact]
    public void The_position_reported_with_a_lift_does_not_scroll_or_move_the_pointer()
    {
        Pad pad = AfterScrolling();

        pad.Engine.ContactUp(2, 200, 400, 310);
        pad.Engine.ContactUp(1, 300, 300, 320);

        pad.ShouldHaveEmitted(WheelV(30), WheelV(30));
    }

    [Fact]
    public void A_second_finger_landing_mid_move_stops_the_pointer_and_scrolls_at_once()
    {
        var pad = new Pad();
        long time = pad.MovingFinger();

        pad.MoveBy(1, 5, 5, time + 10);
        pad.Down(2, 150, 50, time + 20);

        // No hold-back: the touch is past being a tap, so the first movement already scrolls.
        pad.MoveBy(1, 0, 10, time + 30);
        pad.MoveBy(2, 0, 10, time + 30);
        pad.MoveBy(1, 0, 10, time + 40);
        pad.MoveBy(2, 0, 10, time + 40);

        pad.ShouldHaveEmitted(Moved(5, 5), WheelV(30), WheelV(30));

        pad.Up(2, time + 50);
        pad.Up(1, time + 60);

        pad.ShouldHaveEmitted(Moved(5, 5), WheelV(30), WheelV(30));
    }

    [Fact]
    public void A_second_finger_that_lands_and_lifts_quickly_mid_move_is_not_a_click()
    {
        var pad = new Pad();
        long time = pad.MovingFinger();

        pad.MoveBy(1, 5, 5, time + 10);
        pad.Down(2, 150, 50, time + 20);
        pad.Up(2, time + 60);
        pad.Up(1, time + 70);

        pad.ShouldHaveEmitted(Moved(5, 5));
    }

    [Fact]
    public void The_first_finger_carries_on_without_a_jump_after_a_second_finger_came_and_went()
    {
        var pad = new Pad();
        long time = pad.MovingFinger();

        pad.MoveBy(1, 5, 5, time + 10);
        pad.Down(2, 150, 50, time + 20);
        pad.MoveBy(1, 60, 0, time + 30);
        pad.Up(2, time + 40);

        pad.MoveBy(1, 9, 0, time + 50);
        pad.MoveBy(1, 2, 1, time + 60);

        // The 60 units moved with two fingers down never reach the pointer; they scrolled.
        Assert.Equal(new[] { (5, 5), (2, 1) }, pad.Sink.Moves);
    }

    [Fact]
    public void A_new_second_finger_after_one_lifted_scrolls_again()
    {
        Pad pad = AfterScrolling();

        pad.Up(2, 310);
        pad.Down(3, 200, 100, 320);
        for (int i = 1; i <= 10; i++)
        {
            pad.MoveBy(1, 0, 2, 320 + (i * 5));
            pad.MoveBy(3, 0, 2, 320 + (i * 5));
        }

        pad.Up(1, 400);
        pad.Up(3, 410);

        pad.ShouldHaveEmitted(Pad.Times(4, WheelV(30)));
    }

    [Fact]
    public void A_three_finger_tap_does_nothing()
    {
        var pad = new Pad();

        pad.Down(1, 100, 100, 0);
        pad.Down(2, 200, 100, 10);
        pad.Down(3, 300, 100, 20);
        pad.Up(1, 60);
        pad.Up(2, 70);
        pad.Up(3, 80);

        Assert.Empty(pad.Events);
        Assert.Equal(0, pad.Engine.ContactCount);
    }

    [Fact]
    public void Four_fingers_do_nothing()
    {
        var pad = new Pad();

        for (int id = 1; id <= 4; id++)
        {
            pad.Down(id, id * 60, 100, id);
        }

        for (int step = 1; step <= 20; step++)
        {
            for (int id = 1; id <= 4; id++)
            {
                pad.MoveBy(id, 3, 5, 10 + (step * 20));
            }
        }

        for (int id = 4; id >= 1; id--)
        {
            pad.Up(id, 1000 + id);
        }

        Assert.Empty(pad.Events);
    }

    [Fact]
    public void Three_moving_fingers_emit_nothing()
    {
        var pad = new Pad();

        pad.Down(1, 100, 100, 0);
        pad.Down(2, 200, 100, 0);
        pad.Down(3, 300, 100, 0);
        pad.Engine.Tick(250);
        for (int step = 1; step <= 20; step++)
        {
            pad.MoveBy(1, 0, 4, 250 + (step * 5));
            pad.MoveBy(2, 0, 4, 250 + (step * 5));
            pad.MoveBy(3, 0, 4, 250 + (step * 5));
        }

        Assert.Empty(pad.Events);
    }

    [Fact]
    public void A_third_finger_stops_the_scroll()
    {
        Pad pad = AfterScrolling();

        pad.Down(3, 300, 100, 310);
        pad.TwoFingerSwipe(0, 2, steps: 20, 310);
        pad.MoveBy(3, 0, 40, 420);

        pad.ShouldHaveEmitted(WheelV(30), WheelV(30));
    }

    [Fact]
    public void When_the_third_finger_lifts_scrolling_starts_afresh_from_where_the_fingers_are()
    {
        var pad = new Pad();
        long time = pad.ScrollingFingers();

        // 75 wheel units: two steps sent, 15 units left over.
        time = pad.TwoFingerSwipe(0, 2, steps: 12, time);
        pad.MoveBy(1, 0, 2, time + 5);
        pad.ShouldHaveEmitted(WheelV(30), WheelV(30));

        pad.Down(3, 300, 100, time + 10);
        pad.MoveBy(1, 0, 50, time + 20);
        pad.Up(3, time + 30);

        // Neither the 15 units nor the 50 units moved under three fingers come back:
        // exactly 30 new wheel units give exactly one more step, on the last event.
        time = pad.TwoFingerSwipe(0, 2, steps: 4, time + 30);
        pad.MoveBy(1, 0, 2, time + 5);
        pad.ShouldHaveEmitted(WheelV(30), WheelV(30));

        pad.MoveBy(2, 0, 2, time + 5);
        pad.ShouldHaveEmitted(WheelV(30), WheelV(30), WheelV(30));
    }

    [Theory]
    [InlineData(1, 2, 3)]
    [InlineData(3, 2, 1)]
    [InlineData(2, 3, 1)]
    public void Fingers_leaving_one_by_one_after_three_never_click(int first, int second, int third)
    {
        var pad = new Pad();

        pad.Down(1, 100, 100, 0);
        pad.Down(2, 200, 100, 5);
        pad.Down(3, 300, 100, 10);
        pad.Up(first, 40);
        pad.Up(second, 50);
        pad.Up(third, 60);

        Assert.Empty(pad.Events);
    }

    [Fact]
    public void The_last_of_three_fingers_can_move_the_pointer_without_a_jump()
    {
        var pad = new Pad();

        pad.Down(1, 100, 100, 0);
        pad.Down(2, 200, 100, 5);
        pad.Down(3, 300, 100, 10);
        pad.MoveBy(1, 70, 70, 300);
        pad.Up(3, 310);
        pad.Up(2, 320);

        pad.MoveBy(1, 9, 0, 330);
        pad.MoveBy(1, 1, 4, 340);
        pad.Up(1, 350);

        pad.ShouldHaveEmitted(Moved(1, 4));
    }

    [Fact]
    public void A_tap_followed_by_three_fingers_is_not_a_drag()
    {
        var pad = new Pad();

        pad.Tap(0, 50);
        pad.Down(1, 100, 100, 150);
        pad.Down(2, 200, 100, 155);
        pad.Down(3, 300, 100, 160);
        pad.Engine.Tick(600);
        pad.MoveBy(1, 0, 30, 610);
        pad.Up(1, 700);
        pad.Up(2, 710);
        pad.Up(3, 720);

        pad.ShouldHaveEmitted(LeftDown, LeftUp);
        Assert.False(pad.Engine.IsDragging);
    }

    [Fact]
    public void The_touch_after_a_three_finger_touch_works_normally()
    {
        var pad = new Pad();

        pad.Down(1, 100, 100, 0);
        pad.Down(2, 200, 100, 5);
        pad.Down(3, 300, 100, 10);
        pad.Up(1, 40);
        pad.Up(2, 50);
        pad.Up(3, 60);

        pad.Tap(1000, 1050);

        pad.ShouldHaveEmitted(LeftDown, LeftUp);
    }
}
