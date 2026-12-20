using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using static TouchTest.NativeMethods;

namespace TouchTest;

/// <summary>A run of the selected tests: setup, the tests, cleanup, summary.</summary>
internal static class Runner
{
    private enum Outcome
    {
        NotRun,
        Passed,
        Failed,
        Skipped,
    }

    /// <summary>Runs the tests and returns the exit code: the number of failed tests plus the tests that could not run.</summary>
    public static int Run(Options options)
    {
        var outcomes = new Dictionary<string, (Outcome Outcome, string Note)>(StringComparer.Ordinal);
        foreach (TestCase test in options.Tests)
        {
            outcomes[test.Name] = test.TouchOnly && options.Input == InputMode.Mouse ? (Outcome.Skipped, "touch only") : (Outcome.NotRun, "");
        }

        int runnable = outcomes.Values.Count(o => o.Outcome != Outcome.Skipped);
        var clock = new RunClock(options.Timeout);
        var resources = new Resources(options.Keep);
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"TouchTest: --input {(options.Input == InputMode.Touch ? "touch" : "mouse")}, tests {string.Join(",", options.Tests.Select(t => t.Name))}, timeout {options.Timeout.TotalSeconds:0} s"));
        Console.WriteLine("Real input is injected now: do not use the mouse, keyboard or screen until the run ends (Ctrl+C stops it).");

        string? current = null;
        using (new Interruptions(clock, resources, runnable))
        {
            try
            {
                Session session = Setup(options, clock, resources);
                foreach (TestCase test in options.Tests)
                {
                    if (outcomes[test.Name].Outcome == Outcome.Skipped)
                    {
                        Console.WriteLine();
                        Console.WriteLine($"SKIP {test.Name} (touch only; --input mouse)");
                        continue;
                    }

                    current = test.Name;
                    outcomes[test.Name] = RunTest(session, test);
                    current = null;
                }
            }
            catch (RunAbortedException ex)
            {
                Abort(ex.Message, current, outcomes, resources);
            }
            catch (Exception ex)
            {
                Abort("internal error: " + ex, current, outcomes, resources);
            }
            finally
            {
                Console.WriteLine();
                resources.Cleanup();
            }
        }

        Console.WriteLine();
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Summary ({clock.Elapsed.TotalSeconds:0.0} s):"));
        foreach (TestCase test in options.Tests)
        {
            (Outcome outcome, string note) = outcomes[test.Name];
            string word = outcome switch
            {
                Outcome.Passed => "PASS",
                Outcome.Failed => "FAIL",
                Outcome.Skipped => "SKIP",
                _ => "NOT RUN",
            };
            Console.WriteLine($"  {word,-7} {test.Name}{(note.Length > 0 ? " - " + note : "")}");
        }

        int exitCode = outcomes.Values.Count(o => o.Outcome is Outcome.Failed or Outcome.NotRun);
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Exit code {exitCode} (failed or not run)."));
        return exitCode;
    }

    private static void Abort(string reason, string? current, Dictionary<string, (Outcome Outcome, string Note)> outcomes, Resources resources)
    {
        resources.Input?.ReleaseAll();
        Console.WriteLine();
        Console.WriteLine("ABORTED: " + reason);
        if (current != null)
        {
            Console.WriteLine($"FAIL {current} (run aborted)");
            outcomes[current] = (Outcome.Failed, "run aborted: " + FirstLine(reason));
        }

        foreach (string name in outcomes.Where(o => o.Value.Outcome == Outcome.NotRun).Select(o => o.Key).ToList())
        {
            outcomes[name] = (Outcome.NotRun, "run aborted before it");
        }
    }

    private static (Outcome, string) RunTest(Session session, TestCase test)
    {
        Console.WriteLine();
        Console.WriteLine($"== {test.Name}: {test.Description}");
        var t = new TestContext();
        KeyboardState before = session.State();
        try
        {
            session.Prepare(test.NeedsDanish);
            test.Run(session, t);
        }
        catch (TestFailedException ex)
        {
            t.Fail("the test could not go on", ex.Message);
        }

        DescribeAppDiagnostics(before, session.State());
        IReadOnlyList<ForegroundChange> lost = [.. session.Foreground.LostSince(t.Started).Where(change => change.Window != session.EditorWindow)];
        foreach (ForegroundChange change in lost.Take(3))
        {
            t.Fail(
                "foreground window (EVENT_SYSTEM_FOREGROUND)",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"expected the target window throughout, actual {change.Description} {Stopwatch.GetElapsedTime(t.Started, change.Timestamp).TotalMilliseconds:0} ms into the test"));
        }

        if (lost.Count > 3)
        {
            t.Fail("foreground window (EVENT_SYSTEM_FOREGROUND)", string.Create(CultureInfo.InvariantCulture, $"{lost.Count - 3} more changes"));
        }

        bool passed = t.Failures == 0;
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{(passed ? "PASS" : "FAIL")} {test.Name} ({RunClock.MillisecondsSince(t.Started) / 1000:0.0} s)"));
        return passed
            ? (Outcome.Passed, "")
            : (Outcome.Failed, string.Create(CultureInfo.InvariantCulture, $"{t.Failures} check(s) failed"));
    }

    /// <summary>Reports what the app itself says about trouble (state members outside the contract; information only).</summary>
    private static void DescribeAppDiagnostics(KeyboardState before, KeyboardState after)
    {
        if (after.Pid == before.Pid && after.FailedSends > before.FailedSends)
        {
            TestContext.Info(string.Create(
                CultureInfo.InvariantCulture,
                $"the app reports failed SendInput calls during this test: failedSends went from {before.FailedSends} to {after.FailedSends}"));
        }

        if (after.Pid == before.Pid && before.FingerCopies >= 0 && after.FingerCopies > before.FingerCopies)
        {
            TestContext.Info(string.Create(
                CultureInfo.InvariantCulture,
                $"the app ignored {after.FingerCopies - before.FingerCopies} mouse button message(s) as the copy Windows makes of a finger; " +
                $"WPF alone would have taken {Math.Max(0, after.FingerCopiesWpfMissed - Math.Max(0, before.FingerCopiesWpfMissed))} of them for a mouse click"));
        }

        if (after.Badge.Length > 0)
        {
            TestContext.Info("the keyboard shows the warning " + Display.Quote(after.Badge));
        }
    }

    private static Session Setup(Options options, RunClock clock, Resources resources)
    {
        if (IsToggledOn(VK_CAPITAL))
        {
            throw new RunAbortedException("CapsLock is on: the expected texts assume it is off. Switch CapsLock off and start again (nothing was injected).");
        }

        if (!File.Exists(options.AppPath))
        {
            throw new RunAbortedException($"the keyboard app was not found: {options.AppPath} (build src/OnScreenKeyboard.App first, or pass --app; nothing was injected)");
        }

        IReadOnlyList<MonitorInfo> monitors = Monitors.Enumerate();
        PixelRect bounds = options.Bounds ?? ScreenLayout.DefaultKeyboardBounds(Monitors.Primary(monitors));
        MonitorInfo monitor = Monitors.Containing(monitors, bounds)
            ?? throw new RunAbortedException($"the keyboard bounds {bounds} are not on any monitor");
        PixelRect targetRect = ScreenLayout.TargetRect(bounds, monitor, out string? problem)
            ?? throw new RunAbortedException(problem ?? "there is no room for the target window");
        Console.WriteLine($"monitor {monitor}");
        Console.WriteLine($"keyboard bounds {bounds}{(options.Bounds == null ? " (default)" : " (--bounds)")}, target window {targetRect}");

        resources.SaveCursor();
        resources.BeginTimerPeriod();
        IPointerInput input = options.Input == InputMode.Touch
            ? TouchInjector.Create(maxContacts: 2, holdJitter: 1, options.DeviceNumbersFrom)
            : new MouseInjector();
        resources.Input = input;
        if (options.Input == InputMode.Touch)
        {
            Console.WriteLine("touch injection: " + PointerDevices.DescribeInjected());
        }

        // The target first, so that the app finds it in the foreground when it starts (and its start is checked too).
        TargetWindow target = TargetWindow.Open(targetRect);
        resources.Target = target;
        ActivateTarget(clock, target, "the target window could not be made the foreground window");
        var foregroundWatcher = new ForegroundWatcher(target.Handle);
        resources.Foreground = foregroundWatcher;

        string statePath = Path.Combine(Path.GetTempPath(), "TouchTest", string.Create(CultureInfo.InvariantCulture, $"state-{Environment.ProcessId}.json"));
        Directory.CreateDirectory(Path.GetDirectoryName(statePath)!);
        KeyboardApp app = KeyboardApp.Start(options.AppPath, bounds, statePath, options.PadEngine is { } engine ? ["--pad-engine", engine] : null);
        resources.App = app;
        Console.WriteLine("started " + app.CommandLine);
        KeyboardState first = app.WaitForFirstState(clock);
        DescribeFirstState(first, bounds, targetRect);

        clock.Sleep(300);
        string? startupFocusProblem = null;
        nint foreground = GetForegroundWindow();
        if (foreground != target.Handle)
        {
            startupFocusProblem = Display.Window(foreground);
            Console.WriteLine($"WARN  right after the keyboard app started, the foreground window was {startupFocusProblem}; the target window is brought back once (the focus test reports this)");
            ActivateTarget(clock, target, "the target window could not be brought back to the foreground after the app started");
        }

        return new Session(clock, input, target, app, foregroundWatcher, startupFocusProblem);
    }

    private static void ActivateTarget(RunClock clock, TargetWindow target, string failure)
    {
        if (target.BringToForeground() || clock.WaitUntil(() => GetForegroundWindow() == target.Handle, 2000))
        {
            return;
        }

        throw new RunAbortedException(
            $"{failure}: the foreground window is {Display.Window(GetForegroundWindow())}. Windows lets a process take the foreground only in some " +
            "situations; start TouchTest from a console window that is in the foreground, and do not touch anything meanwhile.");
    }

    private static void DescribeFirstState(KeyboardState state, PixelRect bounds, PixelRect targetRect)
    {
        string visible = string.Join(" ", state.Visible.Select(v => v.Value ? v.Key : v.Key + "-"));
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"app pid {state.Pid}, window 0x{state.Hwnd:X} at {state.Window}, layout {state.Layout}, targetKlid \"{state.TargetKlid}\", " +
            $"{state.Keys.Count} keys, {state.Controls.Count} controls, visible: {visible}, caps {OnOff(state.CapsLock)}, num {OnOff(state.NumLock)}"));

        var warnings = new List<string>();
        if (!state.Window.IsCloseTo(bounds, 2))
        {
            warnings.Add($"the keyboard window {state.Window} differs from the requested bounds {bounds}");
        }

        if (WindowRectOf(state.Hwnd) is { } real && !real.IsCloseTo(state.Window, 2))
        {
            warnings.Add($"the window rectangle in the state file {state.Window} differs from GetWindowRect {real}");
        }

        var outside = state.Keys.Where(k => !state.Window.Contains(k.Value, 2)).Select(k => k.Key)
            .Concat(state.Controls.Where(c => !state.Window.Contains(c.Value.Rect, 2)).Select(c => c.Key)).ToList();
        if (outside.Count > 0)
        {
            warnings.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"{outside.Count} keys or controls lie outside the window (presses there are refused): {string.Join(" ", outside.Take(10))}"));
        }

        if (Monitors.Intersection(state.Window, targetRect).Area > 0)
        {
            warnings.Add($"the keyboard window {state.Window} overlaps the target window {targetRect}");
        }

        (string Section, bool Expected)[] defaults =
        [
            ("function", true), ("nav", false), ("numpad", false), ("emoji", false), ("touchpad", false), ("suggestions", true),
        ];
        foreach ((string section, bool expected) in defaults.Where(d => state.IsVisible(d.Section) != d.Expected))
        {
            warnings.Add($"visible.{section} is {OnOff(!expected)}, the --test-mode default is {OnOff(expected)}");
        }

        if (state.Layout != "da-DK")
        {
            warnings.Add($"the layout is \"{state.Layout}\", the --test-mode default is da-DK");
        }

        foreach (string warning in warnings)
        {
            Console.WriteLine("WARN  " + warning);
        }
    }

    private static string OnOff(bool on) => on ? "on" : "off";

    private static string FirstLine(string text)
    {
        int end = text.IndexOfAny(['\r', '\n']);
        return end < 0 ? text : text[..end];
    }

    /// <summary>Everything that has to be undone at the end of the run, also from other threads in an emergency.</summary>
    private sealed class Resources(bool keepApp)
    {
        private volatile IPointerInput? input;
        private volatile TargetWindow? target;
        private volatile KeyboardApp? app;
        private (int X, int Y)? cursor;
        private bool timerPeriod;
        private int finished;

        public IPointerInput? Input { get => input; set => input = value; }

        public TargetWindow? Target { get => target; set => target = value; }

        public ForegroundWatcher? Foreground { get; set; }

        public KeyboardApp? App { get => app; set => app = value; }

        public void SaveCursor()
        {
            if (GetCursorPos(out POINT point))
            {
                cursor = (point.x, point.y);
            }
        }

        public void BeginTimerPeriod() => timerPeriod = timeBeginPeriod(1) == 0;

        /// <summary>The orderly end of the run, on the main thread. Every step runs even when an earlier one fails.</summary>
        public void Cleanup()
        {
            if (Interlocked.Exchange(ref finished, 1) == 1)
            {
                return;
            }

            Step("releasing all contacts and buttons", () => Input?.ReleaseAll());
            Step("stopping the foreground watcher", () => Foreground?.Dispose());
            Step("ending the keyboard app", () =>
            {
                if (App != null)
                {
                    Console.WriteLine("cleanup: " + App.Close(keepApp));
                }
            });
            Step("reading the app's error log", ReportAppErrors);
            Step("checking modifier keys", ReportStuckModifiers);
            Step("closing the target window", () => Target?.Dispose());
            Step("ending touch injection", () =>
            {
                if (Input is TouchInjector touch)
                {
                    TouchStats stats = touch.Stats;
                    Console.WriteLine(string.Create(
                        CultureInfo.InvariantCulture,
                        $"cleanup: touch frames {stats.Frames}, refresh frames {stats.Refreshes}, longest gap between frames of a held contact {stats.LongestGapMs:0.0} ms (limit 15 ms)"));
                }

                Input?.Dispose();
            });
            Step("restoring the cursor position", RestoreCursor);
            Step("restoring the timer resolution", EndTimerPeriod);
            if (!keepApp)
            {
                Step("deleting the state file", () => App?.DeleteStateFile());
            }

            Step("releasing the app's process handle", () => App?.Dispose());
        }

        /// <summary>The fast end of the run from another thread (second Ctrl+C, console closing, watchdog). Never throws.</summary>
        public void Emergency()
        {
            if (Interlocked.Exchange(ref finished, 1) == 1)
            {
                return;
            }

            Quietly(() => Input?.ReleaseAll());
            if (!keepApp)
            {
                Quietly(() => App?.KillQuietly());
            }

            Quietly(() =>
            {
                IReadOnlyList<string> released = StuckModifiers.ReleaseAll();
                if (released.Count > 0)
                {
                    Console.Error.WriteLine("released stuck modifier keys: " + string.Join(", ", released));
                }
            });
            Quietly(RestoreCursor);
            Quietly(EndTimerPeriod);
        }

        private void ReportAppErrors()
        {
            const int TailLines = 20;
            if (App?.ErrorLogWrittenSinceStart() is not { } log)
            {
                return;
            }

            using var stream = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            var lines = new Queue<string>();
            while (reader.ReadLine() is { } line)
            {
                lines.Enqueue(line);
                if (lines.Count > TailLines)
                {
                    _ = lines.Dequeue();
                }
            }

            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"cleanup: the keyboard app logged errors during the run to {log}; its last {lines.Count} lines:"));
            foreach (string line in lines)
            {
                Console.WriteLine("  | " + line);
            }
        }

        private static void ReportStuckModifiers()
        {
            IReadOnlyList<string> down = StuckModifiers.Down();
            if (down.Count == 0)
            {
                Console.WriteLine("cleanup: no modifier key is down");
                return;
            }

            IReadOnlyList<string> released = StuckModifiers.ReleaseAll();
            Thread.Sleep(50);
            IReadOnlyList<string> still = StuckModifiers.Down();
            Console.WriteLine(
                $"cleanup: WARNING modifier keys were down after the run: {string.Join(", ", down)}; key-up sent by scan code for {string.Join(", ", released)}" +
                (still.Count > 0 ? "; still down: " + string.Join(", ", still) : "; all are up now"));
        }

        private static void Step(string what, Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"cleanup: {what} failed: {ex.Message}");
            }
        }

        private static void Quietly(Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("emergency cleanup step failed: " + ex.Message);
            }
        }

        private void RestoreCursor()
        {
            if (cursor is { } point)
            {
                _ = SetCursorPos(point.X, point.Y);
            }
        }

        private void EndTimerPeriod()
        {
            if (timerPeriod)
            {
                timerPeriod = false;
                _ = timeEndPeriod(1);
            }
        }
    }

    /// <summary>
    /// Ctrl+C (first: release everything and stop at the next step; second: emergency exit), the console being closed
    /// or the session ending (emergency cleanup), and a watchdog that forces an exit 20 s after the global timeout.
    /// </summary>
    private sealed class Interruptions : IDisposable
    {
        private readonly RunClock clock;
        private readonly Resources resources;
        private readonly int forcedExitCode;
        private readonly PosixSignalRegistration hangup;
        private readonly PosixSignalRegistration terminate;
        private readonly System.Threading.Timer watchdog;
        private int interrupts;

        public Interruptions(RunClock clock, Resources resources, int forcedExitCode)
        {
            this.clock = clock;
            this.resources = resources;
            this.forcedExitCode = forcedExitCode;
            Console.CancelKeyPress += OnCancelKeyPress;
            hangup = PosixSignalRegistration.Create(PosixSignal.SIGHUP, OnTerminating);
            terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, OnTerminating);
            watchdog = new System.Threading.Timer(OnWatchdog, null, clock.Limit + TimeSpan.FromSeconds(20), Timeout.InfiniteTimeSpan);
        }

        public void Dispose()
        {
            Console.CancelKeyPress -= OnCancelKeyPress;
            hangup.Dispose();
            terminate.Dispose();
            watchdog.Dispose();
        }

        private void OnCancelKeyPress(object? sender, ConsoleCancelEventArgs e)
        {
            e.Cancel = true;
            if (Interlocked.Increment(ref interrupts) == 1)
            {
                clock.Stop("aborted by Ctrl+C");
                resources.Input?.ReleaseAll();
                Console.Error.WriteLine("Ctrl+C: all contacts and buttons released; the run stops at the next step (Ctrl+C again exits at once).");
                return;
            }

            Console.Error.WriteLine("Ctrl+C again: emergency exit.");
            resources.Emergency();
            Environment.Exit(forcedExitCode);
        }

        private void OnTerminating(PosixSignalContext context)
        {
            clock.Stop("the console is closing or the session is ending");
            resources.Emergency();
        }

        private void OnWatchdog(object? state)
        {
            Console.Error.WriteLine("The run did not end within 20 s after the global timeout: emergency exit.");
            resources.Emergency();
            Environment.Exit(forcedExitCode);
        }
    }
}
