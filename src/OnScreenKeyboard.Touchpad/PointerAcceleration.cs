namespace OnScreenKeyboard.Touchpad;

/// <summary>
/// The pointer acceleration curve of <see cref="TouchpadGestureEngine"/>: how much pointer travel
/// one unit of finger travel gives, depending on how fast the finger moves.
/// </summary>
/// <remarks>
/// <para>
/// The gain is <c>1 + (MaxGain - 1) * v² / (v² + HalfSpeed²)</c>, where <c>v</c> is the smoothed
/// finger speed in input units per millisecond. The curve is smooth and strictly increasing: it
/// starts at 1 with zero slope, so slow, precise movement is 1:1, passes the midpoint
/// <c>(1 + MaxGain) / 2</c> at <see cref="HalfSpeed"/> and levels off below <see cref="MaxGain"/>.
/// </para>
/// <para>
/// With the constants below and device-independent pixels as the input unit (96 per inch):
/// </para>
/// <list type="table">
/// <listheader><term>Finger speed</term><description>Gain</description></listheader>
/// <item><term>30 units/s (0.03 per ms, about 8 mm/s)</term><description>1.01</description></item>
/// <item><term>200 units/s (0.2 per ms, about 53 mm/s)</term><description>1.41</description></item>
/// <item><term>500 units/s (0.5 per ms, about 132 mm/s)</term><description>2.50</description></item>
/// <item><term>1000 units/s (1.0 per ms, about 265 mm/s)</term><description>3.40</description></item>
/// <item><term>2000 units/s (2.0 per ms, about 530 mm/s)</term><description>3.82</description></item>
/// </list>
/// <para>
/// The finger speed is an exponential moving average with a time constant of
/// <see cref="SpeedSmoothingMs"/>, so the gain does not flutter with the millisecond resolution of
/// the timestamps. The gap before a movement sample counts for at most
/// <see cref="MaxSampleIntervalMs"/>, so a finger that rested and then moves is not measured as slow.
/// </para>
/// </remarks>
public static class PointerAcceleration
{
    /// <summary>The gain the curve approaches at very high finger speed.</summary>
    public const double MaxGain = 4.0;

    /// <summary>
    /// The finger speed, in input units per millisecond, at which the gain is halfway between 1 and
    /// <see cref="MaxGain"/>. 0.5 is 500 device-independent pixels per second, about 132 mm/s.
    /// </summary>
    public const double HalfSpeed = 0.5;

    /// <summary>The time constant, in milliseconds, of the moving average that estimates the finger speed.</summary>
    public const double SpeedSmoothingMs = 25.0;

    /// <summary>
    /// The longest interval, in milliseconds, a single movement sample is spread over when the
    /// finger speed is estimated.
    /// </summary>
    public const double MaxSampleIntervalMs = 40.0;

    /// <summary>The highest finger speed, in input units per millisecond, the estimator reports.</summary>
    internal const double MaxSpeed = 50.0;

    /// <summary>Returns the pointer gain for a finger speed.</summary>
    /// <param name="speed">The finger speed in input units per millisecond.</param>
    /// <returns>
    /// A factor from 1 up to <see cref="MaxGain"/>. Speeds that are zero, negative or not a number give 1.
    /// </returns>
    public static double Gain(double speed)
    {
        if (!(speed > 0))
        {
            return 1.0;
        }

        double ratio = HalfSpeed / speed;
        return 1.0 + ((MaxGain - 1.0) / (1.0 + (ratio * ratio)));
    }
}
