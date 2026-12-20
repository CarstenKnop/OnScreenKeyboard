using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static TouchTest.NativeMethods;

namespace TouchTest;

/// <summary>One mouse event seen by the low-level mouse hook.</summary>
/// <param name="Ms">Milliseconds since the trace began.</param>
/// <param name="Message">The mouse message (WM_MOUSEMOVE, WM_LBUTTONDOWN, ...).</param>
/// <param name="X">Where the event puts the cursor.</param>
/// <param name="Y">Where the event puts the cursor.</param>
/// <param name="Injected">Injected with SendInput (not from a device).</param>
/// <param name="FromTouch">Made by Windows from a touch (dwExtraInfo signature 0xFF5157xx).</param>
internal readonly record struct TracedMouseEvent(double Ms, int Message, int X, int Y, bool Injected, bool FromTouch);

/// <summary>One change of the cursor's position or visibility seen by polling.</summary>
/// <param name="Ms">Milliseconds since the trace began.</param>
/// <param name="X">The cursor position.</param>
/// <param name="Y">The cursor position.</param>
/// <param name="Flags">The flags of GetCursorInfo: 1 showing, 2 suppressed (hidden because of touch), 0 hidden.</param>
internal readonly record struct TracedCursor(double Ms, int X, int Y, uint Flags);

/// <summary>
/// Watches the mouse cursor closely while it exists: every mouse event of the desktop (WH_MOUSE_LL) and the cursor's
/// position and visibility about every half millisecond. A look every few milliseconds misses a cursor that is thrown
/// somewhere and put back at once, which the eye sees as flicker.
/// </summary>
internal sealed unsafe class CursorTrace : IDisposable
{
    private const uint TouchSignatureMask = 0xFFFFFF00;
    private const uint TouchSignature = 0xFF515700;

    private static CursorTrace? current;

    private readonly Lock gate = new();
    private readonly List<TracedMouseEvent> events = [];
    private readonly List<TracedCursor> cursor = [];
    private readonly long began = Stopwatch.GetTimestamp();
    private readonly HookThread hookThread;
    private readonly Thread poller;
    private volatile bool stop;
    private long polls;
    private long failures;
    private int lastError;

    /// <summary>How often the cursor was looked at, how often that failed, and the last error.</summary>
    public string PollStats => $"{Interlocked.Read(ref polls)} looks, {Interlocked.Read(ref failures)} failed (last Win32 error {lastError})";

    /// <summary>Starts watching.</summary>
    public CursorTrace()
    {
        current = this;
        hookThread = new HookThread(
            "cursor trace (WH_MOUSE_LL)",
            static () =>
            {
                var callback = (delegate* unmanaged[Stdcall]<int, nint, nint, nint>)&OnMouse;
                nint hook = SetWindowsHookEx(WH_MOUSE_LL, (nint)callback, GetModuleHandle(0), 0);
                return (hook, hook == 0 ? Marshal.GetLastPInvokeError() : 0);
            },
            static hook => UnhookWindowsHookEx(hook));
        poller = new Thread(Poll) { IsBackground = true, Name = "TouchTest cursor poller", Priority = ThreadPriority.AboveNormal };
        poller.Start();
    }

    /// <summary>Milliseconds since the trace began.</summary>
    public double Now => Stopwatch.GetElapsedTime(began).TotalMilliseconds;

    /// <summary>The mouse events so far.</summary>
    public IReadOnlyList<TracedMouseEvent> Events()
    {
        lock (gate)
        {
            return [.. events];
        }
    }

    /// <summary>The cursor changes so far; each entry holds until the next one.</summary>
    public IReadOnlyList<TracedCursor> Cursor()
    {
        lock (gate)
        {
            return [.. cursor];
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        stop = true;
        poller.Join(1000);
        hookThread.Dispose();
        if (current == this)
        {
            current = null;
        }
    }

    /// <summary>A line for the log.</summary>
    public static string Describe(TracedMouseEvent e) => string.Create(
        CultureInfo.InvariantCulture,
        $"{e.Ms,8:0.0} ms  msg 0x{e.Message:X4} at {e.X},{e.Y} {(e.FromTouch ? "from touch" : e.Injected ? "injected" : "device")}");

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint OnMouse(int code, nint wParam, nint lParam)
    {
        if (code >= 0 && current is { } trace)
        {
            MSLLHOOKSTRUCT info = *(MSLLHOOKSTRUCT*)lParam;
            var traced = new TracedMouseEvent(
                trace.Now,
                (int)wParam,
                info.pt.x,
                info.pt.y,
                (info.flags & LLMHF_INJECTED) != 0,
                ((uint)info.dwExtraInfo & TouchSignatureMask) == TouchSignature);
            lock (trace.gate)
            {
                trace.events.Add(traced);
            }
        }

        return CallNextHookEx(0, code, wParam, lParam);
    }

    private void Poll()
    {
        (int X, int Y, uint Flags) last = (int.MinValue, int.MinValue, uint.MaxValue);
        while (!stop)
        {
            var info = new CURSORINFO { cbSize = (uint)Marshal.SizeOf<CURSORINFO>() };
            Interlocked.Increment(ref polls);
            if (!GetCursorInfo(ref info))
            {
                lastError = Marshal.GetLastPInvokeError();
                Interlocked.Increment(ref failures);
            }
            else
            {
                (int, int, uint) seen = (info.ptScreenPos.x, info.ptScreenPos.y, info.flags);
                if (seen != last)
                {
                    last = seen;
                    lock (gate)
                    {
                        cursor.Add(new TracedCursor(Now, info.ptScreenPos.x, info.ptScreenPos.y, info.flags));
                    }
                }
            }

            Thread.SpinWait(300);
            Thread.Yield();
        }
    }
}
