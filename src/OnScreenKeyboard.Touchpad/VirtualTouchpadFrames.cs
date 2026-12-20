namespace OnScreenKeyboard.Touchpad;

/// <summary>
/// One entry of the description of a virtual touchpad: a value its frames carry, and the range of that value.
/// </summary>
/// <param name="Collection">0 for a value a frame has once, 1 for a value every finger has.</param>
/// <param name="UsagePage">The HID usage page.</param>
/// <param name="Usage">The HID usage.</param>
/// <param name="LogicalMax">The largest value; the smallest is 0.</param>
/// <param name="Unit">The HID unit code, 0 for none.</param>
/// <param name="UnitExponent">The HID unit exponent code.</param>
/// <param name="PhysicalMax">What the largest value stands for, in the unit.</param>
public readonly record struct PadUsage(int Collection, int UsagePage, int Usage, int LogicalMax, int Unit = 0, int UnitExponent = 0, int PhysicalMax = 0);

/// <summary>One value of a frame of a virtual touchpad.</summary>
/// <param name="UsagePage">The HID usage page.</param>
/// <param name="Usage">The HID usage.</param>
/// <param name="Value">The value.</param>
/// <param name="Collection">0 for a value the frame has once, otherwise the number of the finger in this frame, from 1.</param>
public readonly record struct PadValue(int UsagePage, int Usage, int Value, int Collection);

/// <summary>
/// The fingers and buttons of a virtual precision touchpad, and the frames that tell Windows about them.
/// </summary>
/// <remarks>
/// <para>
/// Windows' own on-screen touchpad does not move the pointer itself. It registers a touchpad that does not exist
/// as hardware and reports, frame by frame, where each finger is; Windows' touchpad engine then does everything
/// it does for a real touchpad: the pointer movement and its acceleration, taps, tap-and-drag, two-finger
/// scrolling and the multi-finger gestures, all with the user's touchpad settings. This class builds the same
/// description and the same frames as that pad (read from Windows 11, build 26300), plus the scan time a
/// hardware touchpad reports, so that frames which reach the program unevenly are still timed as the screen
/// measured them.
/// </para>
/// <para>
/// A frame holds the number of fingers, the three buttons, the scan time, and seven values for every finger. A
/// finger that lifted is reported once more, as no longer touching, and is gone from the next frame on. A
/// finger that no longer counts is reported without confidence until it has lifted.
/// </para>
/// </remarks>
public sealed class VirtualTouchpadFrames
{
    /// <summary>The most fingers a frame holds, as Windows' own pad declares.</summary>
    public const int MaxContacts = 10;

    /// <summary>The pressure Windows' own pad reports for every finger that touches.</summary>
    public const int Pressure = 100;

    private const int PageGenericDesktop = 0x01;
    private const int PageButton = 0x09;
    private const int PageDigitizer = 0x0D;
    private const int UsageX = 0x30;
    private const int UsageY = 0x31;
    private const int UsageTipPressure = 0x30;
    private const int UsageInRange = 0x32;
    private const int UsageTipSwitch = 0x42;
    private const int UsageConfidence = 0x47;
    private const int UsageContactId = 0x51;
    private const int UsageContactCount = 0x54;
    private const int UsageScanTime = 0x56;
    private const int UnitInch = 0x13;
    private const int ExponentHundredths = 0x0E;

    private readonly List<Finger> _fingers = [];
    private readonly bool _scanTime;
    private long _lastScanTime = long.MinValue;

    /// <summary>What is added to the times given, so that no frame is timed before the one that went out before it.</summary>
    private long _timeShift;

    /// <param name="scanTime">Whether the frames carry a scan time (the description must then have it too).</param>
    public VirtualTouchpadFrames(bool scanTime = true)
    {
        _scanTime = scanTime;
    }

    /// <summary>Whether the left button is held (the pad's own button, not a tap).</summary>
    public bool LeftButton { get; set; }

    /// <summary>Whether the right button is held.</summary>
    public bool RightButton { get; set; }

    /// <summary>The number of fingers that touch.</summary>
    public int ContactCount => _fingers.Count(finger => !finger.Lifted);

    /// <summary>True while a finger touches or a button is held.</summary>
    public bool AnythingDown => LeftButton || RightButton || ContactCount > 0;

    /// <summary>True when a finger lifted and Windows has not been told yet: a frame is owed.</summary>
    public bool LiftPending => _fingers.Exists(finger => finger.Lifted);

    /// <summary>
    /// The description of the touchpad: for 400 by 400 counts and 525 by 525 hundredths of an inch, without a
    /// scan time, exactly that of Windows' own on-screen pad.
    /// </summary>
    /// <param name="width">The largest horizontal position.</param>
    /// <param name="height">The largest vertical position.</param>
    /// <param name="widthHundredthsOfInch">The width the pad claims to have, in hundredths of an inch.</param>
    /// <param name="heightHundredthsOfInch">The height the pad claims to have, in hundredths of an inch.</param>
    /// <param name="scanTime">Whether frames carry a scan time.</param>
    public static PadUsage[] Describe(int width, int height, int widthHundredthsOfInch, int heightHundredthsOfInch, bool scanTime = true)
    {
        var usages = new List<PadUsage>
        {
            new(1, PageGenericDesktop, UsageX, Math.Max(1, width), UnitInch, ExponentHundredths, Math.Max(1, widthHundredthsOfInch)),
            new(1, PageGenericDesktop, UsageY, Math.Max(1, height), UnitInch, ExponentHundredths, Math.Max(1, heightHundredthsOfInch)),
            new(1, PageDigitizer, UsageTipSwitch, 1, PhysicalMax: 1),
            new(1, PageDigitizer, UsageInRange, 1, PhysicalMax: 1),
            new(1, PageDigitizer, UsageTipPressure, 1024),
            new(1, PageDigitizer, UsageConfidence, 1),
            new(1, PageDigitizer, UsageContactId, MaxContacts),
            new(0, PageButton, 1, 1, PhysicalMax: 1),
            new(0, PageButton, 2, 1, PhysicalMax: 1),
            new(0, PageButton, 3, 1, PhysicalMax: 1),
            new(0, PageDigitizer, UsageContactCount, MaxContacts),
        };
        if (scanTime)
        {
            usages.Add(new PadUsage(0, PageDigitizer, UsageScanTime, 65535));
        }

        return [.. usages];
    }

    /// <summary>A finger came down.</summary>
    /// <param name="id">The host's id of the finger.</param>
    /// <param name="x">The horizontal position in counts.</param>
    /// <param name="y">The vertical position in counts.</param>
    /// <returns>False when the finger is already down or the pad is full: nothing changed.</returns>
    public bool ContactDown(int id, int x, int y)
    {
        if (_fingers.Exists(finger => finger.Id == id && !finger.Lifted) || _fingers.Count >= MaxContacts)
        {
            return false;
        }

        // The smallest number no finger has, a lifted one that is still to be reported included.
        int number = 0;
        while (_fingers.Exists(finger => finger.Number == number))
        {
            number++;
        }

        _fingers.Add(new Finger { Id = id, Number = number, X = x, Y = y });
        return true;
    }

    /// <summary>A finger moved.</summary>
    /// <returns>False when no such finger is down.</returns>
    public bool ContactMove(int id, int x, int y)
    {
        Finger? finger = _fingers.Find(candidate => candidate.Id == id && !candidate.Lifted);
        if (finger is null)
        {
            return false;
        }

        finger.X = x;
        finger.Y = y;
        return true;
    }

    /// <summary>
    /// A finger no longer counts (the system took it away, the pad went from under it). From the next frame on it
    /// is reported as a touch that was not meant, the way a touchpad reports a resting palm, so that Windows makes
    /// no tap of it when it lifts.
    /// </summary>
    /// <returns>False when no such finger is down.</returns>
    public bool ContactCancel(int id)
    {
        Finger? finger = _fingers.Find(candidate => candidate.Id == id && !candidate.Lifted);
        if (finger is null)
        {
            return false;
        }

        finger.Unintended = true;
        return true;
    }

    /// <summary>A finger lifted. It stays where it last was; the next frame reports it as no longer touching.</summary>
    /// <returns>False when no such finger is down.</returns>
    public bool ContactUp(int id)
    {
        Finger? finger = _fingers.Find(candidate => candidate.Id == id && !candidate.Lifted);
        if (finger is null)
        {
            return false;
        }

        if (finger.Reported)
        {
            finger.Lifted = true;
        }
        else
        {
            // Windows never heard of it: there is nothing to take back.
            _fingers.Remove(finger);
        }

        return true;
    }

    /// <summary>Lifts every finger and lets go of both buttons; the next frame tells Windows.</summary>
    public void ReleaseAll()
    {
        LeftButton = false;
        RightButton = false;
        foreach (Finger finger in _fingers.ToList())
        {
            if (!finger.Lifted)
            {
                ContactUp(finger.Id);
            }
        }
    }

    /// <summary>Forgets everything without a frame (the device is gone).</summary>
    public void Reset()
    {
        LeftButton = false;
        RightButton = false;
        _fingers.Clear();
        _lastScanTime = long.MinValue;
        _timeShift = 0;
    }

    /// <summary>
    /// The frame for the state as it is now. Fingers that lifted are in it for the last time.
    /// </summary>
    /// <param name="scanTime">
    /// When the screen measured this state, in units of 100 microseconds from any fixed start. A time that is not
    /// later than that of the frame before counts as one unit later, and the frames after it are moved by as
    /// much: time never stands still or runs backwards, and the frames that follow keep their distance. (Windows
    /// works out how fast a finger moves from the time between two frames: a frame that seemed to come right
    /// after the one before it would look like a very fast finger.)
    /// </param>
    public PadValue[] NextFrame(long scanTime)
    {
        long time = scanTime + _timeShift;
        if (_lastScanTime != long.MinValue && time <= _lastScanTime)
        {
            _timeShift += _lastScanTime + 1 - time;
            time = _lastScanTime + 1;
        }

        _lastScanTime = time;

        var values = new List<PadValue>(5 + (7 * _fingers.Count))
        {
            new(PageDigitizer, UsageContactCount, _fingers.Count, 0),
            new(PageButton, 1, 0, 0),
            new(PageButton, 2, LeftButton ? 1 : 0, 0),
            new(PageButton, 3, RightButton ? 1 : 0, 0),
        };
        if (_scanTime)
        {
            values.Add(new PadValue(PageDigitizer, UsageScanTime, (int)(time & 0xFFFF), 0));
        }

        for (int i = 0; i < _fingers.Count; i++)
        {
            Finger finger = _fingers[i];
            int touching = finger.Lifted ? 0 : 1;
            int collection = i + 1;
            values.Add(new PadValue(PageGenericDesktop, UsageX, finger.X, collection));
            values.Add(new PadValue(PageGenericDesktop, UsageY, finger.Y, collection));
            values.Add(new PadValue(PageDigitizer, UsageTipSwitch, touching, collection));
            values.Add(new PadValue(PageDigitizer, UsageInRange, touching, collection));
            values.Add(new PadValue(PageDigitizer, UsageTipPressure, Pressure, collection));
            values.Add(new PadValue(PageDigitizer, UsageConfidence, finger.Unintended ? 0 : 1, collection));
            values.Add(new PadValue(PageDigitizer, UsageContactId, finger.Number, collection));
            finger.Reported = true;
        }

        _fingers.RemoveAll(finger => finger.Lifted);
        return [.. values];
    }

    private sealed class Finger
    {
        public int Id { get; init; }

        /// <summary>The contact id Windows knows the finger by: the smallest that was free when it landed.</summary>
        public int Number { get; init; }

        public int X { get; set; }

        public int Y { get; set; }

        /// <summary>A frame has told Windows that the finger is down.</summary>
        public bool Reported { get; set; }

        /// <summary>The touch no longer counts: reported without confidence, as a palm is.</summary>
        public bool Unintended { get; set; }

        public bool Lifted { get; set; }
    }
}
