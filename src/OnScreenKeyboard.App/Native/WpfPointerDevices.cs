using System.Reflection;
using System.Windows.Input;
using OnScreenKeyboard.Core.Input;
using static OnScreenKeyboard.App.Native.NativeMethods;

namespace OnScreenKeyboard.App.Native;

/// <summary>
/// Keeps WPF from failing on a pen that reports a value with a range too large for it (see <see cref="DeviceRange"/>).
/// </summary>
/// <remarks>
/// WPF offers no setting for this, so its own table is changed: it lists the unit exponents WPF knows, and for a value
/// with an exponent that is not in it WPF uses a default resolution instead of calculating one. Only the exponents of
/// values WPF would fail on are taken out, so on a PC without such a pen nothing changes. Other values with the same
/// exponent get their default resolution too; the keyboard uses none of those.
/// </remarks>
internal static class WpfPointerDevices
{
    /// <summary>
    /// Looks at the devices that are there now. To be called before WPF receives any input. A pen that is plugged in
    /// later is not covered.
    /// </summary>
    public static void AvoidNegativeResolutions()
    {
        HashSet<byte> exponents = FailingExponents();
        if (exponents.Count == 0)
        {
            return;
        }

        // The runtime is part of the installed keyboard, so the table is there. Should a later version of WPF have
        // another one, or have the fault mended, the keyboard starts as before.
        object? table = typeof(Stylus).Assembly
            .GetType("System.Windows.Input.StylusPointer.PointerStylusPointPropertyInfoHelper")?
            .GetField("_hidExponentMap", BindingFlags.Static | BindingFlags.NonPublic)?
            .GetValue(null);
        if (table is IDictionary<byte, short> known)
        {
            foreach (byte exponent in exponents)
            {
                known.Remove(exponent);
            }
        }
    }

    /// <summary>The unit exponents of the values WPF would fail on.</summary>
    private static HashSet<byte> FailingExponents()
    {
        var exponents = new HashSet<byte>();
        uint deviceCount = 0;
        if (!GetPointerDevices(ref deviceCount, null) || deviceCount == 0)
        {
            return exponents;
        }

        var devices = new POINTER_DEVICE_INFO[deviceCount];
        if (!GetPointerDevices(ref deviceCount, devices))
        {
            return exponents;
        }

        foreach (POINTER_DEVICE_INFO device in devices)
        {
            uint propertyCount = 0;
            if (!GetPointerDeviceProperties(device.device, ref propertyCount, null) || propertyCount == 0)
            {
                continue;
            }

            var properties = new POINTER_DEVICE_PROPERTY[propertyCount];
            if (!GetPointerDeviceProperties(device.device, ref propertyCount, properties))
            {
                continue;
            }

            foreach (POINTER_DEVICE_PROPERTY property in properties)
            {
                if (DeviceRange.HasNegativeResolution(property.logicalMin, property.logicalMax, property.physicalMin, property.physicalMax))
                {
                    exponents.Add((byte)(property.unitExponent & DeviceRange.ExponentMask));
                }
            }
        }

        return exponents;
    }
}
