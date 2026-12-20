using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using static OnScreenKeyboard.App.Native.NativeMethods;

namespace OnScreenKeyboard.App.Services;

/// <summary>What the mouse pad's record notes (see <see cref="PadTrace"/>).</summary>
internal enum PadEvent : byte
{
    /// <summary>A finger came down on the pad: its number, where (screen pixels), and on what and for whom (see <see cref="PadTrace.ForWindows"/>).</summary>
    FingerDown,

    /// <summary>A finger moved: its number and where; the last value is 1 when it no longer counts.</summary>
    FingerMove,

    /// <summary>A finger lifted: its number and where.</summary>
    FingerUp,

    /// <summary>Windows took a finger away from the pad: its number.</summary>
    FingerTaken,

    /// <summary>A touch on the pad that the pad did not take: its number, where, and the kind of pointer.</summary>
    NotTaken,

    /// <summary>A frame for Windows' touchpad engine: fingers, buttons, scan time, and 1 when Windows took it.</summary>
    Frame,

    /// <summary>The touchpad was registered with Windows: its size in counts and in hundredths of an inch.</summary>
    Device,

    /// <summary>The touchpad was taken away from Windows.</summary>
    DeviceGone,

    /// <summary>Who works the pointer from now on: 0 the keyboard, 1 Windows, 2 Windows once it is ready.</summary>
    Engine,

    /// <summary>The keyboard's own engine moved the pointer: by how much.</summary>
    OwnMove,

    /// <summary>The keyboard's own engine pressed (1) or let go of (0) a mouse button: which, and which way.</summary>
    OwnButton,

    /// <summary>The keyboard's own engine turned the wheel: by how much, and 1 for sideways.</summary>
    OwnWheel,

    /// <summary>Where the pointer is and whether it shows (the flags of GetCursorInfo).</summary>
    Cursor,

    /// <summary>The pad took the pointer back from the keyboard: from where, to where.</summary>
    PointerHome,

    /// <summary>A mouse button of the system went down (1) or came up (0).</summary>
    MouseButton,

    /// <summary>The pointer did not react to a stroke: how often in a row.</summary>
    NoEffect,

    /// <summary>The pad let go of everything.</summary>
    Cancel,

    /// <summary>The keyboard was shown (1) or hidden (0); the second value is 1 when it had opened by itself.</summary>
    Keyboard,

    /// <summary>
    /// A finger came down on (1) or left (0) the keyboard outside the pad: how many are there now, and the number
    /// Windows gave the finger's device. Never which key.
    /// </summary>
    KeyTouch,

    /// <summary>
    /// A mouse button went down or came up on the keyboard, and what the message was made from: what was found
    /// (see <see cref="PadTrace.MouseDown"/> and the values after it), Windows' answer (the kind of device, from
    /// the ninth bit on who sent it, and from the seventeenth how many milliseconds after the last touch the
    /// message was made), the extra information of the message, and the number of the device WPF names (-1 for
    /// none). Never where or on which key.
    /// </summary>
    MouseMessage,
}

/// <summary>
/// The last moments of what the mouse pad saw and did, kept in memory only: where fingers touched the pad, what was
/// passed on to Windows, where the pointer was and whether it showed. It is written to a file only when the user
/// asks for it (Settings, Mouse pad), so that a fault that shows in daily use can be looked at afterwards. It holds
/// no key, no text and no name of a window or a program.
/// </summary>
internal sealed class PadTrace
{
    /// <summary>Added to what a finger landed on (0 the pad, 1 its left button, 2 its right button) when Windows' engine works the gesture.</summary>
    public const int ForWindows = 16;

    /// <summary>In the first value of <see cref="PadEvent.MouseMessage"/>: the button went down (clear: it came up).</summary>
    public const int MouseDown = 1;

    /// <summary>In the first value of <see cref="PadEvent.MouseMessage"/>: the message was ignored as the copy of a finger.</summary>
    public const int MouseIgnored = 2;

    /// <summary>In the first value of <see cref="PadEvent.MouseMessage"/>: WPF marks the event as a finger's.</summary>
    public const int MouseWpfFinger = 4;

    /// <summary>In the first value of <see cref="PadEvent.MouseMessage"/>: a finger that arrived as touch was on the keyboard, or had just left.</summary>
    public const int MouseFingerSeen = 8;

    /// <summary>In the first value of <see cref="PadEvent.MouseMessage"/>: Windows answered what the message was made from.</summary>
    public const int MouseAsked = 16;

    /// <summary>In the first value of <see cref="PadEvent.MouseMessage"/>: a release that went the way of its press, not the way it would have gone by itself.</summary>
    public const int MouseAsItsPress = 32;

    /// <summary>In the second value of <see cref="PadEvent.MouseMessage"/>, in place of the time since the last touch: no touch has arrived yet.</summary>
    public const int NoTouchYet = short.MinValue;

    /// <summary>Most of a minute of fingers on the pad; older entries make room for new ones.</summary>
    private const int Capacity = 16384;

    private readonly Entry[] _entries = new Entry[Capacity];
    private long _count;
    private (int X, int Y, uint Flags) _cursor = (int.MinValue, int.MinValue, uint.MaxValue);

    /// <summary>Notes something that happened, with up to four numbers (see <see cref="PadEvent"/>).</summary>
    public void Add(PadEvent kind, int a = 0, int b = 0, int c = 0, int d = 0)
    {
        _entries[_count % Capacity] = new Entry(Stopwatch.GetTimestamp(), kind, a, b, c, d);
        _count++;
    }

    /// <summary>Notes where the pointer is and whether it shows, when that changed since the last look.</summary>
    public void NoteCursor()
    {
        var info = new CURSORINFO { cbSize = (uint)Marshal.SizeOf<CURSORINFO>() };
        if (!GetCursorInfo(ref info))
        {
            return;
        }

        (int X, int Y, uint Flags) seen = (info.ptScreenPos.X, info.ptScreenPos.Y, info.flags);
        if (seen != _cursor)
        {
            _cursor = seen;
            Add(PadEvent.Cursor, seen.X, seen.Y, (int)seen.Flags);
        }
    }

    /// <summary>The record as text: the header lines, then one line for everything noted, oldest first.</summary>
    public string Report(IEnumerable<string> header)
    {
        var text = new StringBuilder();
        foreach (string line in header)
        {
            text.Append("# ").AppendLine(line);
        }

        long first = Math.Max(0, _count - Capacity);
        text.Append("# ").AppendLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{_count - first} entries{(first > 0 ? $" (the {first} before them are gone)" : "")}; times count from the first one"));
        if (_count == first)
        {
            return text.ToString();
        }

        long origin = _entries[first % Capacity].Ticks;
        for (long i = first; i < _count; i++)
        {
            Entry entry = _entries[i % Capacity];
            double ms = (entry.Ticks - origin) * 1000.0 / Stopwatch.Frequency;
            text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{ms,11:0.0} ms  {Describe(entry)}"));
        }

        return text.ToString();
    }

    private static string Describe(Entry e) => e.Kind switch
    {
        PadEvent.FingerDown => string.Create(
            CultureInfo.InvariantCulture,
            $"finger {e.A} down at {e.B},{e.C} on {Part(e.D & 15)}, {((e.D & ForWindows) != 0 ? "for Windows' touchpad engine" : "for the keyboard's own engine")}"),
        PadEvent.FingerMove => string.Create(CultureInfo.InvariantCulture, $"finger {e.A} at {e.B},{e.C}{(e.D != 0 ? " (no longer counts)" : "")}"),
        PadEvent.FingerUp => string.Create(CultureInfo.InvariantCulture, $"finger {e.A} up at {e.B},{e.C}{(e.D != 0 ? " (no longer counts)" : "")}"),
        PadEvent.FingerTaken => string.Create(CultureInfo.InvariantCulture, $"finger {e.A} TAKEN AWAY by Windows{(e.D != 0 ? " (no longer counts)" : "")}"),
        PadEvent.NotTaken => string.Create(CultureInfo.InvariantCulture, $"pointer {e.A} at {e.B},{e.C} on the pad NOT TAKEN (pointer type {e.D})"),
        PadEvent.Frame => string.Create(
            CultureInfo.InvariantCulture,
            $"to Windows: {e.A} finger(s), buttons {e.B}, time {e.C}{(e.D == 0 ? ", REFUSED" : "")}"),
        PadEvent.Device => string.Create(
            CultureInfo.InvariantCulture,
            $"touchpad registered: {e.A} x {e.B} counts, {e.C / 100.0:0.00} x {e.D / 100.0:0.00} inch"),
        PadEvent.DeviceGone => "touchpad removed",
        PadEvent.Engine => "pointer worked by " + e.A switch
        {
            0 => "the keyboard's own engine",
            1 => "Windows' touchpad engine",
            _ => "Windows' touchpad engine once it is ready (until then the keyboard's own)",
        },
        PadEvent.OwnMove => string.Create(CultureInfo.InvariantCulture, $"keyboard moves the pointer by {e.A},{e.B}"),
        PadEvent.OwnButton => string.Create(CultureInfo.InvariantCulture, $"keyboard: mouse button {e.A} {(e.B != 0 ? "down" : "up")}"),
        PadEvent.OwnWheel => string.Create(CultureInfo.InvariantCulture, $"keyboard: wheel {e.A}{(e.B != 0 ? " sideways" : "")}"),
        PadEvent.Cursor => string.Create(
            CultureInfo.InvariantCulture,
            $"pointer at {e.A},{e.B} {e.C switch { 1 => "showing", 2 => "HIDDEN BY TOUCH", 0 => "hidden", _ => "flags " + e.C }}"),
        PadEvent.PointerHome => string.Create(CultureInfo.InvariantCulture, $"pointer taken back from {e.A},{e.B} to {e.C},{e.D}"),
        PadEvent.MouseButton => e.A != 0 ? "a mouse button is down" : "the mouse buttons are up",
        PadEvent.NoEffect => string.Create(CultureInfo.InvariantCulture, $"THE POINTER DID NOT REACT to a stroke ({e.A} in a row)"),
        PadEvent.Cancel => "the pad lets go of everything",
        PadEvent.Keyboard => (e.A != 0 ? "keyboard shown" : "KEYBOARD HIDDEN") + (e.B != 0 ? " (it opened by itself)" : ""),
        PadEvent.KeyTouch => string.Create(
            CultureInfo.InvariantCulture,
            $"a finger {(e.A != 0 ? "came down on" : "left")} the keyboard outside the pad ({e.B} there now; device number {e.C})"),
        PadEvent.MouseMessage => string.Create(
            CultureInfo.InvariantCulture,
            $"mouse button {((e.A & MouseDown) != 0 ? "down" : "up")} on the keyboard: Windows says {Source(e.A, e.B)}, extra information {unchecked((uint)e.C):X8}, ")
            + (e.D < 0 ? "WPF names no device" : string.Create(CultureInfo.InvariantCulture, $"WPF names device {e.D}"))
            + ((e.A & MouseWpfFinger) != 0 ? " (a finger), " : ", ")
            + ((e.A & MouseFingerSeen) != 0 ? "a finger is on the keyboard or just left" : "no finger on the keyboard")
            + SinceTouch(e.B >> 16)
            + ((e.A & MouseIgnored) != 0 ? ": ignored as the copy of a finger" : ": taken as a mouse click")
            + ((e.A & MouseAsItsPress) != 0 ? " AS ITS PRESS WAS" : "")
            + (((e.A & MouseIgnored) != 0) != ((e.A & MouseWpfFinger) != 0) ? " - WPF ALONE WOULD HAVE SAID OTHERWISE" : ""),
        _ => e.Kind.ToString(),
    };

    /// <summary>How long after the last touch a mouse message was made, in words.</summary>
    private static string SinceTouch(int ms) => ms switch
    {
        NoTouchYet => " (no touch yet)",
        short.MaxValue => " (made more than 32 s after the last touch)",
        short.MinValue + 1 => " (made more than 32 s before the last touch)",
        >= 0 => string.Create(CultureInfo.InvariantCulture, $" (made {ms} ms after the last touch)"),
        _ => string.Create(CultureInfo.InvariantCulture, $" (made {-ms} ms before the last touch)"),
    };

    /// <summary>Windows' answer to what a mouse message was made from, in words.</summary>
    private static string Source(int found, int answer)
    {
        if ((found & MouseAsked) == 0)
        {
            return "nothing (the question failed)";
        }

        string device = (answer & 0xFF) switch
        {
            0 => "nothing",
            1 => "keyboard",
            2 => "mouse",
            4 => "touch",
            8 => "pen",
            16 => "touchpad",
            int other => string.Create(CultureInfo.InvariantCulture, $"device type {other}"),
        };
        string origin = (answer >> 8 & 0xFF) switch
        {
            0 => "",
            1 => " from a device",
            2 => " sent by a program",
            4 => " sent by Windows",
            int other => string.Create(CultureInfo.InvariantCulture, $" (origin {other})"),
        };
        return device + origin;
    }

    private static string Part(int code) => code switch
    {
        0 => "the pad",
        1 => "the Left button",
        _ => "the Right button",
    };

    private readonly record struct Entry(long Ticks, PadEvent Kind, int A, int B, int C, int D);
}
