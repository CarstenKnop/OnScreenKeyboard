namespace OnScreenKeyboard.Touchpad;

/// <summary>
/// One touch contact that is currently down on the pad: where it is, how fast it moves, and whether
/// its movement is still held back.
/// </summary>
/// <remarks>
/// A contact starts out held, anchored where and when it landed. While it is held it produces no
/// pointer movement. The engine releases it once it has travelled far enough from the anchor or has
/// been down long enough, and may anchor it again later (when it is the finger that remains after a
/// two-finger gesture).
/// </remarks>
internal sealed class Contact
{
    private double _unmeasuredDistance;
    private long _speedTime;

    /// <summary>Creates a contact that is held and anchored at its landing point.</summary>
    /// <param name="id">The contact id given by the host.</param>
    /// <param name="x">The landing position, horizontal.</param>
    /// <param name="y">The landing position, vertical.</param>
    /// <param name="timeMs">The landing time in milliseconds.</param>
    public Contact(int id, double x, double y, long timeMs)
    {
        Id = id;
        X = x;
        Y = y;
        AnchorX = x;
        AnchorY = y;
        AnchorTime = timeMs;
        LandingX = x;
        LandingY = y;
        LandingTime = timeMs;
        Held = true;
        _speedTime = timeMs;
    }

    /// <summary>The contact id given by the host.</summary>
    public int Id { get; }

    /// <summary>The most recent horizontal position.</summary>
    public double X { get; private set; }

    /// <summary>The most recent vertical position.</summary>
    public double Y { get; private set; }

    /// <summary>The horizontal position the hold-back is measured from.</summary>
    public double AnchorX { get; private set; }

    /// <summary>The vertical position the hold-back is measured from.</summary>
    public double AnchorY { get; private set; }

    /// <summary>The time, in milliseconds, the hold-back is measured from.</summary>
    public long AnchorTime { get; private set; }

    /// <summary>The horizontal position where the contact landed.</summary>
    public double LandingX { get; }

    /// <summary>The vertical position where the contact landed.</summary>
    public double LandingY { get; }

    /// <summary>The time, in milliseconds, the contact landed.</summary>
    public long LandingTime { get; }

    /// <summary>The farthest the contact has been from where it landed.</summary>
    public double FarthestFromLanding { get; private set; }

    /// <summary>The smoothed speed as it was before the most recent movement.</summary>
    public double SpeedBeforeMove { get; private set; }

    /// <summary>Whether the movement of this contact is currently held back.</summary>
    public bool Held { get; private set; }

    /// <summary>The smoothed speed of the contact in input units per millisecond.</summary>
    public double Speed { get; private set; }

    /// <summary>The straight-line distance between the current position and the anchor.</summary>
    public double TravelFromAnchor => double.Hypot(X - AnchorX, Y - AnchorY);

    /// <summary>Records a movement of the finger and updates the speed estimate.</summary>
    /// <param name="x">The new horizontal position.</param>
    /// <param name="y">The new vertical position.</param>
    /// <param name="timeMs">The time of the movement in milliseconds.</param>
    public void MoveTo(double x, double y, long timeMs)
    {
        _unmeasuredDistance += double.Hypot(x - X, y - Y);
        X = x;
        Y = y;
        SpeedBeforeMove = Speed;
        FarthestFromLanding = Math.Max(FarthestFromLanding, double.Hypot(x - LandingX, y - LandingY));

        long elapsed = timeMs - _speedTime;
        if (elapsed < 0)
        {
            // The clock went backwards: measure the next sample from here.
            _speedTime = timeMs;
            return;
        }

        if (elapsed == 0)
        {
            // Several events in the same millisecond: their distance counts in the next sample.
            return;
        }

        double interval = Math.Min(elapsed, PointerAcceleration.MaxSampleIntervalMs);
        double sample = Math.Min(_unmeasuredDistance / interval, PointerAcceleration.MaxSpeed);
        double weight = 1.0 - Math.Exp(-elapsed / PointerAcceleration.SpeedSmoothingMs);
        Speed += weight * (sample - Speed);
        _unmeasuredDistance = 0;
        _speedTime = timeMs;
    }

    /// <summary>
    /// Places the contact at a new position that is not a movement of the finger: the distance does
    /// not count as travel and the speed estimate starts again from zero.
    /// </summary>
    /// <param name="x">The new horizontal position.</param>
    /// <param name="y">The new vertical position.</param>
    /// <param name="timeMs">The time in milliseconds.</param>
    public void Rebase(double x, double y, long timeMs)
    {
        X = x;
        Y = y;
        FarthestFromLanding = Math.Max(FarthestFromLanding, double.Hypot(x - LandingX, y - LandingY));
        Speed = 0;
        SpeedBeforeMove = 0;
        _unmeasuredDistance = 0;
        _speedTime = timeMs;
    }

    /// <summary>Holds the movement of this contact back again, anchored at its current position.</summary>
    /// <param name="timeMs">The time in milliseconds the new hold-back starts.</param>
    public void Hold(long timeMs)
    {
        AnchorX = X;
        AnchorY = Y;
        AnchorTime = timeMs;
        Held = true;
    }

    /// <summary>Ends the hold-back: from now on the movement of this contact counts.</summary>
    public void Release() => Held = false;
}
