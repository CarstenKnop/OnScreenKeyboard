namespace OnScreenKeyboard.Core.Input;

/// <summary>
/// Finds the values of a pen or touch screen whose range WPF cannot work with.
/// </summary>
/// <remarks>
/// Every pen and touch screen tells Windows which values it reports (position, pressure, tilt, a serial number) and
/// the range of each, once as plain numbers (logical) and once in real units (physical). WPF divides the two sizes
/// to get a resolution, in 32-bit arithmetic. The pen of some laptops reports its serial number with the range
/// -2147483648 to 2147483647: the size of that range does not fit, comes out as -1, and WPF throws an exception
/// about a negative resolution. It does so at the first touch, while it sets up all devices, so not only the pen but
/// the touch screen too stays unusable, and the keyboard ended as soon as a finger touched it.
/// </remarks>
public static class DeviceRange
{
    /// <summary>The bits of a value's unit exponent that hold the exponent.</summary>
    public const uint ExponentMask = 0xF;

    /// <summary>True when WPF gets a negative resolution out of these ranges, and throws.</summary>
    /// <param name="logicalMin">The lowest number the device reports.</param>
    /// <param name="logicalMax">The highest number the device reports.</param>
    /// <param name="physicalMin">The lowest number in real units.</param>
    /// <param name="physicalMax">The highest number in real units.</param>
    public static bool HasNegativeResolution(int logicalMin, int logicalMax, int physicalMin, int physicalMax) =>
        // The same arithmetic as WPF's, overflow included. Without a physical size WPF uses a default instead.
        unchecked(physicalMax - physicalMin) > 0 && unchecked(logicalMax - logicalMin) < 0;
}
