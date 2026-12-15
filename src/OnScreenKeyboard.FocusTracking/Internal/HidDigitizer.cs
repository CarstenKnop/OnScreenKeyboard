using System.Runtime.InteropServices;
using OnScreenKeyboard.FocusTracking.Interop;

namespace OnScreenKeyboard.FocusTracking.Internal;

/// <summary>Reads the contacts in the input reports of one device: <see cref="HidDigitizer"/>, or a stand-in in the probe tool's self-test.</summary>
internal unsafe interface IContactReader
{
    /// <summary>True for a pen, false for a touch screen.</summary>
    bool IsPen { get; }

    /// <summary>Reads one input report.</summary>
    /// <param name="report">The report, starting with the report id when the device uses report ids.</param>
    /// <param name="length">The report length in bytes.</param>
    /// <param name="now">The current time.</param>
    /// <param name="contacts">Receives the valid contacts of the report.</param>
    /// <param name="allLifted">True when the report completes a frame in which no contact touches the surface.</param>
    /// <returns>False when the report is not a contact report of this device (another report id).</returns>
    bool TryParse(byte* report, uint length, TimeSpan now, List<ContactSample> contacts, out bool allLifted);
}

/// <summary>
/// Reads the input reports of one touch screen or pen digitizer with the HID parser: which contacts
/// are on the surface and, where the device can be mapped to a display, where. Used on one thread.
/// </summary>
/// <remarks>
/// A touch screen report holds a fixed number of contact slots (one HID logical collection each)
/// and a contact count. With more contacts than slots the device spreads one frame over several
/// reports ("hybrid mode"): the first carries the count of the whole frame, the others carry 0.
/// A pen report holds one slot and no count.
/// </remarks>
internal sealed unsafe class HidDigitizer : IContactReader, IDisposable
{
    /// <summary>How long a display mapping is trusted before it is looked up again (rotation, docking).</summary>
    private static readonly TimeSpan DisplayRefreshInterval = TimeSpan.FromSeconds(2);

    private const int MaxUsagesPerSlot = 16;
    private const int MaxFrameContacts = 256;

    private readonly nint _device;
    private readonly ContactSlot[] _slots;
    private readonly bool _hasContactCount;
    private readonly ushort _contactCountLink;

    private void* _preparsed;
    private int _frameRemaining;
    private bool _frameAnyDown;
    private bool _anyDown;
    private DisplayMapping? _display;
    private TimeSpan? _displayChecked;

    private HidDigitizer(nint device, void* preparsed, bool isPen, ContactSlot[] slots, bool hasContactCount, ushort contactCountLink)
    {
        _device = device;
        _preparsed = preparsed;
        IsPen = isPen;
        _slots = slots;
        _hasContactCount = hasContactCount;
        _contactCountLink = contactCountLink;
    }

    /// <summary>True for a pen (top-level usage 0x02), false for a touch screen (0x04).</summary>
    public bool IsPen { get; }

    /// <summary>How many contacts one input report can hold.</summary>
    public int ContactSlots => _slots.Length;

    /// <summary>The report descriptor has a contact count (touch screens do, pens do not).</summary>
    public bool HasContactCount => _hasContactCount;

    /// <summary>Every slot has X and Y with a usable logical range.</summary>
    public bool HasCoordinates
    {
        get
        {
            foreach (ContactSlot slot in _slots)
            {
                if (!slot.HasPosition)
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <summary>Loads the preparsed data of a raw input device and finds its contact slots.</summary>
    /// <param name="device">The raw input device handle.</param>
    /// <returns>The reader, or null when the device has no tip switch the HID parser can find.</returns>
    public static HidDigitizer? TryCreate(nint device)
    {
        uint size = 0;
        if (device == 0 || User32.GetRawInputDeviceInfoW(device, User32.RIDI_PREPARSEDDATA, null, ref size) != 0 || size == 0)
        {
            return null;
        }

        void* preparsed = NativeMemory.Alloc(size);
        HidDigitizer? digitizer = null;
        try
        {
            uint copied = User32.GetRawInputDeviceInfoW(device, User32.RIDI_PREPARSEDDATA, preparsed, ref size);
            if (copied != 0 && copied != uint.MaxValue)
            {
                digitizer = Create(device, preparsed);
            }
        }
        finally
        {
            if (digitizer is null)
            {
                NativeMemory.Free(preparsed);
            }
        }

        return digitizer;
    }

    /// <summary>Reads one input report.</summary>
    /// <param name="report">The report, starting with the report id when the device uses report ids.</param>
    /// <param name="length">The report length in bytes.</param>
    /// <param name="now">The current time.</param>
    /// <param name="contacts">Receives the valid contacts of the report.</param>
    /// <param name="allLifted">True when the report completes a frame in which no contact touches the surface.</param>
    /// <returns>False when the report is not a contact report of this device (another report id).</returns>
    public bool TryParse(byte* report, uint length, TimeSpan now, List<ContactSample> contacts, out bool allLifted)
    {
        contacts.Clear();
        allLifted = false;
        if (_preparsed is null)
        {
            return false;
        }

        if (!_anyDown && (_displayChecked is not { } last || now - last >= DisplayRefreshInterval))
        {
            _displayChecked = now;
            _display = TouchDevices.FindDisplay(_device);
        }

        int valid = _slots.Length;
        if (_hasContactCount)
        {
            int status = Hid.HidP_GetUsageValue(
                Hid.HidP_Input, Hid.PageDigitizer, _contactCountLink, Hid.UsageContactCount, out uint count, _preparsed, report, length);
            if (status != Hid.HIDP_STATUS_SUCCESS)
            {
                return false;
            }

            if (count > 0)
            {
                _frameRemaining = (int)Math.Min(count, MaxFrameContacts);
                _frameAnyDown = false;
            }

            valid = Math.Min(valid, _frameRemaining);
            _frameRemaining -= valid;
        }
        else
        {
            _frameAnyDown = false;
        }

        ushort* usages = stackalloc ushort[MaxUsagesPerSlot];
        bool readAny = false;
        for (int i = 0; i < valid; i++)
        {
            ref readonly ContactSlot slot = ref _slots[i];
            uint usageCount = MaxUsagesPerSlot;
            if (Hid.HidP_GetUsages(Hid.HidP_Input, Hid.PageDigitizer, slot.Link, usages, ref usageCount, _preparsed, report, length)
                != Hid.HIDP_STATUS_SUCCESS)
            {
                continue;
            }

            readAny = true;
            bool tip = false;
            bool confident = !slot.HasConfidence;
            for (uint u = 0; u < usageCount; u++)
            {
                tip |= usages[u] is Hid.UsageTipSwitch or Hid.UsageEraser;
                confident |= usages[u] == Hid.UsageConfidence;
            }

            // A contact the device marks as not confident is a palm or an accidental touch; Windows ignores it too.
            bool down = tip && confident;

            uint id = (uint)i;
            if (slot.HasContactId
                && Hid.HidP_GetUsageValue(Hid.HidP_Input, Hid.PageDigitizer, slot.Link, Hid.UsageContactId, out id, _preparsed, report, length)
                    != Hid.HIDP_STATUS_SUCCESS)
            {
                continue;
            }

            ScreenPoint? position = null;
            ScreenPoint? motion = null;
            if (down && slot.HasPosition && _display is { } display
                && Hid.HidP_GetUsageValue(Hid.HidP_Input, Hid.PageGenericDesktop, slot.Link, Hid.UsageX, out uint x, _preparsed, report, length)
                    == Hid.HIDP_STATUS_SUCCESS
                && Hid.HidP_GetUsageValue(Hid.HidP_Input, Hid.PageGenericDesktop, slot.Link, Hid.UsageY, out uint y, _preparsed, report, length)
                    == Hid.HIDP_STATUS_SUCCESS)
            {
                position = slot.Map(display, x, y);
                motion = slot.Motion(display, x, y);
            }

            contacts.Add(new ContactSample(id, down, position, motion));
            _frameAnyDown |= down;
        }

        if (valid > 0 && !readAny)
        {
            return false;
        }

        bool frameComplete = !_hasContactCount || _frameRemaining == 0;
        allLifted = frameComplete && !_frameAnyDown;
        if (frameComplete)
        {
            _anyDown = _frameAnyDown;
        }

        return true;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_preparsed is not null)
        {
            NativeMemory.Free(_preparsed);
            _preparsed = null;
        }
    }

    private static HidDigitizer? Create(nint device, void* preparsed)
    {
        if (Hid.HidP_GetCaps(preparsed, out HIDP_CAPS caps) != Hid.HIDP_STATUS_SUCCESS
            || caps.UsagePage != Hid.PageDigitizer
            || caps.NumberInputButtonCaps == 0)
        {
            return null;
        }

        HIDP_BUTTON_CAPS[] buttons = new HIDP_BUTTON_CAPS[caps.NumberInputButtonCaps];
        ushort buttonCount = caps.NumberInputButtonCaps;
        fixed (HIDP_BUTTON_CAPS* first = buttons)
        {
            if (Hid.HidP_GetButtonCaps(Hid.HidP_Input, first, ref buttonCount, preparsed) != Hid.HIDP_STATUS_SUCCESS)
            {
                return null;
            }
        }

        HIDP_VALUE_CAPS[] values = new HIDP_VALUE_CAPS[caps.NumberInputValueCaps];
        ushort valueCount = caps.NumberInputValueCaps;
        if (valueCount > 0)
        {
            fixed (HIDP_VALUE_CAPS* first = values)
            {
                if (Hid.HidP_GetValueCaps(Hid.HidP_Input, first, ref valueCount, preparsed) != Hid.HIDP_STATUS_SUCCESS)
                {
                    valueCount = 0;
                }
            }
        }

        // Every logical collection with a tip switch is one contact slot. The parser may list the
        // capabilities in any order; the slots of a report are filled in collection order.
        SortedSet<ushort> links = [];
        HashSet<ushort> confidenceLinks = [];
        for (int i = 0; i < buttonCount; i++)
        {
            if (buttons[i].UsagePage != Hid.PageDigitizer)
            {
                continue;
            }

            if (buttons[i].Covers(Hid.UsageTipSwitch))
            {
                links.Add(buttons[i].LinkCollection);
            }

            if (buttons[i].Covers(Hid.UsageConfidence))
            {
                confidenceLinks.Add(buttons[i].LinkCollection);
            }
        }

        if (links.Count == 0)
        {
            return null;
        }

        ReadOnlySpan<HIDP_VALUE_CAPS> valueCaps = values.AsSpan(0, valueCount);
        List<ContactSlot> slots = [];
        foreach (ushort link in links)
        {
            bool hasContactId = Find(valueCaps, Hid.PageDigitizer, Hid.UsageContactId, link) is not null;
            HIDP_VALUE_CAPS? x = Find(valueCaps, Hid.PageGenericDesktop, Hid.UsageX, link);
            HIDP_VALUE_CAPS? y = Find(valueCaps, Hid.PageGenericDesktop, Hid.UsageY, link);
            slots.Add(new ContactSlot(
                link,
                hasContactId,
                confidenceLinks.Contains(link),
                x?.LogicalMin ?? 0,
                x?.LogicalMax ?? 0,
                y?.LogicalMin ?? 0,
                y?.LogicalMax ?? 0));
        }

        HIDP_VALUE_CAPS? contactCount = Find(valueCaps, Hid.PageDigitizer, Hid.UsageContactCount, null);
        return new HidDigitizer(
            device,
            preparsed,
            caps.Usage == Hid.UsagePen,
            [.. slots],
            contactCount is not null,
            contactCount?.LinkCollection ?? 0);
    }

    private static HIDP_VALUE_CAPS? Find(ReadOnlySpan<HIDP_VALUE_CAPS> caps, ushort page, ushort usage, ushort? link)
    {
        foreach (ref readonly HIDP_VALUE_CAPS cap in caps)
        {
            if (cap.UsagePage == page && cap.Covers(usage) && (link is null || cap.LinkCollection == link))
            {
                return cap;
            }
        }

        return null;
    }

    /// <summary>One contact of a report: a HID logical collection with a tip switch.</summary>
    /// <param name="Link">The link collection index the HID parser addresses the slot by.</param>
    /// <param name="HasContactId">The slot reports a contact identifier (touch screens do, pens do not).</param>
    /// <param name="HasConfidence">The slot reports the confidence bit that tells fingers from palms.</param>
    /// <param name="XMin">Logical minimum of X.</param>
    /// <param name="XMax">Logical maximum of X.</param>
    /// <param name="YMin">Logical minimum of Y.</param>
    /// <param name="YMax">Logical maximum of Y.</param>
    internal readonly record struct ContactSlot(ushort Link, bool HasContactId, bool HasConfidence, int XMin, int XMax, int YMin, int YMax)
    {
        /// <summary>True when X and Y exist with an unsigned, non-empty logical range.</summary>
        public bool HasPosition => XMin >= 0 && YMin >= 0 && XMax > XMin && YMax > YMin;

        /// <summary>
        /// Maps a logical position to the screen. Only for a display that is not rotated or is upside
        /// down; for a quarter turn the result is null and the watcher falls back to the cursor.
        /// </summary>
        public ScreenPoint? Map(DisplayMapping display, uint x, uint y)
        {
            if (!display.AxesAligned)
            {
                return null;
            }

            ScreenRect bounds = display.Bounds;
            long px = Scale(x, XMin, XMax, bounds.Width);
            long py = Scale(y, YMin, YMax, bounds.Height);
            if (display.Orientation == User32.DISPLAYCONFIG_ROTATION_ROTATE180)
            {
                px = bounds.Width - 1 - px;
                py = bounds.Height - 1 - py;
            }

            return new ScreenPoint(bounds.X + (int)px, bounds.Y + (int)py);
        }

        /// <summary>The position in pixels along the device's own axes: distances are right in every orientation.</summary>
        public ScreenPoint Motion(DisplayMapping display, uint x, uint y) =>
            new((int)Scale(x, XMin, XMax, display.NativeWidth), (int)Scale(y, YMin, YMax, display.NativeHeight));

        private static long Scale(uint value, int min, int max, int pixels)
        {
            long range = (long)max - min;
            long offset = Math.Clamp(value - min, 0, range);
            return offset * Math.Max(pixels - 1, 0) / range;
        }
    }
}
