namespace OnScreenKeyboard.Touchpad;

/// <summary>
/// The arithmetic between a touch screen's pixels and the units of <see cref="TouchpadGestureEngine"/>, and
/// between a screen position and the scale Windows uses for absolute mouse input.
/// </summary>
/// <remarks>
/// The engine's limits are meant physically: a tap may wobble about 2.5 mm, a fingertip that travels 130 mm a
/// second is moving fast. Its input unit is therefore 1/96 inch of real finger travel, not a
/// device-independent pixel: on a small, dense screen (13 inches at 3840 pixels, shown at 200 %) a
/// device-independent pixel is only 0.15 mm, and limits counted in those would be 1.7 times too tight.
/// </remarks>
public static class PadGeometry
{
    /// <summary>The units of real finger travel in one inch.</summary>
    public const double UnitsPerInch = 96.0;

    /// <summary>
    /// How many engine units one screen pixel of finger travel is.
    /// </summary>
    /// <param name="physicalDpi">
    /// The pixels per inch of the panel as the monitor reports its size (MDT_RAW_DPI), or 0 when unknown.
    /// </param>
    /// <param name="effectiveDpi">The pixels per inch Windows scales the screen for (96 at 100 %).</param>
    /// <returns>
    /// 96 divided by the physical pixels per inch. The physical value is used only when it is plausible next to
    /// the scaling the user runs the screen at (between 0.6 and 2.5 times the effective value): monitors may
    /// report no size or a made-up one, and a projector or TV has no meaningful size. Otherwise the effective
    /// value is used, which is right for a screen whose scaling matches its density.
    /// </returns>
    public static double UnitsPerPixel(double physicalDpi, double effectiveDpi)
    {
        double effective = effectiveDpi is >= 48 and <= 960 ? effectiveDpi : UnitsPerInch;
        bool plausible = physicalDpi >= effective * 0.6 && physicalDpi <= effective * 2.5;
        return UnitsPerInch / (plausible ? physicalDpi : effective);
    }

    /// <summary>
    /// Converts a pixel coordinate to the 0..65535 scale of absolute mouse input (MOUSEEVENTF_ABSOLUTE with
    /// MOUSEEVENTF_VIRTUALDESK), so that Windows maps it back to exactly that pixel.
    /// </summary>
    /// <param name="pixel">The coordinate on the virtual desktop.</param>
    /// <param name="origin">Where the virtual desktop starts on that axis (it is negative with a monitor to the left or above).</param>
    /// <param name="size">The size of the virtual desktop on that axis, in pixels.</param>
    /// <returns>The scaled coordinate; a pixel outside the desktop gives its nearest edge.</returns>
    /// <remarks>
    /// Windows turns the scaled value n into the pixel <c>origin + floor(n * size / 65536)</c>. The smallest n
    /// that reaches a pixel is therefore <c>ceil((pixel - origin) * 65536 / size)</c>. Unlike a relative
    /// movement, an absolute one is not changed by the user's mouse speed and "enhance pointer precision".
    /// </remarks>
    public static int ToAbsolute(int pixel, int origin, int size)
    {
        if (size <= 0)
        {
            return 0;
        }

        long offset = Math.Clamp((long)pixel - origin, 0, size - 1);
        long scaled = ((offset * 65536) + size - 1) / size;
        return (int)Math.Clamp(scaled, 0, 65535);
    }
}
