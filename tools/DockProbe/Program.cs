using System.Diagnostics;
using OnScreenKeyboard.Docking;
using static DockProbe.NativeMethods;

namespace DockProbe;

/// <summary>
/// Checks <see cref="AppBarDock"/> against the real shell.
/// <para>
/// Default run: shows a coloured strip, docks it at the bottom edge with a height of 300 px, moves it to the
/// returned rectangle, checks that the bottom of the monitor's work area moved up by about 300 px, undocks
/// after 1500 ms and checks that the work area is back.
/// </para>
/// <para>
/// <c>--extended</c>: uses two strips on the same edge (80 px and 220 px, 300 px in total) to exercise what a
/// single appbar cannot show: re-negotiating another height in place, the <c>ABN_POSCHANGED</c> callback with
/// <see cref="AppBarDock.BoundsChanged"/> when the outer appbar leaves, the absence of a negotiation loop
/// when the window is moved from that event, and undocking through <c>WM_DESTROY</c>.
/// </para>
/// <para>
/// Both runs reserve screen space for 1.5 seconds (under two seconds even when a step times out), never
/// activate a window, and exit with 0 when every check passed and with 1 otherwise.
/// </para>
/// </summary>
internal static class Program
{
    private const int DockHeightPx = 300;
    private const int DockedForMs = 1500;
    private const int TolerancePx = 4;
    private const int SettleTimeoutMs = 1000;
    private const int ExtendedSettleTimeoutMs = 400;
    private const int WatchdogMs = 6000;

    private static readonly Stopwatch s_clock = Stopwatch.StartNew();
    private static bool s_failed;

    /// <summary>Milliseconds since the probe started; used to time-stamp log lines of asynchronous events.</summary>
    internal static long ElapsedMs => s_clock.ElapsedMilliseconds;

    /// <summary>Formats a rectangle as its edges and its size.</summary>
    internal static string Format(PixelRect rect) =>
        $"({rect.X}, {rect.Y})-({rect.Right}, {rect.Bottom}) {rect.Width}x{rect.Height}";

    private static int Main(string[] args)
    {
        bool extended = args.Contains("--extended", StringComparer.OrdinalIgnoreCase);
        Console.WriteLine($"DockProbe, {(extended ? "extended" : "default")} run");

        using Timer watchdog = new(_ => GiveUp(), null, WatchdogMs, Timeout.Infinite);
        Console.CancelKeyPress += (_, _) => StripWindow.UndockAll();
        try
        {
            Check(SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2), "process is per-monitor-v2 DPI aware");
            if (extended)
            {
                RunExtended();
            }
            else
            {
                RunDefault();
            }

            if (StripWindow.MessageFailure is { } failure)
            {
                Check(false, $"no exception while handling window messages ({failure})");
            }
        }
        catch (Exception ex)
        {
            Check(false, $"no unhandled exception ({ex})");
        }
        finally
        {
            StripWindow.UndockAll();
        }

        Console.WriteLine(s_failed ? "RESULT: FAIL" : "RESULT: PASS");
        return s_failed ? 1 : 0;
    }

    private static void RunDefault()
    {
        PixelRect primaryWork = MonitorSnapshot.Read(MonitorFromPoint(default, MONITOR_DEFAULTTOPRIMARY)).Work;
        using StripWindow strip = new("strip", Rgb(0x2D, 0x7D, 0xD2), BottomStrip(primaryWork, DockHeightPx));
        strip.ShowNoActivate();
        Pump(50);

        nint monitor = MonitorFromWindow(strip.Handle, MONITOR_DEFAULTTONEAREST);
        MonitorSnapshot before = MonitorSnapshot.Read(monitor);
        PrintStart(strip, before);

        Console.WriteLine($"docking at t={ElapsedMs} ms");
        Stopwatch docked = Stopwatch.StartNew();
        PixelRect rect = strip.Dock.Dock(DockHeightPx);
        long dockCallMs = docked.ElapsedMilliseconds;
        strip.MoveTo(rect);
        long settledAfter = WaitForWorkBottom(monitor, before.Work.Bottom - DockHeightPx, SettleTimeoutMs);
        MonitorSnapshot during = MonitorSnapshot.Read(monitor);

        Console.WriteLine($"Dock({DockHeightPx}) returned  : {Format(rect)}  (call took {dockCallMs} ms)");
        Console.WriteLine($"work area docked    : {Format(during.Work)}  (reached after {Describe(settledAfter)})");
        Console.WriteLine($"work bottom moved up: {before.Work.Bottom - during.Work.Bottom} px ({before.Work.Bottom} -> {during.Work.Bottom})");

        Check(strip.Dock.IsDocked && strip.Dock.Bounds == rect, "IsDocked is true and Bounds equals the returned rectangle");
        Check(
            rect.Height == DockHeightPx && rect.X == before.Monitor.X && rect.Width == before.Monitor.Width,
            $"returned rectangle is {DockHeightPx} px high and spans the monitor width");
        Check(rect.Bottom == before.Work.Bottom, "returned rectangle ends where the work area ended (above the taskbar)");
        Check(
            Math.Abs(before.Work.Bottom - during.Work.Bottom - DockHeightPx) <= TolerancePx,
            $"bottom of the work area moved up by about {DockHeightPx} px");
        Check(during.Work.Bottom == rect.Y, "work area ends where the docked window begins");
        Check(strip.WindowRect == rect, $"window is at the returned rectangle ({Format(strip.WindowRect)})");

        CheckQuietUntil(docked, DockedForMs, strip);
        Check(strip.BoundsChangedCount == 0, $"no BoundsChanged without an external change ({strip.BoundsChangedCount} raised)");
        Check(GetForegroundWindow() != strip.Handle, "strip is not the foreground window");

        long undockAt = docked.ElapsedMilliseconds;
        strip.Dock.Undock();
        long undockCallMs = docked.ElapsedMilliseconds - undockAt;
        long restoredAfter = WaitForWorkArea(monitor, before.Work, SettleTimeoutMs);
        MonitorSnapshot after = MonitorSnapshot.Read(monitor);

        Console.WriteLine($"Undock called after : {undockAt} ms  (call took {undockCallMs} ms)");
        Console.WriteLine($"work area after     : {Format(after.Work)}  (reached after {Describe(restoredAfter)})");
        Check(!strip.Dock.IsDocked && strip.Dock.Bounds.IsEmpty, "IsDocked is false and Bounds is empty after Undock");
        Check(after.Work == before.Work, "work area is back to its size before docking");

        CheckIdempotentRelease(strip);
        PrintCounters(strip);
    }

    private static void RunExtended()
    {
        const int FirstHeightPx = 80;
        const int SecondHeightPx = 220;
        const int ResizedHeightPx = 160;
        const int IdleWindowStartMs = 550;
        const int OuterLeavesAtMs = 800;
        const int FollowTimeoutMs = 500;

        PixelRect primaryWork = MonitorSnapshot.Read(MonitorFromPoint(default, MONITOR_DEFAULTTOPRIMARY)).Work;
        PixelRect firstStart = BottomStrip(primaryWork, FirstHeightPx);
        PixelRect secondStart = BottomStrip(primaryWork with { Height = primaryWork.Height - FirstHeightPx }, SecondHeightPx);
        using StripWindow first = new("first", Rgb(0xD2, 0x6A, 0x2D), firstStart);
        using StripWindow second = new("second", Rgb(0x2D, 0x7D, 0xD2), secondStart);
        first.ShowNoActivate();
        second.ShowNoActivate();
        Pump(50);

        nint monitor = MonitorFromWindow(first.Handle, MONITOR_DEFAULTTONEAREST);
        MonitorSnapshot before = MonitorSnapshot.Read(monitor);
        PrintStart(first, before);
        int workBottom = before.Work.Bottom;

        // 1. The first appbar takes the edge.
        Console.WriteLine($"docking at t={ElapsedMs} ms");
        Stopwatch docked = Stopwatch.StartNew();
        PixelRect firstRect = first.Dock.Dock(FirstHeightPx);
        long firstDockCallMs = docked.ElapsedMilliseconds;
        first.MoveTo(firstRect);
        long settled = WaitForWorkBottom(monitor, workBottom - FirstHeightPx, ExtendedSettleTimeoutMs);
        Console.WriteLine($"first.Dock({FirstHeightPx}) returned  : {Format(firstRect)}  (call took {firstDockCallMs} ms); work bottom {MonitorSnapshot.Read(monitor).Work.Bottom} after {Describe(settled)}");
        Check(MonitorSnapshot.Read(monitor).Work.Bottom == workBottom - FirstHeightPx, $"work bottom moved up by {FirstHeightPx} px");

        // 2. The second appbar on the same edge has to stack with it.
        PixelRect secondRect = second.Dock.Dock(SecondHeightPx);
        second.MoveTo(secondRect);
        settled = WaitForWorkBottom(monitor, workBottom - FirstHeightPx - SecondHeightPx, ExtendedSettleTimeoutMs);
        Pump(30);
        Console.WriteLine($"second.Dock({SecondHeightPx}) returned: {Format(secondRect)}; work bottom {MonitorSnapshot.Read(monitor).Work.Bottom} after {Describe(settled)}");
        Console.WriteLine($"bounds now          : first {Format(first.Dock.Bounds)}, second {Format(second.Dock.Bounds)}");
        Check(
            MonitorSnapshot.Read(monitor).Work.Bottom == workBottom - FirstHeightPx - SecondHeightPx,
            $"work bottom moved up by {FirstHeightPx + SecondHeightPx} px with both appbars");
        Check(!Overlaps(first.Dock.Bounds, second.Dock.Bounds), "the two reserved rectangles do not overlap");

        // 3. Another height for the same appbar: negotiated in place.
        PixelRect resizedRect = second.Dock.Dock(ResizedHeightPx);
        second.MoveTo(resizedRect);
        settled = WaitForWorkBottom(monitor, workBottom - FirstHeightPx - ResizedHeightPx, ExtendedSettleTimeoutMs);
        Pump(30);
        Console.WriteLine($"second.Dock({ResizedHeightPx}) returned: {Format(resizedRect)}; work bottom {MonitorSnapshot.Read(monitor).Work.Bottom} after {Describe(settled)}");
        Check(resizedRect.Height == ResizedHeightPx && second.Dock.Bounds == resizedRect, $"second appbar is now {ResizedHeightPx} px high");
        Check(
            MonitorSnapshot.Read(monitor).Work.Bottom == workBottom - FirstHeightPx - ResizedHeightPx,
            $"work bottom is {FirstHeightPx + ResizedHeightPx} px above the start after the in-place change");

        // Two appbars that answer ABN_POSCHANGED with ABM_SETPOS must not keep notifying each other. The shell
        // posts its notifications with a delay, so let them arrive first and then watch a window without changes.
        PumpUntilElapsed(docked, IdleWindowStartMs);
        int callbacksBefore = first.CallbackCount + second.CallbackCount;
        int eventsAtIdleStart = first.BoundsChangedCount + second.BoundsChangedCount;
        PumpUntilElapsed(docked, OuterLeavesAtMs);
        int callbacksWhileIdle = first.CallbackCount + second.CallbackCount - callbacksBefore;
        int eventsWhileIdle = first.BoundsChangedCount + second.BoundsChangedCount - eventsAtIdleStart;
        Console.WriteLine($"while stacking up   : {first.BoundsChangedCount} BoundsChanged for 'first', {second.BoundsChangedCount} for 'second'");
        Check(
            callbacksWhileIdle <= 2 && eventsWhileIdle == 0,
            $"the two appbars do not keep notifying each other ({callbacksWhileIdle} appbar callbacks and {eventsWhileIdle} BoundsChanged in {OuterLeavesAtMs - IdleWindowStartMs} ms without a change)");

        // 4. The appbar nearest to the edge leaves: the shell tells the other one (ABN_POSCHANGED), which must
        //    report the rectangle it slid into.
        (StripWindow outer, StripWindow inner) = first.Dock.Bounds.Y > second.Dock.Bounds.Y ? (first, second) : (second, first);
        int innerHeight = inner.Dock.Bounds.Height;
        int eventsBefore = inner.BoundsChangedCount;
        int movesBefore = inner.WindowPosChangedCount;
        callbacksBefore = inner.CallbackCount;
        Console.WriteLine($"undocking '{outer.Name}' (nearest to the edge) after {docked.ElapsedMilliseconds} ms; '{inner.Name}' must follow");
        outer.Dock.Undock();
        outer.Hide();
        Stopwatch wait = Stopwatch.StartNew();
        bool followed = PumpUntil(
            () => inner.BoundsChangedCount > eventsBefore && MonitorSnapshot.Read(monitor).Work.Bottom == workBottom - innerHeight,
            FollowTimeoutMs);
        Console.WriteLine($"bounds now          : {inner.Name} {Format(inner.Dock.Bounds)}; work bottom {MonitorSnapshot.Read(monitor).Work.Bottom} after {(followed ? $"{wait.ElapsedMilliseconds} ms" : "TIMEOUT")}");
        Check(inner.BoundsChangedCount > eventsBefore, $"BoundsChanged was raised for '{inner.Name}'");
        Check(inner.Dock.Bounds.Bottom == workBottom && inner.Dock.Bounds.Height == innerHeight, $"'{inner.Name}' slid down to the edge and kept its height");
        Check(inner.WindowRect == inner.Dock.Bounds, $"window '{inner.Name}' is at the reported rectangle ({Format(inner.WindowRect)})");
        Check(MonitorSnapshot.Read(monitor).Work.Bottom == workBottom - innerHeight, $"work bottom is {innerHeight} px above the start");

        // 5. Moving the window from BoundsChanged must not make the dock negotiate for ever.
        PumpUntilElapsed(docked, DockedForMs);
        int events = inner.BoundsChangedCount - eventsBefore;
        int moves = inner.WindowPosChangedCount - movesBefore;
        int callbacks = inner.CallbackCount - callbacksBefore;
        Check(events == 1, $"exactly one BoundsChanged for one external change ({events} raised)");
        Check(
            moves <= 4 && callbacks <= 6,
            $"no negotiation loop: since '{outer.Name}' left, '{inner.Name}' saw {moves} WM_WINDOWPOSCHANGED and {callbacks} appbar callbacks");
        Check(GetForegroundWindow() != first.Handle && GetForegroundWindow() != second.Handle, "no strip is the foreground window");

        // 6. Destroying the window while docked: WM_DESTROY must undock.
        long destroyAt = docked.ElapsedMilliseconds;
        inner.DestroyWindowOnly();
        long destroyCallMs = docked.ElapsedMilliseconds - destroyAt;
        bool undockedByDestroy = !inner.Dock.IsDocked;
        inner.Dock.Undock();
        long restoredAfter = WaitForWorkArea(monitor, before.Work, SettleTimeoutMs);
        MonitorSnapshot after = MonitorSnapshot.Read(monitor);
        Console.WriteLine($"DestroyWindow called after {destroyAt} ms  (call took {destroyCallMs} ms)");
        Console.WriteLine($"work area after     : {Format(after.Work)}  (reached after {Describe(restoredAfter)})");
        Check(undockedByDestroy, "WM_DESTROY undocked the appbar");
        Check(after.Work == before.Work, "work area is back to its size before docking");

        CheckIdempotentRelease(first);
        CheckIdempotentRelease(second);
        PrintCounters(first);
        PrintCounters(second);
    }

    /// <summary>
    /// Pumps messages until <paramref name="untilMs"/> on <paramref name="docked"/> and checks that the last
    /// 400 ms of that time brought no further <see cref="AppBarDock.BoundsChanged"/> and no stream of
    /// position or work-area messages: the signature of a negotiation loop.
    /// </summary>
    private static void CheckQuietUntil(Stopwatch docked, int untilMs, StripWindow window)
    {
        const int QuietMs = 400;
        PumpUntilElapsed(docked, untilMs - QuietMs);
        int bounds = window.BoundsChangedCount;
        int moves = window.WindowPosChangedCount;
        int workAreas = window.WorkAreaChangedCount;
        int callbacks = window.CallbackCount;
        PumpUntilElapsed(docked, untilMs);

        int newBounds = window.BoundsChangedCount - bounds;
        int newMoves = window.WindowPosChangedCount - moves;
        int newWorkAreas = window.WorkAreaChangedCount - workAreas;
        int newCallbacks = window.CallbackCount - callbacks;
        Check(
            newBounds == 0 && newMoves <= 2 && newWorkAreas <= 2 && newCallbacks <= 2,
            $"no negotiation loop: in the last {QuietMs} ms docked '{window.Name}' saw {newBounds} BoundsChanged, {newMoves} WM_WINDOWPOSCHANGED, {newWorkAreas} work-area changes, {newCallbacks} appbar callbacks");
    }

    private static void CheckIdempotentRelease(StripWindow window)
    {
        try
        {
            window.Dock.Undock();
            window.Dock.Undock();
            window.Dock.Dispose();
            window.Dock.Dispose();
            Check(!window.Dock.IsDocked, $"'{window.Name}': repeated Undock and Dispose are harmless");
        }
        catch (Exception ex)
        {
            Check(false, $"'{window.Name}': repeated Undock and Dispose are harmless ({ex.GetType().Name}: {ex.Message})");
        }

        try
        {
            window.Dock.Dock(DockHeightPx);
            window.Dock.Undock();
            Check(false, $"'{window.Name}': Dock after Dispose throws ObjectDisposedException");
        }
        catch (ObjectDisposedException)
        {
            Check(true, $"'{window.Name}': Dock after Dispose throws ObjectDisposedException");
        }
    }

    private static void PrintStart(StripWindow window, MonitorSnapshot before)
    {
        bool perMonitorV2 = AreDpiAwarenessContextsEqual(GetWindowDpiAwarenessContext(window.Handle), DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        Console.WriteLine($"monitor             : {Format(before.Monitor)}, window DPI {GetDpiForWindow(window.Handle)}");
        Console.WriteLine($"work area before    : {Format(before.Work)}");
        Check(perMonitorV2, "window is per-monitor-v2 DPI aware");
    }

    private static void PrintCounters(StripWindow window) =>
        Console.WriteLine(
            $"'{window.Name}' totals: {window.BoundsChangedCount} BoundsChanged, {window.FullScreenAppChangedCount} FullScreenAppChanged, " +
            $"{window.CallbackCount} appbar callbacks, {window.WindowPosChangedCount} WM_WINDOWPOSCHANGED, {window.WorkAreaChangedCount} WM_SETTINGCHANGE(SPI_SETWORKAREA)");

    private static void Check(bool passed, string what)
    {
        Console.WriteLine($"{(passed ? "PASS" : "FAIL")}: {what}");
        s_failed |= !passed;
    }

    /// <summary>Last resort when the run did not finish in time: give the screen space back and end the process.</summary>
    private static void GiveUp()
    {
        Console.WriteLine($"FAIL: the probe did not finish within {WatchdogMs} ms; undocking and exiting");
        StripWindow.UndockAll();
        Environment.Exit(1);
    }

    private static long WaitForWorkBottom(nint monitor, int bottom, int timeoutMs)
    {
        Stopwatch wait = Stopwatch.StartNew();
        return PumpUntil(() => Math.Abs(MonitorSnapshot.Read(monitor).Work.Bottom - bottom) <= TolerancePx, timeoutMs) ? wait.ElapsedMilliseconds : -1;
    }

    private static long WaitForWorkArea(nint monitor, PixelRect work, int timeoutMs)
    {
        Stopwatch wait = Stopwatch.StartNew();
        return PumpUntil(() => MonitorSnapshot.Read(monitor).Work == work, timeoutMs) ? wait.ElapsedMilliseconds : -1;
    }

    private static string Describe(long elapsedMs) => elapsedMs < 0 ? "TIMEOUT" : $"{elapsedMs} ms";

    private static void Pump(int milliseconds) => PumpUntil(static () => false, milliseconds);

    private static void PumpUntilElapsed(Stopwatch clock, int untilMs) => Pump((int)Math.Max(0, untilMs - clock.ElapsedMilliseconds));

    /// <summary>
    /// Dispatches window messages until <paramref name="done"/> holds or the time is up.
    /// </summary>
    /// <returns><see langword="true"/> when <paramref name="done"/> held before the timeout.</returns>
    private static bool PumpUntil(Func<bool> done, int timeoutMs)
    {
        Stopwatch elapsed = Stopwatch.StartNew();
        while (true)
        {
            while (PeekMessageW(out MSG message, 0, 0, 0, PM_REMOVE))
            {
                DispatchMessageW(in message);
            }

            if (done())
            {
                return true;
            }

            long remaining = timeoutMs - elapsed.ElapsedMilliseconds;
            if (remaining <= 0)
            {
                return false;
            }

            MsgWaitForMultipleObjectsEx(0, 0, (uint)Math.Min(remaining, 10), QS_ALLINPUT, MWMO_INPUTAVAILABLE);
        }
    }

    private static PixelRect BottomStrip(PixelRect area, int height) =>
        new(area.X, area.Bottom - height, area.Width, height);

    private static bool Overlaps(PixelRect a, PixelRect b) =>
        a.X < b.Right && b.X < a.Right && a.Y < b.Bottom && b.Y < a.Bottom;

    private static uint Rgb(byte red, byte green, byte blue) => red | ((uint)green << 8) | ((uint)blue << 16);

    /// <summary>The bounds and the work area of a monitor at one moment, in physical pixels.</summary>
    private readonly record struct MonitorSnapshot(PixelRect Monitor, PixelRect Work)
    {
        public static unsafe MonitorSnapshot Read(nint monitor)
        {
            MONITORINFO info = new() { cbSize = (uint)sizeof(MONITORINFO) };
            if (!GetMonitorInfoW(monitor, ref info))
            {
                throw new InvalidOperationException("GetMonitorInfo failed.");
            }

            return new MonitorSnapshot(ToPixelRect(info.rcMonitor), ToPixelRect(info.rcWork));
        }

        private static PixelRect ToPixelRect(RECT rect) =>
            new(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
    }
}
