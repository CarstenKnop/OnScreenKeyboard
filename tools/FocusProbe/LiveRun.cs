using System.Diagnostics;
using OnScreenKeyboard.FocusTracking;
using OnScreenKeyboard.FocusTracking.Internal;

namespace FocusProbe;

/// <summary>The options of a live run.</summary>
/// <param name="Seconds">How long to watch.</param>
/// <param name="Cycles">How many quick start/stop cycles to run after watching.</param>
/// <param name="SkipStop">Leave Main with the watcher running (tests that the process still exits).</param>
/// <param name="ShowNames">Print accessible names of editable elements (they may contain private text).</param>
/// <param name="TapOnField">Set <see cref="TextFocusWatcher.TapMustHitField"/>: only a tap on the field itself counts.</param>
internal sealed record LiveOptions(int Seconds, int Cycles, bool SkipStop, bool ShowNames, bool TapOnField = false);

/// <summary>Starts a <see cref="TextFocusWatcher"/> and prints what it reports. Observes only.</summary>
internal sealed class LiveRun
{
    private static readonly TimeSpan StartupWait = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan StopLimit = TimeSpan.FromSeconds(1);

    private readonly LiveOptions _options;
    private readonly object _consoleGate = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Dictionary<string, List<double>> _delays = [];
    private WinEventFocusMonitor? _winEvents;
    private int _eventCount;
    private int _focusEventCount;
    private int _gestureCount;

    public LiveRun(LiveOptions options) => _options = options;

    /// <summary>Runs the probe.</summary>
    /// <returns>0 when registration and shutdown behaved, 1 otherwise.</returns>
    public int Run()
    {
        bool ok = true;
        PrintDevices();

        using WinEventFocusMonitor winEvents = new();
        winEvents.Start();
        _winEvents = winEvents;
        Print("probe", winEvents.IsHooked
            ? "EVENT_OBJECT_FOCUS WinEvent hook installed (out of context, for measuring UI Automation event delays)"
            : "EVENT_OBJECT_FOCUS WinEvent hook could not be installed; no delay measurements");

        TextFocusWatcher watcher = new() { TapMustHitField = _options.TapOnField };
        watcher.DiagnosticMessage += message => Print("diag", message);
        watcher.FocusTraced += OnTrace;
        watcher.GestureTraced += OnGesture;
        watcher.TextFocusGained += info => PrintEvent("TextFocusGained", info);
        watcher.TextFieldTouched += info => PrintEvent("TextFieldTouched", info);
        watcher.TextFieldBroughtForward += info => PrintEvent("TextFieldBroughtForward", info);
        watcher.TextFocusLost += () =>
        {
            Interlocked.Increment(ref _eventCount);
            Print("EVENT", "TextFocusLost");
        };

        long started = Stopwatch.GetTimestamp();
        watcher.Start();
        Print("probe", $"Start() returned after {Stopwatch.GetElapsedTime(started).TotalMilliseconds:0.0} ms");
        while ((!watcher.IsTouchInputActive || !watcher.IsUIAutomationActive) && Stopwatch.GetElapsedTime(started) < StartupWait)
        {
            Thread.Sleep(10);
        }

        Print("probe", $"Raw Input touch/pen registration: {(watcher.IsTouchInputActive ? "ACTIVE" : "NOT ACTIVE")}");
        Print("probe", $"UI Automation focus-changed handler: {(watcher.IsUIAutomationActive ? "ACTIVE" : "NOT ACTIVE")}");
        ok &= watcher.IsTouchInputActive && watcher.IsUIAutomationActive;

        Print("probe", $"watching for {_options.Seconds} s; IsTextFocused={watcher.IsTextFocused}; TapMustHitField={watcher.TapMustHitField}");
        Thread.Sleep(TimeSpan.FromSeconds(_options.Seconds));
        Print("probe",
            $"{_focusEventCount} UI Automation focus event(s) evaluated, {_gestureCount} touch/pen gesture(s) received through Raw Input,"
            + $" {_eventCount} watcher event(s) raised");
        PrintDelaySummary();

        if (_options.SkipStop)
        {
            Print("probe", "leaving Main WITHOUT Stop()/Dispose(): the process must still exit at once");
            return ok ? 0 : 1;
        }

        ok &= StopAndReport(watcher, "Stop()");
        watcher.Dispose();

        for (int cycle = 1; cycle <= _options.Cycles; cycle++)
        {
            using TextFocusWatcher quick = new();
            quick.Start();
            DateTime until = DateTime.UtcNow.AddSeconds(2);
            while ((!quick.IsTouchInputActive || !quick.IsUIAutomationActive) && DateTime.UtcNow < until)
            {
                Thread.Sleep(5);
            }

            bool active = quick.IsTouchInputActive && quick.IsUIAutomationActive;
            Thread.Sleep(200);
            ok &= active;
            ok &= StopAndReport(quick, $"cycle {cycle}: {(active ? "registered" : "REGISTRATION FAILED")}, Stop()");
        }

        Print("probe", ok ? "result: OK" : "result: PROBLEMS (see above)");
        return ok ? 0 : 1;
    }

    private bool StopAndReport(TextFocusWatcher watcher, string label)
    {
        long started = Stopwatch.GetTimestamp();
        watcher.Stop();
        TimeSpan elapsed = Stopwatch.GetElapsedTime(started);
        StopReport? report = watcher.LastStopReport;
        string details = report is { } r
            ? $"touch thread {(r.TouchThreadEnded ? "ended" : "STILL RUNNING")}, focus thread {(r.FocusThreadEnded ? "ended" : "STILL RUNNING")}"
              + (r.HandlerRemovalTime is { } removal ? $", RemoveFocusChangedEventHandler {removal.TotalMilliseconds:0.0} ms" : string.Empty)
            : "no report";
        bool ok = elapsed < StopLimit && report is { TouchThreadEnded: true, FocusThreadEnded: true };
        Print("probe", $"{label} returned after {elapsed.TotalMilliseconds:0.0} ms ({details}){(ok ? string.Empty : "  <-- PROBLEM")}");
        return ok;
    }

    private void PrintDevices()
    {
        IReadOnlyList<TouchDeviceInfo> devices = TextFocusWatcher.GetTouchDevices();
        Print("probe", $"touch screens and pens (GetRawInputDeviceList, usage page 0x0D): {devices.Count}");
        foreach (TouchDeviceInfo device in devices)
        {
            string display = device.Display is { } d ? $"({d.X},{d.Y} {d.Width}x{d.Height})" : "none";
            Print("probe",
                $"  {(device.IsPen ? "pen" : "touch screen")} 0x{device.DeviceHandle:X} VID_{device.VendorId:X4} PID_{device.ProductId:X4}"
                + $" slots={device.ContactSlots} contactCount={device.ReportsContactCount} hidPosition={device.ReportsPosition}"
                + $" display={display} path={device.DevicePath}");
        }
    }

    private void OnTrace(FocusTrace trace)
    {
        string delay = string.Empty;
        if (trace.Source == "event")
        {
            Interlocked.Increment(ref _focusEventCount);
            if (_winEvents?.DelayBefore(trace.ProcessId, trace.Arrived) is { } d)
            {
                delay = $", WinEvent->UIA {d.TotalMilliseconds:0} ms";
                RecordDelay(trace.ProcessName.Length > 0 ? trace.ProcessName : $"pid {trace.ProcessId}", d.TotalMilliseconds);
            }
        }

        string name = _options.ShowNames && trace.Name.Length > 0 ? $" name=\"{trace.Name}\"" : string.Empty;
        string field = trace.FieldBounds is { } f ? $" field=({f.X},{f.Y} {f.Width}x{f.Height})" : string.Empty;
        double evaluation = (trace.Evaluated - trace.Arrived).TotalMilliseconds;
        Print(trace.Source == "event" ? "uia" : "look", $"{trace.Verdict,-12} {trace.Description}{name}{field} (evaluated in {evaluation:0.0} ms{delay})");
    }

    private void OnGesture(TouchGesture gesture)
    {
        Interlocked.Increment(ref _gestureCount);
        string kind = gesture.IsTap ? "tap" : gesture.MaxContacts > 1 ? $"{gesture.MaxContacts}-contact gesture" : "drag";
        string where = gesture.DownPoint is { } down ? $" at ({down.X},{down.Y})"
            : gesture.CursorPoint is { } cursor ? $" near the cursor ({cursor.X},{cursor.Y})"
            : " (no position)";
        double duration = gesture.Up is { } up ? (up - gesture.Down).TotalMilliseconds : 0;
        Print("touch", $"{kind}{where}, {duration:0} ms{(gesture.HitIgnoredWindow ? ", on an ignored window" : string.Empty)}");
    }

    private void RecordDelay(string process, double milliseconds)
    {
        lock (_delays)
        {
            if (!_delays.TryGetValue(process, out List<double>? list))
            {
                _delays[process] = list = [];
            }

            list.Add(milliseconds);
        }
    }

    private void PrintDelaySummary()
    {
        lock (_delays)
        {
            if (_delays.Count == 0)
            {
                Print("probe", "WinEvent->UIA focus delay: no focus change with a matching WinEvent was observed");
                return;
            }

            foreach ((string process, List<double> values) in _delays)
            {
                string rest = values.Count > 1
                    ? $", then median {Median(values.Skip(1)):0} ms over {values.Count - 1} more"
                    : string.Empty;
                Print("probe", $"WinEvent->UIA focus delay for {process}: first {values[0]:0} ms{rest}");
            }
        }
    }

    private static double Median(IEnumerable<double> values)
    {
        double[] sorted = [.. values.Order()];
        return sorted.Length == 0 ? 0 : sorted.Length % 2 == 1 ? sorted[sorted.Length / 2] : (sorted[(sorted.Length / 2) - 1] + sorted[sorted.Length / 2]) / 2;
    }

    private void PrintEvent(string kind, TextFocusInfo info)
    {
        Interlocked.Increment(ref _eventCount);
        string bounds = info.Bounds is { } b ? $"({b.X},{b.Y} {b.Width}x{b.Height})" : "none";
        string caret = info.CaretBounds is { } c ? $" caret=({c.X},{c.Y} {c.Width}x{c.Height})" : string.Empty;
        string name = _options.ShowNames ? $" name=\"{info.Name}\"" : string.Empty;
        Print("EVENT",
            $"{kind} {info.ControlType} {info.ProcessName} pid={info.ProcessId} hwnd=0x{info.WindowHandle:X} byTouch={info.ByTouch}"
            + $" password={info.IsPassword} terminal={info.IsTerminal} class={info.ClassName} framework={info.FrameworkId}"
            + $" bounds={bounds}{caret}{name}");
    }

    private void Print(string kind, string message)
    {
        lock (_consoleGate)
        {
            Console.WriteLine($"[{_clock.Elapsed.TotalSeconds,8:0.000} s {DateTime.Now:HH:mm:ss.fff}] {kind,-5} {message}");
        }
    }
}
