using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using static TouchTest.NativeMethods;

namespace TouchTest;

/// <summary>
/// A way to press points of the screen: touch contacts or the left mouse button.
/// Coordinates are physical screen pixels. The safety checks (inside the keyboard window, target window
/// in the foreground) are done by the caller before <see cref="Down"/>.
/// </summary>
internal interface IPointerInput : IDisposable
{
    /// <summary>The kind of input this driver injects.</summary>
    InputMode Mode { get; }

    /// <summary>The number of simultaneous contacts (2 for touch, 1 for the mouse).</summary>
    int MaxContacts { get; }

    /// <summary>
    /// Prepares a press without pressing: the mouse moves the cursor to the point and waits until it is there;
    /// touch does nothing.
    /// </summary>
    void Approach(int x, int y);

    /// <summary>Puts the contact down at the point.</summary>
    void Down(int contact, int x, int y);

    /// <summary>Moves a contact that is down.</summary>
    void Move(int contact, int x, int y);

    /// <summary>Lifts the contact. Does nothing when it is not down (for example because <see cref="ReleaseAll"/> lifted it).</summary>
    void Up(int contact);

    /// <summary>Lifts every contact and releases every button. Never throws; safe to call from finally blocks and from other threads.</summary>
    void ReleaseAll();
}

/// <summary>Counters of the touch injector, for the report.</summary>
/// <param name="Frames">InjectTouchInput calls.</param>
/// <param name="Refreshes">Frames sent by the refresh thread to keep resting contacts alive.</param>
/// <param name="LongestGapMs">The longest time between two frames while a contact was down.</param>
internal readonly record struct TouchStats(long Frames, long Refreshes, double LongestGapMs);

/// <summary>
/// Real touch input through InitializeTouchInjection and InjectTouchInput, with up to two simultaneous contacts.
/// </summary>
/// <remarks>
/// Lessons built in (found earlier on this PC): the coordinates are physical pixels, so the process must be
/// per-monitor DPI aware; a contact that is down must be refreshed with an UPDATE frame at least every 15 ms
/// or the system drops it (later calls then fail with error 1460 or 87). A background thread on a
/// high-resolution timer sleeps until the next frame is due and sends that refresh 5 ms after the last frame
/// (a late wake-up of a few milliseconds on a busy PC then still stays well inside the 15 ms).
/// Every frame carries all contacts that are down. A resting contact moves back and forth by a pixel between
/// refresh frames, as in the verified PowerShell harness. A contact is lifted where its last frame put it:
/// Windows 11 build 26300 rejects an UP frame at another point with error 87 (it then ends the contact by
/// itself), which a jittered refresh just before the lift would otherwise cause about every second tap.
/// A contact that is no longer refreshed (for example because this process died) is cancelled by the system by itself.
/// </remarks>
internal sealed class TouchInjector : IPointerInput
{
    /// <summary>A resting contact gets an UPDATE frame when this much time has passed since the last frame.</summary>
    public const double RefreshIntervalMs = 5;

    private const int ContactHalfSize = 2;

    private readonly Lock gate = new();
    private readonly Contact?[] contacts;
    private readonly int holdJitter;
    private readonly ManualResetEventSlim anyDown = new(false);
    private readonly Thread pump;
    private volatile bool stopping;
    private long lastFrame = Stopwatch.GetTimestamp();
    private int jitterPhase;
    private string? fault;
    private int faultError;
    private long frames;
    private long refreshes;
    private double longestGapMs;

    private TouchInjector(int maxContacts, int holdJitter)
    {
        contacts = new Contact?[maxContacts];
        this.holdJitter = holdJitter;
        pump = new Thread(PumpLoop) { IsBackground = true, Name = "TouchTest contact refresh", Priority = ThreadPriority.AboveNormal };
        pump.Start();
    }

    private sealed class Contact(int x, int y)
    {
        public int X = x;
        public int Y = y;

        /// <summary>The x of the last frame this contact was sent in (X, or X moved by the hold jitter).</summary>
        public int SentX = x;
    }

    /// <inheritdoc />
    public InputMode Mode => InputMode.Touch;

    /// <inheritdoc />
    public int MaxContacts => contacts.Length;

    /// <summary>
    /// The Win32 error of the call that failed (5 when Windows refused the input because of the integrity level),
    /// or 0 while nothing failed. After a failure the injector refuses all further input.
    /// </summary>
    public int FaultError => Volatile.Read(ref faultError);

    /// <summary>Frame counters and the longest gap between frames of a held contact.</summary>
    public TouchStats Stats
    {
        get
        {
            lock (gate)
            {
                return new TouchStats(frames, refreshes, longestGapMs);
            }
        }
    }

    /// <summary>
    /// Registers this process for touch injection. Returns 0 on success, otherwise the Win32 error code.
    /// Nothing is injected by this call.
    /// </summary>
    public static int Initialize(int maxContacts) =>
        InitializeTouchInjection((uint)maxContacts, TOUCH_FEEDBACK_DEFAULT) ? 0 : Marshal.GetLastPInvokeError();

    /// <summary>
    /// Initialises touch injection and starts the refresh thread.
    /// <paramref name="holdJitter"/> is the number of pixels a resting contact moves back and forth between refresh frames (0 = perfectly still).
    /// </summary>
    public static TouchInjector Create(int maxContacts, int holdJitter)
    {
        int error = Initialize(maxContacts);
        if (error != 0)
        {
            throw new RunAbortedException(string.Create(CultureInfo.InvariantCulture, $"InitializeTouchInjection failed with Win32 error {error} ({Explain(error)})"));
        }

        return new TouchInjector(maxContacts, holdJitter);
    }

    /// <inheritdoc />
    public void Approach(int x, int y)
    {
    }

    /// <inheritdoc />
    public void Down(int contact, int x, int y)
    {
        lock (gate)
        {
            ThrowIfFaulted();
            if (contacts[contact] != null)
            {
                throw new InvalidOperationException($"touch contact {contact} is already down");
            }

            contacts[contact] = new Contact(x, y);
            if (!SendFrame(contact, POINTER_FLAG_DOWN | POINTER_FLAG_INRANGE | POINTER_FLAG_INCONTACT, out int error))
            {
                contacts[contact] = null;
                Fail("down", contact, error);
            }

            anyDown.Set();
        }
    }

    /// <inheritdoc />
    public void Move(int contact, int x, int y)
    {
        lock (gate)
        {
            ThrowIfFaulted();
            Contact state = contacts[contact]
                ?? throw new RunAbortedException($"touch contact {contact} is no longer down (all input was released)");
            state.X = x;
            state.Y = y;
            if (!SendFrame(-1, 0, out int error))
            {
                Fail("move", contact, error);
            }
        }
    }

    /// <inheritdoc />
    public void Up(int contact)
    {
        lock (gate)
        {
            if (contacts[contact] == null)
            {
                // Lifted already: by ReleaseAll (nothing to report) or because the refresh thread failed (report that).
                ThrowIfFaulted();
                return;
            }

            bool sent = SendFrame(contact, POINTER_FLAG_UP, out int error);
            contacts[contact] = null;
            if (!AnyDown())
            {
                anyDown.Reset();
            }

            if (!sent)
            {
                Fail("up", contact, error);
            }
        }
    }

    /// <inheritdoc />
    public void ReleaseAll()
    {
        lock (gate)
        {
            LiftEverything();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        stopping = true;
        ReleaseAll();
        anyDown.Set();
        if (Thread.CurrentThread != pump && pump.Join(1000))
        {
            anyDown.Dispose();
        }
    }

    private void PumpLoop()
    {
        using PreciseTimer? timer = PreciseTimer.TryCreate();
        while (!stopping)
        {
            if (!anyDown.Wait(100))
            {
                continue;
            }

            double due;
            lock (gate)
            {
                due = RefreshIntervalMs - Stopwatch.GetElapsedTime(lastFrame).TotalMilliseconds;
            }

            if (due > 0)
            {
                // Sleep until the refresh is due, then look again: another frame may have been sent meanwhile.
                if (timer == null || !timer.Wait(due))
                {
                    Thread.Sleep(1);
                }

                continue;
            }

            lock (gate)
            {
                if (stopping || fault != null || !AnyDown() || Stopwatch.GetElapsedTime(lastFrame).TotalMilliseconds < RefreshIntervalMs)
                {
                    continue;
                }

                jitterPhase ^= 1;
                refreshes++;
                if (!SendFrame(-1, 0, out int error))
                {
                    Volatile.Write(ref faultError, error);
                    fault = string.Create(CultureInfo.InvariantCulture, $"the refresh of a held touch contact failed with Win32 error {error} ({Explain(error)})");
                    LiftEverything();
                }
            }
        }
    }

    private bool AnyDown()
    {
        foreach (Contact? contact in contacts)
        {
            if (contact != null)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Injects one frame with all contacts that are down. The contact <paramref name="changed"/> gets
    /// <paramref name="changedFlags"/>, every other contact is an UPDATE at its current position.
    /// The caller holds the lock.
    /// </summary>
    private bool SendFrame(int changed, uint changedFlags, out int error)
    {
        int count = 0;
        foreach (Contact? contact in contacts)
        {
            count += contact != null ? 1 : 0;
        }

        // A frame that only puts the first contact down does not end a gap; every other frame does.
        bool heldBefore = count > 1 || changedFlags != (POINTER_FLAG_DOWN | POINTER_FLAG_INRANGE | POINTER_FLAG_INCONTACT);
        var frame = new POINTER_TOUCH_INFO[count];
        int index = 0;
        for (int id = 0; id < contacts.Length; id++)
        {
            if (contacts[id] is not { } contact)
            {
                continue;
            }

            bool isChanged = id == changed;
            int x = !isChanged ? contact.X + (holdJitter * jitterPhase)
                : changedFlags == POINTER_FLAG_UP ? contact.SentX
                : contact.X;
            contact.SentX = x;
            ref POINTER_TOUCH_INFO info = ref frame[index++];
            info.pointerInfo.pointerType = PT_TOUCH;
            info.pointerInfo.pointerId = (uint)id;
            info.pointerInfo.pointerFlags = isChanged ? changedFlags : POINTER_FLAG_UPDATE | POINTER_FLAG_INRANGE | POINTER_FLAG_INCONTACT;
            info.pointerInfo.ptPixelLocation.x = x;
            info.pointerInfo.ptPixelLocation.y = contact.Y;
            info.touchMask = TOUCH_MASK_CONTACTAREA | TOUCH_MASK_ORIENTATION | TOUCH_MASK_PRESSURE;
            info.rcContact.left = x - ContactHalfSize;
            info.rcContact.right = x + ContactHalfSize;
            info.rcContact.top = contact.Y - ContactHalfSize;
            info.rcContact.bottom = contact.Y + ContactHalfSize;
            info.orientation = 90;
            info.pressure = 32000;
        }

        bool ok = InjectTouchInput((uint)count, frame);
        error = ok ? 0 : Marshal.GetLastPInvokeError();
        long now = Stopwatch.GetTimestamp();
        if (heldBefore)
        {
            longestGapMs = Math.Max(longestGapMs, Stopwatch.GetElapsedTime(lastFrame, now).TotalMilliseconds);
        }

        lastFrame = now;
        frames++;
        return ok;
    }

    /// <summary>Lifts all contacts in one frame, ignoring errors. The caller holds the lock.</summary>
    private void LiftEverything()
    {
        if (!AnyDown())
        {
            return;
        }

        var frame = new List<POINTER_TOUCH_INFO>();
        for (int id = 0; id < contacts.Length; id++)
        {
            if (contacts[id] is not { } contact)
            {
                continue;
            }

            var info = default(POINTER_TOUCH_INFO);
            info.pointerInfo.pointerType = PT_TOUCH;
            info.pointerInfo.pointerId = (uint)id;
            info.pointerInfo.pointerFlags = POINTER_FLAG_UP;
            info.pointerInfo.ptPixelLocation.x = contact.SentX;
            info.pointerInfo.ptPixelLocation.y = contact.Y;
            frame.Add(info);
            contacts[id] = null;
        }

        _ = InjectTouchInput((uint)frame.Count, frame.ToArray());
        lastFrame = Stopwatch.GetTimestamp();
        frames++;
        anyDown.Reset();
    }

    private void ThrowIfFaulted()
    {
        if (fault != null)
        {
            throw new RunAbortedException("touch injection: " + fault);
        }
    }

    private void Fail(string action, int contact, int error)
    {
        Volatile.Write(ref faultError, error);
        fault = string.Create(CultureInfo.InvariantCulture, $"InjectTouchInput ({action}, contact {contact}) failed with Win32 error {error} ({Explain(error)})");
        LiftEverything();
        throw new RunAbortedException("touch injection: " + fault);
    }

    private static string Explain(int error) => error switch
    {
        5 => "access denied: the window under the contact or the foreground window runs at a higher integrity level",
        87 => "invalid parameter: usually a contact that the system has already dropped",
        1460 => "timeout: the contact was not refreshed in time and the system dropped it",
        _ => new System.ComponentModel.Win32Exception(error).Message,
    };
}

/// <summary>The mouse through SendInput: absolute moves on the virtual desktop and the left button.</summary>
internal sealed class MouseInjector : IPointerInput
{
    /// <summary>Marks the input events of the harness in dwExtraInfo, so that its own low-level hook can tell them from the app's.</summary>
    public const nuint Signature = 0x54544D31;

    private const int ArrivalTolerance = 2;
    private const int ArrivalTimeoutMs = 400;

    private readonly Lock gate = new();
    private bool leftDown;

    /// <inheritdoc />
    public InputMode Mode => InputMode.Mouse;

    /// <inheritdoc />
    public int MaxContacts => 1;

    /// <inheritdoc />
    public void Approach(int x, int y)
    {
        MoveCursor(x, y);
        long begin = Stopwatch.GetTimestamp();
        while (!IsCursorAt(x, y))
        {
            if (Stopwatch.GetElapsedTime(begin).TotalMilliseconds > ArrivalTimeoutMs)
            {
                _ = GetCursorPos(out POINT actual);
                throw new RunAbortedException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"the mouse cursor did not arrive at {x},{y} (it is at {actual.x},{actual.y}); is someone using the mouse?"));
            }

            Thread.Sleep(5);
        }
    }

    /// <inheritdoc />
    public void Down(int contact, int x, int y)
    {
        RequireSingleContact(contact);
        lock (gate)
        {
            if (leftDown)
            {
                throw new InvalidOperationException("the left mouse button is already down");
            }

            if (!IsCursorAt(x, y))
            {
                _ = GetCursorPos(out POINT actual);
                throw new RunAbortedException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"the mouse cursor is at {actual.x},{actual.y} instead of {x},{y}; the button was not pressed"));
            }

            Send(MOUSEEVENTF_LEFTDOWN, 0, 0);
            leftDown = true;
        }
    }

    /// <inheritdoc />
    public void Move(int contact, int x, int y)
    {
        RequireSingleContact(contact);
        MoveCursor(x, y);
    }

    /// <inheritdoc />
    public void Up(int contact)
    {
        RequireSingleContact(contact);
        lock (gate)
        {
            if (!leftDown)
            {
                return;
            }

            leftDown = false;
            Send(MOUSEEVENTF_LEFTUP, 0, 0);
        }
    }

    /// <inheritdoc />
    public void ReleaseAll()
    {
        lock (gate)
        {
            if (!leftDown)
            {
                return;
            }

            leftDown = false;
            try
            {
                Send(MOUSEEVENTF_LEFTUP, 0, 0);
            }
            catch (RunAbortedException)
            {
                // Nothing more can be done here; the caller is already cleaning up.
            }
        }
    }

    /// <inheritdoc />
    public void Dispose() => ReleaseAll();

    private static void RequireSingleContact(int contact)
    {
        if (contact != 0)
        {
            throw new InvalidOperationException("the mouse has only one contact");
        }
    }

    private static bool IsCursorAt(int x, int y) =>
        GetCursorPos(out POINT actual) && Math.Abs(actual.x - x) <= ArrivalTolerance && Math.Abs(actual.y - y) <= ArrivalTolerance;

    /// <summary>
    /// Converts a pixel coordinate to the 0..65535 scale of MOUSEEVENTF_ABSOLUTE so that the system maps it back to exactly that pixel.
    /// <paramref name="origin"/> and <paramref name="size"/> describe the virtual desktop on that axis.
    /// </summary>
    private static int Normalize(int pixel, int origin, int size)
    {
        long scaled = ((long)(pixel - origin) * 65536 + size - 1) / size;
        return (int)Math.Clamp(scaled, 0, 65535);
    }

    private static void MoveCursor(int x, int y)
    {
        int nx = Normalize(x, GetSystemMetrics(SM_XVIRTUALSCREEN), GetSystemMetrics(SM_CXVIRTUALSCREEN));
        int ny = Normalize(y, GetSystemMetrics(SM_YVIRTUALSCREEN), GetSystemMetrics(SM_CYVIRTUALSCREEN));
        Send(MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK, nx, ny);
    }

    private static void Send(uint flags, int dx, int dy)
    {
        var input = new INPUT { type = INPUT_MOUSE };
        input.u.mi.dx = dx;
        input.u.mi.dy = dy;
        input.u.mi.dwFlags = flags;
        input.u.mi.dwExtraInfo = Signature;
        if (SendInput(1, [input], Marshal.SizeOf<INPUT>()) != 1)
        {
            int error = Marshal.GetLastPInvokeError();
            throw new RunAbortedException(string.Create(CultureInfo.InvariantCulture, $"SendInput (mouse, flags 0x{flags:X}) failed with Win32 error {error}"));
        }
    }
}

/// <summary>Last line of defence against modifier keys that stay down after the keyboard app was killed or crashed.</summary>
internal static class StuckModifiers
{
    /// <summary>
    /// An unassigned virtual key. Pressed and released before a stuck Win or Alt key is let go, it makes Windows treat
    /// the release as part of a combination, so the release does not open the Start menu or activate a menu bar.
    /// </summary>
    private const ushort MaskKey = 0xE8;

    // AltGr comes before left Ctrl: on layouts with AltGr its release also releases the left Ctrl that Windows added to it.
    private static readonly (int Vk, ushort Scan, bool Extended, string Name)[] Keys =
    [
        (VK_LSHIFT, 0x2A, false, "left Shift"),
        (VK_RSHIFT, 0x36, false, "right Shift"),
        (VK_RMENU, 0x38, true, "right Alt (AltGr)"),
        (VK_LMENU, 0x38, false, "left Alt"),
        (VK_LCONTROL, 0x1D, false, "left Ctrl"),
        (VK_RCONTROL, 0x1D, true, "right Ctrl"),
        (VK_LWIN, 0x5B, true, "left Win"),
        (VK_RWIN, 0x5C, true, "right Win"),
    ];

    private static readonly (int Vk, string Name)[] GenericKeys =
    [
        (VK_SHIFT, "VK_SHIFT"),
        (VK_CONTROL, "VK_CONTROL"),
        (VK_MENU, "VK_MENU"),
        (VK_LWIN, "VK_LWIN"),
        (VK_RWIN, "VK_RWIN"),
    ];

    /// <summary>The generic modifier keys that are down right now: VK_SHIFT, VK_CONTROL, VK_MENU, VK_LWIN, VK_RWIN (GetAsyncKeyState).</summary>
    public static IReadOnlyList<string> GenericDown() => [.. GenericKeys.Where(key => IsKeyDown(key.Vk)).Select(key => key.Name)];

    /// <summary>The left and right modifier keys that are down right now (GetAsyncKeyState).</summary>
    public static IReadOnlyList<string> Down() => [.. Keys.Where(key => IsKeyDown(key.Vk)).Select(key => key.Name)];

    /// <summary>
    /// Sends a key-up (never a key-down) by scan code for every modifier key that is down right now and returns their names.
    /// Used only when the run is over, so that the user is not left with a stuck Shift, Ctrl, Alt or Win key.
    /// Before a Win or Alt key is let go, the unassigned virtual key 0xE8 is tapped (see <see cref="MaskKey"/>).
    /// </summary>
    public static IReadOnlyList<string> ReleaseAll()
    {
        var down = Keys.Where(key => IsKeyDown(key.Vk)).ToList();
        if (down.Count == 0)
        {
            return [];
        }

        if (down.Any(key => key.Vk is VK_LMENU or VK_RMENU or VK_LWIN or VK_RWIN))
        {
            _ = Send(Keyboard(MaskKey, 0, 0));
            _ = Send(Keyboard(MaskKey, 0, KEYEVENTF_KEYUP));
        }

        var released = new List<string>();
        foreach ((int vk, ushort scan, bool extended, string name) in down)
        {
            // Up already because an earlier key-up released it too (AltGr and its left Ctrl): no second key-up.
            if (!IsKeyDown(vk))
            {
                released.Add(name);
                continue;
            }

            uint flags = KEYEVENTF_SCANCODE | KEYEVENTF_KEYUP | (extended ? KEYEVENTF_EXTENDEDKEY : 0);
            if (Send(Keyboard(0, scan, flags)))
            {
                released.Add(name);
            }
        }

        return released;
    }

    private static INPUT Keyboard(ushort vk, ushort scan, uint flags)
    {
        var input = new INPUT { type = INPUT_KEYBOARD };
        input.u.ki.wVk = vk;
        input.u.ki.wScan = scan;
        input.u.ki.dwFlags = flags;
        input.u.ki.dwExtraInfo = MouseInjector.Signature;
        return input;
    }

    private static bool Send(INPUT input) => SendInput(1, [input], Marshal.SizeOf<INPUT>()) == 1;
}
