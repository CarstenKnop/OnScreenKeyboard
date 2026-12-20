using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using static TouchTest.NativeMethods;

namespace TouchTest;

/// <summary>
/// One run against a started keyboard app: the only way the tests press anything. Every press and every move of a
/// contact first passes the safety guard: the point must lie inside the keyboard window that the app reports and
/// that really exists, the window under the point must belong to the app, and the target window must be the
/// foreground window. Otherwise all input is released and the run is aborted.
/// </summary>
internal sealed class Session(
    RunClock clock,
    IPointerInput input,
    TargetWindow target,
    KeyboardApp app,
    ForegroundWatcher foreground,
    string? startupFocusProblem)
{
    /// <summary>How long a tap keeps the contact down (as in the verified PowerShell harness).</summary>
    public const int TapHoldMs = 80;

    /// <summary>The pause after a tap before the next action.</summary>
    public const int TapGapMs = 60;

    /// <summary>Characters that arrive later than this after a lift (or slide) count as typed after it.</summary>
    public const int LateGraceMs = 150;

    /// <summary>The time between two frames of <see cref="Glide"/>: a touch screen reports a finger about 120 times a second.</summary>
    public const int GlideFrameMs = 8;

    private const int QuietMs = 150;
    private const int StateTimeoutMs = 1500;

    /// <summary>Keys the harness never presses: with them, later taps would form Ctrl, Win or Alt combinations (Alt+F4 and the like).</summary>
    private static readonly HashSet<string> NeverPressed = new(StringComparer.Ordinal)
    {
        "ControlLeft", "ControlRight", "MetaLeft", "MetaRight", "AltLeft", "ContextMenu",
    };

    /// <summary>The modifier keys the tests use; only these are released by tapping when a test starts.</summary>
    private static readonly HashSet<string> TestModifiers = new(StringComparer.Ordinal) { "ShiftLeft", "ShiftRight", "AltRight" };

    /// <summary>The time budget of the run.</summary>
    public RunClock Clock => clock;

    /// <summary>The window that receives the text.</summary>
    public TargetWindow Target => target;

    /// <summary>The keyboard app under test.</summary>
    public KeyboardApp App => app;

    /// <summary>Foreground changes during the run.</summary>
    public ForegroundWatcher Foreground => foreground;

    /// <summary>The window that was in the foreground right after the app started, when it was not the target; otherwise null.</summary>
    public string? StartupFocusProblem => startupFocusProblem;

    /// <summary>How often the foreground window was checked after or during a tap (always the target, or the run was aborted).</summary>
    public int ForegroundChecks { get; private set; }

    /// <summary>
    /// While true, a window of the app that takes the focus on purpose (its text editor, never the keyboard itself) may be
    /// in the foreground instead of the target window, and its controls may be pressed.
    /// </summary>
    public bool EditorMayHaveFocus { get; set; }

    /// <summary>The app's text editor once a test opened it: it is meant to take the focus.</summary>
    public nint EditorWindow { get; set; }

    /// <summary>The app's current state.</summary>
    public KeyboardState State() => app.Read();

    /// <summary>Waits; aborts the run on Ctrl+C or the global timeout.</summary>
    public void Sleep(int milliseconds) => clock.Sleep(milliseconds);

    /// <summary>Taps a key or control with <paramref name="contact"/>: down, <see cref="TapHoldMs"/>, up, <see cref="TapGapMs"/>.</summary>
    public void Tap(string id, int contact = 0)
    {
        Press(id, contact);
        try
        {
            clock.Sleep(TapHoldMs);
            RequireForeground($"while {id} is pressed");
        }
        finally
        {
            input.Up(contact);
        }

        clock.Sleep(TapGapMs);
        RequireForeground($"after tapping {id}");
    }

    /// <summary>Taps the keys or controls one after the other with contact 0.</summary>
    public void TapAll(params string[] ids)
    {
        foreach (string id in ids)
        {
            Tap(id);
        }
    }

    /// <summary>Puts <paramref name="contact"/> down on the centre of a key or control and leaves it down. Returns the point.</summary>
    public (int X, int Y) Press(string id, int contact = 0)
    {
        if (NeverPressed.Contains(id))
        {
            input.ReleaseAll();
            throw new RunAbortedException($"refusing to press {id}: the harness never presses Ctrl, Win, left Alt or Menu keys");
        }

        KeyboardState state = State();
        PixelRect rect = state.Find(id) ?? throw new TestFailedException($"\"{id}\" is not on the keyboard (neither in keys nor in controls of the state file)");
        PressAt(rect.CenterX, rect.CenterY, contact, id, state);
        return (rect.CenterX, rect.CenterY);
    }

    /// <summary>Puts <paramref name="contact"/> down at a point and leaves it down.</summary>
    public void PressAt(int x, int y, int contact, string what, KeyboardState state)
    {
        if (contact < 0 || contact >= input.MaxContacts)
        {
            throw new TestFailedException(string.Create(
                CultureInfo.InvariantCulture,
                $"pressing {what} needs contact {contact}, but --input {(input.Mode == InputMode.Touch ? "touch" : "mouse")} has {input.MaxContacts}"));
        }

        Guard(x, y, state, "pressing " + what);
        input.Approach(x, y);
        if (input.Mode == InputMode.Mouse)
        {
            // Moving the cursor took a moment: check again right before the button goes down.
            Guard(x, y, state, "pressing " + what);
        }

        input.Down(contact, x, y);
    }

    /// <summary>Moves a contact that is down; the new point passes the same guard as a press.</summary>
    public void Move(int contact, int x, int y, string what, KeyboardState state)
    {
        Guard(x, y, state, what);
        input.Move(contact, x, y);
    }

    /// <summary>Lifts a contact.</summary>
    public void Lift(int contact) => input.Up(contact);

    /// <summary>
    /// For the report of a tap that did nothing: where the key or control is, which window is at its middle now
    /// and which window is in the foreground (class and program, never a title).
    /// </summary>
    public string WhereIs(string id)
    {
        if (State().Find(id) is not { } rect)
        {
            return $"\"{id}\" is not on the keyboard";
        }

        return $"{id} is at {rect}; the window there is {Display.Window(WindowAt(rect.CenterX, rect.CenterY))}; the foreground window is {Display.Window(GetForegroundWindow())}";
    }

    /// <summary>
    /// Moves contacts that are down along straight lines the way a touch screen reports fingers: one frame every
    /// <see cref="GlideFrameMs"/> in which every contact is where a finger at an even speed would be by then, and
    /// no frame in between. (Windows' touchpad logic works out how fast a finger is from the time between two
    /// frames; a step that follows a refresh frame within a millisecond looks like a very fast finger.) Every
    /// point passes the same guard as a press. <paramref name="each"/> runs after every frame; when it returns
    /// false the glide ends where it is, and so does the result.
    /// </summary>
    public bool Glide(KeyboardState state, string what, int durationMs, Func<bool>? each, params (int Contact, int FromX, int FromY, int ToX, int ToY)[] paths)
    {
        var moves = new (int Contact, int X, int Y)[paths.Length];
        long start = Stopwatch.GetTimestamp();
        long last = start;
        input.Stroking = true;
        try
        {
            double part;
            do
            {
                WaitUntil(last, GlideFrameMs);
                last = Stopwatch.GetTimestamp();
                part = Math.Min(1.0, Stopwatch.GetElapsedTime(start, last).TotalMilliseconds / Math.Max(1, durationMs));
                for (int i = 0; i < paths.Length; i++)
                {
                    (int contact, int fromX, int fromY, int toX, int toY) = paths[i];
                    int x = fromX + (int)Math.Round((toX - fromX) * part);
                    int y = fromY + (int)Math.Round((toY - fromY) * part);
                    Guard(x, y, state, what);
                    moves[i] = (contact, x, y);
                }

                input.MoveAll(moves);
                if (each != null && !each())
                {
                    return false;
                }
            }
            while (part < 1.0);
        }
        finally
        {
            input.Stroking = false;
        }

        return true;
    }

    /// <summary>Waits until so many milliseconds after <paramref name="since"/>, to the millisecond: sleeps while there is time, then spins.</summary>
    private void WaitUntil(long since, double milliseconds)
    {
        while (true)
        {
            double left = milliseconds - Stopwatch.GetElapsedTime(since).TotalMilliseconds;
            if (left <= 0)
            {
                return;
            }

            clock.ThrowIfStopped();
            if (left > 2)
            {
                Thread.Sleep(1);
            }
            else
            {
                Thread.SpinWait(40);
            }
        }
    }

    /// <summary>Aborts the run (after releasing all input) when the target window is not the foreground window.</summary>
    public void RequireForeground(string moment)
    {
        nint current = GetForegroundWindow();
        ForegroundChecks++;
        if (current == target.Handle || IsEditor(current))
        {
            return;
        }

        input.ReleaseAll();
        throw new RunAbortedException(string.Create(
            CultureInfo.InvariantCulture,
            $"foreground window {moment}: expected the target window 0x{target.Handle:X}, actual {Display.Window(current)} (the keyboard must never take the focus)"));
    }

    /// <summary>
    /// Polls the state file until <paramref name="condition"/> holds or <paramref name="timeoutMs"/> has passed.
    /// <paramref name="last"/> is the last state read.
    /// </summary>
    public bool WaitForState(Func<KeyboardState, bool> condition, int timeoutMs, out KeyboardState last)
    {
        KeyboardState current = State();
        bool met = condition(current) || clock.WaitUntil(() => condition(current = State()), timeoutMs);
        last = current;
        return met;
    }

    /// <summary>Checks that the state file shows <paramref name="expected"/> for a modifier key within 1.5 s.</summary>
    public void ExpectModifier(TestContext t, string moment, string id, string expected)
    {
        bool met = WaitForState(s => s.Modifier(id) == expected, StateTimeoutMs, out KeyboardState last);
        t.Check($"modifiers.{id} {moment}", met, expected, last.Modifier(id));
    }

    /// <summary>
    /// Empties the text box. Characters still on their way from the previous step are allowed to arrive first
    /// (the text must have been unchanged for 150 ms), so that they cannot leak into the next check.
    /// </summary>
    public void ResetText()
    {
        _ = clock.WaitUntil(() => RunClock.MillisecondsSince(target.LastChange) >= QuietMs, 1500);
        target.ClearText();
        string left = target.ReadText();
        if (left.Length != 0)
        {
            throw new TestFailedException("the text box could not be emptied; it holds " + Display.Quote(left));
        }
    }

    /// <summary>The text in the text box.</summary>
    public string ReadText() => target.ReadText();

    /// <summary>Waits until the text box holds <paramref name="expected"/> (at most <paramref name="timeoutMs"/>); returns the text then.</summary>
    public string WaitForText(string expected, int timeoutMs = 1500) => WaitForText(text => text == expected, timeoutMs);

    /// <summary>
    /// Waits until <paramref name="done"/> accepts the text (at most <paramref name="timeoutMs"/>), then 200 ms more so that
    /// characters that follow are seen too, and returns the text.
    /// </summary>
    public string WaitForText(Func<string, bool> done, int timeoutMs = 1500)
    {
        string text = target.ReadText();
        if (done(text) || clock.WaitUntil(() => done(text = target.ReadText()), timeoutMs))
        {
            clock.Sleep(200);
            text = target.ReadText();
        }

        return text;
    }

    /// <summary>
    /// Makes sure that the app shows <paramref name="layoutId"/> and that the target window types with the matching Windows
    /// layout (its KLID ends with <paramref name="klidSuffix"/>), tapping layout:&lt;id&gt; when needed.
    /// </summary>
    public void EnsureLayout(string layoutId, string klidSuffix)
    {
        KeyboardState state = State();
        string own = target.ReadKeyboardLayoutName();
        if (LayoutMatches(state, own, layoutId, klidSuffix))
        {
            return;
        }

        Tap("layout:" + layoutId);
        bool switched = clock.WaitUntil(
            () =>
            {
                state = State();
                own = target.ReadKeyboardLayoutName();
                return LayoutMatches(state, own, layoutId, klidSuffix);
            },
            4000,
            50);
        if (!switched)
        {
            throw new TestFailedException(
                $"the keyboard could not be switched to {layoutId}: the app reports layout \"{state.Layout}\" and targetKlid \"{state.TargetKlid}\", " +
                $"the target window types with layout \"{own}\" (expected a KLID ending in {klidSuffix})");
        }
    }

    /// <summary>
    /// Starts a test: releases Shift or AltGr left latched or locked by an earlier test and, when needed, selects da-DK.
    /// Aborts the run when any other modifier is active or a Ctrl, Alt or Win key is down: typing then would send combinations.
    /// </summary>
    public void Prepare(bool needsDanish)
    {
        KeyboardState state = State();
        RequireNoForeignModifiers(altGrActive: state.Modifier("AltRight") is "Held" or "Latched" or "Locked");
        foreach ((string id, string value) in state.Modifiers)
        {
            if (value == "Up")
            {
                continue;
            }

            if (!TestModifiers.Contains(id))
            {
                input.ReleaseAll();
                throw new RunAbortedException(
                    $"modifiers.{id} is {value} at the start of a test although the harness never presses it; typing now would send {id} combinations");
            }

            if (value == "Held")
            {
                TestContext.Info($"modifiers.{id} is Held although no finger is down");
                continue;
            }

            for (int tap = 0; tap < 2 && State().Modifier(id) != "Up"; tap++)
            {
                string before = State().Modifier(id);
                Tap(id);
                _ = WaitForState(s => s.Modifier(id) != before, StateTimeoutMs, out _);
            }

            TestContext.Info($"modifiers.{id} was {value} when the test started; after tapping it, it is {State().Modifier(id)}");
        }

        if (needsDanish)
        {
            EnsureLayout("da-DK", "0406");
        }

        RequireNoForeignModifiers(altGrActive: false);
    }

    /// <summary>
    /// Runs <paramref name="body"/>, then <paramref name="restore"/> (also when the test failed, but not when the run is
    /// aborted: after an abort nothing more is injected). A failing restore is reported and does not fail the test again.
    /// </summary>
    public static void RunAndRestore(Action body, Action restore)
    {
        try
        {
            body();
        }
        catch (TestFailedException)
        {
            TryRestore(restore);
            throw;
        }

        TryRestore(restore);
    }

    /// <summary>
    /// Moves the mouse cursor to a point of the target window (never anywhere else) and waits until it is there.
    /// Used by the touchpad test, so that the click the app sends lands on the harness's own text box.
    /// </summary>
    public void ParkCursor(int x, int y)
    {
        nint window = WindowAt(x, y);
        if (ProcessOf(window) != (uint)Environment.ProcessId)
        {
            throw new TestFailedException($"the cursor cannot be parked at {Display.Point(x, y)}: that is {Display.Window(window)}, not the target window");
        }

        if (!SetCursorPos(x, y) || !clock.WaitUntil(() => CursorPosition() == (x, y), 300, 10))
        {
            throw new TestFailedException($"the cursor did not stay at {Display.Point(x, y)}; is someone using the mouse?");
        }
    }

    /// <summary>The cursor position (physical pixels).</summary>
    public static (int X, int Y) CursorPosition() => GetCursorPos(out POINT p) ? (p.x, p.y) : (int.MinValue, int.MinValue);

    /// <summary>The flags of GetCursorInfo (CURSOR_SHOWING, CURSOR_SUPPRESSED), or <see cref="uint.MaxValue"/> when the call fails.</summary>
    public static uint CursorFlags()
    {
        var info = new CURSORINFO { cbSize = (uint)Marshal.SizeOf<CURSORINFO>() };
        return GetCursorInfo(ref info) ? info.flags : uint.MaxValue;
    }

    /// <summary>
    /// Aborts the run when a Ctrl, Alt or Win key is down at the system level (GetAsyncKeyState): every tap would then form a
    /// combination. With <paramref name="altGrActive"/> the left Ctrl and right Alt that the app's own AltGr holds are allowed.
    /// </summary>
    private void RequireNoForeignModifiers(bool altGrActive)
    {
        (int Vk, string Name)[] keys =
        [
            (VK_LCONTROL, "left Ctrl"), (VK_RCONTROL, "right Ctrl"), (VK_LMENU, "left Alt"), (VK_RMENU, "right Alt"), (VK_LWIN, "left Win"), (VK_RWIN, "right Win"),
        ];
        var down = keys.Where(key => !(altGrActive && key.Vk is VK_LCONTROL or VK_RMENU) && IsKeyDown(key.Vk)).Select(key => key.Name).ToList();
        if (down.Count == 0)
        {
            return;
        }

        input.ReleaseAll();
        throw new RunAbortedException(
            $"{string.Join(", ", down)} is down (GetAsyncKeyState) at the start of a test; every tap would form a combination. Is someone holding a key?");
    }

    private static bool LayoutMatches(KeyboardState state, string own, string layoutId, string klidSuffix) =>
        state.Layout == layoutId
        && state.TargetKlid.EndsWith(klidSuffix, StringComparison.OrdinalIgnoreCase)
        && own.EndsWith(klidSuffix, StringComparison.OrdinalIgnoreCase);

    private static void TryRestore(Action restore)
    {
        try
        {
            restore();
        }
        catch (TestFailedException ex)
        {
            Console.WriteLine("   warn  the keyboard could not be restored after the test: " + ex.Message);
        }
    }

    /// <summary>True for the app's text editor, while the test allows it: a window of the app other than the keyboard (0 while the focus moves between the two).</summary>
    private bool IsEditor(nint window) =>
        EditorMayHaveFocus && (window == 0 || (ProcessOf(window) == (uint)app.ProcessId && window != State().Hwnd));

    private void Guard(int x, int y, KeyboardState state, string action)
    {
        clock.ThrowIfStopped();
        if (FindSafetyProblem(x, y, state) is not { } problem)
        {
            return;
        }

        input.ReleaseAll();
        throw new RunAbortedException($"safety stop before {action}: {problem}");
    }

    private string? FindSafetyProblem(int x, int y, KeyboardState state)
    {
        string point = Display.Point(x, y);
        nint front = GetForegroundWindow();
        if (EditorMayHaveFocus && !state.Window.Contains(x, y) && IsEditor(front) && WindowRectOf(front) is { } editor && editor.Contains(x, y))
        {
            nint under = WindowAt(x, y);
            return ProcessOf(under) == (uint)app.ProcessId ? null : $"the point {point} in the text editor is covered by {Display.Window(under)}";
        }

        if (!state.Window.Contains(x, y))
        {
            return $"the point {point} is outside the keyboard window {state.Window} that the app reports";
        }

        if (!IsWindow(state.Hwnd))
        {
            return string.Create(CultureInfo.InvariantCulture, $"the keyboard window 0x{state.Hwnd:X} that the app reports does not exist");
        }

        uint owner = ProcessOf(state.Hwnd);
        if (owner != (uint)app.ProcessId)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"the keyboard window 0x{state.Hwnd:X} belongs to {Display.Process(owner)}, not to the keyboard app (pid {app.ProcessId})");
        }

        if (WindowRectOf(state.Hwnd) is not { } real || !real.Contains(x, y))
        {
            return $"the point {point} is outside the keyboard window's real rectangle {WindowRectOf(state.Hwnd)?.ToString() ?? "(none)"}";
        }

        nint hit = WindowAt(x, y);
        if (ProcessOf(hit) != (uint)app.ProcessId)
        {
            return $"the point {point} is covered by {Display.Window(hit)}";
        }

        nint current = GetForegroundWindow();
        if (current != target.Handle && !IsEditor(current))
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"the foreground window is {Display.Window(current)} instead of the target window 0x{target.Handle:X}");
        }

        return null;
    }
}
