namespace OnScreenKeyboard.Touchpad;

/// <summary>
/// User-adjustable behaviour of <see cref="TouchpadGestureEngine"/>.
/// </summary>
/// <remarks>
/// The engine keeps a reference to the instance it was constructed with and reads the values on
/// every event, so a change takes effect immediately, also in the middle of a gesture. Values that
/// are negative or not a number are treated as zero.
/// </remarks>
public sealed class TouchpadSettings
{
    /// <summary>
    /// Pointer speed multiplier. At 1.0, with <see cref="Acceleration"/> off, one input unit of
    /// finger travel moves the pointer by one count.
    /// </summary>
    public double Speed { get; set; } = 1.0;

    /// <summary>
    /// When <see langword="true"/>, a faster finger gives disproportionately more pointer travel,
    /// following the curve of <see cref="PointerAcceleration.Gain"/>.
    /// </summary>
    public bool Acceleration { get; set; } = true;

    /// <summary>
    /// When <see langword="true"/>, a one-finger tap is a left click, a two-finger tap is a right
    /// click and a tap followed by a touch that stays down is a drag. When <see langword="false"/>
    /// the engine never presses a button; a drag that is already in progress when it is turned off
    /// still releases the left button when its finger lifts.
    /// </summary>
    public bool TapToClick { get; set; } = true;

    /// <summary>
    /// When <see langword="true"/>, the content follows the fingers as on a touchscreen: fingers
    /// moving down give a positive vertical wheel delta, fingers moving right give a negative
    /// horizontal wheel delta. When <see langword="false"/> both signs are reversed (traditional
    /// wheel direction).
    /// </summary>
    public bool NaturalScrolling { get; set; } = true;

    /// <summary>
    /// Scroll speed multiplier applied on top of <see cref="TouchpadGestureEngine.WheelDeltaPerUnit"/>.
    /// </summary>
    public double ScrollSpeed { get; set; } = 1.0;

    /// <summary>
    /// The longest time, in milliseconds, a contact may stay down and still count as a tap. A new
    /// contact that stays down longer starts moving the pointer even without travel.
    /// </summary>
    public int TapMaxDurationMs { get; set; } = 200;

    /// <summary>
    /// The longest travel, in input units (the host passes device-independent pixels), a contact
    /// may have and still count as a tap. Travel is the straight-line distance from where the
    /// contact landed; a contact that gets farther away than this is no longer a tap, even if it
    /// returns, and starts moving the pointer. At zero, any movement at all ends the tap.
    /// </summary>
    public double TapMaxTravel { get; set; } = 8;

    /// <summary>
    /// The longest pause, in milliseconds, between the end of a tap and the start of the next touch
    /// for that touch to begin a tap-and-drag when it stays down.
    /// </summary>
    public int DoubleTapWindowMs { get; set; } = 300;

    /// <summary>
    /// How late, in milliseconds, the pointer movement of a slowly moving finger is passed on. Movement that is
    /// still waiting when the finger lifts is dropped: a fingertip rolls off the surface as it lifts, which the
    /// surface reports as a quick movement of a few millimetres, and that must not move the pointer away from
    /// where it was aimed. A finger that moves faster than <see cref="LiftGuardSpeed"/> is not delayed. Zero
    /// turns the guard off.
    /// </summary>
    public int LiftGuardMs { get; set; } = 30;

    /// <summary>
    /// The smoothed finger speed, in input units per millisecond, below which <see cref="LiftGuardMs"/> applies.
    /// 0.35 is about 93 mm/s when the input unit is 1/96 inch.
    /// </summary>
    public double LiftGuardSpeed { get; set; } = 0.35;

    /// <summary>
    /// The longest travel, in input units, of a short one-finger touch that still counts as a tap although it
    /// got farther away than <see cref="TapMaxTravel"/>, as long as the touch has not moved the pointer or done
    /// anything else yet (its first movement was still waiting for <see cref="LiftGuardMs"/> when it lifted).
    /// Zero or anything not above <see cref="TapMaxTravel"/> forgives nothing.
    /// </summary>
    public double TapForgivenTravel { get; set; }
}
