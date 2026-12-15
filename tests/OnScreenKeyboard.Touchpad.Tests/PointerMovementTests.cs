using static OnScreenKeyboard.Touchpad.Tests.RecordingSink;

namespace OnScreenKeyboard.Touchpad.Tests;

public class PointerMovementTests
{
    /// <summary>
    /// Moves finger 1 to the right in equal steps, starting after its hold-back is over, and
    /// returns the pointer travel that resulted.
    /// </summary>
    private static int Travel(Pad pad, double unitsPerStep, int steps, long intervalMs)
    {
        long time = pad.MovingFinger();
        for (int i = 0; i < steps; i++)
        {
            time += intervalMs;
            pad.MoveBy(1, unitsPerStep, 0, time);
        }

        return pad.Sink.TotalDx;
    }

    [Fact]
    public void Movement_is_held_back_until_the_finger_has_travelled_farther_than_the_tap_distance()
    {
        var pad = new Pad();

        pad.Down(1, 50, 50, 0);
        pad.MoveBy(1, 3, 0, 10);
        pad.MoveBy(1, 3, 0, 20);
        Assert.Empty(pad.Events);

        // Nine units from the landing point: the hold-back ends with this movement.
        pad.MoveBy(1, 3, 0, 30);
        Assert.Empty(pad.Events);

        pad.MoveBy(1, 3, 0, 40);
        pad.MoveBy(1, -1, 2, 50);

        pad.ShouldHaveEmitted(Moved(3, 0), Moved(-1, 2));
    }

    [Fact]
    public void The_held_back_travel_is_not_made_up_for_afterwards()
    {
        var pad = new Pad();

        pad.Down(1, 50, 50, 0);
        pad.MoveBy(1, 7, 0, 10);
        pad.MoveBy(1, 40, 0, 20);
        pad.MoveBy(1, 1, 0, 30);

        pad.ShouldHaveEmitted(Moved(1, 0));
    }

    [Fact]
    public void A_resting_finger_moves_the_pointer_once_the_tap_duration_has_passed()
    {
        var pad = new Pad();

        pad.Down(1, 50, 50, 0);
        pad.MoveBy(1, 2, 0, 100);
        pad.MoveBy(1, 1, 0, 200);
        Assert.Empty(pad.Events);

        // Longer than a tap may last: this movement counts, the three units before it do not.
        pad.MoveBy(1, 1, 0, 201);

        pad.ShouldHaveEmitted(Moved(1, 0));
    }

    [Fact]
    public void Movement_is_reported_in_both_directions_on_both_axes()
    {
        var pad = new Pad();
        long time = pad.MovingFinger();

        pad.MoveBy(1, 4, 0, time + 10);
        pad.MoveBy(1, 0, 7, time + 20);
        pad.MoveBy(1, -9, 0, time + 30);
        pad.MoveBy(1, 0, -2, time + 40);
        pad.MoveBy(1, -3, 5, time + 50);

        pad.ShouldHaveEmitted(Moved(4, 0), Moved(0, 7), Moved(-9, 0), Moved(0, -2), Moved(-3, 5));
        Assert.False(pad.Sink.AnyButtonHeld);
    }

    [Fact]
    public void Slow_movement_accumulates_until_it_makes_a_whole_count()
    {
        var pad = new Pad();
        long time = pad.MovingFinger();

        for (int i = 0; i < 3; i++)
        {
            pad.MoveBy(1, 0.25, 0, time += 10);
        }

        Assert.Empty(pad.Events);

        pad.MoveBy(1, 0.25, 0, time += 10);
        pad.ShouldHaveEmitted(Moved(1, 0));

        for (int i = 0; i < 36; i++)
        {
            pad.MoveBy(1, 0.25, 0, time += 10);
        }

        // Forty quarter units are ten counts: nothing was lost.
        pad.ShouldHaveEmitted(Pad.Times(10, Moved(1, 0)));
    }

    [Fact]
    public void Remainders_are_kept_for_each_axis_with_their_sign()
    {
        var pad = new Pad();
        long time = pad.MovingFinger();

        pad.MoveBy(1, -0.5, 0.25, time + 10);
        Assert.Empty(pad.Events);

        pad.MoveBy(1, -0.5, 0.25, time + 20);
        pad.ShouldHaveEmitted(Moved(-1, 0));

        pad.MoveBy(1, -0.5, 0.25, time + 30);
        pad.MoveBy(1, -0.5, 0.25, time + 40);
        pad.ShouldHaveEmitted(Moved(-1, 0), Moved(-1, 1));
    }

    [Fact]
    public void Turning_back_uses_up_the_remainder_first()
    {
        var pad = new Pad();
        long time = pad.MovingFinger();

        pad.MoveBy(1, 0.75, 0, time + 10);
        pad.MoveBy(1, -0.75, 0, time + 20);
        pad.MoveBy(1, -0.75, 0, time + 30);
        Assert.Empty(pad.Events);

        pad.MoveBy(1, -0.25, 0, time + 40);
        pad.ShouldHaveEmitted(Moved(-1, 0));
    }

    [Fact]
    public void Speed_multiplies_the_pointer_travel()
    {
        var pad = new Pad(settings => settings.Speed = 2);
        long time = pad.MovingFinger();

        pad.MoveBy(1, 3, -2, time + 10);

        pad.ShouldHaveEmitted(Moved(6, -4));
    }

    [Fact]
    public void A_fractional_speed_carries_its_remainder()
    {
        var pad = new Pad(settings => settings.Speed = 0.5);
        long time = pad.MovingFinger();

        pad.MoveBy(1, 3, 0, time + 10);
        pad.MoveBy(1, 3, 0, time + 20);

        pad.ShouldHaveEmitted(Moved(1, 0), Moved(2, 0));
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-2.0)]
    [InlineData(double.NaN)]
    public void A_speed_that_is_not_positive_stops_the_pointer(double speed)
    {
        var pad = new Pad(settings => settings.Speed = speed);
        long time = pad.MovingFinger();

        pad.MoveBy(1, 30, 30, time + 10);
        pad.MoveBy(1, -70, 10, time + 20);

        Assert.Empty(pad.Events);
    }

    [Fact]
    public void A_change_of_speed_takes_effect_at_once()
    {
        var pad = new Pad();
        long time = pad.MovingFinger();

        pad.MoveBy(1, 2, 0, time + 10);
        pad.Settings.Speed = 3;
        pad.MoveBy(1, 2, 0, time + 20);

        pad.ShouldHaveEmitted(Moved(2, 0), Moved(6, 0));
    }

    [Fact]
    public void Without_acceleration_the_travel_does_not_depend_on_the_finger_speed()
    {
        int slow = Travel(new Pad(), unitsPerStep: 1, steps: 100, intervalMs: 10);
        int fast = Travel(new Pad(), unitsPerStep: 10, steps: 10, intervalMs: 10);

        Assert.Equal(100, slow);
        Assert.Equal(100, fast);
    }

    [Fact]
    public void With_acceleration_a_faster_finger_gives_disproportionately_more_travel()
    {
        // The same 100 units of finger travel at 100 units/s and at 1000 units/s.
        int slow = Travel(new Pad(settings => settings.Acceleration = true), unitsPerStep: 1, steps: 100, intervalMs: 10);
        int fast = Travel(new Pad(settings => settings.Acceleration = true), unitsPerStep: 10, steps: 10, intervalMs: 10);

        Assert.InRange(slow, 100, 125);
        Assert.InRange(fast, 250, 400);
        Assert.True(fast > 2 * slow, $"fast {fast}, slow {slow}");
    }

    [Fact]
    public void At_a_steady_finger_speed_the_gain_settles_on_the_curve()
    {
        var pad = new Pad(settings => settings.Acceleration = true);
        long time = pad.MovingFinger();

        // 5 units every 10 ms is the half speed, where the gain is 2.5.
        for (int i = 0; i < 60; i++)
        {
            pad.MoveBy(1, 5, 0, time += 10);
        }

        int before = pad.Sink.TotalDx;
        for (int i = 0; i < 10; i++)
        {
            pad.MoveBy(1, 5, 0, time += 10);
        }

        Assert.InRange(pad.Sink.TotalDx - before, 124, 126);
    }

    [Fact]
    public void Acceleration_leaves_slow_precise_movement_one_to_one()
    {
        // 100 units at 12.5 units/s.
        int travel = Travel(new Pad(settings => settings.Acceleration = true), unitsPerStep: 0.25, steps: 400, intervalMs: 20);

        Assert.InRange(travel, 100, 101);
    }

    [Fact]
    public void Acceleration_applies_to_both_axes_alike()
    {
        var pad = new Pad(settings => settings.Acceleration = true);
        long time = pad.MovingFinger();

        for (int i = 0; i < 40; i++)
        {
            pad.MoveBy(1, 6, -6, time += 10);
        }

        Assert.Equal(pad.Sink.TotalDx, -pad.Sink.TotalDy);
        Assert.True(pad.Sink.TotalDx > 240, $"travel {pad.Sink.TotalDx}");
    }

    [Fact]
    public void The_speed_measured_during_the_hold_back_counts_when_movement_starts()
    {
        // A fast flick: the finger is at full speed when the hold-back ends, so the very first
        // reported movement is already accelerated.
        var pad = new Pad(settings => settings.Acceleration = true);

        pad.Down(1, 50, 50, 0);
        for (int i = 1; i <= 5; i++)
        {
            pad.MoveBy(1, 10, 0, i * 10);
        }

        Assert.Equal(4, pad.Sink.Moves.Count);
        Assert.True(pad.Sink.Moves[0].Dx > 20, $"first move {pad.Sink.Moves[0].Dx}");
        Assert.True(pad.Sink.TotalDx > 80, $"travel {pad.Sink.TotalDx}");
    }
}
