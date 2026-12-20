namespace OnScreenKeyboard.Touchpad;

/// <summary>
/// The part of the screen a virtual touchpad covers, in screen pixels, and the arithmetic between a finger on the
/// screen and a position on that touchpad.
/// </summary>
/// <remarks>
/// <para>
/// The touchpad is larger than the pad that is drawn: it reaches one pad width beyond it on the left and the
/// right and one pad height above and below. A finger that came down on the pad and slides off it keeps moving
/// the pointer, and the drawn pad lies in the middle of the touchpad, away from the edges, where Windows may
/// treat a touch as a resting palm.
/// </para>
/// <para>
/// One count is one screen pixel. How fast the pointer goes follows from the size the touchpad claims to have:
/// Windows' touchpad engine works in real distances.
/// </para>
/// </remarks>
/// <param name="Left">The left edge on the screen.</param>
/// <param name="Top">The top edge on the screen.</param>
/// <param name="Width">The width in pixels, which is the largest horizontal position.</param>
/// <param name="Height">The height in pixels, which is the largest vertical position.</param>
public readonly record struct VirtualTouchpadArea(int Left, int Top, int Width, int Height)
{
    /// <summary>
    /// What Windows' own on-screen touchpad claims: 5.25 inches for 400 device-independent pixels, so about 1.3
    /// times the size it is drawn at on a screen of normal density.
    /// </summary>
    public const double HundredthsOfInchPerDip = 525.0 / 400.0;

    /// <summary>The touchpad around a pad that is drawn at the given place on the screen.</summary>
    public static VirtualTouchpadArea Around(int padLeft, int padTop, int padWidth, int padHeight)
    {
        int width = Math.Max(1, padWidth);
        int height = Math.Max(1, padHeight);
        return new VirtualTouchpadArea(padLeft - width, padTop - height, 3 * width, 3 * height);
    }

    /// <summary>The horizontal position of a finger at a screen coordinate; outside the touchpad, its nearest edge.</summary>
    public int X(double screenX) => Position(screenX, Left, Width);

    /// <summary>The vertical position of a finger at a screen coordinate; outside the touchpad, its nearest edge.</summary>
    public int Y(double screenY) => Position(screenY, Top, Height);

    /// <summary>
    /// The size a stretch of the touchpad claims to have, in hundredths of an inch.
    /// </summary>
    /// <param name="pixels">The stretch in screen pixels.</param>
    /// <param name="pixelsPerDip">The screen's scaling: 1 at 100 %, 2 at 200 %.</param>
    /// <param name="speed">
    /// The user's pointer speed, 1 for normal: at 1 the stretch claims what Windows' own on-screen touchpad claims
    /// for it, and the pointer moves as it does there. A larger claim makes the pointer faster.
    /// </param>
    public static int HundredthsOfInch(int pixels, double pixelsPerDip, double speed)
    {
        double scale = pixelsPerDip is >= 0.5 and <= 10 ? pixelsPerDip : 1;
        double factor = double.IsFinite(speed) && speed > 0 ? Math.Clamp(speed, 0.25, 4) : 1;
        return (int)Math.Clamp(Math.Round(Math.Max(1, pixels) / scale * HundredthsOfInchPerDip * factor), 1, 1_000_000);
    }

    private static int Position(double screen, int start, int size)
    {
        if (double.IsNaN(screen))
        {
            return 0;
        }

        return (int)Math.Clamp(Math.Round(screen) - start, 0, Math.Max(1, size));
    }
}
