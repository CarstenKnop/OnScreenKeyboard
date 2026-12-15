using OnScreenKeyboard.FocusTracking.Interop;

namespace OnScreenKeyboard.FocusTracking.Internal;

/// <summary>The display a digitizer is mapped to and how the desktop is rotated on it.</summary>
/// <param name="Bounds">The display rectangle in physical screen pixels (as the desktop is currently oriented).</param>
/// <param name="Orientation">A DISPLAYCONFIG_ROTATION value: 1 none, 2 a quarter turn, 3 upside down, 4 three quarters.</param>
internal readonly record struct DisplayMapping(ScreenRect Bounds, uint Orientation)
{
    /// <summary>True when the device axes run along the screen axes (not rotated, or upside down).</summary>
    public bool AxesAligned =>
        Orientation is User32.DISPLAYCONFIG_ROTATION_IDENTITY or User32.DISPLAYCONFIG_ROTATION_ROTATE180;

    /// <summary>The display size in pixels along the device's X axis.</summary>
    public int NativeWidth => AxesAligned ? Bounds.Width : Bounds.Height;

    /// <summary>The display size in pixels along the device's Y axis.</summary>
    public int NativeHeight => AxesAligned ? Bounds.Height : Bounds.Width;
}

/// <summary>Finds the touch screens and pens of the system and the displays they are mapped to.</summary>
internal static unsafe class TouchDevices
{
    /// <summary>Lists the touch screen and pen digitizers Raw Input knows. Never throws.</summary>
    public static IReadOnlyList<TouchDeviceInfo> Enumerate()
    {
        uint entrySize = (uint)sizeof(RAWINPUTDEVICELIST);
        uint count = 0;
        if (User32.GetRawInputDeviceList(null, ref count, entrySize) == uint.MaxValue || count == 0)
        {
            return [];
        }

        RAWINPUTDEVICELIST[] entries = new RAWINPUTDEVICELIST[count];
        uint written;
        fixed (RAWINPUTDEVICELIST* first = entries)
        {
            written = User32.GetRawInputDeviceList(first, ref count, entrySize);
        }

        if (written == uint.MaxValue)
        {
            return [];
        }

        // A thread that is not DPI aware would get the display rectangles in scaled coordinates.
        nint previousContext = User32.SetThreadDpiAwarenessContext(User32.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        try
        {
            List<TouchDeviceInfo> devices = [];
            for (int i = 0; i < Math.Min(written, entries.Length); i++)
            {
                if (entries[i].dwType == User32.RIM_TYPEHID && Describe(entries[i].hDevice) is { } device)
                {
                    devices.Add(device);
                }
            }

            return devices;
        }
        finally
        {
            if (previousContext != 0)
            {
                User32.SetThreadDpiAwarenessContext(previousContext);
            }
        }
    }

    /// <summary>Finds the display a digitizer is mapped to.</summary>
    /// <param name="device">The raw input device handle, which is also the pointer device handle.</param>
    /// <returns>
    /// The display in physical pixels (for a per-monitor DPI aware thread) and its rotation, or null when
    /// the system does not list the device as a pointer device mapped to a display.
    /// </returns>
    public static DisplayMapping? FindDisplay(nint device)
    {
        uint count = 0;
        if (device == 0 || !User32.GetPointerDevices(ref count, null) || count == 0)
        {
            return null;
        }

        POINTER_DEVICE_INFO[] infos = new POINTER_DEVICE_INFO[count];
        fixed (POINTER_DEVICE_INFO* first = infos)
        {
            if (!User32.GetPointerDevices(ref count, first))
            {
                return null;
            }
        }

        for (int i = 0; i < Math.Min(count, infos.Length); i++)
        {
            if (infos[i].device != device)
            {
                continue;
            }

            uint orientation = infos[i].displayOrientation;
            if (orientation is < User32.DISPLAYCONFIG_ROTATION_IDENTITY or > User32.DISPLAYCONFIG_ROTATION_ROTATE270)
            {
                return null;
            }

            return User32.GetPointerDeviceRects(device, out _, out RECT display) && display.ToScreenRect() is { } bounds
                ? new DisplayMapping(bounds, orientation)
                : null;
        }

        return null;
    }

    private static TouchDeviceInfo? Describe(nint device)
    {
        RID_DEVICE_INFO info = new() { cbSize = (uint)sizeof(RID_DEVICE_INFO) };
        uint size = info.cbSize;
        uint copied = User32.GetRawInputDeviceInfoW(device, User32.RIDI_DEVICEINFO, &info, ref size);
        if (copied == 0 || copied == uint.MaxValue
            || info.usUsagePage != Hid.PageDigitizer
            || info.usUsage is not (Hid.UsageTouchScreen or Hid.UsagePen))
        {
            return null;
        }

        using HidDigitizer? digitizer = HidDigitizer.TryCreate(device);
        DisplayMapping? display = FindDisplay(device);
        return new TouchDeviceInfo(
            device,
            info.usUsage == Hid.UsagePen,
            DevicePath(device),
            (int)info.dwVendorId,
            (int)info.dwProductId,
            digitizer?.ContactSlots ?? 0,
            digitizer?.HasContactCount ?? false,
            digitizer is { HasCoordinates: true } && display is { AxesAligned: true },
            display?.Bounds);
    }

    private static string DevicePath(nint device)
    {
        uint length = 0;
        if (User32.GetRawInputDeviceInfoW(device, User32.RIDI_DEVICENAME, null, ref length) != 0 || length == 0 || length > 4096)
        {
            return string.Empty;
        }

        char[] buffer = new char[length];
        fixed (char* first = buffer)
        {
            uint copied = User32.GetRawInputDeviceInfoW(device, User32.RIDI_DEVICENAME, first, ref length);
            return copied == 0 || copied == uint.MaxValue
                ? string.Empty
                : new string(first, 0, (int)Math.Min(copied, (uint)buffer.Length)).TrimEnd('\0');
        }
    }
}
