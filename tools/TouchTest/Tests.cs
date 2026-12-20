using System.Diagnostics;
using System.Globalization;
using static TouchTest.NativeMethods;

namespace TouchTest;

/// <summary>The report of one test: every check prints PASS or FAIL with the expected and the actual value.</summary>
internal sealed class TestContext
{
    /// <summary>When the test started (<see cref="Stopwatch.GetTimestamp"/>).</summary>
    public long Started { get; } = Stopwatch.GetTimestamp();

    /// <summary>The number of failed checks.</summary>
    public int Failures { get; private set; }

    /// <summary>Prints a check.</summary>
    public void Check(string label, bool passed, string expected, string actual)
    {
        if (!passed)
        {
            Failures++;
        }

        Console.WriteLine($"   {(passed ? "PASS" : "FAIL")}  {label}: expected {expected}, actual {actual}");
    }

    /// <summary>Compares two texts; both are printed quoted, with their code points when they are not plain ASCII.</summary>
    public void Expect(string label, string expected, string actual) => Check(label, expected == actual, Display.Quote(expected), Display.Quote(actual));

    /// <summary>Prints a passed check whose failure would have aborted the run instead (the foreground checks of every tap).</summary>
    public static void Passed(string label, string detail) => Console.WriteLine($"   PASS  {label}: {detail}");

    /// <summary>Prints a failure that is not a comparison.</summary>
    public void Fail(string label, string reason)
    {
        Failures++;
        Console.WriteLine($"   FAIL  {label}: {reason}");
    }

    /// <summary>Prints information that is not checked.</summary>
    public static void Info(string text) => Console.WriteLine($"   info  {text}");

    /// <summary>Prints a check that was not done, and why.</summary>
    public static void Skip(string label, string reason) => Console.WriteLine($"   skip  {label}: {reason}");
}

/// <summary>A test case.</summary>
/// <param name="Name">The name used with --tests.</param>
/// <param name="Description">One line for --list and the report.</param>
/// <param name="TouchOnly">Skipped with --input mouse.</param>
/// <param name="NeedsDanish">The test starts with the app on da-DK and the target window typing Danish.</param>
/// <param name="Run">The test.</param>
internal sealed record TestCase(string Name, string Description, bool TouchOnly, bool NeedsDanish, Action<Session, TestContext> Run);

/// <summary>All tests, in the order they run.</summary>
internal static class TestCatalog
{
    /// <summary>The tests in run order; "stuck" is last because it checks what all others left behind.</summary>
    public static IReadOnlyList<TestCase> All { get; } =
    [
        new("focus", "every tap keeps GetForegroundWindow() equal to the target window", false, true, Tests.Focus),
        new("alphabet", "da-DK: a to z, then ae, o-slash, a-ring: 29 characters in order", false, true, Tests.Alphabet),
        new("altgr", "da-DK: AltGr then Digit2 3 4 5 7 8 9 0 IntlBackslash KeyM Equal gives @ pound $ euro { [ ] } \\ micro |; AltGr BracketRight Space gives ~", false, true, Tests.AltGr),
        new("dead", "da-DK dead keys: e-acute, u-umlaut, a-circumflex, n-tilde", false, true, Tests.DeadKeys),
        new("sticky", "Shift latches for one key, locks on the second tap, releases on the third; the state file follows", false, true, Tests.Sticky),
        new("chord", "hold ShiftLeft with one finger, tap a b c with another, lift, tap d: \"ABCd\"", true, true, Tests.Chord),
        new("repeat", "holding KeyX for 1500 ms types 20 to 45 x; nothing arrives after the lift", false, true, Tests.Repeat),
        new("slideoff", "hold KeyX, slide 3 key widths up after 300 ms, rest 1 s: nothing arrives after the slide", true, true, Tests.SlideOff),
        new("layouts", "en-US, en-GB and da-DK switch the target window's layout and type ; @ / pound @ / ae", false, false, Tests.Layouts),
        new("sections", "toggle:numpad, toggle:nav and toggle:function change and restore the keys; Numpad7 types 7", false, true, Tests.Sections),
        new("emoji", "toggle:emoji, tap emoji:0: the text box contains that emoji; toggle back", false, true, Tests.Emoji),
        new("suggest", "type h e l: suggestions appear; suggestion:0 replaces the word, plus one space", false, true, Tests.Suggest),
        new("dictionary", "the dictionary buttons change the language of the suggestions and leave the keys alone", false, true, Tests.Dictionary),
        new("editor", "toggle:editor, type with correction, Backspace takes it back, a suggestion, a second line, Send: the text box has it all and the focus", false, true, Tests.Editor),
        new("gaps", "a touch between two blocks of keys types the nearest key; the heatmap counts the touches", false, true, Tests.Gaps),
        new("records", "a new word typed twice and the touch counts are still there after the app was closed and started again", false, true, Tests.Records),
        new("touchpad", "the mouse pad moves the cursor without jumping into the pad; one tap is one injected click", true, false, Tests.Touchpad),
        new("padcursor", "while a finger strokes the mouse pad and after it lifts, the cursor is never thrown onto the keyboard and never hidden", true, false, Tests.PadCursor),
        new("padbuttons", "finger 1 holds the pad's Left button while finger 0 strokes the pad: the left mouse button goes down once, the cursor moves with it down, and it comes up once", true, false, Tests.PadButtons),
        new("padscroll", "two fingers stroke the mouse pad downwards: mouse wheel events arrive, no button is pressed and the cursor stays where it is", true, false, Tests.PadScroll),
        new("panels", "finger drags that start on a button scroll the emoji and settings pages and click nothing; a tap on an emoji types it once and does not scroll", true, false, Tests.Panels),
        new("secondfinger", "finger 0 rests on ShiftLeft while finger 1 taps toggle:numpad: one click; on the emoji page finger 0 rests on an emoji while finger 1 taps another: each typed once", true, false, Tests.SecondFinger),
        new("emojikeys", "Space and Backspace beside the emoji grid: one character per tap, repeat while held, nothing after the lift or after a slide-off", true, false, Tests.EmojiKeys),
        new("doubletap", "finger 0 taps toggle:function; 90 ms after its lift finger 1 presses toggle:nav for 150 ms: both apply, and the foreground window stays the target", true, false, Tests.DoubleTap),
        new("tray", "toggle:tray turns \"Stay in the tray\" on, a second tap turns it off; a test run keeps the keyboard on screen", false, false, Tests.Tray),
        new("stuck", "no modifier is down after the tests; Shift locked, app killed and restarted: Shift is up within 3 s", false, false, Tests.Stuck),
    ];

    /// <summary>The test with this name (case-insensitive), or null.</summary>
    public static TestCase? Find(string name) => All.FirstOrDefault(test => test.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
}

/// <summary>The test cases. Each starts with a cleared text box (where it types), acts, then checks.</summary>
internal static class Tests
{
    private const string Danish = "da-DK";
    private const string DanishKlid = "0406";

    private static readonly string[] NumpadKeys = ["NumLock", "Numpad0", "Numpad1", "Numpad2", "Numpad3", "Numpad4", "Numpad5", "Numpad6", "Numpad7", "Numpad8", "Numpad9"];
    private static readonly string[] NavShownKeys = ["Insert", "Home", "PageUp", "Delete", "End", "PageDown", "ArrowUp", "ArrowLeft", "ArrowDown", "ArrowRight", "MetaRight", "ContextMenu"];
    private static readonly string[] NavHiddenKeys = ["ArrowUp", "ArrowLeft", "ArrowDown", "ArrowRight", "Delete"];
    private static readonly string[] NavShownOnlyKeys = ["Insert", "Home", "PageUp", "End", "PageDown", "MetaRight", "ContextMenu"];
    private static readonly string[] FunctionKeys = ["F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12"];

    private static readonly (string Section, string Toggle)[] SectionToggles =
    [
        ("numpad", "toggle:numpad"),
        ("nav", "toggle:nav"),
        ("function", "toggle:function"),
    ];

    /// <summary>focus: taps keys and a toolbar control; every tap checks the foreground window during and after the press.</summary>
    public static void Focus(Session h, TestContext t)
    {
        t.Check(
            "foreground window right after the keyboard app started",
            h.StartupFocusProblem == null,
            "the target window",
            h.StartupFocusProblem ?? "the target window");
        KeyboardState state = h.State();
        long style = ExtendedStyleOf(state.Hwnd);
        TestContext.Info(string.Create(
            CultureInfo.InvariantCulture,
            $"keyboard window 0x{state.Hwnd:X}: WS_EX_NOACTIVATE {SetOrNot(style, WS_EX_NOACTIVATE)}, WS_EX_TOPMOST {SetOrNot(style, WS_EX_TOPMOST)}"));

        h.ResetText();
        int checksBefore = h.ForegroundChecks;
        string[] keys = ["KeyQ", "KeyW", "KeyE", "Space", "ShiftLeft", "KeyR", "Backspace", "Digit1"];
        h.TapAll(keys);
        TestContext.Passed(
            $"GetForegroundWindow() during and after each of {keys.Length} key taps",
            string.Create(CultureInfo.InvariantCulture, $"the target window in all {h.ForegroundChecks - checksBefore} checks"));
        t.Expect("typed text (q w e Space, Shift r, Backspace, 1)", "qwe 1", h.WaitForText("qwe 1"));

        bool functionShown = h.State().IsVisible("function");
        Session.RunAndRestore(
            () =>
            {
                h.Tap("toggle:function");
                bool flipped = h.WaitForState(s => s.IsVisible("function") != functionShown, 2000, out _);
                h.Tap("toggle:function");
                bool back = h.WaitForState(s => s.IsVisible("function") == functionShown, 2000, out _);
                TestContext.Passed("GetForegroundWindow() during and after tapping toggle:function twice", "the target window");
                t.Check(
                    "toggle:function tapped twice",
                    flipped && back,
                    "visible.function flips and flips back",
                    $"{(flipped ? "flipped" : "did not flip")}, {(back ? "flipped back" : "did not flip back")}");
            },
            () => RestoreSection(h, "function", "toggle:function", functionShown));

        bool focused = h.Target.TextBoxHasFocus();
        t.Check("keyboard focus inside the target window", focused, "the text box", focused ? "the text box" : "not the text box");
    }

    /// <summary>alphabet: a to z, then the three Danish letters in alphabet order.</summary>
    public static void Alphabet(Session h, TestContext t)
    {
        h.ResetText();
        for (char letter = 'A'; letter <= 'Z'; letter++)
        {
            h.Tap("Key" + letter);
        }

        h.TapAll("Semicolon", "Quote", "BracketLeft");
        const string expected = "abcdefghijklmnopqrstuvwxyz\u00E6\u00F8\u00E5";
        t.Expect("KeyA..KeyZ, Semicolon, Quote, BracketLeft (29 characters)", expected, h.WaitForText(expected));
    }

    /// <summary>altgr: AltGr tapped before each of eleven keys, and AltGr + dead tilde + Space.</summary>
    public static void AltGr(Session h, TestContext t)
    {
        string[] keys = ["Digit2", "Digit3", "Digit4", "Digit5", "Digit7", "Digit8", "Digit9", "Digit0", "IntlBackslash", "KeyM", "Equal"];
        const string expected = "@\u00A3$\u20AC{[]}\\\u00B5|";
        h.ResetText();
        foreach (string id in keys)
        {
            h.Tap("AltRight");
            h.Tap(id);
        }

        t.Expect("AltRight tapped before each of " + string.Join(" ", keys), expected, h.WaitForText(expected));

        h.ResetText();
        h.TapAll("AltRight", "BracketRight", "Space");
        t.Expect("AltRight, BracketRight (dead tilde), Space", "~", h.WaitForText("~"));
    }

    /// <summary>dead: the dead keys of the Danish layout compose with the next letter.</summary>
    public static void DeadKeys(Session h, TestContext t)
    {
        (string[] Keys, string Expected)[] cases =
        [
            (["Equal", "KeyE"], "\u00E9"),
            (["BracketRight", "KeyU"], "\u00FC"),
            (["ShiftLeft", "BracketRight", "KeyA"], "\u00E2"),
            (["AltRight", "BracketRight", "KeyN"], "\u00F1"),
        ];
        foreach ((string[] keys, string expected) in cases)
        {
            h.ResetText();
            h.TapAll(keys);
            t.Expect(string.Join(", ", keys), expected, h.WaitForText(expected));
        }
    }

    /// <summary>sticky: latch, lock and release of ShiftLeft, with the modifiers map of the state file.</summary>
    public static void Sticky(Session h, TestContext t)
    {
        h.ResetText();
        string atStart = h.State().Modifier("ShiftLeft");
        t.Check("modifiers.ShiftLeft at the start", atStart == "Up", "Up", atStart);
        h.Tap("ShiftLeft");
        h.ExpectModifier(t, "after one tap", "ShiftLeft", "Latched");
        h.Tap("KeyA");
        h.ExpectModifier(t, "after the next key (a)", "ShiftLeft", "Up");
        h.Tap("KeyB");
        t.Expect("Shift, a, b", "Ab", h.WaitForText("Ab"));

        h.ResetText();
        h.Tap("ShiftLeft");
        h.ExpectModifier(t, "after the first tap", "ShiftLeft", "Latched");
        h.Tap("ShiftLeft");
        h.ExpectModifier(t, "after the second tap", "ShiftLeft", "Locked");
        h.TapAll("KeyA", "KeyB");
        h.ExpectModifier(t, "after a, b", "ShiftLeft", "Locked");
        h.Tap("ShiftLeft");
        h.ExpectModifier(t, "after the third tap", "ShiftLeft", "Up");
        h.Tap("KeyC");
        t.Expect("Shift, Shift, a, b, Shift, c", "ABc", h.WaitForText("ABc"));
    }

    /// <summary>chord: finger 0 holds ShiftLeft while finger 1 taps; the modifier does not latch.</summary>
    public static void Chord(Session h, TestContext t)
    {
        h.ResetText();
        h.Press("ShiftLeft", 0);
        try
        {
            // A person rests the first finger for a moment before the second one taps.
            h.Sleep(100);
            h.Tap("KeyA", 1);
            h.ExpectModifier(t, "while finger 0 holds it (after a)", "ShiftLeft", "Held");
            h.Tap("KeyB", 1);
            h.Tap("KeyC", 1);
            h.RequireForeground("while ShiftLeft is held");
        }
        finally
        {
            h.Lift(0);
        }

        h.Sleep(Session.TapGapMs);
        h.ExpectModifier(t, "after both fingers are lifted", "ShiftLeft", "Up");
        h.Tap("KeyD");
        t.Expect("hold ShiftLeft (finger 0), tap a b c (finger 1), lift both, tap d", "ABCd", h.WaitForText("ABCd"));
    }

    /// <summary>repeat: a held key repeats at a plausible rate and stops when lifted.</summary>
    public static void Repeat(Session h, TestContext t)
    {
        h.ResetText();
        long lifted;
        h.Press("KeyX", 0);
        try
        {
            h.Sleep(1500);
            h.RequireForeground("while KeyX is held");
        }
        finally
        {
            h.Lift(0);
            lifted = Stopwatch.GetTimestamp();
        }

        h.Sleep(800);
        string text = h.ReadText();
        int late = text.Length - h.Target.LengthAt(RunClock.After(lifted, Session.LateGraceMs));
        t.Check("characters typed while KeyX was held", text.All(c => c == 'x'), "only x", Display.Quote(text));
        t.Check("number of x for a 1500 ms hold", text.Length is >= 20 and <= 45, "20 to 45", Number(text.Length));
        t.Check($"characters arriving more than {Session.LateGraceMs} ms after the lift", late == 0, "0", Number(late));
    }

    /// <summary>slideoff: a finger that slides off a held key ends it; nothing is typed after the slide.</summary>
    public static void SlideOff(Session h, TestContext t)
    {
        const int EdgeMargin = 4;
        const int Steps = 10;
        h.ResetText();
        KeyboardState state = h.State();
        PixelRect key = state.Find("KeyX") ?? throw new TestFailedException("KeyX is not on the keyboard");
        (int x, int y) = h.Press("KeyX", 0);
        int distance = 3 * key.W;
        int endY = Math.Max(y - distance, state.Window.Y + EdgeMargin);
        long slid;
        try
        {
            h.Sleep(300);
            for (int step = 1; step <= Steps; step++)
            {
                h.Move(0, x, y + (endY - y) * step / Steps, "sliding off KeyX", state);
                h.Sleep(10);
            }

            slid = Stopwatch.GetTimestamp();
            h.Sleep(1000);
            h.RequireForeground("while the finger rests after the slide");
        }
        finally
        {
            h.Lift(0);
        }

        h.Sleep(600);
        if (y - endY < distance)
        {
            TestContext.Info(string.Create(CultureInfo.InvariantCulture, $"the slide was shortened from {distance} px to {y - endY} px to stay inside the keyboard window"));
        }

        string text = h.ReadText();
        int beforeSlide = Math.Min(text.Length, h.Target.LengthAt(RunClock.After(slid, Session.LateGraceMs)));
        TestContext.Info("typed before the slide (allowed): " + Display.Quote(text[..beforeSlide]));
        t.Check(
            string.Create(CultureInfo.InvariantCulture, $"characters after sliding {y - endY} px up from KeyX (finger rests 1 s, then lifts)"),
            text.Length == beforeSlide,
            "0",
            string.Create(CultureInfo.InvariantCulture, $"{text.Length - beforeSlide} (text {Display.Quote(text)})"));
    }

    /// <summary>layouts: the layout buttons switch the target window's Windows layout and the keys type accordingly.</summary>
    public static void Layouts(Session h, TestContext t) =>
        Session.RunAndRestore(
            () =>
            {
                LayoutCase(h, t, "en-US", "0409", [(["Semicolon"], ";"), (["ShiftLeft", "Digit2"], "@")]);
                LayoutCase(h, t, "en-GB", "0809", [(["ShiftLeft", "Digit3"], "\u00A3"), (["ShiftLeft", "Quote"], "@")]);
                LayoutCase(h, t, Danish, DanishKlid, [(["Semicolon"], "\u00E6")]);
            },
            () => h.EnsureLayout(Danish, DanishKlid));

    /// <summary>sections: each toggle changes the key set and a second tap restores it exactly.</summary>
    public static void Sections(Session h, TestContext t)
    {
        foreach ((string section, string toggle) in SectionToggles)
        {
            bool wasVisible = h.State().IsVisible(section);
            Session.RunAndRestore(
                () => ToggleTwice(h, t, section, toggle, wasVisible),
                () => RestoreSection(h, section, toggle, wasVisible));
        }
    }

    /// <summary>emoji: the first cell of the emoji picker types its emoji.</summary>
    public static void Emoji(Session h, TestContext t)
    {
        bool wasVisible = h.State().IsVisible("emoji");
        Session.RunAndRestore(
            () =>
            {
                if (!wasVisible)
                {
                    h.Tap("toggle:emoji");
                    bool shown = h.WaitForState(s => s.IsVisible("emoji") && s.ControlText("emoji:0") != null, 3000, out KeyboardState opened);
                    t.Check(
                        "toggle:emoji",
                        shown,
                        "visible.emoji true and an emoji:0 control",
                        $"visible.emoji {Bool(opened.IsVisible("emoji"))}, emoji:0 {(opened.ControlText("emoji:0") != null ? "present" : "missing")}");
                    if (!shown)
                    {
                        return;
                    }
                }

                string emoji = h.State().ControlText("emoji:0") ?? "";
                if (emoji.Length == 0)
                {
                    t.Fail("emoji:0", "the state file gives no text for the first emoji cell");
                    return;
                }

                // Several times: an emoji is two UTF-16 units, and a lost half shows only now and then.
                const int Taps = 12;
                h.ResetText();
                for (int tap = 0; tap < Taps; tap++)
                {
                    h.Tap("emoji:0");
                }

                string expected = string.Concat(Enumerable.Repeat(emoji, Taps));
                t.Expect($"text box after tapping emoji:0 {Taps} times", expected, h.WaitForText(expected));

                if (!wasVisible)
                {
                    h.Tap("toggle:emoji");
                    bool hidden = h.WaitForState(s => !s.IsVisible("emoji"), 3000, out KeyboardState closed);
                    t.Check("toggle:emoji again", hidden, "visible.emoji false", "visible.emoji " + Bool(closed.IsVisible("emoji")));
                }
            },
            () => RestoreSection(h, "emoji", "toggle:emoji", wasVisible));
    }

    /// <summary>suggest: a partial word gets suggestions, and the first one replaces the word.</summary>
    public static void Suggest(Session h, TestContext t)
    {
        // The text box is emptied behind the app's back; a Space first gives its word tracking a word boundary.
        h.ResetText();
        h.Tap("Space");
        _ = h.WaitForText(" ");
        h.ResetText();
        h.TapAll("KeyH", "KeyE", "KeyL");
        t.Expect("typed text", "hel", h.WaitForText("hel"));

        bool offered = h.WaitForState(s => s.Suggestions.Count > 0 && !string.IsNullOrEmpty(s.ControlText("suggestion:0")), 2000, out KeyboardState state);
        string shown = string.Join(", ", state.Suggestions.Take(8).Select(Display.Quote));
        t.Check(
            "suggestions after h e l",
            offered,
            "at least one, and a suggestion:0 control with its word",
            string.Create(
                CultureInfo.InvariantCulture,
                $"{state.Suggestions.Count} [{shown}], suggestion:0 {(state.ControlText("suggestion:0") is { } w ? Display.Quote(w) : "missing")}"));
        if (!offered)
        {
            return;
        }

        string word = state.ControlText("suggestion:0")!;
        if (word != state.Suggestions[0])
        {
            TestContext.Info($"suggestion:0 shows {Display.Quote(word)} while suggestions[0] is {Display.Quote(state.Suggestions[0])}");
        }

        h.Tap("suggestion:0");
        string expected = word + " ";
        t.Expect("text after tapping suggestion:0", expected, h.WaitForText(expected, 2000));
    }

    /// <summary>dictionary: English words on Danish keys, and back.</summary>
    public static void Dictionary(Session h, TestContext t)
    {
        Session.RunAndRestore(
            () =>
            {
                h.Tap("dictionary:en-GB");
                bool loaded = h.WaitForState(s => s.Dictionary == "en-GB" && s.DictionaryLoaded, 5000, out KeyboardState state);
                t.Check("dictionary after tapping dictionary:en-GB", loaded && state.Layout == Danish, "en-GB, keys da-DK", $"{state.Dictionary}, keys {state.Layout}");
                h.ResetText();
                h.Tap("Space");
                h.TapAll("KeyT", "KeyH", "KeyO", "KeyU", "KeyG");
                bool offered = h.WaitForState(s => s.Suggestions.Contains("though"), 2000, out state);
                t.Check("suggestions after t h o u g", offered, "though among them", string.Join(", ", state.Suggestions));
            },
            () =>
            {
                h.Tap("dictionary:da-DK");
                bool back = h.WaitForState(s => s.Dictionary == Danish && s.DictionaryLoaded, 5000, out KeyboardState state);
                t.Check("dictionary after tapping dictionary:da-DK", back, Danish, state.Dictionary);
            });
    }

    /// <summary>editor: a text written in the text editor arrives in the target window, corrected.</summary>
    public static void Editor(Session h, TestContext t)
    {
        h.ResetText();
        h.EditorMayHaveFocus = true;
        TestContext.Info("the text editor takes the focus on purpose; the keyboard itself must not");
        Session.RunAndRestore(
            () =>
            {
                h.Tap("toggle:editor");
                bool open = h.WaitForState(s => s.EditorActive, 3000, out KeyboardState state);
                t.Check("the text editor after tapping toggle:editor", open, "on screen with the focus", $"visible {state.EditorVisible}, active {state.EditorActive}");
                if (!open)
                {
                    return;
                }

                h.EditorWindow = GetForegroundWindow();
                t.Check("the text editor is a window of its own", h.EditorWindow != state.Hwnd, "not the keyboard", h.EditorWindow != state.Hwnd ? "not the keyboard" : "the keyboard");
                h.Sleep(300);
                h.TapAll("KeyF", "KeyR", "KeyO", "KeyD", "KeyI", "Space");
                Text("a capital and a correction after f r o d i Space", "Fordi ");
                h.Tap("Backspace");
                Text("Backspace right after it takes the correction back", "Frodi ");
                h.TapAll("KeyH", "KeyE", "KeyL");
                bool offered = h.WaitForState(s => s.Suggestions.Count > 0 && s.EditorText == "Frodi hel" && !string.IsNullOrEmpty(s.ControlText("suggestion:0")), 2000, out state);
                t.Check("suggestions for the word in the editor", offered, "at least one", string.Join(", ", state.Suggestions));
                string word = state.ControlText("suggestion:0") ?? "hel";
                h.Tap("suggestion:0");
                Text("the suggestion replaces the word", $"Frodi {word} ");
                h.Tap("Period");
                Text("a full stop takes the place of the space after a suggestion", $"Frodi {word}.");
                h.TapAll("Enter", "KeyO", "KeyK");
                Text("a second line", $"Frodi {word}.\r\nOk");
                t.Expect("the target window's text while the editor is open", "", h.ReadText());

                nint sendTo = h.State().EditorTarget;
                t.Check("the window the editor sends to", sendTo == h.Target.Handle, "the target window", sendTo == h.Target.Handle ? "the target window" : Display.Window(sendTo));
                if (sendTo != h.Target.Handle)
                {
                    // Never type into a window that is not the harness's own.
                    return;
                }

                h.Tap("editor:send");
                string expected = $"Frodi {word}.\r\nOk";
                t.Expect("the target window's text after Send", expected, h.WaitForText(expected, 4000));
                bool closed = h.WaitForState(s => !s.EditorVisible && s.EditorText.Length == 0, 2000, out state);
                t.Check("the text editor after Send", closed, "closed and empty", $"visible {state.EditorVisible}, text {Display.Quote(state.EditorText)}");
                h.EditorMayHaveFocus = false;
                h.RequireForeground("after the text was sent");
                h.Tap("KeyX");
                t.Expect("a key typed after Send goes to the target window", expected + "x", h.WaitForText(expected + "x"));
            },
            () =>
            {
                h.EditorMayHaveFocus = true;
                if (h.State().EditorVisible)
                {
                    h.Tap("editor:close");
                    _ = h.WaitForState(s => !s.EditorVisible, 2000, out _);
                    h.Sleep(300);
                }

                h.EditorMayHaveFocus = false;
            });

        void Text(string label, string expected)
        {
            _ = h.WaitForState(s => s.EditorText == expected, 2000, out KeyboardState state);
            t.Expect(label, expected, state.EditorText);
        }
    }

    /// <summary>gaps: a touch beside the keys, such as just above the number row, is not lost.</summary>
    public static void Gaps(Session h, TestContext t)
    {
        h.ResetText();
        KeyboardState state = h.State();
        if (state.Find("Digit5") is not { } digit)
        {
            t.Fail("Digit5", "it is not on the keyboard");
            return;
        }

        // Between the function keys and the number row: no key's own place.
        int y = digit.Y - Math.Max(2, digit.H / 20);
        long before = state.HeatmapTouches;
        h.PressAt(digit.CenterX, y, 0, "just above Digit5", state);
        h.Sleep(Session.TapHoldMs);
        h.Lift(0);
        t.Expect("typed text after a touch just above Digit5", "5", h.WaitForText("5"));
        h.Tap("KeyA");
        bool counted = h.WaitForState(s => s.HeatmapTouches == before + 2, 1500, out state);
        t.Check("touches counted by the heatmap", counted, Number((int)before + 2), Number((int)state.HeatmapTouches));
    }

    /// <summary>records: learned words and the heatmap survive a restart.</summary>
    public static void Records(Session h, TestContext t)
    {
        string[] word = ["KeyZ", "KeyO", "KeyR", "KeyB", "KeyU", "KeyD"];
        h.ResetText();
        h.Tap("Space");
        h.TapAll("KeyZ", "KeyO", "KeyR", "KeyB");
        _ = h.WaitForText(" zorb");
        h.Sleep(300);
        t.Check("suggestions after z o r b before the word was used", !h.State().Suggestions.Contains("zorbud"), "without zorbud", string.Join(", ", h.State().Suggestions));
        h.TapAll("KeyU", "KeyD", "Space");
        h.TapAll(word);
        h.Tap("Space");
        _ = h.WaitForText(" zorbud zorbud ");
        long touches = h.State().HeatmapTouches;

        h.App.CloseForRestart();
        h.App.Restart();
        _ = h.App.WaitForFirstState(h.Clock);
        bool ready = h.WaitForState(s => s.Dictionary == Danish && s.DictionaryLoaded && s.TargetKlid.Length > 0, 8000, out KeyboardState state);
        t.Check("the restarted app", ready, "its Danish dictionary loaded", $"{state.Dictionary}, loaded {state.DictionaryLoaded}");
        t.Check("touches counted by the heatmap after the restart", state.HeatmapTouches == touches, Number((int)touches), Number((int)state.HeatmapTouches));
        h.Sleep(300);

        h.ResetText();
        h.Tap("Space");
        h.TapAll("KeyZ", "KeyO", "KeyR", "KeyB");
        bool offered = h.WaitForState(s => s.Suggestions.Contains("zorbud"), 2000, out state);
        t.Check("suggestions after z o r b in the restarted app", offered, "zorbud among them", string.Join(", ", state.Suggestions));
    }

    /// <summary>touchpad: a drag moves the cursor (no jump to the finger) and a tap is exactly one injected click.</summary>
    public static void Touchpad(Session h, TestContext t)
    {
        bool wasVisible = h.State().IsVisible("touchpad");
        Session.RunAndRestore(
            () => TouchpadDragAndTap(h, t, wasVisible),
            () => RestoreSection(h, "touchpad", "toggle:touchpad", wasVisible));
    }

    /// <summary>padcursor: the cursor is watched every half millisecond through two strokes on the mouse pad and their lifts.</summary>
    public static void PadCursor(Session h, TestContext t)
    {
        bool wasVisible = h.State().IsVisible("touchpad");
        Session.RunAndRestore(
            () => PadCursorStrokes(h, t, wasVisible),
            () => RestoreSection(h, "touchpad", "toggle:touchpad", wasVisible));
    }

    /// <summary>padbuttons: the pad's Left button held by one finger while another strokes the pad is a drag.</summary>
    public static void PadButtons(Session h, TestContext t)
    {
        bool wasVisible = h.State().IsVisible("touchpad");
        Session.RunAndRestore(
            () => PadButtonDrag(h, t, wasVisible),
            () => RestoreSection(h, "touchpad", "toggle:touchpad", wasVisible));
    }

    /// <summary>padscroll: two fingers on the pad turn the mouse wheel and nothing else.</summary>
    public static void PadScroll(Session h, TestContext t)
    {
        bool wasVisible = h.State().IsVisible("touchpad");
        Session.RunAndRestore(
            () => PadTwoFingerScroll(h, t, wasVisible),
            () => RestoreSection(h, "touchpad", "toggle:touchpad", wasVisible));
    }

    /// <summary>
    /// Opens the mouse pad if it is closed and waits until it is settled who works the pointer: Windows' touchpad
    /// engine takes a moment to get ready, and until then a gesture goes to the pad's own engine.
    /// </summary>
    private static KeyboardState OpenPad(Session h, bool wasVisible)
    {
        long touchesBefore = h.State().Touches;
        if (!wasVisible)
        {
            h.Tap("toggle:touchpad");
        }

        if (!h.WaitForState(s => s.IsVisible("touchpad") && s.Find("touchpad:surface") != null && s.PadEngine != "windows-preparing", 6000, out KeyboardState opened))
        {
            throw new TestFailedException(
                $"the mouse pad did not open, or Windows' touchpad did not get ready (padEngine \"{opened.PadEngine}\")"
                + (wasVisible ? string.Empty : "; " + TouchesSeen(touchesBefore, opened.Touches) + "; " + h.WhereIs("toggle:touchpad")));
        }

        TestContext.Info(opened.PadEngine switch
        {
            "windows" => "the pointer is worked by Windows' touchpad engine",
            "own" => "the pointer is worked by the keyboard's own engine",
            _ => "the state file does not say who works the pointer",
        });
        return opened;
    }

    /// <summary>What the keyboard's count of touches says about a tap that had no effect.</summary>
    private static string TouchesSeen(long before, long after) =>
        before < 0 || after < 0 ? "the state file does not say how many touches the keyboard has seen"
        : string.Create(CultureInfo.InvariantCulture, $"the keyboard had counted {before} touches before the tap and counts {after} now: the tap {(after > before ? "reached it" : "did not reach it")}");

    /// <summary>
    /// How many times the finger's way the pointer goes at most. Windows' touchpad logic speeds a stroke up (it
    /// takes the pad for a touchpad of 5.25 inches per 400 units of screen size, as Windows' own on-screen
    /// touchpad says, and the faster the finger, the further the pointer); the keyboard's own stays below five times.
    /// </summary>
    private static int MostGain(KeyboardState state) => state.PadEngine == "windows" ? 10 : 5;

    /// <summary>
    /// The finger's way for a stroke that keeps the cursor on the text box: the wanted way, shortened until a
    /// pointer that goes <paramref name="mostGain"/> times as far from the start still ends on the box, and until
    /// it fits the pad.
    /// </summary>
    private static (int Dx, int Dy) FingerWay(PixelRect box, int startX, int startY, int wantX, int wantY, PixelRect pad, int mostGain)
    {
        double roomX = box.X + box.W - 1 - startX;
        double roomY = box.Y + box.H - 1 - startY;
        double scale = Math.Min(1.0, Math.Min(roomX / (wantX * (double)mostGain), roomY / (wantY * (double)mostGain)));
        scale = Math.Min(scale, Math.Min((pad.W - 12) / (double)wantX, (pad.H - 12) / (double)wantY));
        return (Math.Max(1, (int)(wantX * scale)), Math.Max(1, (int)(wantY * scale)));
    }

    private static void PadButtonDrag(Session h, TestContext t, bool wasVisible)
    {
        KeyboardState state = OpenPad(h, wasVisible);
        PixelRect surface = state.Find("touchpad:surface") ?? throw new TestFailedException("touchpad:surface is not on the keyboard");
        PixelRect button = state.Find("touchpad:left") ?? throw new TestFailedException("touchpad:left is not on the keyboard");
        PixelRect box = h.Target.TextBoxScreenRect();

        // The button goes down on the harness's own text box, and the cursor stays inside it: a short stroke.
        int startX = box.X + box.W / 4;
        int startY = box.Y + box.H / 4;
        h.ParkCursor(startX, startY);
        PixelRect inner = surface.Inset(Math.Clamp(Math.Min(surface.W, surface.H) / 8, 2, 12));
        (int dx, int dy) = FingerWay(box, startX, startY, 60, 30, inner, MostGain(state));
        int fingerX = inner.X + (inner.W - 1 - dx) / 2;
        int fingerY = inner.Y + (inner.H - 1 - dy) / 2;
        bool OnBox()
        {
            (int cx, int cy) = Session.CursorPosition();
            return box.Contains(cx, cy);
        }

        IReadOnlyList<TracedMouseEvent> events;
        double strokeBegan;
        double strokeEnded;
        using (var trace = new CursorTrace())
        {
            h.Sleep(150);
            h.PressAt(button.CenterX, button.CenterY, 1, "touchpad:left (held)", state);
            try
            {
                h.Sleep(200);
                strokeBegan = trace.Now;
                h.PressAt(fingerX, fingerY, 0, "touchpad:surface (stroke while touchpad:left is held)", state);
                try
                {
                    h.Sleep(120);

                    // With the button held the cursor drags: the stroke stops at once should it leave the text box.
                    if (h.Glide(state, "stroking touchpad:surface", 250, OnBox, (0, fingerX, fingerY, fingerX + dx, fingerY + dy)))
                    {
                        h.Sleep(250);
                    }
                }
                finally
                {
                    h.Lift(0);
                }

                strokeEnded = trace.Now;
                h.Sleep(250);
            }
            finally
            {
                h.Lift(1);
            }

            h.Sleep(600);
            events = trace.Events();
        }

        var downs = events.Where(e => e.Message == 0x0201).ToList();
        var ups = events.Where(e => e.Message == 0x0202).ToList();
        int others = events.Count(e => e.Message is >= 0x0203 and <= 0x020E);
        int fromTouch = events.Count(e => e.FromTouch);
        t.Check(
            "mouse buttons while touchpad:left was held and a finger stroked the pad (WH_MOUSE_LL)",
            downs.Count == 1 && ups.Count == 1 && others == 0,
            "left down once, left up once, nothing else",
            string.Create(CultureInfo.InvariantCulture, $"left down {downs.Count} x, left up {ups.Count} x, {others} other button or wheel events"));
        t.Check("mouse events that Windows made out of the fingers on the pad", fromTouch == 0, "0", Number(fromTouch));
        if (downs.Count > 0 && ups.Count > 0)
        {
            TracedMouseEvent down = downs[0];
            TracedMouseEvent up = ups[^1];
            t.Check(
                "when the button went down and came up",
                down.Ms < strokeBegan && up.Ms > strokeEnded,
                "down before the stroke began, up after it ended",
                string.Create(CultureInfo.InvariantCulture, $"down at {down.Ms:0} ms, stroke {strokeBegan:0} to {strokeEnded:0} ms, up at {up.Ms:0} ms"));
            t.Check(
                "where the button went down and came up",
                box.Contains(down.X, down.Y) && box.Contains(up.X, up.Y),
                "both on the test window's text box " + box,
                string.Create(CultureInfo.InvariantCulture, $"down at {down.X},{down.Y}, up at {up.X},{up.Y}"));
            t.Check(
                "where the button came up, seen from where it went down",
                up.X - down.X >= 20 && up.Y - down.Y >= 10,
                "at least 20 px right and 10 px down: the cursor moved with the button held",
                string.Create(CultureInfo.InvariantCulture, $"{up.X - down.X} px right, {up.Y - down.Y} px down"));
        }
    }

    private static void PadTwoFingerScroll(Session h, TestContext t, bool wasVisible)
    {
        KeyboardState state = OpenPad(h, wasVisible);
        PixelRect surface = state.Find("touchpad:surface") ?? throw new TestFailedException("touchpad:surface is not on the keyboard");
        PixelRect box = h.Target.TextBoxScreenRect();
        h.ParkCursor(box.CenterX, box.CenterY);
        PixelRect inner = surface.Inset(Math.Clamp(Math.Min(surface.W, surface.H) / 8, 2, 12));
        int gap = Math.Min(200, inner.W - 12);
        int dy = Math.Min(100, inner.H - 12);
        int x0 = inner.X + (inner.W - gap) / 2;
        int x1 = x0 + gap;
        int y0 = inner.Y + (inner.H - dy) / 2;
        bool OnBox()
        {
            (int cx, int cy) = Session.CursorPosition();
            return box.Contains(cx, cy);
        }

        IReadOnlyList<TracedMouseEvent> events;
        using (var trace = new CursorTrace())
        {
            h.Sleep(150);
            h.PressAt(x0, y0, 0, "touchpad:surface (first of two fingers)", state);
            try
            {
                h.PressAt(x1, y0, 1, "touchpad:surface (second of two fingers)", state);
                try
                {
                    h.Sleep(100);

                    // Two fingers scroll and leave the cursor alone; should it move off the text box all the same, they lift at once.
                    h.Glide(state, "two fingers stroking touchpad:surface", 300, OnBox, (0, x0, y0, x0, y0 + dy), (1, x1, y0, x1, y0 + dy));
                    h.Sleep(100);
                }
                finally
                {
                    h.Lift(1);
                }
            }
            finally
            {
                h.Lift(0);
            }

            // Windows lets a scroll run on for a moment after the fingers lifted.
            h.Sleep(1500);
            events = trace.Events();
        }

        int wheel = events.Count(e => e.Message is 0x020A or 0x020E);
        int buttons = events.Count(e => e.Message is >= 0x0201 and <= 0x0209);
        (int endX, int endY) = Session.CursorPosition();
        t.Check(
            "mouse wheel events for two fingers stroking the pad 100 px downwards (WH_MOUSE_LL)",
            wheel >= 1,
            "at least 1",
            Number(wheel));
        t.Check("mouse button events during the scroll", buttons == 0, "0", Number(buttons));
        t.Check(
            "the cursor after the scroll",
            Math.Abs(endX - box.CenterX) <= 3 && Math.Abs(endY - box.CenterY) <= 3,
            "where it was, " + Display.Point(box.CenterX, box.CenterY),
            Display.Point(endX, endY));
    }

    private static void PadCursorStrokes(Session h, TestContext t, bool wasVisible)
    {
        KeyboardState state = OpenPad(h, wasVisible);
        PixelRect surface = state.Find("touchpad:surface") ?? throw new TestFailedException("touchpad:surface is not on the keyboard");
        PixelRect keyboard = state.Window;
        PixelRect box = h.Target.TextBoxScreenRect();

        // The cursor has to stay on the harness's own text box: it starts in its upper left part, the first stroke
        // goes right and down, the second back, and both are short enough for the fastest pointer.
        int startX = box.X + box.W / 4;
        int startY = box.Y + box.H / 4;
        h.ParkCursor(startX, startY);
        PixelRect inner = surface.Inset(Math.Clamp(Math.Min(surface.W, surface.H) / 8, 2, 12));
        (int dx, int dy) = FingerWay(box, startX, startY, 160, 80, inner, MostGain(state));
        int x0 = inner.X + (inner.W - dx) / 2;
        int y0 = inner.Y + (inner.H - dy) / 2;
        bool strayed = false;
        bool OnBox()
        {
            (int cx, int cy) = Session.CursorPosition();
            return box.Contains(cx, cy);
        }

        var marks = new List<(string Name, double Ms)>();
        IReadOnlyList<TracedMouseEvent> events;
        IReadOnlyList<TracedCursor> cursor;
        double end;
        using (var trace = new CursorTrace())
        {
            h.Sleep(150);
            for (int stroke = 0; stroke < 2; stroke++)
            {
                // Like a real finger: it comes down, rests, strokes, rests, and moves a little as it lifts.
                bool forward = stroke == 0;
                int fromX = forward ? x0 : x0 + dx;
                int fromY = forward ? y0 : y0 + dy;
                int toX = forward ? x0 + dx : x0;
                int toY = forward ? y0 + dy : y0;
                marks.Add(($"down {stroke + 1}", trace.Now));
                h.PressAt(fromX, fromY, 0, "touchpad:surface (stroke)", state);
                try
                {
                    h.Sleep(250);
                    if (h.Glide(state, "stroking touchpad:surface", 300, OnBox, (0, fromX, fromY, toX, toY)))
                    {
                        h.Sleep(200);
                        h.Glide(state, "lifting off touchpad:surface", 2 * Session.GlideFrameMs, null, (0, toX, toY, toX + 3, toY + 4));
                    }
                    else
                    {
                        strayed = true;
                    }
                }
                finally
                {
                    marks.Add(($"lift {stroke + 1}", trace.Now));
                    h.Lift(0);
                }

                h.Sleep(600);
                if (strayed)
                {
                    break;
                }
            }

            end = trace.Now;
            events = trace.Events();
            cursor = trace.Cursor();
        }

        // How long the cursor was on the keyboard, and how long it was not drawn, from the first touch on.
        double first = marks[0].Ms;
        double onKeyboardMs = 0;
        double hiddenMs = 0;
        int visits = 0;
        int hides = 0;
        TracedCursor? firstVisit = null;
        TracedCursor? firstHide = null;
        TracedCursor? firstOffBox = null;
        var landings = marks.Where(m => m.Name.StartsWith("down", StringComparison.Ordinal)).Select(m => m.Ms).ToList();
        double[] hiddenAfterLanding = new double[landings.Count];
        for (int i = 0; i < cursor.Count; i++)
        {
            TracedCursor c = cursor[i];
            double from = Math.Max(c.Ms, first);
            double until = i + 1 < cursor.Count ? cursor[i + 1].Ms : end;
            if (until <= from)
            {
                continue;
            }

            if (!box.Contains(c.X, c.Y))
            {
                firstOffBox ??= c;
            }

            if (keyboard.Contains(c.X, c.Y))
            {
                onKeyboardMs += until - from;
                visits++;
                firstVisit ??= c;
            }

            if (c.Flags != 1)
            {
                hiddenMs += until - from;
                hides++;
                firstHide ??= c;

                // To the landing it follows; a spell that runs into the next landing is shared out.
                for (int landing = 0; landing < landings.Count; landing++)
                {
                    double begins = landings[landing];
                    double ends = landing + 1 < landings.Count ? landings[landing + 1] : double.MaxValue;
                    double shared = Math.Min(until, ends) - Math.Max(from, begins);
                    if (shared > 0)
                    {
                        hiddenAfterLanding[landing] += shared;
                    }
                }
            }
        }

        var fromTouch = events.Where(e => e.FromTouch).ToList();
        TracedCursor last = cursor.Count > 0 ? cursor[^1] : default;
        string Mark(double ms) => string.Join(", ", marks.Select(m => string.Create(CultureInfo.InvariantCulture, $"{m.Name} at {m.Ms:0}"))) + string.Create(CultureInfo.InvariantCulture, $"; first at {ms:0.0} ms");

        t.Check(
            "mouse events that Windows made out of the finger on the pad (WH_MOUSE_LL, dwExtraInfo 0xFF5157xx)",
            fromTouch.Count == 0,
            "0",
            fromTouch.Count == 0 ? "0" : string.Create(CultureInfo.InvariantCulture, $"{fromTouch.Count} ({Mark(fromTouch[0].Ms)})"));
        t.Check(
            "time the cursor spent on the keyboard " + keyboard + ", looked at every half millisecond",
            visits == 0,
            "never",
            visits == 0 ? "never" : string.Create(CultureInfo.InvariantCulture, $"{onKeyboardMs:0.0} ms in {visits} visits ({Mark(firstVisit!.Value.Ms)})"));
        t.Check(
            "the cursor through the strokes, seen from the test window",
            firstOffBox == null && !strayed,
            "always on its text box " + box,
            firstOffBox is { } off
                ? string.Create(CultureInfo.InvariantCulture, $"left it: at {off.X},{off.Y} ({Mark(off.Ms)}){(strayed ? "; the strokes were stopped" : string.Empty)}")
                : strayed ? "left it; the strokes were stopped" : "always on it");
        t.Check(
            "time the cursor was not drawn (GetCursorInfo flags other than CURSOR_SHOWING) after each time the finger landed",
            hiddenAfterLanding.All(ms => ms <= 60),
            "at most the 60 ms it takes to show it, each time",
            string.Join(" and ", hiddenAfterLanding.Select(ms => string.Create(CultureInfo.InvariantCulture, $"{ms:0.0} ms")))
                + string.Create(CultureInfo.InvariantCulture, $" ({hiddenMs:0.0} ms in {hides} spells in all)")
                + (firstHide is { } hide ? " (" + Mark(hide.Ms) + ")" : string.Empty));
        t.Check(
            "the cursor 600 ms after the last lift",
            !keyboard.Contains(last.X, last.Y) && last.Flags == 1,
            "off the keyboard and showing",
            string.Create(CultureInfo.InvariantCulture, $"at {last.X},{last.Y}, flags {Display.CursorFlags(last.Flags)}"));

        TestContext.Info(string.Create(CultureInfo.InvariantCulture, $"{events.Count} mouse events, {cursor.Count} cursor changes; {Mark(first)}"));
        foreach (IGrouping<string, TracedMouseEvent> group in events.GroupBy(e => $"msg 0x{e.Message:X4} {(e.FromTouch ? "from touch" : e.Injected ? "injected" : "device")}"))
        {
            TestContext.Info(string.Create(CultureInfo.InvariantCulture, $"  {group.Count()} x {group.Key}"));
        }

        foreach ((string name, double ms) in marks)
        {
            TestContext.Info(string.Create(CultureInfo.InvariantCulture, $"  around {name} ({ms:0.0} ms):"));
            foreach (TracedMouseEvent e in events.Where(e => e.Ms >= ms - 5 && e.Ms <= ms + 120).Take(14))
            {
                TestContext.Info("    " + CursorTrace.Describe(e));
            }

            foreach (TracedCursor c in cursor.Where(c => c.Ms >= ms - 5 && c.Ms <= ms + 120).Take(14))
            {
                TestContext.Info(string.Create(CultureInfo.InvariantCulture, $"    {c.Ms,8:0.0} ms  cursor {c.X},{c.Y} flags {c.Flags}{(keyboard.Contains(c.X, c.Y) ? "  ON THE KEYBOARD" : string.Empty)}"));
            }
        }
    }

    /// <summary>panels: a finger drag scrolls the emoji page and the settings page even when it starts on a button, and clicks nothing.</summary>
    public static void Panels(Session h, TestContext t)
    {
        PageDrag(h, t, "emoji", "toggle:emoji", "emoji:");
        PageDrag(h, t, "settings", "toggle:settings", "setting:");
    }

    /// <summary>
    /// tray: toggle:tray turns "Stay in the tray" on and a second tap turns it off again; the button shows the setting.
    /// A real keyboard also goes to the tray at the first tap; in a test run it stays, so the state file still lists it.
    /// </summary>
    public static void Tray(Session h, TestContext t)
    {
        string? before = h.State().ControlText("toggle:tray");
        if (before is not ("on" or "off"))
        {
            t.Fail("toggle:tray", "the state file does not list it as on or off (a keyboard too narrow for it hides it)");
            return;
        }

        string flipped = before == "on" ? "off" : "on";
        Session.RunAndRestore(
            () =>
            {
                h.Tap("toggle:tray");
                bool changed = h.WaitForState(s => s.ControlText("toggle:tray") == flipped, 3000, out KeyboardState after);
                t.Check("toggle:tray after one tap (listed, so the keyboard is still on screen)", changed, flipped, after.ControlText("toggle:tray") ?? "(not listed)");

                h.Tap("toggle:tray");
                bool back = h.WaitForState(s => s.ControlText("toggle:tray") == before, 3000, out KeyboardState again);
                t.Check("toggle:tray after a second tap", back, before, again.ControlText("toggle:tray") ?? "(not listed)");
            },
            () =>
            {
                if (h.State().ControlText("toggle:tray") == flipped)
                {
                    h.Tap("toggle:tray");
                    if (!h.WaitForState(s => s.ControlText("toggle:tray") == before, 2000, out _))
                    {
                        throw new TestFailedException($"toggle:tray did not go back to {before}");
                    }
                }
            });
    }

    /// <summary>secondfinger: a second finger clicks buttons, exactly once, while the first one rests on the keyboard.</summary>
    public static void SecondFinger(Session h, TestContext t)
    {
        bool numpad = h.State().IsVisible("numpad");
        Session.RunAndRestore(
            () =>
            {
                h.Press("ShiftLeft", 0);
                try
                {
                    h.Sleep(100);
                    h.Tap("toggle:numpad", 1);
                    bool flipped = h.WaitForState(s => s.IsVisible("numpad") != numpad, 2000, out _);

                    // A second click (from the touch and again from a mouse click made of it) would turn it back.
                    h.Sleep(500);
                    bool now = h.State().IsVisible("numpad");
                    t.Check(
                        "visible.numpad after finger 1 tapped toggle:numpad while finger 0 held ShiftLeft",
                        flipped && now != numpad,
                        Bool(!numpad) + " (one click)",
                        Bool(now) + (flipped ? "" : " (it never changed)"));
                }
                finally
                {
                    h.Lift(0);
                }
            },
            () => RestoreSection(h, "numpad", "toggle:numpad", numpad));

        bool emojiShown = h.State().IsVisible("emoji");
        Session.RunAndRestore(
            () =>
            {
                if (!emojiShown && !OpenPage(h, t, "emoji", "toggle:emoji"))
                {
                    return;
                }

                h.ResetText();
                KeyboardState state = h.State();
                string? first = state.ControlText("emoji:0");
                string? second = state.ControlText("emoji:2");
                if (string.IsNullOrEmpty(first) || string.IsNullOrEmpty(second))
                {
                    t.Fail("emoji:0 and emoji:2", "the state file does not list both cells");
                    return;
                }

                h.Press("emoji:0", 0);
                try
                {
                    h.Sleep(150);
                    h.Tap("emoji:2", 1);
                    string during = h.WaitForText(second);
                    t.Expect("text after finger 1 tapped emoji:2 while finger 0 rested on emoji:0", second, during);
                }
                finally
                {
                    h.Lift(0);
                }

                string both = h.WaitForText(second + first);
                t.Expect("text after finger 0 was lifted too (each emoji once, in the order of the lifts)", second + first, both);
            },
            () => RestoreSection(h, "emoji", "toggle:emoji", emojiShown));
    }

    /// <summary>emojikeys: the Space and Backspace keys beside the emoji grid behave like keys: down, repeat, up, and always released.</summary>
    public static void EmojiKeys(Session h, TestContext t)
    {
        bool wasVisible = h.State().IsVisible("emoji");
        Session.RunAndRestore(
            () =>
            {
                if (wasVisible)
                {
                    // Text is typed on the keys first.
                    h.Tap("toggle:emoji");
                    _ = h.WaitForState(s => !s.IsVisible("emoji"), 3000, out _);
                }

                h.ResetText();
                h.Press("KeyX", 0);
                try
                {
                    h.Sleep(2500);
                }
                finally
                {
                    h.Lift(0);
                }

                h.Sleep(500);
                int typed = h.ReadText().Length;
                if (typed < 40)
                {
                    t.Fail("preparing the text (KeyX held 2.5 s)", string.Create(CultureInfo.InvariantCulture, $"only {typed} characters arrived, 40 or more are needed"));
                    return;
                }

                if (!OpenPage(h, t, "emoji", "toggle:emoji"))
                {
                    return;
                }

                h.Tap("emojikey:Space");
                string afterSpace = h.WaitForText(s => s.Length >= typed + 1);
                t.Check(
                    "one tap on the Space key of the emoji page",
                    afterSpace.Length == typed + 1 && afterSpace.EndsWith(' '),
                    string.Create(CultureInfo.InvariantCulture, $"{typed + 1} characters, the last a space"),
                    string.Create(CultureInfo.InvariantCulture, $"{afterSpace.Length} characters ending in {Display.Quote(afterSpace[^1..])}"));

                h.Tap("emojikey:Backspace");
                string afterBackspace = h.WaitForText(s => s.Length <= typed);
                t.Check("one tap on the Backspace key of the emoji page", afterBackspace.Length == typed, Number(typed) + " characters", Number(afterBackspace.Length));

                // Held: one at once, then after 0.5 s about 30 a second.
                int before = h.ReadText().Length;
                long lifted;
                h.Press("emojikey:Backspace", 0);
                try
                {
                    h.Sleep(1200);
                    h.RequireForeground("while Backspace of the emoji page is held");
                }
                finally
                {
                    h.Lift(0);
                    lifted = Stopwatch.GetTimestamp();
                }

                h.Sleep(800);
                int now = h.ReadText().Length;
                int late = h.Target.LengthAt(RunClock.After(lifted, Session.LateGraceMs)) - now;
                t.Check("characters deleted by holding Backspace of the emoji page for 1200 ms", before - now is >= 8 and <= 30, "8 to 30", Number(before - now));
                t.Check($"characters deleted more than {Session.LateGraceMs} ms after the lift", late == 0, "0", Number(late));

                // Slide-off: the finger leaves the key after 300 ms and rests on the page for 1 s.
                KeyboardState state = h.State();
                PixelRect key = state.Find("emojikey:Backspace") ?? throw new TestFailedException("emojikey:Backspace is not on the keyboard");
                (int x, int y) = h.Press("emojikey:Backspace", 0);
                int endY = Math.Max(y - (3 * key.H), state.Window.Y + 4);
                long slid;
                try
                {
                    h.Sleep(300);
                    for (int step = 1; step <= 10; step++)
                    {
                        h.Move(0, x, y + ((endY - y) * step / 10), "sliding off Backspace of the emoji page", state);
                        h.Sleep(10);
                    }

                    slid = Stopwatch.GetTimestamp();
                    h.Sleep(1000);
                }
                finally
                {
                    h.Lift(0);
                }

                h.Sleep(500);
                int afterSlide = h.ReadText().Length;
                int deletedAfterSlide = h.Target.LengthAt(RunClock.After(slid, Session.LateGraceMs)) - afterSlide;
                t.Check(
                    string.Create(CultureInfo.InvariantCulture, $"characters deleted after sliding {y - endY} px up from Backspace of the emoji page"),
                    deletedAfterSlide == 0,
                    "0",
                    Number(deletedAfterSlide));
            },
            () => RestoreSection(h, "emoji", "toggle:emoji", wasVisible));
    }

    /// <summary>
    /// Drags a page up with one finger, starting on its lowest button, and checks that the page scrolled and that the
    /// button did not click: no emoji typed, no setting changed. On the emoji page a tap then types one emoji and does
    /// not scroll.
    /// </summary>
    private static void PageDrag(Session h, TestContext t, string page, string toggle, string buttonPrefix)
    {
        const int Steps = 12;
        bool wasVisible = h.State().IsVisible(page);
        Session.RunAndRestore(
            () =>
            {
                if (!wasVisible && !OpenPage(h, t, page, toggle))
                {
                    return;
                }

                h.ResetText();
                KeyboardState before = h.State();
                double startOffset = before.Scroll(page) ?? 0;
                (string id, PixelRect button)? lowest = before.Controls
                    .Where(c => c.Key.StartsWith(buttonPrefix, StringComparison.Ordinal) && c.Value.Rect.Bottom <= before.Window.Bottom - 4)
                    .OrderByDescending(c => c.Value.Rect.CenterY)
                    .Select(c => ((string, PixelRect)?)(c.Key, c.Value.Rect))
                    .FirstOrDefault();
                if (lowest is not { } start)
                {
                    t.Fail($"{page} page", $"the state file lists no {buttonPrefix}* control to start the drag on");
                    return;
                }

                Dictionary<string, string> togglesBefore = ControlTexts(before, "setting:");
                int x = start.button.CenterX;
                int y = start.button.CenterY;
                int distance = Math.Max(1, Math.Min(y - before.Window.Y - (before.Window.H / 4), before.Window.H * 2 / 5));
                h.PressAt(x, y, 0, $"{start.id} (start of a drag)", before);
                try
                {
                    h.Sleep(30);
                    for (int step = 1; step <= Steps; step++)
                    {
                        h.Move(0, x, y - (distance * step / Steps), $"dragging the {page} page", before);
                        h.Sleep(12);
                    }
                }
                finally
                {
                    h.Lift(0);
                }

                // Momentum: wait until the page has come to rest (two equal readings in a row, at most 4 s).
                KeyboardState after = h.State();
                double? previous = after.Scroll(page);
                // A page just opened for the first time is still being drawn and follows late: give it 2 s to start.
                for (int waited = 0; waited < 4000; waited += 150)
                {
                    h.Sleep(150);
                    after = h.State();
                    double? reading = after.Scroll(page);
                    if ((waited > 2000 || reading > startOffset) && reading is { } r && previous is { } p && Math.Abs(r - p) < 0.05)
                    {
                        break;
                    }

                    previous = reading;
                }

                double endOffset = after.Scroll(page) ?? 0;
                t.Check(
                    string.Create(CultureInfo.InvariantCulture, $"scroll.{page} after a {distance} px finger drag up that started on {start.id}"),
                    endOffset > startOffset + 20,
                    string.Create(CultureInfo.InvariantCulture, $"more than {startOffset + 20:0.#}"),
                    string.Create(CultureInfo.InvariantCulture, $"{endOffset:0.#}"));

                if (page == "emoji")
                {
                    t.Expect("text box after the drag (the emoji it started on must not be typed)", "", h.ReadText());
                    TapDoesNotScroll(h, t, after);
                }
                else
                {
                    Dictionary<string, string> togglesAfter = ControlTexts(after, "setting:");
                    string[] changed = [.. togglesBefore.Where(b => togglesAfter.TryGetValue(b.Key, out string? a) && a != b.Value).Select(b => b.Key)];
                    int compared = togglesBefore.Keys.Count(togglesAfter.ContainsKey);
                    t.Check(
                        string.Create(CultureInfo.InvariantCulture, $"settings buttons that changed during the drag ({compared} compared, {start.id} {(togglesAfter.ContainsKey(start.id) ? "among them" : "scrolled out of sight")})"),
                        changed.Length == 0,
                        "none",
                        changed.Length == 0 ? "none" : string.Join(", ", changed));
                }
            },
            () => RestoreSection(h, page, toggle, wasVisible));
    }

    private static void TapDoesNotScroll(Session h, TestContext t, KeyboardState state)
    {
        string? emoji = state.ControlText("emoji:0");
        if (string.IsNullOrEmpty(emoji))
        {
            t.Fail("emoji:0", "the state file gives no text for the first visible emoji cell");
            return;
        }

        double offset = state.Scroll("emoji") ?? 0;
        h.ResetText();
        h.Tap("emoji:0");
        string text = h.WaitForText(emoji);
        t.Expect("text box after one tap on emoji:0", emoji, text);
        double after = h.State().Scroll("emoji") ?? 0;
        t.Check(
            "scroll.emoji after the tap",
            Math.Abs(after - offset) < 1,
            string.Create(CultureInfo.InvariantCulture, $"{offset:0.#} (unchanged)"),
            string.Create(CultureInfo.InvariantCulture, $"{after:0.#}"));
    }

    /// <summary>Opens the emoji or settings page with its toolbar toggle; false (and a failed check) when it does not open.</summary>
    private static bool OpenPage(Session h, TestContext t, string page, string toggle)
    {
        h.Tap(toggle);
        bool shown = h.WaitForState(s => s.IsVisible(page) && s.Scroll(page) is not null, 3000, out KeyboardState opened);
        t.Check(
            toggle,
            shown,
            $"visible.{page} true and scroll.{page} reported",
            $"visible.{page} {Bool(opened.IsVisible(page))}, scroll.{page} {(opened.Scroll(page) is { } o ? o.ToString("0.#", CultureInfo.InvariantCulture) : "missing")}");
        return shown;
    }

    private static Dictionary<string, string> ControlTexts(KeyboardState state, string prefix) =>
        state.Controls.Where(c => c.Key.StartsWith(prefix, StringComparison.Ordinal)).ToDictionary(c => c.Key, c => c.Value.Text, StringComparer.Ordinal);

    /// <summary>stuck: modifiers are up after the tests, and a killed app does not leave Shift down after a restart.</summary>
    public static void Stuck(Session h, TestContext t)
    {
        IReadOnlyList<string> down = StuckModifiers.GenericDown();
        t.Check(
            "modifier keys down after the other tests (GetAsyncKeyState VK_SHIFT, VK_CONTROL, VK_MENU, VK_LWIN, VK_RWIN)",
            down.Count == 0,
            "none",
            down.Count == 0 ? "none" : string.Join(", ", down));

        h.Tap("ShiftLeft");
        h.ExpectModifier(t, "after one tap", "ShiftLeft", "Latched");
        h.Tap("ShiftLeft");
        h.ExpectModifier(t, "after two taps", "ShiftLeft", "Locked");
        TestContext.Info("Shift at the system level while ShiftLeft is locked: " + UpOrDown(IsKeyDown(VK_SHIFT)));

        h.App.Kill();
        TestContext.Info("Shift right after the app was killed: " + UpOrDown(IsKeyDown(VK_SHIFT)));
        long restarted = Stopwatch.GetTimestamp();
        h.App.Restart();
        bool up = h.Clock.WaitUntil(() => !IsKeyDown(VK_SHIFT), 3000, 10);
        double elapsed = RunClock.MillisecondsSince(restarted);
        t.Check(
            "Shift (GetAsyncKeyState VK_SHIFT) after the app was started again",
            up,
            "up within 3000 ms",
            string.Create(CultureInfo.InvariantCulture, $"{(up ? "up" : "still down")} after {elapsed:0} ms"));

        KeyboardState fresh = h.App.WaitForFirstState(h.Clock);
        t.Check("modifiers.ShiftLeft in the restarted app", fresh.Modifier("ShiftLeft") == "Up", "Up", fresh.Modifier("ShiftLeft"));
        h.Sleep(300);
        nint current = GetForegroundWindow();
        t.Check(
            "foreground window after the restart",
            current == h.Target.Handle,
            "the target window",
            current == h.Target.Handle ? "the target window" : Display.Window(current));
    }

    private static void LayoutCase(Session h, TestContext t, string layout, string klidSuffix, (string[] Keys, string Expected)[] steps)
    {
        h.Tap("layout:" + layout);
        bool switched = h.WaitForState(
            s => s.Layout == layout && s.TargetKlid.EndsWith(klidSuffix, StringComparison.OrdinalIgnoreCase),
            4000,
            out KeyboardState state);
        t.Check(
            $"layout and targetKlid after tapping layout:{layout}",
            switched,
            $"layout {layout}, targetKlid ending in {klidSuffix}",
            $"layout {Display.Quote(state.Layout)}, targetKlid {Display.Quote(state.TargetKlid)}");

        string own = "";
        bool ownSwitched = h.Clock.WaitUntil(() => (own = h.Target.ReadKeyboardLayoutName()).EndsWith(klidSuffix, StringComparison.OrdinalIgnoreCase), 2000, 50);
        t.Check("the target window's own layout (GetKeyboardLayoutName on its thread)", ownSwitched, "a KLID ending in " + klidSuffix, Display.Quote(own));
        if (!switched || !ownSwitched)
        {
            TestContext.Skip("typing on " + layout, "the layout did not switch");
            return;
        }

        foreach ((string[] keys, string expected) in steps)
        {
            h.ResetText();
            h.TapAll(keys);
            t.Expect($"{layout}: {string.Join(", ", keys)}", expected, h.WaitForText(expected));
        }
    }

    private static void ToggleTwice(Session h, TestContext t, string section, string toggle, bool wasVisible)
    {
        KeyboardState before = h.State();
        CheckSectionKeys(t, section, before);
        if (section == "numpad" && wasVisible)
        {
            Numpad7(h, t, before);
        }

        h.Tap(toggle);
        bool flipped = h.WaitForState(s => s.IsVisible(section) != wasVisible, 2000, out KeyboardState toggled);
        t.Check($"visible.{section} after {toggle}", flipped, Bool(!wasVisible), Bool(toggled.IsVisible(section)));
        if (!flipped)
        {
            return;
        }

        t.Check($"key ids after {toggle}", !toggled.KeyIdSet().SetEquals(before.KeyIdSet()), "a different set", Difference(before, toggled));
        CheckSectionKeys(t, section, toggled);
        if (section == "numpad" && !wasVisible)
        {
            Numpad7(h, t, toggled);
        }

        h.Tap(toggle);
        bool back = h.WaitForState(s => s.IsVisible(section) == wasVisible, 2000, out KeyboardState restored);
        t.Check($"visible.{section} after {toggle} again", back, Bool(wasVisible), Bool(restored.IsVisible(section)));
        t.Check(
            $"key ids after {toggle} twice",
            restored.KeyIdSet().SetEquals(before.KeyIdSet()),
            string.Create(CultureInfo.InvariantCulture, $"the same {before.Keys.Count} ids as before"),
            Difference(before, restored));
    }

    private static void CheckSectionKeys(TestContext t, string section, KeyboardState state)
    {
        bool visible = state.IsVisible(section);
        (string[] required, string[] forbidden) = (section, visible) switch
        {
            ("numpad", true) => (NumpadKeys, Array.Empty<string>()),
            ("numpad", false) => (Array.Empty<string>(), NumpadKeys),
            ("nav", true) => (NavShownKeys, Array.Empty<string>()),
            ("nav", false) => (NavHiddenKeys, NavShownOnlyKeys),
            ("function", true) => (FunctionKeys, Array.Empty<string>()),
            _ => (Array.Empty<string>(), FunctionKeys),
        };
        var missing = required.Where(id => !state.Keys.ContainsKey(id)).ToList();
        var extra = forbidden.Where(id => state.Keys.ContainsKey(id)).ToList();
        string expectation = (required.Length > 0 ? "present: " + string.Join(" ", required) : "")
            + (required.Length > 0 && forbidden.Length > 0 ? "; " : "")
            + (forbidden.Length > 0 ? "absent: " + string.Join(" ", forbidden) : "");
        t.Check(
            $"keys while {section} is {(visible ? "shown" : "hidden")}",
            missing.Count == 0 && extra.Count == 0,
            expectation,
            missing.Count == 0 && extra.Count == 0 ? "as expected" : $"missing: {IdList(missing)}; present: {IdList(extra)}");
    }

    private static void Numpad7(Session h, TestContext t, KeyboardState state)
    {
        if (!state.NumLock)
        {
            TestContext.Skip(
                "Numpad7 types 7",
                "locks.num is false; the harness does not switch NumLock (switch it on before the run to include this check)");
            return;
        }

        h.ResetText();
        h.Tap("Numpad7");
        t.Expect("Numpad7 with locks.num true", "7", h.WaitForText("7"));
    }

    /// <summary>
    /// doubletap: a second finger presses the toolbar while the change of the first tap still waits (the app
    /// holds back what resizes the window for a moment after a finger is lifted). The window must not move
    /// from under the second finger: both taps count, and no click lands in the window behind the keyboard.
    /// </summary>
    public static void DoubleTap(Session h, TestContext t)
    {
        KeyboardState state = h.State();
        bool function = state.IsVisible("function");
        bool nav = state.IsVisible("nav");
        PixelRect first = state.Find("toggle:function") ?? throw new TestFailedException("toggle:function is not on the keyboard");
        PixelRect second = state.Find("toggle:nav") ?? throw new TestFailedException("toggle:nav is not on the keyboard");
        Session.RunAndRestore(
            () =>
            {
                h.PressAt(first.CenterX, first.CenterY, 0, "toggle:function", state);
                try
                {
                    h.Sleep(Session.TapHoldMs);
                }
                finally
                {
                    h.Lift(0);
                }

                long lifted = Stopwatch.GetTimestamp();

                // Down while the first change waits, and still down when it would have come without the wait.
                h.Sleep(90);

                // A harness that comes late (a busy PC) would press after the wait is over, where the window may
                // no longer be: that tells nothing about the keyboard (and the safety guard would stop the run).
                // Before either way out, the first change is let land (the app may hold it back for up to a second,
                // then a tick and the state dump): the restore then finds it and puts it back, and nothing the app
                // still holds back meets the next test's fingers.
                double late = RunClock.MillisecondsSince(lifted);
                if (late > 120)
                {
                    _ = h.WaitForState(s => s.IsVisible("function") != function, 1500, out _);
                    throw new TestFailedException(string.Create(
                        CultureInfo.InvariantCulture,
                        $"inconclusive: the harness came too late for the second press ({late:0} ms after the first lift instead of 90)"));
                }

                PixelRect? seen = WindowRectOf(state.Hwnd);
                if (seen != state.Window)
                {
                    _ = h.WaitForState(s => s.IsVisible("function") != function, 1500, out _);
                    throw new TestFailedException(string.Create(
                        CultureInfo.InvariantCulture,
                        $"the keyboard window changed {late:0} ms after the first lift, before the second press: {seen?.ToString() ?? "(none)"} instead of {state.Window}"));
                }

                h.PressAt(second.CenterX, second.CenterY, 1, "toggle:nav", state);
                try
                {
                    h.Sleep(150);
                    h.RequireForeground("while toggle:nav is pressed, 90 ms after toggle:function was tapped");
                }
                finally
                {
                    h.Lift(1);
                }

                h.Sleep(Session.TapGapMs);
                h.RequireForeground("after the double tap");
                bool both = h.WaitForState(s => s.IsVisible("function") != function && s.IsVisible("nav") != nav, 2000, out KeyboardState after);
                h.Sleep(300);
                h.RequireForeground("300 ms after the double tap");
                t.Check(
                    "toggle:function, then toggle:nav pressed 90 ms after the first lift and held 150 ms",
                    both,
                    $"visible.function {Bool(!function)} and visible.nav {Bool(!nav)}",
                    $"visible.function {Bool(after.IsVisible("function"))} and visible.nav {Bool(after.IsVisible("nav"))}");
            },
            () =>
            {
                try
                {
                    RestoreSection(h, "function", "toggle:function", function);
                }
                finally
                {
                    RestoreSection(h, "nav", "toggle:nav", nav);
                }
            });
    }

    private static void RestoreSection(Session h, string section, string toggle, bool visible)
    {
        if (h.State().IsVisible(section) == visible)
        {
            return;
        }

        h.Tap(toggle);
        if (!h.WaitForState(s => s.IsVisible(section) == visible, 2000, out _))
        {
            throw new TestFailedException($"{toggle} did not set visible.{section} back to {Bool(visible)}");
        }
    }

    private static void TouchpadDragAndTap(Session h, TestContext t, bool wasVisible)
    {
        if (!wasVisible)
        {
            long touchesBefore = h.State().Touches;
            h.Tap("toggle:touchpad");
            bool shown = h.WaitForState(s => s.IsVisible("touchpad") && s.Find("touchpad:surface") != null, 3000, out KeyboardState opened);
            t.Check(
                "toggle:touchpad",
                shown,
                "visible.touchpad true and a touchpad:surface control",
                $"visible.touchpad {Bool(opened.IsVisible("touchpad"))}, touchpad:surface {(opened.Find("touchpad:surface") != null ? "present" : "missing")}"
                + (shown ? string.Empty : "; " + TouchesSeen(touchesBefore, opened.Touches) + "; " + h.WhereIs("toggle:touchpad")));
            if (!shown)
            {
                return;
            }
        }

        KeyboardState state = OpenPad(h, wasVisible: true);
        PixelRect surface = state.Find("touchpad:surface") ?? throw new TestFailedException("touchpad:surface is not on the keyboard");
        PixelRect box = h.Target.TextBoxScreenRect();
        TestContext.Info($"touchpad:surface {surface}; the cursor starts on the target's text box {box}");

        // The drag: the cursor starts on the harness's own text box and has to stay on it. One finger moves right
        // and down on the pad, 200 px and 100 px at most: as far as the fastest pointer allows.
        bool byWindows = state.PadEngine == "windows";
        int startX = box.X + box.W / 4;
        int startY = box.Y + box.H / 4;
        h.ParkCursor(startX, startY);
        PixelRect inner = surface.Inset(Math.Clamp(Math.Min(surface.W, surface.H) / 8, 2, 12));
        (int dx, int dy) = FingerWay(box, startX, startY, 200, 100, inner, MostGain(state));
        if (dx < 200 || dy < 100)
        {
            TestContext.Info(string.Create(
                CultureInfo.InvariantCulture,
                $"the finger moves {dx} px right and {dy} px down instead of 200 and 100: the cursor has to stay on the text box, and the pad is {inner.W} x {inner.H} px"));
        }

        int fingerX = inner.X + (inner.W - 1 - dx) / 2;
        int fingerY = inner.Y + (inner.H - 1 - dy) / 2;
        var flagsDuring = new SortedSet<uint>();
        (int X, int Y)? jumped = null;
        (int X, int Y)? strayed = null;
        bool Sample()
        {
            (int cx, int cy) = Session.CursorPosition();
            flagsDuring.Add(Session.CursorFlags());
            if (jumped == null && surface.Contains(cx, cy))
            {
                jumped = (cx, cy);
            }

            if (strayed == null && !box.Contains(cx, cy))
            {
                strayed = (cx, cy);
            }

            return strayed == null;
        }

        h.PressAt(fingerX, fingerY, 0, "touchpad:surface (start of the drag)", state);
        try
        {
            h.Sleep(40);

            // Should the cursor leave the text box, the finger lifts at once.
            if (Sample() && h.Glide(state, "dragging on touchpad:surface", 600, Sample, (0, fingerX, fingerY, fingerX + dx, fingerY + dy)))
            {
                h.Sleep(60);
                Sample();
            }
        }
        finally
        {
            h.Lift(0);
        }

        h.Sleep(300);
        (int endX, int endY) = Session.CursorPosition();
        uint flagsAfter = Session.CursorFlags();
        if (jumped == null && surface.Contains(endX, endY))
        {
            jumped = (endX, endY);
        }

        if (strayed == null && !box.Contains(endX, endY))
        {
            strayed = (endX, endY);
        }

        int movedX = endX - startX;
        int movedY = endY - startY;
        double distance = Math.Sqrt(((double)movedX * movedX) + ((double)movedY * movedY));
        double times = distance / Math.Sqrt(((double)dx * dx) + ((double)dy * dy));
        (double least, double most) = byWindows ? (1.0, 10.0) : (0.2, 4.5);
        t.Check(
            string.Create(CultureInfo.InvariantCulture, $"cursor movement for a finger drag of {dx} px right and {dy} px down in 0.6 s"),
            movedX > 0 && movedY > 0 && times >= least && times <= most,
            string.Create(CultureInfo.InvariantCulture, $"right and down, {least:0.#} to {most:0.#} times as far as the finger"),
            string.Create(CultureInfo.InvariantCulture, $"{movedX} px right, {movedY} px down, {distance:0} px in total, {times:0.0} times as far"));
        t.Check(
            "the cursor during and after the drag, seen from the test window",
            strayed == null,
            "always on its text box " + box,
            strayed is { } gone ? "left it at " + Display.Point(gone.X, gone.Y) + "; the finger was lifted" : "always on it");
        t.Check(
            "cursor position during and after the drag",
            jumped == null,
            "never inside touchpad:surface " + surface,
            jumped is { } at ? "inside at " + Display.Point(at.X, at.Y) : "never inside");
        TestContext.Info(
            $"GetCursorInfo flags during the drag: {string.Join(", ", flagsDuring.Select(Display.CursorFlags))}; after the drag: {Display.CursorFlags(flagsAfter)}");

        // The tap: the app clicks where the cursor is, which is parked on the harness's own text box.
        h.ParkCursor(box.CenterX, box.CenterY);
        ClickCounts counts;
        using (var counter = new MouseClickCounter())
        {
            h.Tap("touchpad:surface");
            h.Sleep(800);
            counts = counter.Snapshot();
        }

        t.Check(
            "injected left-button events for one tap on touchpad:surface (WH_MOUSE_LL)",
            counts.InjectedDowns == 1 && counts.InjectedUps == 1,
            "1 down, 1 up",
            string.Create(CultureInfo.InvariantCulture, $"{counts.InjectedDowns} down, {counts.InjectedUps} up"));
        TestContext.Info("low-level mouse hook: " + counts);
    }

    private static string Difference(KeyboardState before, KeyboardState after)
    {
        var added = after.Keys.Keys.Where(id => !before.Keys.ContainsKey(id)).Order(StringComparer.Ordinal).ToList();
        var removed = before.Keys.Keys.Where(id => !after.Keys.ContainsKey(id)).Order(StringComparer.Ordinal).ToList();
        return added.Count == 0 && removed.Count == 0
            ? string.Create(CultureInfo.InvariantCulture, $"the same {before.Keys.Count} ids")
            : $"added: {IdList(added)}; removed: {IdList(removed)}";
    }

    private static string IdList(List<string> ids) => ids.Count switch
    {
        0 => "none",
        <= 14 => string.Join(" ", ids),
        _ => string.Join(" ", ids.Take(14)) + string.Create(CultureInfo.InvariantCulture, $" ... ({ids.Count} in all)"),
    };

    private static string Bool(bool value) => value ? "true" : "false";

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string SetOrNot(long style, long flag) => (style & flag) != 0 ? "set" : "not set";

    private static string UpOrDown(bool down) => down ? "down" : "up";
}
