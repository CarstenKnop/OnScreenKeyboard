namespace OnScreenKeyboard.FocusTracking;

/// <summary>
/// A touch screen or pen digitizer that Raw Input lists (GetRawInputDeviceList) and that
/// <see cref="TextFocusWatcher"/> listens to. For diagnostics.
/// </summary>
/// <param name="DeviceHandle">The raw input device handle; only meaningful in this process.</param>
/// <param name="IsPen">True for a pen (HID usage 0x0D/0x02), false for a touch screen (0x0D/0x04).</param>
/// <param name="DevicePath">The device interface path, for example <c>\\?\HID#VID_...</c>; may be empty.</param>
/// <param name="VendorId">The HID vendor id.</param>
/// <param name="ProductId">The HID product id.</param>
/// <param name="ContactSlots">
/// How many contacts one input report can hold according to the report descriptor, or 0 when the
/// descriptor could not be read. Such a device still counts as touched while it sends reports.
/// </param>
/// <param name="ReportsContactCount">The report descriptor contains a contact count.</param>
/// <param name="ReportsPosition">
/// True when contact positions are taken from the reports: the descriptor has X and Y, and the
/// display the digitizer is mapped to is not rotated by a quarter turn (landscape or upside down).
/// Otherwise the watcher falls back to the position of the system cursor, which follows the touch.
/// </param>
/// <param name="Display">
/// The display the digitizer is mapped to, in physical screen pixels, or null when the system
/// does not list the device as a pointer device.
/// </param>
public sealed record TouchDeviceInfo(
    nint DeviceHandle,
    bool IsPen,
    string DevicePath,
    int VendorId,
    int ProductId,
    int ContactSlots,
    bool ReportsContactCount,
    bool ReportsPosition,
    ScreenRect? Display);
