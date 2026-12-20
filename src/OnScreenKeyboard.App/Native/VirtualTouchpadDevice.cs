using OnScreenKeyboard.Touchpad;
using static OnScreenKeyboard.App.Native.NativeMethods;

namespace OnScreenKeyboard.App.Native;

/// <summary>
/// A touchpad that exists for Windows only: the mouse pad reports its fingers to it, and Windows' own touchpad
/// engine moves the pointer, clicks and scrolls, the way it does for the touchpad of a laptop and for Windows' own
/// on-screen touchpad.
/// </summary>
/// <remarks>
/// The three functions behind it are in user32.dll but not documented; Windows' on-screen touchpad uses them
/// (see <see cref="VirtualTouchpadFrames"/>). A Windows that lacks them, or refuses, gives no device: the pad then
/// works the pointer itself.
/// </remarks>
internal sealed class VirtualTouchpadDevice : IDisposable
{
    private nint _handle;
    private INJECTION_VALUE[] _buffer = new INJECTION_VALUE[5 + (7 * VirtualTouchpadFrames.MaxContacts)];

    private VirtualTouchpadDevice(nint handle, bool scanTime)
    {
        _handle = handle;
        HasScanTime = scanTime;
    }

    /// <summary>Whether the frames of this device carry a scan time.</summary>
    public bool HasScanTime { get; }

    /// <summary>
    /// Registers the touchpad; null when this Windows cannot. First with a scan time, as hardware reports it, then
    /// as plainly as Windows' own pad.
    /// </summary>
    /// <param name="width">The largest horizontal position.</param>
    /// <param name="height">The largest vertical position.</param>
    /// <param name="widthHundredthsOfInch">The width the touchpad claims to have.</param>
    /// <param name="heightHundredthsOfInch">The height the touchpad claims to have.</param>
    /// <param name="monitor">The monitor the keyboard is on.</param>
    public static VirtualTouchpadDevice? TryCreate(int width, int height, int widthHundredthsOfInch, int heightHundredthsOfInch, nint monitor)
    {
        foreach (bool scanTime in (bool[])[true, false])
        {
            PadUsage[] usages = VirtualTouchpadFrames.Describe(width, height, widthHundredthsOfInch, heightHundredthsOfInch, scanTime);
            var properties = new INJECTION_PROPERTY[usages.Length];
            for (int i = 0; i < usages.Length; i++)
            {
                PadUsage usage = usages[i];
                properties[i] = new INJECTION_PROPERTY
                {
                    Collection = (ushort)usage.Collection,
                    UsagePage = (ushort)usage.UsagePage,
                    Usage = (ushort)usage.Usage,
                    LogicalMax = usage.LogicalMax,
                    Unit = (ushort)usage.Unit,
                    UnitExponent = (ushort)usage.UnitExponent,
                    One = 1,
                    PhysicalMax = usage.PhysicalMax,
                };
            }

            try
            {
                if (InitializeInputDeviceInjection(HID_PAGE_DIGITIZER, HID_USAGE_TOUCH_PAD, properties, (uint)properties.Length, monitor, 1, out nint handle)
                    && handle != 0)
                {
                    return new VirtualTouchpadDevice(handle, scanTime);
                }
            }
            catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
            {
                // A Windows without these functions.
                return null;
            }
        }

        return null;
    }

    /// <summary>
    /// Registers a touchpad and takes it away again at once; false when this Windows cannot. The first
    /// registration can take Windows half a second (measured: 541 ms once, 5 ms every time after), so the pad has
    /// this done on another thread before it registers its own.
    /// </summary>
    public static bool CanCreate(nint monitor)
    {
        using VirtualTouchpadDevice? device = TryCreate(400, 400, 525, 525, monitor);
        return device is not null;
    }

    /// <summary>Reports a frame. False when Windows did not take it (the device is of no use any more).</summary>
    public bool Send(PadValue[] frame)
    {
        if (_handle == 0)
        {
            return false;
        }

        if (frame.Length > _buffer.Length)
        {
            _buffer = new INJECTION_VALUE[frame.Length];
        }

        for (int i = 0; i < frame.Length; i++)
        {
            PadValue value = frame[i];
            _buffer[i] = new INJECTION_VALUE
            {
                UsagePage = (ushort)value.UsagePage,
                Usage = (ushort)value.Usage,
                Value = value.Value,
                Collection = (ushort)value.Collection,
            };
        }

        try
        {
            return InjectDeviceInput(_handle, _buffer, (uint)frame.Length);
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        nint handle = _handle;
        _handle = 0;
        if (handle == 0)
        {
            return;
        }

        try
        {
            RemoveInjectionDevice(handle);
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            // Nothing to remove then.
        }
    }
}
