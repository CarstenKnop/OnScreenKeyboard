using static OnScreenKeyboard.Touchpad.Tests.RecordingSink;

namespace OnScreenKeyboard.Touchpad.Tests;

/// <summary>
/// The movement of a slow finger waits a moment and is dropped when the finger lifts first; a short touch that
/// wobbled a little too far is still a tap when none of it has shown.
/// </summary>
public class LiftGuardTests
{
    private static Pad GuardedPad(Action<TouchpadSettings>? more = null) => new(settings =>
    {
        settings.LiftGuardMs = 30;
        more?.Invoke(settings);
    });

    [Fact]
    public void Slow_movement_is_passed_on_thirty_milliseconds_late()
    {
        Pad pad = GuardedPad();
        long time = pad.MovingFinger();

        pad.MoveBy(1, 2, 0, time + 10);
        pad.MoveBy(1, 2, 1, time + 21);
        Assert.Empty(pad.Events);
        Assert.Equal(time + 40, pad.Engine.NextTickTimeMs);

        pad.Engine.Tick(time + 39);
        Assert.Empty(pad.Events);

        pad.Engine.Tick(time + 40);
        pad.ShouldHaveEmitted(Moved(2, 0));
        Assert.Equal(time + 51, pad.Engine.NextTickTimeMs);

        // The next movement passes on what is due by then, and waits itself.
        pad.MoveBy(1, 1, 0, time + 55);
        pad.ShouldHaveEmitted(Moved(2, 0), Moved(2, 1));

        pad.Engine.Tick(time + 85);
        pad.ShouldHaveEmitted(Moved(2, 0), Moved(2, 1), Moved(1, 0));
        Assert.Null(pad.Engine.NextTickTimeMs);
    }

    [Fact]
    public void The_jerk_of_a_lifting_fingertip_does_not_move_the_pointer()
    {
        Pad pad = GuardedPad();
        long time = pad.MovingFinger();

        // The finger aims: slow, small steps, then rests on the target.
        for (int i = 1; i <= 10; i++)
        {
            pad.MoveBy(1, 1, 0, time + (i * 11));
        }

        time += 110;
        pad.Engine.Tick(time + 200);
        Assert.Equal(10, pad.Sink.TotalDx);
        int moves = pad.Events.Count;

        // It rolls off the glass: 5 mm in two frames, then it is gone.
        pad.MoveBy(1, -3, 5, time + 211);
        pad.MoveBy(1, -12, 40, time + 222);
        pad.Up(1, time + 233);
        pad.Engine.Tick(time + 400);

        Assert.Equal(moves, pad.Events.Count);
        Assert.Equal(10, pad.Sink.TotalDx);
        Assert.Equal(0, pad.Sink.TotalDy);
        Assert.Null(pad.Engine.NextTickTimeMs);
    }

    [Fact]
    public void A_lift_never_moves_the_pointer_even_when_waiting_movement_is_due()
    {
        Pad pad = GuardedPad();
        long time = pad.MovingFinger();

        pad.MoveBy(1, 3, 0, time + 10);

        // No tick in between: the movement is 90 ms old when the finger lifts.
        pad.Up(1, time + 100);

        Assert.Empty(pad.Events);
    }

    [Fact]
    public void A_fast_finger_is_not_delayed_once_its_start_has_been_passed_on()
    {
        Pad pad = GuardedPad();
        long time = pad.MovingFinger();

        // 10 units every 10 ms is one unit a millisecond: three times the guard's speed.
        for (int i = 1; i <= 6; i++)
        {
            pad.MoveBy(1, 10, 0, time + (i * 10));
        }

        // The first two samples were measured as slow (the finger started from rest) and wait until 40 and 50 ms.
        Assert.Equal(60, pad.Sink.TotalDx);
        int before = pad.Events.Count;

        pad.MoveBy(1, 10, 0, time + 70);
        pad.MoveBy(1, 10, 0, time + 80);

        Assert.Equal(before + 2, pad.Events.Count);
        Assert.Equal(80, pad.Sink.TotalDx);
        Assert.Null(pad.Engine.NextTickTimeMs);
    }

    [Fact]
    public void A_fast_stroke_that_ends_in_a_lift_keeps_all_its_travel()
    {
        Pad pad = GuardedPad();
        long time = pad.MovingFinger();

        for (int i = 1; i <= 8; i++)
        {
            pad.MoveBy(1, 10, 0, time + (i * 10));
        }

        pad.Up(1, time + 90);

        Assert.Equal(80, pad.Sink.TotalDx);
    }

    [Fact]
    public void A_second_finger_landing_drops_the_movement_that_was_waiting()
    {
        Pad pad = GuardedPad();
        long time = pad.MovingFinger();

        pad.MoveBy(1, 3, 0, time + 10);
        pad.Down(2, 200, 50, time + 20);
        pad.Engine.Tick(time + 100);

        Assert.Empty(pad.Events);
    }

    [Fact]
    public void A_drag_is_dropped_where_the_finger_aimed_not_where_it_rolled_off()
    {
        Pad pad = GuardedPad();
        pad.Tap(0, 50);
        pad.Down(1, 50, 50, 150);
        pad.Engine.Tick(360);
        pad.ShouldHaveEmitted(LeftDown, LeftUp, LeftDown);

        for (int i = 1; i <= 5; i++)
        {
            pad.MoveBy(1, 2, 0, 360 + (i * 11));
        }

        pad.Engine.Tick(600);
        Assert.Equal(10, pad.Sink.TotalDx);

        pad.MoveBy(1, 0, 30, 611);
        pad.Up(1, 622);

        Assert.Equal(LeftUp, pad.Events[^1]);
        Assert.Equal(0, pad.Sink.TotalDy);
        Assert.False(pad.Sink.AnyButtonHeld);
    }

    [Fact]
    public void With_the_guard_off_movement_is_passed_on_at_once()
    {
        var pad = new Pad();
        long time = pad.MovingFinger();

        pad.MoveBy(1, 2, 0, time + 10);

        pad.ShouldHaveEmitted(Moved(2, 0));
        Assert.Null(pad.Engine.NextTickTimeMs);
    }

    [Theory]
    [InlineData(9)] // within the tap travel anyway
    [InlineData(12)]
    [InlineData(16)]
    public void A_short_touch_that_wobbled_a_little_too_far_is_still_a_tap(double travel)
    {
        Pad pad = GuardedPad(settings =>
        {
            settings.TapMaxTravel = 10;
            settings.TapForgivenTravel = 16;
        });

        pad.Down(1, 50, 50, 0);
        pad.MoveBy(1, 0, travel / 2, 11);
        pad.MoveBy(1, 0, travel / 2, 22);
        pad.Up(1, 45);
        pad.Engine.Tick(300);

        pad.ShouldHaveEmitted(LeftDown, LeftUp);
    }

    [Fact]
    public void A_touch_that_went_farther_than_is_forgiven_is_no_tap()
    {
        Pad pad = GuardedPad(settings =>
        {
            settings.TapMaxTravel = 10;
            settings.TapForgivenTravel = 16;
        });

        pad.Down(1, 50, 50, 0);
        pad.MoveBy(1, 0, 9, 11);
        pad.MoveBy(1, 0, 9, 22);
        pad.Up(1, 45);

        Assert.Empty(pad.Events);
    }

    [Fact]
    public void A_touch_that_wobbled_too_far_and_stayed_too_long_is_no_tap()
    {
        Pad pad = GuardedPad(settings =>
        {
            settings.TapMaxTravel = 10;
            settings.TapForgivenTravel = 16;
        });

        pad.Down(1, 50, 50, 0);
        pad.MoveBy(1, 0, 12, 11);
        pad.Up(1, 230);

        Assert.Empty(pad.Events);
    }

    [Fact]
    public void A_touch_that_has_already_moved_the_pointer_is_no_tap()
    {
        Pad pad = GuardedPad(settings =>
        {
            settings.TapMaxTravel = 10;
            settings.TapForgivenTravel = 16;
        });

        pad.Down(1, 50, 50, 0);
        pad.MoveBy(1, 0, 11, 11);
        pad.MoveBy(1, 0, 2, 22);
        pad.Engine.Tick(60);
        pad.ShouldHaveEmitted(Moved(0, 2));

        pad.Up(1, 70);

        pad.ShouldHaveEmitted(Moved(0, 2));
    }

    [Fact]
    public void Nothing_is_forgiven_unless_the_setting_says_so()
    {
        Pad pad = GuardedPad(settings => settings.TapMaxTravel = 10);

        pad.Down(1, 50, 50, 0);
        pad.MoveBy(1, 0, 12, 11);
        pad.Up(1, 45);

        Assert.Empty(pad.Events);
    }

    [Fact]
    public void A_forgiven_tap_can_start_a_tap_and_drag()
    {
        Pad pad = GuardedPad(settings =>
        {
            settings.TapMaxTravel = 10;
            settings.TapForgivenTravel = 16;
        });

        pad.Down(1, 50, 50, 0);
        pad.MoveBy(1, 0, 12, 11);
        pad.Up(1, 45);
        pad.Down(1, 50, 62, 150);
        pad.Engine.Tick(360);

        pad.ShouldHaveEmitted(LeftDown, LeftUp, LeftDown);
        Assert.True(pad.Engine.IsDragging);
    }

    [Fact]
    public void Real_finger_taps_click_once_each_and_never_move_the_pointer()
    {
        (Pad pad, List<(long Time, int Finger, char Kind, int Events)> log) = Replay(finger => finger is >= 2 and <= 5 or 20);

        pad.ShouldHaveEmitted(LeftDown, LeftUp, LeftDown, LeftUp, LeftDown, LeftUp, LeftDown, LeftUp, LeftDown, LeftUp);
        Assert.Equal(5, log.Count(entry => entry.Kind == 'U'));
    }

    [Fact]
    public void A_real_aiming_stroke_moves_the_pointer_and_its_lift_does_not()
    {
        (Pad pad, List<(long Time, int Finger, char Kind, int Events)> log) = Replay(finger => finger == 1);

        // The finger went up and to the left, 224 pixels from where it landed.
        Assert.All(pad.Events, action => Assert.True(IsMove(action), action));
        Assert.InRange(pad.Sink.TotalDx, -400, -100);
        Assert.InRange(pad.Sink.TotalDy, -500, -150);

        // Nothing more came with the lift or after it.
        (long _, int _, char _, int before) = log.Last(entry => entry.Kind == 'M');
        Assert.Equal(before, pad.Events.Count);

        // It aimed: no single step was a jump (the largest is the start of the stroke, passed on in one piece).
        Assert.All(pad.Sink.Moves, move => Assert.InRange(Math.Abs(move.Dx) + Math.Abs(move.Dy), 1, 60));
    }

    [Fact]
    public void A_real_tap_and_drag_holds_the_button_for_the_drag()
    {
        (Pad pad, _) = Replay(finger => finger is 6 or 7);

        Assert.Equal(LeftDown, pad.Events[0]);
        Assert.Equal(LeftUp, pad.Events[1]);
        Assert.Equal(LeftDown, pad.Events[2]);
        Assert.Equal(LeftUp, pad.Events[^1]);
        Assert.All(pad.Events.Skip(3).SkipLast(1), action => Assert.True(IsMove(action), action));
        Assert.True(pad.Sink.TotalDx > 100, $"the drag went {pad.Sink.TotalDx} to the right");
        Assert.False(pad.Sink.AnyButtonHeld);
    }

    /// <summary>
    /// Plays recorded frames of a real finger to an engine set up as the keyboard sets it up, with the keyboard's
    /// 15 ms timer in between. The log has the number of emitted actions after each frame.
    /// </summary>
    private static (Pad Pad, List<(long Time, int Finger, char Kind, int Events)> Log) Replay(Func<int, bool> fingers)
    {
        var pad = new Pad(settings =>
        {
            settings.Acceleration = true;
            settings.LiftGuardMs = 30;
            settings.TapMaxTravel = 10;
            settings.TapForgivenTravel = 16;
            settings.Speed = 1.5 / RealFinger.UnitsPerPixel;
        });
        var log = new List<(long, int, char, int)>();
        long? last = null;
        foreach ((long time, int finger, char kind, int x, int y) in RealFinger.Frames().Where(frame => fingers(frame.Finger)))
        {
            for (long tick = (last ?? time) + 15; tick < time; tick += 15)
            {
                pad.Engine.Tick(tick);
            }

            double ux = x * RealFinger.UnitsPerPixel;
            double uy = y * RealFinger.UnitsPerPixel;
            switch (kind)
            {
                case 'D':
                    pad.Engine.ContactDown(finger, ux, uy, time);
                    break;
                case 'M':
                    pad.Engine.ContactMove(finger, ux, uy, time);
                    break;
                default:
                    pad.Engine.ContactUp(finger, ux, uy, time);
                    break;
            }

            log.Add((time, finger, kind, pad.Events.Count));
            last = time;
        }

        pad.Engine.Tick((last ?? 0) + 500);
        return (pad, log);
    }
}
