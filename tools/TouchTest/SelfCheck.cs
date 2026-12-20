using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using static TouchTest.NativeMethods;

namespace TouchTest;

/// <summary>
/// --self-check: everything that can be verified without injecting input or opening a window. Touch injection is
/// initialised (that injects nothing), the structure layouts are compared with values measured from the Windows SDK
/// headers, the refresh timer is measured, the two hooks are installed and removed again, the state parser reads the
/// contract's sample, and the monitors, DPI and the placement of a run are printed.
/// </summary>
internal static class SelfCheck
{
    /// <summary>Runs the self-check. Returns 0 when every check passed, otherwise 1.</summary>
    public static int Run(Options options, string? dpiProblem)
    {
        Console.WriteLine("TouchTest self-check: no input is injected and no window is opened.");
        var report = new Report();
        report.Info(
            "process",
            $"{RuntimeInformation.ProcessArchitecture}, {(Environment.Is64BitProcess ? "64" : "32")}-bit, {RuntimeInformation.FrameworkDescription}, {RuntimeInformation.OSDescription}");
        report.Check("per-monitor DPI awareness v2", dpiProblem == null, dpiProblem ?? "the thread DPI awareness context is PER_MONITOR_AWARE_V2");
        CheckStructureLayouts(report);

        int error = TouchInjector.Initialize(2);
        report.Check(
            "InitializeTouchInjection(2, TOUCH_FEEDBACK_DEFAULT)",
            error == 0,
            error == 0 ? "touch injection is initialised for 2 contacts" : string.Create(CultureInfo.InvariantCulture, $"Win32 error {error}: {new Win32Exception(error).Message}"));
        DescribeDigitizer(report);
        report.Info("device numbers", PointerDevices.DescribeInjected());
        CheckMonitors(report, options);
        CheckRefreshTimer(report);
        CheckStateParser(report);
        CheckHooks(report);

        report.Info(
            "keyboard app",
            File.Exists(options.AppPath) ? options.AppPath + " (found)" : options.AppPath + " (not found: build src/OnScreenKeyboard.App before a run)");
        report.Info(
            "run options",
            string.Create(
                CultureInfo.InvariantCulture,
                $"--input {(options.Input == InputMode.Touch ? "touch" : "mouse")}, --tests {string.Join(",", options.Tests.Select(t => t.Name))}, --timeout {options.Timeout.TotalSeconds:0}{(options.Keep ? ", --keep" : "")}"));
        bool caps = IsToggledOn(VK_CAPITAL);
        report.Info(
            "lock keys",
            $"CapsLock {(caps ? "on (a run refuses to start while it is on)" : "off")}, NumLock {(IsToggledOn(VK_NUMLOCK) ? "on" : "off (the sections test then skips its Numpad7 check)")}");

        Console.WriteLine(report.Failures == 0
            ? "Self-check passed."
            : string.Create(CultureInfo.InvariantCulture, $"Self-check FAILED: {report.Failures} problem(s)."));
        return report.Failures == 0 ? 0 : 1;
    }

    private static unsafe void CheckStructureLayouts(Report report)
    {
        // Measured with MSVC from WinUser.h of the Windows SDK 10.0.26100 (sizeof/offsetof), for x64 and x86.
        (string Name, int Actual, int X64, int X86)[] items =
        [
            ("sizeof POINTER_TOUCH_INFO", sizeof(POINTER_TOUCH_INFO), 144, 136),
            ("offsetof POINTER_TOUCH_INFO.touchFlags", Offset<POINTER_TOUCH_INFO>(nameof(POINTER_TOUCH_INFO.touchFlags)), 96, 88),
            ("offsetof POINTER_TOUCH_INFO.rcContact", Offset<POINTER_TOUCH_INFO>(nameof(POINTER_TOUCH_INFO.rcContact)), 104, 96),
            ("offsetof POINTER_TOUCH_INFO.orientation", Offset<POINTER_TOUCH_INFO>(nameof(POINTER_TOUCH_INFO.orientation)), 136, 128),
            ("offsetof POINTER_TOUCH_INFO.pressure", Offset<POINTER_TOUCH_INFO>(nameof(POINTER_TOUCH_INFO.pressure)), 140, 132),
            ("offsetof POINTER_INFO.ptPixelLocation", Offset<POINTER_INFO>(nameof(POINTER_INFO.ptPixelLocation)), 32, 24),
            ("offsetof POINTER_INFO.PerformanceCount", Offset<POINTER_INFO>(nameof(POINTER_INFO.PerformanceCount)), 80, 72),
            ("offsetof POINTER_INFO.ButtonChangeType", Offset<POINTER_INFO>(nameof(POINTER_INFO.ButtonChangeType)), 88, 80),
            ("sizeof INPUT", sizeof(INPUT), 40, 28),
            ("offsetof INPUT.mi/ki", Offset<INPUT>(nameof(INPUT.u)), 8, 4),
            ("sizeof MOUSEINPUT", sizeof(MOUSEINPUT), 32, 24),
            ("sizeof KEYBDINPUT", sizeof(KEYBDINPUT), 24, 16),
            ("sizeof MSLLHOOKSTRUCT", sizeof(MSLLHOOKSTRUCT), 32, 24),
            ("offsetof MSLLHOOKSTRUCT.dwExtraInfo", Offset<MSLLHOOKSTRUCT>(nameof(MSLLHOOKSTRUCT.dwExtraInfo)), 24, 20),
            ("sizeof CURSORINFO", sizeof(CURSORINFO), 24, 20),
            ("sizeof MONITORINFOEXW", sizeof(MONITORINFOEXW), 104, 104),
            ("sizeof MSG", sizeof(MSG), 48, 28),
        ];
        bool is64 = Environment.Is64BitProcess;
        var wrong = items
            .Where(item => item.Actual != (is64 ? item.X64 : item.X86))
            .Select(item => string.Create(CultureInfo.InvariantCulture, $"{item.Name} is {item.Actual}, WinUser.h says {(is64 ? item.X64 : item.X86)}"))
            .ToList();
        report.Check(
            $"structure layouts against WinUser.h ({(is64 ? "64" : "32")}-bit)",
            wrong.Count == 0,
            wrong.Count == 0 ? string.Create(CultureInfo.InvariantCulture, $"all {items.Length} sizes and offsets match") : string.Join("; ", wrong));
    }

    private static int Offset<T>(string field) => Marshal.OffsetOf<T>(field).ToInt32();

    private static void DescribeDigitizer(Report report)
    {
        int digitizer = GetSystemMetrics(SM_DIGITIZER);
        if (digitizer == 0)
        {
            report.Info("touch digitizer", "none reported (injected touch does not need one)");
            return;
        }

        var parts = new List<string>();
        if ((digitizer & NID_INTEGRATED_TOUCH) != 0)
        {
            parts.Add("integrated touch");
        }

        if ((digitizer & NID_EXTERNAL_TOUCH) != 0)
        {
            parts.Add("external touch");
        }

        if ((digitizer & NID_MULTI_INPUT) != 0)
        {
            parts.Add("multi-input");
        }

        if ((digitizer & NID_READY) != 0)
        {
            parts.Add("ready");
        }

        report.Info(
            "touch digitizer",
            string.Create(CultureInfo.InvariantCulture, $"SM_DIGITIZER 0x{digitizer:X2} ({string.Join(", ", parts)}), SM_MAXIMUMTOUCHES {GetSystemMetrics(SM_MAXIMUMTOUCHES)}"));
    }

    private static void CheckMonitors(Report report, Options options)
    {
        IReadOnlyList<MonitorInfo> monitors;
        try
        {
            monitors = Monitors.Enumerate();
        }
        catch (RunAbortedException ex)
        {
            report.Check("monitors", false, ex.Message);
            return;
        }

        foreach (MonitorInfo monitor in monitors)
        {
            report.Info("monitor", monitor.ToString());
        }

        report.Info(
            "virtual screen",
            string.Create(
                CultureInfo.InvariantCulture,
                $"{GetSystemMetrics(SM_XVIRTUALSCREEN)},{GetSystemMetrics(SM_YVIRTUALSCREEN)},{GetSystemMetrics(SM_CXVIRTUALSCREEN)},{GetSystemMetrics(SM_CYVIRTUALSCREEN)}"));

        PixelRect bounds = options.Bounds ?? ScreenLayout.DefaultKeyboardBounds(Monitors.Primary(monitors));
        MonitorInfo? home = Monitors.Containing(monitors, bounds);
        if (home == null)
        {
            report.Check("keyboard bounds", false, $"{bounds} is not on any monitor");
            return;
        }

        string origin = options.Bounds == null ? "default: 70 % x 40 % of the primary work area, centred in its lower half" : "--bounds";
        bool inWorkArea = home.WorkArea.Contains(bounds, 0);
        report.Check(
            "keyboard bounds",
            true,
            $"{bounds} ({origin}) on {home.Device}{(inWorkArea ? "" : ", not entirely inside the work area")}");
        PixelRect? target = ScreenLayout.TargetRect(bounds, home, out string? problem);
        report.Check(
            "target window placement",
            target is { } rect && Monitors.Intersection(rect, bounds).Area == 0,
            target is { } placed ? $"{placed}, does not overlap the keyboard bounds" : problem ?? "no room");
    }

    private static void CheckRefreshTimer(Report report)
    {
        using PreciseTimer? timer = PreciseTimer.TryCreate();
        if (timer == null)
        {
            report.Check("contact refresh timer", false, "no waitable timer could be created");
            return;
        }

        // The refresh thread sleeps until a frame is due, so the gap of a resting contact is one such wait.
        const int Waits = 100;
        (double average, double longest) = timer.Measure(TouchInjector.RefreshIntervalMs, Waits);
        report.Check(
            "contact refresh timer",
            true,
            string.Create(
                CultureInfo.InvariantCulture,
                $"{(timer.IsHighResolution ? "high-resolution" : "standard")} waitable timer; {Waits} waits of {TouchInjector.RefreshIntervalMs} ms took {average:0.00} ms on average and " +
                $"{longest:0.00} ms at most, which is the longest a resting contact would go without a frame{(longest <= 15 ? " (limit 15 ms)" : " - WARNING: above the 15 ms limit right now (busy PC?)")}"));
    }

    private static void CheckStateParser(Report report)
    {
        // The contract's members plus members the app writes beyond it (placement, shown, panel, badge, failedSends, ...).
        const string Sample = """
            {
              "seq": 17,
              "pid": 1234, "hwnd": 987654,
              "layout": "da-DK",
              "targetKlid": "00000406",
              "placement": "Floating", "shown": true, "autoShown": false, "panel": "Keys", "badge": "",
              "window": { "x": 100, "y": 600, "w": 1400, "h": 500 },
              "visible": { "function": true, "nav": false, "numpad": false, "emoji": false, "settings": false, "touchpad": false, "suggestions": true },
              "keys": [ { "id": "KeyA", "x": 160, "y": 820, "w": 80, "h": 80 }, { "id": "ShiftLeft", "x": 100.4, "y": 900, "w": 120, "h": 80 } ],
              "controls": [
                { "id": "layout:da-DK", "x": 110, "y": 610, "w": 60, "h": 40, "text": "DA" },
                { "id": "close", "x": 1450, "y": 610, "w": 40, "h": 40 },
                { "id": "suggestion:0", "x": 400, "y": 610, "w": 120, "h": 40, "text": "hello" }
              ],
              "modifiers": { "ShiftLeft": "Latched" },
              "locks": { "caps": false, "num": true, "scroll": false },
              "suggestions": [ "hello", "help" ],
              "failedSends": 2
            }
            """;
        string? problem = null;
        try
        {
            KeyboardState state = KeyboardState.Parse(Sample);
            bool ok = state.Seq == 17 && state.Pid == 1234 && state.Hwnd == 987654 && state.Layout == "da-DK" && state.TargetKlid == "00000406"
                && state.Window == new PixelRect(100, 600, 1400, 500) && state.IsVisible("function") && !state.IsVisible("nav")
                && state.Find("KeyA") == new PixelRect(160, 820, 80, 80) && state.Find("ShiftLeft") == new PixelRect(100, 900, 120, 80)
                && state.ControlText("suggestion:0") == "hello" && state.Find("layout:da-DK") == new PixelRect(110, 610, 60, 40)
                && state.ControlText("close") == "" && state.ControlText("emoji:0") == null
                && state.Modifier("ShiftLeft") == "Latched" && state.Modifier("ShiftRight") == "(missing)"
                && !state.CapsLock && state.NumLock && state.Suggestions.SequenceEqual(["hello", "help"])
                && state.FailedSends == 2 && state.Badge.Length == 0;
            problem = ok ? null : "the sample was parsed with wrong values";
        }
        catch (FormatException ex)
        {
            problem = "the sample was rejected: " + ex.Message;
        }

        bool rejectsIncomplete;
        try
        {
            _ = KeyboardState.Parse("""{ "seq": 1, "pid": 2, "hwnd": 3, "window": { "x": 0, "y": 0, "w": 1, "h": 1 } }""");
            rejectsIncomplete = false;
        }
        catch (FormatException)
        {
            rejectsIncomplete = true;
        }

        report.Check(
            "state file parser",
            problem == null && rejectsIncomplete,
            problem ?? (rejectsIncomplete ? "reads the contract's sample and rejects a state without keys" : "accepted a state without keys"));
    }

    private static void CheckHooks(Report report)
    {
        try
        {
            using (new ForegroundWatcher(0))
            {
            }

            using (new MouseClickCounter())
            {
            }

            report.Check("hooks", true, "the WinEvent foreground hook and the WH_MOUSE_LL hook were installed and removed on their message-loop threads");
        }
        catch (RunAbortedException ex)
        {
            report.Check("hooks", false, ex.Message);
        }
    }

    private sealed class Report
    {
        public int Failures { get; private set; }

        public void Check(string label, bool passed, string detail)
        {
            if (!passed)
            {
                Failures++;
            }

            Console.WriteLine($"  {(passed ? "ok  " : "FAIL")}  {label}: {detail}");
        }

        public void Info(string label, string detail) => Console.WriteLine($"  info  {label}: {detail}");
    }
}
