namespace OnScreenKeyboard.Touchpad.Tests;

public class PointerAccelerationTests
{
    [Theory]
    [InlineData(0.0)]
    [InlineData(-3.0)]
    [InlineData(double.NaN)]
    [InlineData(double.NegativeInfinity)]
    public void A_finger_that_does_not_move_forward_has_a_gain_of_one(double speed)
    {
        Assert.Equal(1.0, PointerAcceleration.Gain(speed));
    }

    [Fact]
    public void The_gain_at_the_half_speed_is_halfway_to_the_maximum()
    {
        Assert.Equal((1.0 + PointerAcceleration.MaxGain) / 2, PointerAcceleration.Gain(PointerAcceleration.HalfSpeed), 12);
    }

    [Theory]
    [InlineData(0.03, 1.01)]
    [InlineData(0.2, 1.41)]
    [InlineData(0.5, 2.50)]
    [InlineData(1.0, 3.40)]
    [InlineData(2.0, 3.82)]
    public void The_gain_matches_the_documented_table(double speed, double expectedGain)
    {
        Assert.Equal(expectedGain, PointerAcceleration.Gain(speed), 2);
    }

    [Fact]
    public void The_gain_grows_with_the_speed_and_stays_below_the_maximum()
    {
        double previous = PointerAcceleration.Gain(0);
        for (int i = 1; i <= 1000; i++)
        {
            double gain = PointerAcceleration.Gain(i * 0.01);

            Assert.True(gain > previous, $"not increasing at {i * 0.01}");
            Assert.True(gain < PointerAcceleration.MaxGain, $"too high at {i * 0.01}");
            previous = gain;
        }
    }

    [Fact]
    public void The_gain_changes_smoothly()
    {
        // No step anywhere: a change of 0.001 units/ms never changes the gain by more than 0.005.
        for (int i = 0; i < 5000; i++)
        {
            double step = PointerAcceleration.Gain((i + 1) * 0.001) - PointerAcceleration.Gain(i * 0.001);

            Assert.InRange(step, 0, 0.005);
        }
    }

    [Fact]
    public void The_gain_starts_flat_so_precise_movement_is_one_to_one()
    {
        Assert.InRange(PointerAcceleration.Gain(0.01), 1.0, 1.002);
        Assert.InRange(PointerAcceleration.Gain(0.05), 1.0, 1.03);
    }

    [Fact]
    public void The_gain_never_exceeds_the_maximum()
    {
        Assert.InRange(PointerAcceleration.Gain(1e6), 3.99, PointerAcceleration.MaxGain);
        Assert.Equal(PointerAcceleration.MaxGain, PointerAcceleration.Gain(double.PositiveInfinity));
    }
}
