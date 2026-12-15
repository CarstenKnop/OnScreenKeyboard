using OnScreenKeyboard.FocusTracking;
using OnScreenKeyboard.FocusTracking.Internal;
using OnScreenKeyboard.FocusTracking.Interop;

namespace FocusProbe;

/// <summary>
/// Exercises the internal state machine, contact tracker, HID coordinate mapping, text classifier and
/// window filter with synthetic input. No window, no hook, no input injection.
/// </summary>
internal static class SelfTest
{
    private static readonly ScreenRect BoundsA = new(50, 80, 200, 40);
    private static readonly ScreenRect BoundsB = new(50, 280, 200, 40);
    private static readonly ScreenRect BoundsD = new(250, 250, 200, 100);

    /// <summary>Runs every test and prints one line per test.</summary>
    /// <returns>0 when all passed, 1 otherwise.</returns>
    public static int Run()
    {
        (string Name, Action<Check> Body)[] tests =
        [
            ("state: a field that has focus at start is reported once, not as touched", FocusAtStart),
            ("state: a tap that moves focus into a text field", TapMovesFocusIntoField),
            ("state: focus enters a text field without touch", FocusWithoutTouch),
            ("state: a tap on the field that already has focus", TapOnFocusedField),
            ("state: a tap elsewhere while a field has focus stays quiet", TapElsewhereStaysQuiet),
            ("state: focus moves to a button -> lost after 150 ms", ButtonLostAfterSettle),
            ("state: focus moves to a list item -> lost after 1 s", ListItemLostAfterOneSecond),
            ("state: list item, then a button -> lost 150 ms after the button", ListItemThenButton),
            ("state: menu item, then back to the same field -> nothing", MenuThenBackToSameField),
            ("state: keyboard arrow key into a suggestion list keeps text focus", KeyboardArrowIntoSuggestions),
            ("state: keyboard arrow key, but the field is gone -> lost after 1 s", KeyboardArrowFieldGone),
            ("state: keyboard Tab key into another field is not a touch", KeyboardTabToAnotherField),
            ("state: a pan that lands focus in a field is not a tap", PanIntoField),
            ("state: focus moving to an ignored window changes nothing", IgnoredFocus),
            ("state: a caret that appears after the focus event", LateCaret),
            ("state: lazy UI Automation tree, found by the second look after a tap", LazyTreeAfterTap),
            ("state: focus change long after the touch is not by touch", FocusLongAfterTouch),
            ("state: application that does not answer -> lost after retries", UnansweredApplication),
            ("state: a two-finger tap is not a tap", TwoFingerTap),
            ("state: moving from field to field by touch", MoveBetweenFieldsByTouch),
            ("state: password fields are editable and flagged", PasswordField),
            ("state: focus event after the tap ended -> touched once", FocusEventAfterTapEnded),
            ("state: a stream of focus events cannot postpone the loss", FocusStreamCannotPostponeLoss),
            ("state: focus event for the focused field after a tap elsewhere is no touch", RefocusAfterTapElsewhere),
            ("state: a hidden input proxy of (nearly) no size accepts a tap anywhere", HiddenInputProxy),
            ("state: tap at the edge of the field, within the margin", TapWithinMargin),
            ("state: a tap elsewhere that moves focus into a field counts (taps need not hit the field)", WindowBroughtForwardByDefault),
            ("strict: a tap that only brings a window forward does not count", StrictWindowBroughtForward),
            ("strict: a tap on the field that moves focus into it counts", StrictTapOnField),
            ("strict: a tap on the field that already has focus, and one beside it", StrictTapOnFocusedField),
            ("strict: an input proxy counts taps on the editor around it, not elsewhere", StrictInputProxy),
            ("strict: a tap of unknown position counts only on a field that had focus before it", StrictUnknownPosition),
            ("strict: switched on and off while a field has focus", StrictSwitchedWhileFocused),
            ("strict: a tap on another window lying over the field does not count", StrictTapOnWindowOverField),
            ("strict: a tap on the field's own window counts; an unknown window decides nothing", StrictTapOnFieldWindow),
            ("strict: the margin around the field grows with the display scale, never below 12 px", StrictMarginScales),
            ("strict: a pen without screen position taps where it hovered", StrictPenWithoutPosition),
            ("strict: a tap on a field in a pop-up that leaves the Win32 focus on its owner counts", StrictFieldInPopup),
            ("strict: a tap on a window that gives way to the field's window counts (Start to Search)", StrictTappedWindowGaveWay),
            ("strict: a tap on a shell window that closes over another app's field does not count (Start tile, notification)", StrictClosingShellWindow),
            ("strict: a field found by a look dates from the look, for taps of unknown position", StrictFoundByLookNotBefore),
            ("strict: a touch that moves focus without touching the field brings it forward after the lift", StrictForwardAfterLift),
            ("strict: a tap that counts brings nothing forward; nothing is brought forward without the option", ForwardOnlyWithoutTouch),
            ("state: a late look after an older tap raises no second touch", LateLookAfterOlderTap),
            ("state: a late look after an older tap does not look again once a newer tap counted", LateLookDoesNotQueryAgain),
            ("state: a focus event handled after a newer tap counted does not count the older tap", LateFocusEventAfterNewerTap),
            ("thread: field bounds are worked out only while taps must hit the field and a gesture is recent", FieldBoundsWantedRule),
            ("tracker: tap", TrackerTap),
            ("tracker: travel beyond the tap tolerance is a drag", TrackerDrag),
            ("tracker: jitter within the tolerance is still a tap", TrackerJitter),
            ("tracker: two contacts", TrackerTwoContacts),
            ("tracker: HID position on the keyboard", TrackerKeyboardByPosition),
            ("tracker: stale cursor on the keyboard does not hide a tap elsewhere", TrackerStaleCursor),
            ("tracker: no HID position, the cursor follows the touch", TrackerCursorFollows),
            ("tracker: no HID position, the cursor stays on the keyboard", TrackerCursorStays),
            ("tracker: no HID position, the cursor moves at the lift", TrackerCursorMovesAtLift),
            ("tracker: lost lift report ends the gesture after 3 s", TrackerLostLift),
            ("tracker: unparseable device counts while it sends reports", TrackerActivity),
            ("tracker: contacts on two devices form one gesture", TrackerTwoDevices),
            ("tracker: unplugged device ends the gesture", TrackerDeviceRemoved),
            ("tracker: recent gestures newest first, at most 4", TrackerRecent),
            ("tracker: travel measured without screen position (rotated display)", TrackerMotionOnly),
            ("tracker: an all-lifted report ends every contact", TrackerAllLifted),
            ("tracker: the window and the field margin where the gesture started", TrackerWindowAndMargin),
            ("tracker: a pen without screen position takes the cursor it moved by hovering", TrackerPenWithoutPosition),
            ("tracker: a pen without screen position tells once, at the lift, that it touched elsewhere", TrackerPenReportsPlace),
            ("touch input: a pen's reports reach the tracker as a pen's", TouchInputTellsPen),
            ("hid: logical to screen mapping (landscape, upside down, quarter turn, offset)", HidMapping),
            ("classifier: editable and not editable elements", Classifier),
            ("classifier: control types the keyboard stays open for", KeepOpenTypes),
            ("filter: own process and registered windows", Filter),
        ];

        int failed = 0;
        foreach ((string name, Action<Check> body) in tests)
        {
            Check check = new();
            try
            {
                body(check);
            }
            catch (Exception ex)
            {
                check.Fail($"threw {ex.GetType().Name}: {ex.Message}");
            }

            if (check.Failures.Count == 0)
            {
                Console.WriteLine($"PASS  {name}");
            }
            else
            {
                failed++;
                Console.WriteLine($"FAIL  {name}");
                foreach (string failure in check.Failures)
                {
                    Console.WriteLine($"        {failure}");
                }
            }
        }

        Console.WriteLine();
        Console.WriteLine(failed == 0 ? $"self-test: all {tests.Length} tests passed" : $"self-test: {failed} of {tests.Length} tests FAILED");
        return failed == 0 ? 0 : 1;
    }

    // ---- State machine -------------------------------------------------------------------------

    private static void FocusAtStart(Check c)
    {
        // A tap elsewhere just before the start (on another on-screen keyboard, say) does not count.
        FocusScenario elsewhere = new();
        elsewhere.Tap(600, 600);
        elsewhere.Advance(50);
        elsewhere.Start(() => elsewhere.Edit("A", BoundsA));
        elsewhere.Advance(2000);
        c.Events(elsewhere, "Gained A");
        c.Releases(elsewhere);

        // A tap on the field itself counts once the look after the tap confirms it.
        FocusScenario onField = new();
        onField.Tap(100, 100);
        onField.Advance(50);
        onField.Start(() => onField.Edit("A", BoundsA));
        onField.Advance(2000);
        c.Events(onField, "Gained A", "Touched A");
        c.Releases(onField);

        FocusScenario nothing = new();
        nothing.Tap(100, 100);
        nothing.Start(() => nothing.Other(UiaIds.Button));
        nothing.Advance(2000);
        c.Events(nothing, []);
        c.Releases(nothing);
    }

    private static void TapMovesFocusIntoField(Check c)
    {
        FocusScenario s = new();
        s.SetFocus(() => s.Other(UiaIds.Button));
        s.Advance(200);
        s.Down(1, 100, 100);
        s.Advance(30);
        s.SetFocus(() => s.Edit("A", BoundsA));
        c.Events(s, "Gained A touch");
        s.Advance(50);
        s.Up(1);
        c.Events(s, "Gained A touch", "Touched A");
        s.Advance(1000);
        c.Events(s, "Gained A touch", "Touched A");
        c.True(s.Machine.IsTextFocused, "text focused");
        c.Releases(s);
    }

    private static void FocusWithoutTouch(Check c)
    {
        FocusScenario s = new();
        s.SetFocus(() => s.Edit("A", BoundsA));
        s.Advance(2000);
        c.Events(s, "Gained A");
        c.Releases(s);
    }

    private static void TapOnFocusedField(Check c)
    {
        FocusScenario s = new();
        s.SetFocus(() => s.Edit("A", BoundsA));
        s.Advance(2000);
        s.Tap(100, 100);
        TimeSpan lift = s.Now;
        s.Advance(140);
        c.Events(s, "Gained A");
        s.Advance(20);
        c.Events(s, "Gained A", "Touched A");
        c.Equal(150.0, (s.Events[^1].Time - lift).TotalMilliseconds, "ms from lift to TextFieldTouched");
        c.Releases(s);
    }

    private static void TapElsewhereStaysQuiet(Check c)
    {
        FocusScenario s = new();
        s.SetFocus(() => s.Edit("A", BoundsA));
        s.Advance(2000);
        int before = s.Queries;
        s.Tap(600, 600);
        s.Advance(1000);
        c.Events(s, "Gained A");
        c.Equal(1, s.Queries - before, "focus queries after the tap");
        c.Releases(s);
    }

    private static void ButtonLostAfterSettle(Check c)
    {
        FocusScenario s = new();
        s.SetFocus(() => s.Edit("A", BoundsA));
        s.Advance(500);
        s.SetFocus(() => s.Other(UiaIds.Button));
        TimeSpan left = s.Now;
        s.Advance(149);
        c.Events(s, "Gained A");
        s.Advance(1);
        c.Events(s, "Gained A", "Lost");
        c.Equal(150.0, (s.Events[^1].Time - left).TotalMilliseconds, "ms until TextFocusLost");
        c.True(!s.Machine.IsTextFocused, "not text focused");
        c.Releases(s);
    }

    private static void ListItemLostAfterOneSecond(Check c)
    {
        FocusScenario s = new();
        s.SetFocus(() => s.Edit("A", BoundsA));
        s.Advance(500);
        s.SetFocus(() => s.Other(UiaIds.ListItem));
        TimeSpan left = s.Now;
        s.Advance(999);
        c.Events(s, "Gained A");
        s.Advance(1);
        c.Events(s, "Gained A", "Lost");
        c.Equal(1000.0, (s.Events[^1].Time - left).TotalMilliseconds, "ms until TextFocusLost");
        c.Releases(s);
    }

    private static void ListItemThenButton(Check c)
    {
        FocusScenario s = new();
        s.SetFocus(() => s.Edit("A", BoundsA));
        s.Advance(500);
        s.SetFocus(() => s.Other(UiaIds.ListItem));
        TimeSpan left = s.Now;
        s.Advance(300);
        s.SetFocus(() => s.Other(UiaIds.Button));
        s.Advance(149);
        c.Events(s, "Gained A");
        s.Advance(1);
        c.Events(s, "Gained A", "Lost");
        c.Equal(450.0, (s.Events[^1].Time - left).TotalMilliseconds, "ms until TextFocusLost");
        c.Releases(s);
    }

    private static void MenuThenBackToSameField(Check c)
    {
        FocusScenario s = new();
        s.SetFocus(() => s.Edit("A", BoundsA));
        s.Advance(500);
        s.SetFocus(() => s.Other(UiaIds.MenuItem));
        s.Advance(500);
        s.SetFocus(() => s.Edit("A", BoundsA));
        s.Advance(2000);
        c.Events(s, "Gained A");
        c.Releases(s);
    }

    private static void KeyboardArrowIntoSuggestions(Check c)
    {
        FocusScenario s = new() { Liveness = TextLiveness.Active };
        s.SetFocus(() => s.Edit("A", BoundsA));
        s.Advance(500);
        s.Down(1, 1200, 900);
        s.Advance(30);
        s.SetFocus(() => s.Other(UiaIds.ListItem));
        s.Advance(50);
        s.Up(1);
        s.Advance(3000);
        c.Events(s, "Gained A");
        c.True(s.LivenessQueries == 1, $"asked once whether the field is alive (asked {s.LivenessQueries} times)");
        c.True(s.Machine.IsTextFocused, "still text focused");
        c.Releases(s);
    }

    private static void KeyboardArrowFieldGone(Check c)
    {
        FocusScenario s = new() { Liveness = TextLiveness.Lost };
        s.SetFocus(() => s.Edit("A", BoundsA));
        s.Advance(500);
        s.Down(1, 1200, 900);
        s.Advance(30);
        s.SetFocus(() => s.Other(UiaIds.ListItem));
        TimeSpan left = s.Now;
        s.Advance(50);
        s.Up(1);
        s.Advance(3000);
        c.Events(s, "Gained A", "Lost");
        c.Equal(1000.0, (s.Events[^1].Time - left).TotalMilliseconds, "ms until TextFocusLost");
        c.Releases(s);
    }

    private static void KeyboardTabToAnotherField(Check c)
    {
        FocusScenario s = new();
        s.SetFocus(() => s.Edit("A", BoundsA));
        s.Advance(500);
        s.Down(1, 1200, 900);
        s.Advance(30);
        s.SetFocus(() => s.Edit("B", BoundsB));
        s.Advance(50);
        s.Up(1);
        s.Advance(1000);
        c.Events(s, "Gained A", "Gained B");
        c.Releases(s);
    }

    private static void PanIntoField(Check c)
    {
        FocusScenario s = new();
        s.SetFocus(() => s.Other(UiaIds.Button));
        s.Advance(500);
        s.Down(1, 100, 100);
        s.Advance(20);
        s.SetFocus(() => s.Edit("A", BoundsA));
        s.Move(1, 100, 160);
        s.Advance(100);
        s.Up(1);
        s.Advance(1000);
        c.Events(s, "Gained A touch");
        c.Releases(s);
    }

    private static void IgnoredFocus(Check c)
    {
        FocusScenario s = new();
        s.SetFocus(() => s.Edit("A", BoundsA));
        s.Advance(500);
        s.SetFocus(s.Ignored);
        s.Advance(2000);
        c.Events(s, "Gained A");
        c.True(s.Machine.IsTextFocused, "still text focused");
        c.Releases(s);
    }

    private static void LateCaret(Check c)
    {
        FocusScenario s = new();
        s.SetFocus(() => s.Other(UiaIds.Pane));
        s.Advance(50);
        s.SetFocus(() => s.Edit("C", BoundsA), raiseEvent: false);
        s.Advance(200);
        c.Events(s, "Gained C");
        c.Releases(s);
    }

    private static void LazyTreeAfterTap(Check c)
    {
        FocusScenario s = new();
        s.SetFocus(() => s.Other(UiaIds.Pane));
        s.Advance(500);
        s.Tap(300, 300);
        s.Advance(300);
        c.Events(s);
        s.SetFocus(() => s.Edit("D", BoundsD), raiseEvent: false);
        s.Advance(400);
        c.Events(s, "Gained D touch", "Touched D");
        c.Releases(s);
    }

    private static void FocusLongAfterTouch(Check c)
    {
        FocusScenario s = new();
        s.SetFocus(() => s.Other(UiaIds.Button));
        s.Advance(200);
        s.Tap(100, 100);
        s.Advance(1500);
        s.SetFocus(() => s.Edit("A", BoundsA));
        s.Advance(1000);
        c.Events(s, "Gained A");
        c.Releases(s);
    }

    private static void UnansweredApplication(Check c)
    {
        FocusScenario s = new() { Liveness = TextLiveness.Unknown };
        s.SetFocus(() => s.Edit("A", BoundsA));
        s.Advance(500);
        s.Down(1, 1200, 900);
        s.Advance(30);
        s.SetFocus(() => s.Other(UiaIds.ListItem));
        TimeSpan left = s.Now;
        s.Advance(50);
        s.Up(1);
        s.Advance(1449 - 50);
        c.Events(s, "Gained A");
        s.Advance(1);
        c.Events(s, "Gained A", "Lost");
        c.Equal(1450.0, (s.Events[^1].Time - left).TotalMilliseconds, "ms until TextFocusLost");
        c.Equal(4, s.LivenessQueries, "liveness queries");
        c.Releases(s);
    }

    private static void TwoFingerTap(Check c)
    {
        FocusScenario s = new();
        s.SetFocus(() => s.Edit("A", BoundsA));
        s.Advance(500);
        s.Down(1, 100, 100);
        s.Down(2, 150, 100);
        s.Advance(50);
        s.Up(1);
        s.Up(2);
        s.Advance(1000);
        c.Events(s, "Gained A");
        c.Releases(s);
    }

    private static void MoveBetweenFieldsByTouch(Check c)
    {
        FocusScenario s = new();
        s.SetFocus(() => s.Edit("A", BoundsA));
        s.Advance(500);
        s.Down(1, 100, 300);
        s.Advance(20);
        s.SetFocus(() => s.Edit("B", BoundsB));
        s.Advance(60);
        s.Up(1);
        s.Advance(1000);
        c.Events(s, "Gained A", "Gained B touch", "Touched B");
        c.Releases(s);
    }

    private static void PasswordField(Check c)
    {
        FocusScenario s = new();
        s.SetFocus(() => s.Edit("P", BoundsA, password: true));
        c.Events(s, "Gained P");
        c.True(s.Events.Count == 1 && s.Events[0].Info!.IsPassword, "IsPassword is reported");
        c.Releases(s);
    }

    private static void FocusEventAfterTapEnded(Check c)
    {
        FocusScenario s = new();
        s.SetFocus(() => s.Other(UiaIds.Button));
        s.Advance(500);
        s.Tap(100, 100);
        s.Advance(100);
        s.SetFocus(() => s.Edit("A", BoundsA));
        s.Advance(1000);
        c.Events(s, "Gained A touch", "Touched A");
        c.Releases(s);
    }

    private static void FocusStreamCannotPostponeLoss(Check c)
    {
        FocusScenario s = new();
        s.SetFocus(() => s.Edit("A", BoundsA));
        s.Advance(500);
        TimeSpan left = s.Now;
        for (int i = 0; i < 20; i++)
        {
            s.SetFocus(() => s.Other(i % 2 == 0 ? UiaIds.Pane : UiaIds.Window));
            s.Advance(100);
        }

        c.Events(s, "Gained A", "Lost");
        c.Equal(1000.0, (s.Events[^1].Time - left).TotalMilliseconds, "ms until TextFocusLost");
        c.Releases(s);
    }

    private static void RefocusAfterTapElsewhere(Check c)
    {
        FocusScenario s = new();
        s.SetFocus(() => s.Edit("A", BoundsA));
        s.Advance(2000);
        s.Tap(600, 20);
        s.Advance(60);
        s.SetFocus(() => s.Edit("A", BoundsA));
        s.Advance(1000);
        c.Events(s, "Gained A");
        c.Releases(s);
    }

    private static void HiddenInputProxy(Check c)
    {
        ScreenRect caretProxy = new(400, 300, 1, 19);
        c.Equal(null, FocusEvaluator.HitTarget(caretProxy), "hit target of a 1 x 19 text area");
        c.Equal(null, FocusEvaluator.HitTarget(new ScreenRect(-9999, 0, 0, 0)), "hit target of an empty text area");
        c.Equal(BoundsA, FocusEvaluator.HitTarget(BoundsA), "hit target of a text field");

        FocusScenario s = new();
        s.SetFocus(() => s.Edit("M", caretProxy));
        s.Advance(2000);
        s.Tap(100, 600);
        s.Advance(1000);
        c.Events(s, "Gained M", "Touched M");
        c.Releases(s);
    }

    private static void TapWithinMargin(Check c)
    {
        FocusScenario s = new();
        s.SetFocus(() => s.Edit("A", BoundsA));
        s.Advance(2000);
        s.Tap(BoundsA.X + BoundsA.Width + FocusStateMachine.TapMargin - 1, BoundsA.Y - FocusStateMachine.TapMargin);
        s.Advance(1000);
        c.Events(s, "Gained A", "Touched A");
        s.Tap(BoundsA.X - FocusStateMachine.TapMargin - 1, BoundsA.Y);
        s.Advance(1000);
        c.Events(s, "Gained A", "Touched A");
        c.Releases(s);
    }

    /// <summary>Where a window's title bar or taskbar button is in these tests: outside every field.</summary>
    private const int TitleBarX = 600;

    private const int TitleBarY = 20;

    private static void WindowBroughtForwardByDefault(Check c)
    {
        // Without TapMustHitField a tap that moves focus into a field counts wherever it landed (labels
        // move focus too), also on the title bar of a window that then puts focus in its field.
        FocusScenario s = new();
        s.SetFocus(() => s.Other(UiaIds.Pane));
        s.Advance(200);
        s.Tap(TitleBarX, TitleBarY);
        s.Advance(60);
        s.SetFocus(() => s.Edit("A", BoundsA));
        s.Advance(1000);
        c.Events(s, "Gained A touch", "Touched A");
        c.Releases(s);
    }

    private static void StrictWindowBroughtForward(Check c)
    {
        // Focus moves while the finger is still down (most frameworks move focus on the down contact).
        FocusScenario during = new() { TapMustHitField = true };
        during.SetFocus(() => during.Other(UiaIds.Pane));
        during.Advance(200);
        during.Down(1, TitleBarX, TitleBarY);
        during.Advance(30);
        during.SetFocus(() => during.Edit("A", BoundsA));
        during.Advance(50);
        during.Up(1);
        during.Advance(1000);
        c.Events(during, "Gained A touch");
        c.True(during.Machine.IsTextFocused, "text focused after a tap during which focus moved");
        c.Releases(during);

        // Focus moves after the tap ended.
        FocusScenario after = new() { TapMustHitField = true };
        after.SetFocus(() => after.Other(UiaIds.Pane));
        after.Advance(200);
        after.Tap(TitleBarX, TitleBarY);
        after.Advance(60);
        after.SetFocus(() => after.Edit("A", BoundsA));
        after.Advance(1000);
        c.Events(after, "Gained A touch");
        c.Releases(after);

        // The window puts focus in its field without a focus event; the look after the tap finds it.
        FocusScenario silent = new() { TapMustHitField = true };
        silent.SetFocus(() => silent.Other(UiaIds.Pane));
        silent.Advance(200);
        silent.Tap(TitleBarX, TitleBarY);
        silent.SetFocus(() => silent.Edit("A", BoundsA), raiseEvent: false);
        silent.Advance(1000);
        c.Events(silent, "Gained A touch");
        c.Releases(silent);

        // A tap on a button opens a window whose field A then gets focus: A itself was not tapped.
        FocusScenario opened = new() { TapMustHitField = true };
        opened.SetFocus(() => opened.Other(UiaIds.Button));
        opened.Advance(200);
        opened.Tap(100, 300);
        opened.Advance(40);
        opened.SetFocus(() => opened.Edit("A", BoundsA));
        opened.Advance(1000);
        c.Events(opened, "Gained A touch");
        c.Releases(opened);
    }

    private static void StrictTapOnField(Check c)
    {
        // Focus moves while the finger is on the field: the touch counts once the finger lifts.
        FocusScenario during = new() { TapMustHitField = true };
        during.SetFocus(() => during.Other(UiaIds.Button));
        during.Advance(200);
        during.Down(1, 100, 100);
        during.Advance(30);
        during.SetFocus(() => during.Edit("A", BoundsA));
        c.Events(during, "Gained A touch");
        during.Advance(50);
        during.Up(1);
        c.Events(during, "Gained A touch", "Touched A");
        during.Advance(1000);
        c.Events(during, "Gained A touch", "Touched A");
        c.Releases(during);

        // Focus moves after the tap ended, the tap just inside the margin.
        FocusScenario after = new() { TapMustHitField = true };
        after.SetFocus(() => after.Other(UiaIds.Button));
        after.Advance(200);
        after.Tap(BoundsA.X - FocusStateMachine.TapMargin + 1, BoundsA.Y + 5);
        after.Advance(60);
        after.SetFocus(() => after.Edit("A", BoundsA));
        c.Events(after, "Gained A touch", "Touched A");
        after.Advance(1000);
        c.Events(after, "Gained A touch", "Touched A");
        c.Releases(after);

        // A lazy UI Automation tree: the look after the tap finds the field.
        FocusScenario lazy = new() { TapMustHitField = true };
        lazy.SetFocus(() => lazy.Other(UiaIds.Pane));
        lazy.Advance(200);
        lazy.Tap(100, 100);
        lazy.SetFocus(() => lazy.Edit("A", BoundsA), raiseEvent: false);
        lazy.Advance(1000);
        c.Events(lazy, "Gained A touch", "Touched A");
        c.Releases(lazy);

        // From one field to another by touch.
        FocusScenario move = new() { TapMustHitField = true };
        move.SetFocus(() => move.Edit("A", BoundsA));
        move.Advance(2000);
        move.Down(1, 100, 300);
        move.Advance(30);
        move.SetFocus(() => move.Edit("B", BoundsB));
        move.Advance(50);
        move.Up(1);
        move.Advance(1000);
        c.Events(move, "Gained A", "Gained B touch", "Touched B");
        c.Releases(move);
    }

    private static void StrictTapOnFocusedField(Check c)
    {
        FocusScenario s = new() { TapMustHitField = true };
        s.SetFocus(() => s.Edit("A", BoundsA));
        s.Advance(2000);
        s.Tap(TitleBarX, TitleBarY);
        s.Advance(1000);
        c.Events(s, "Gained A");
        s.Tap(BoundsA.X - FocusStateMachine.TapMargin - 1, BoundsA.Y);
        s.Advance(1000);
        c.Events(s, "Gained A");
        s.Tap(100, 100);
        s.Advance(1000);
        c.Events(s, "Gained A", "Touched A");

        // The application raises a focus event for the field again after a tap on its title bar.
        s.Tap(TitleBarX, TitleBarY);
        s.Advance(60);
        s.SetFocus(() => s.Edit("A", BoundsA));
        s.Advance(1000);
        c.Events(s, "Gained A", "Touched A");
        c.Releases(s);
    }

    private static void StrictInputProxy(Check c)
    {
        // A code editor in a browser takes text through a hidden text area at the caret; the evaluator
        // finds the editor around it (BoundsD here).
        ScreenRect caretProxy = new(400, 300, 1, 19);
        FocusScenario editor = new() { TapMustHitField = true };
        editor.SetFocus(() => editor.Edit("M", caretProxy, field: BoundsD));
        editor.Advance(2000);
        editor.Tap(300, 300);
        editor.Advance(1000);
        c.Events(editor, "Gained M", "Touched M");
        editor.Tap(100, 600);
        editor.Advance(1000);
        c.Events(editor, "Gained M", "Touched M");
        c.Releases(editor);

        // Nothing is known about where the field is: no tap counts, not even one on the proxy itself.
        FocusScenario unknown = new() { TapMustHitField = true };
        unknown.SetFocus(() => unknown.Edit("M", caretProxy));
        unknown.Advance(2000);
        unknown.Tap(400, 305);
        unknown.Advance(1000);
        c.Events(unknown, "Gained M");
        c.Releases(unknown);
    }

    private static void StrictUnknownPosition(Check c)
    {
        // A touch screen that reports no position, and a cursor that does not move with the touch.
        FocusScenario lenient = new();
        lenient.SetFocus(() => lenient.Edit("A", BoundsA));
        lenient.Advance(2000);
        lenient.TapWithoutPosition();
        lenient.Advance(1000);
        c.Events(lenient, "Gained A", "Touched A");
        c.Releases(lenient);

        // On a field that had focus before the tap, as without the option: no window came forward.
        FocusScenario strict = new() { TapMustHitField = true };
        strict.SetFocus(() => strict.Edit("A", BoundsA));
        strict.Advance(2000);
        strict.TapWithoutPosition();
        strict.Advance(1000);
        c.Events(strict, "Gained A", "Touched A");
        c.Releases(strict);

        // A tap of unknown position that moves focus into a field does not count, whether focus moves
        // after the tap or while it is down; tapping the field again then does.
        FocusScenario after = new() { TapMustHitField = true };
        after.SetFocus(() => after.Other(UiaIds.Pane));
        after.Advance(200);
        after.TapWithoutPosition();
        after.Advance(60);
        after.SetFocus(() => after.Edit("A", BoundsA));
        after.Advance(1000);
        c.Events(after, "Gained A touch");
        after.TapWithoutPosition();
        after.Advance(1000);
        c.Events(after, "Gained A touch", "Touched A");
        c.Releases(after);

        FocusScenario during = new() { TapMustHitField = true };
        during.SetFocus(() => during.Other(UiaIds.Pane));
        during.Advance(200);
        during.DownWithoutPosition(1);
        during.Advance(30);
        during.SetFocus(() => during.Edit("A", BoundsA));
        during.Advance(50);
        during.Up(1);
        during.Advance(1000);
        c.Events(during, "Gained A touch");
        c.Releases(during);

        // Focus was stamped up to 50 ms before the contact (two threads, two clocks): the tap may have
        // moved it, so the field did not have focus before the tap.
        FocusScenario lead = new() { TapMustHitField = true };
        lead.SetFocus(() => lead.Other(UiaIds.Pane));
        lead.Advance(200);
        lead.SetFocus(() => lead.Edit("A", BoundsA));
        lead.Advance(30);
        lead.TapWithoutPosition();
        lead.Advance(1000);
        c.Events(lead, "Gained A");
        lead.Advance(1000);
        lead.TapWithoutPosition();
        lead.Advance(1000);
        c.Events(lead, "Gained A", "Touched A");
        c.Releases(lead);

        // The cursor follows the touch: its position is the tap's.
        FocusScenario cursor = new() { TapMustHitField = true };
        cursor.SetFocus(() => cursor.Other(UiaIds.Pane));
        cursor.Advance(200);
        cursor.DownWithoutPosition(1);
        cursor.Advance(20);
        cursor.Cursor = new ScreenPoint(100, 100);
        cursor.DownWithoutPosition(1);
        cursor.Advance(40);
        cursor.Up(1);
        cursor.SetFocus(() => cursor.Edit("A", BoundsA));
        cursor.Advance(1000);
        c.Events(cursor, "Gained A touch", "Touched A");
        c.Releases(cursor);
    }

    private static void StrictSwitchedWhileFocused(Check c)
    {
        FocusScenario s = new();
        s.SetFocus(() => s.Edit("A", BoundsA));
        s.Advance(2000);
        s.TapMustHitField = true;
        s.Tap(TitleBarX, TitleBarY);
        s.Advance(1000);
        s.Tap(100, 100);
        s.Advance(1000);
        c.Events(s, "Gained A", "Touched A");

        s.TapMustHitField = false;
        s.TapWithoutPosition();
        s.Advance(1000);
        c.Events(s, "Gained A", "Touched A", "Touched A");
        c.Releases(s);
    }

    // Top-level windows of the window tests, and the text area of Notepad.
    private const nint NotepadWindow = 0x1001;
    private const nint DialogWindow = 0x2001;
    private const nint TaskbarWindow = 0x3001;
    private const nint MenuWindow = 0x4001;
    private const nint FrontWindow = 0x5001;
    private const nint BehindWindow = 0x6001;
    private const nint OtherWindow = 0x7001;

    private static readonly ScreenRect NotepadRect = new(0, 0, 990, 1000);
    private static readonly ScreenRect DocRect = new(0, 100, 990, 800);

    /// <summary>The windows on the screen from front to back: the system's hit test finds the first that holds a point.</summary>
    private static void Windows(FocusScenario s, params (nint Root, ScreenRect Rect)[] zOrder) =>
        s.WindowAt = point =>
        {
            foreach ((nint root, ScreenRect rect) in zOrder)
            {
                if (rect.Contains(point.X, point.Y))
                {
                    return root;
                }
            }

            return 0;
        };

    /// <summary>A text area in the top-level window <paramref name="root"/>.</summary>
    private static FocusEvaluation DocIn(FocusScenario s, nint root, ScreenRect? field = null, string name = "Doc", uint processId = 100) =>
        s.Edit(name, field ?? DocRect, processId, root: root);

    private static void StrictTapOnWindowOverField(Check c)
    {
        // The Cancel button of a dialog over the text area: the dialog closes and focus returns to the text
        // area right under the finger. Once the dialog is gone, a tap on the text area counts.
        FocusScenario dialog = new() { TapMustHitField = true };
        Windows(dialog, (NotepadWindow, NotepadRect));
        dialog.SetFocus(() => DocIn(dialog, NotepadWindow));
        dialog.Advance(2000);
        Windows(dialog, (DialogWindow, new ScreenRect(300, 400, 400, 200)), (NotepadWindow, NotepadRect));
        dialog.SetFocus(() => dialog.Other(UiaIds.Button));
        dialog.Advance(400);
        dialog.Tap(500, 500);
        dialog.Advance(40);
        Windows(dialog, (NotepadWindow, NotepadRect));
        dialog.SetFocus(() => DocIn(dialog, NotepadWindow));
        dialog.Advance(1500);
        c.Events(dialog, "Gained Doc", "Lost", "Gained Doc touch");
        dialog.Tap(500, 500);
        dialog.Advance(1000);
        c.Events(dialog, "Gained Doc", "Lost", "Gained Doc touch", "Touched Doc");
        c.Releases(dialog);

        // A taskbar button over an editor whose window reaches under the taskbar.
        FocusScenario taskbar = new() { TapMustHitField = true };
        Windows(taskbar, (TaskbarWindow, new ScreenRect(0, 2064, 3840, 96)), (NotepadWindow, new ScreenRect(0, 1200, 990, 1100)));
        taskbar.SetFocus(() => taskbar.Other(UiaIds.Pane, processId: 200));
        taskbar.Advance(500);
        taskbar.Tap(500, 2110);
        taskbar.Advance(60);
        taskbar.SetFocus(() => DocIn(taskbar, NotepadWindow, new ScreenRect(0, 1300, 990, 900), "E"));
        taskbar.Advance(1500);
        c.Events(taskbar, "Gained E touch");
        c.Releases(taskbar);

        // A menu item over the text area: the menu closes and focus returns to the text area.
        FocusScenario menu = new() { TapMustHitField = true };
        Windows(menu, (NotepadWindow, NotepadRect));
        menu.SetFocus(() => DocIn(menu, NotepadWindow));
        menu.Advance(2000);
        menu.Tap(30, 60);
        menu.Advance(40);
        Windows(menu, (MenuWindow, new ScreenRect(20, 80, 300, 400)), (NotepadWindow, NotepadRect));
        menu.SetFocus(() => menu.Other(UiaIds.MenuItem));
        menu.Advance(400);
        menu.Tap(60, 300);
        menu.Advance(40);
        Windows(menu, (NotepadWindow, NotepadRect));
        menu.SetFocus(() => DocIn(menu, NotepadWindow));
        menu.Advance(1500);
        c.Events(menu, "Gained Doc");
        c.Releases(menu);

        // The close button of the front window, over the text area of the window behind it.
        FocusScenario close = new() { TapMustHitField = true };
        Windows(close, (FrontWindow, new ScreenRect(500, 80, 490, 600)), (BehindWindow, NotepadRect));
        close.SetFocus(() => close.Other(UiaIds.Pane, processId: 300));
        close.Advance(500);
        close.Tap(950, 120);
        close.Advance(60);
        Windows(close, (BehindWindow, NotepadRect));
        close.SetFocus(() => DocIn(close, BehindWindow, name: "Behind", processId: 200));
        close.Advance(1500);
        c.Events(close, "Gained Behind touch");
        c.Releases(close);
    }

    private static void StrictTapOnFieldWindow(Check c)
    {
        // A tap on the field of a window behind another one: the window comes forward, focus in the tapped field.
        FocusScenario activate = new() { TapMustHitField = true };
        Windows(activate, (OtherWindow, new ScreenRect(0, 0, 200, 200)), (NotepadWindow, NotepadRect));
        activate.SetFocus(() => activate.Other(UiaIds.Pane, processId: 300));
        activate.Advance(500);
        activate.Down(1, 500, 500);
        activate.Advance(30);
        activate.SetFocus(() => DocIn(activate, NotepadWindow));
        activate.Advance(50);
        activate.Up(1);
        activate.Advance(1500);
        c.Events(activate, "Gained Doc touch", "Touched Doc");
        c.Releases(activate);

        // The system's hit test found no window: the position alone decides.
        FocusScenario noWindow = new() { TapMustHitField = true };
        noWindow.SetFocus(() => DocIn(noWindow, NotepadWindow));
        noWindow.Advance(2000);
        noWindow.Tap(500, 500);
        noWindow.Advance(1000);
        c.Events(noWindow, "Gained Doc", "Touched Doc");
        c.Releases(noWindow);

        // The field's window is unknown: the position alone decides.
        FocusScenario noRoot = new() { TapMustHitField = true };
        Windows(noRoot, (DialogWindow, new ScreenRect(300, 400, 400, 200)), (NotepadWindow, NotepadRect));
        noRoot.SetFocus(() => DocIn(noRoot, 0));
        noRoot.Advance(2000);
        noRoot.Tap(500, 500);
        noRoot.Advance(1000);
        c.Events(noRoot, "Gained Doc", "Touched Doc");
        c.Releases(noRoot);
    }

    private static void StrictMarginScales(Check c)
    {
        // At 200 % the margin is 24 pixels: 20 pixels beside the field counts there, 25 does not.
        FocusScenario scaled = new() { TapMustHitField = true, FieldMarginAt = _ => 24 };
        scaled.SetFocus(() => scaled.Edit("A", BoundsA));
        scaled.Advance(2000);
        scaled.Tap(BoundsA.X - 25, BoundsA.Y + 5);
        scaled.Advance(1000);
        c.Events(scaled, "Gained A");
        scaled.Tap(BoundsA.X - 20, BoundsA.Y + 5);
        scaled.Advance(1000);
        c.Events(scaled, "Gained A", "Touched A");
        c.Releases(scaled);

        // At 100 % it is 12 pixels, and never less, whatever the monitor says.
        foreach (int margin in (int[])[12, 6, 0])
        {
            FocusScenario normal = new() { TapMustHitField = true, FieldMarginAt = _ => margin };
            normal.SetFocus(() => normal.Edit("A", BoundsA));
            normal.Advance(2000);
            normal.Tap(BoundsA.X - 20, BoundsA.Y + 5);
            normal.Advance(1000);
            c.Events(normal, "Gained A");
            normal.Tap(BoundsA.X - FocusStateMachine.TapMargin, BoundsA.Y + 5);
            normal.Advance(1000);
            c.Events(normal, "Gained A", "Touched A");
            c.Releases(normal);
        }
    }

    private static void StrictPenWithoutPosition(Check c)
    {
        // A pen on a display turned a quarter turn reports no screen position, but its hover moved the cursor.
        FocusScenario onField = new() { TapMustHitField = true };
        onField.SetFocus(() => onField.Other(UiaIds.Pane));
        onField.Advance(200);
        onField.PenTapWithoutPosition(100, 100);
        onField.Advance(60);
        onField.SetFocus(() => onField.Edit("A", BoundsA));
        onField.Advance(1000);
        c.Events(onField, "Gained A touch", "Touched A");
        c.Releases(onField);

        FocusScenario titleBar = new() { TapMustHitField = true };
        titleBar.SetFocus(() => titleBar.Other(UiaIds.Pane));
        titleBar.Advance(200);
        titleBar.PenTapWithoutPosition(TitleBarX, TitleBarY);
        titleBar.Advance(60);
        titleBar.SetFocus(() => titleBar.Edit("A", BoundsA));
        titleBar.Advance(1000);
        c.Events(titleBar, "Gained A touch");
        c.Releases(titleBar);

        // A key of the keyboard itself is no touch on the application.
        FocusScenario key = new() { TapMustHitField = true };
        key.SetFocus(() => key.Edit("A", BoundsA));
        key.Advance(2000);
        key.PenTapWithoutPosition(FocusScenario.KeyboardLeft + 100, 100);
        key.Advance(1000);
        c.Events(key, "Gained A");
        c.Releases(key);

        // The cursor was still on the keyboard when the tip touched, and moves to the pen at once.
        FocusScenario late = new() { TapMustHitField = true };
        late.SetFocus(() => late.Other(UiaIds.Pane));
        late.Advance(200);
        late.Cursor = new ScreenPoint(FocusScenario.KeyboardLeft + 100, 100);
        late.PenDownWithoutPosition(1);
        late.Advance(20);
        late.Cursor = new ScreenPoint(100, 100);
        late.PenDownWithoutPosition(1);
        late.Advance(40);
        late.PenUp(1);
        late.Advance(60);
        late.SetFocus(() => late.Edit("A", BoundsA));
        late.Advance(1000);
        c.Events(late, "Gained A touch", "Touched A");
        c.Releases(late);
    }

    private static void LateLookAfterOlderTap(Check c)
    {
        foreach (bool strict in (bool[])[false, true])
        {
            // A quick double tap whose focus event comes after the second tap: one touch, not two.
            FocusScenario twice = new() { TapMustHitField = strict };
            twice.SetFocus(() => twice.Other(UiaIds.Pane));
            twice.Advance(500);
            twice.Tap(100, 100, 40);
            twice.Advance(30);
            twice.Tap(100, 100, 40);
            twice.Advance(10);
            twice.SetFocus(() => twice.Edit("A", BoundsA));
            twice.Advance(1500);
            c.Events(twice, "Gained A touch", "Touched A");
            c.Releases(twice);

            // The first tap moves focus into B, the second into M under both: the late look after the first
            // tap finds M and does not count the first tap for it.
            ScreenRect m = new(300, 250, 400, 120);
            FocusScenario two = new() { TapMustHitField = strict };
            two.SetFocus(() => two.Other(UiaIds.Pane));
            two.Advance(500);
            two.Down(1, 400, 305);
            two.Advance(20);
            two.SetFocus(() => two.Edit("B", BoundsB));
            two.Advance(40);
            two.Up(1);
            two.Advance(50);
            two.Tap(400, 305, 40);
            two.Advance(20);
            two.SetFocus(() => two.Edit("M", m));
            two.Advance(1500);
            if (strict)
            {
                c.Events(two, "Gained B touch", "Gained M touch", "Touched M");
            }
            else
            {
                c.Events(two, "Gained B touch", "Touched B", "Gained M touch", "Touched M");
            }

            c.Releases(two);
        }
    }

    private static void LateLookDoesNotQueryAgain(Check c)
    {
        foreach (bool strict in (bool[])[false, true])
        {
            // A quick double tap whose focus event comes after the second tap counted: the looks planned
            // after the first tap are stale and ask the application nothing.
            FocusScenario twice = new() { TapMustHitField = strict };
            twice.SetFocus(() => twice.Other(UiaIds.Pane));
            twice.Advance(500);
            twice.Tap(100, 100, 40);
            twice.Advance(30);
            twice.Tap(100, 100, 40);
            twice.Advance(10);
            twice.SetFocus(() => twice.Edit("A", BoundsA));
            int before = twice.Queries;
            twice.Advance(1500);
            c.Events(twice, "Gained A touch", "Touched A");
            c.Equal(0, twice.Queries - before, $"focus queries after the second tap counted (strict {strict})");
            c.Releases(twice);
        }
    }

    private static void LateFocusEventAfterNewerTap(Check c)
    {
        foreach (bool strict in (bool[])[false, true])
        {
            // The focus thread was held up: the focus event that the first tap caused, stamped before the
            // second tap, is handled only after the second tap counted. It counts no second touch.
            FocusScenario late = new() { TapMustHitField = strict };
            late.SetFocus(() => late.Other(UiaIds.Pane));
            late.Advance(500);
            late.Tap(100, 100, 40);
            late.Advance(20);
            TimeSpan stamped = late.Now;
            late.Advance(140);
            late.Tap(100, 100, 40);
            late.Advance(20);
            late.SetFocus(() => late.Edit("A", BoundsA));
            late.Machine.OnFocusChanged(late.Edit("A", BoundsA), stamped, late.Now);
            late.Advance(1500);
            c.Events(late, "Gained A touch", "Touched A");
            c.Releases(late);
        }
    }

    // A pop-up window owned by Notepad that does not take the Win32 focus, and a field in it.
    private const nint PopupWindow = 0x8001;

    private static readonly ScreenRect PopupRect = new(200, 150, 400, 300);
    private static readonly ScreenRect PopupField = new(220, 170, 300, 40);

    private static void StrictFieldInPopup(Check c)
    {
        // The field in the pop-up already has focus; the Win32 focus stays on Notepad. A tap on the field
        // counts: the look after the tap finds the pop-up that holds it.
        FocusScenario retap = new() { TapMustHitField = true };
        Windows(retap, (PopupWindow, PopupRect), (NotepadWindow, NotepadRect));
        retap.SetFocus(() => retap.Edit("P", PopupField, root: NotepadWindow, fieldRoot: PopupWindow));
        retap.Advance(2000);
        retap.Tap(300, 190);
        retap.Advance(1000);
        c.Events(retap, "Gained P", "Touched P");
        c.Releases(retap);

        // Focus moves into the field on the down: the window under the finger is known by then.
        FocusScenario during = new() { TapMustHitField = true };
        Windows(during, (PopupWindow, PopupRect), (NotepadWindow, NotepadRect));
        during.SetFocus(() => during.Other(UiaIds.Pane));
        during.Advance(200);
        during.Down(1, 300, 190);
        during.Advance(30);
        during.SetFocus(() => during.Edit("P", PopupField, root: NotepadWindow, fieldRoot: PopupWindow));
        during.Advance(50);
        during.Up(1);
        during.Advance(1000);
        c.Events(during, "Gained P touch", "Touched P");
        c.Forwards(during);
        c.Releases(during);

        // No HID position: the window under the finger is known only at the lift, after the focus event was
        // evaluated without it. The look after the tap evaluates again and counts the tap.
        FocusScenario cursor = new() { TapMustHitField = true, Cursor = new ScreenPoint(1200, 900) };
        Windows(cursor, (PopupWindow, PopupRect), (NotepadWindow, NotepadRect));
        cursor.SetFocus(() => cursor.Other(UiaIds.Pane));
        cursor.Advance(200);
        cursor.DownWithoutPosition(1);
        cursor.Advance(30);
        cursor.SetFocus(() => cursor.Edit("P", PopupField, root: NotepadWindow, fieldRoot: PopupWindow));
        cursor.Advance(150);
        cursor.Cursor = new ScreenPoint(300, 190);
        cursor.Up(1);
        cursor.Advance(1000);
        c.Events(cursor, "Gained P touch", "Touched P");
        c.Releases(cursor);

        // A menu item over the field: an owned pop-up of the same process too, but the field is in Notepad
        // itself, which the walk up finds. The menu closes and focus returns to the field: no touch.
        FocusScenario menu = new() { TapMustHitField = true };
        Windows(menu, (NotepadWindow, NotepadRect));
        menu.SetFocus(() => menu.Edit("Doc", DocRect, root: NotepadWindow, fieldRoot: NotepadWindow));
        menu.Advance(2000);
        menu.Tap(30, 60);
        menu.Advance(40);
        Windows(menu, (MenuWindow, new ScreenRect(20, 80, 300, 400)), (NotepadWindow, NotepadRect));
        menu.SetFocus(() => menu.Other(UiaIds.MenuItem));
        menu.Advance(400);
        menu.Tap(60, 300);
        menu.Advance(40);
        Windows(menu, (NotepadWindow, NotepadRect));
        menu.SetFocus(() => menu.Edit("Doc", DocRect, root: NotepadWindow, fieldRoot: NotepadWindow));
        menu.Advance(1500);
        c.Events(menu, "Gained Doc");
        c.Releases(menu);
    }

    // Start and the Search window it hands its search box over to: top-level windows of two other processes.
    private const nint StartWindow = 0x9001;
    private const nint SearchWindow = 0x9002;

    private static readonly ScreenRect StartRect = new(0, 0, 990, 900);
    private static readonly ScreenRect SearchRect = new(0, 0, 990, 1000);
    private static readonly ScreenRect SearchBox = new(100, 160, 700, 60);

    private static void StrictTappedWindowGaveWay(Check c)
    {
        // Start's search box is a button: the tap hands over to the box of the Search window at the same
        // place, and Start is cloaked. Focus arrives after the lift.
        FocusScenario start = new() { TapMustHitField = true };
        Windows(start, (StartWindow, StartRect), (NotepadWindow, NotepadRect));
        start.SetFocus(() => start.Other(UiaIds.Pane, processId: 300));
        start.Advance(500);
        start.Tap(400, 190);
        start.Advance(40);
        start.Cloaked.Add(StartWindow);
        Windows(start, (SearchWindow, SearchRect), (NotepadWindow, NotepadRect));
        start.SetFocus(() => start.Edit("Search", SearchBox, processId: 400, root: SearchWindow, processName: "SearchHost"));
        start.Advance(1500);
        c.Events(start, "Gained Search touch", "Touched Search");
        c.Releases(start);

        // Focus arrives on the down, before Start is cloaked: the look after the tap counts it.
        FocusScenario early = new() { TapMustHitField = true };
        Windows(early, (StartWindow, StartRect), (NotepadWindow, NotepadRect));
        early.SetFocus(() => early.Other(UiaIds.Pane, processId: 300));
        early.Advance(500);
        early.Down(1, 400, 190);
        early.Advance(20);
        early.SetFocus(() => early.Edit("Search", SearchBox, processId: 400, root: SearchWindow, processName: "SearchHost"));
        early.Advance(40);
        early.Up(1);
        c.Events(early, "Gained Search touch");
        early.Cloaked.Add(StartWindow);
        Windows(early, (SearchWindow, SearchRect), (NotepadWindow, NotepadRect));
        early.Advance(1500);
        c.Events(early, "Gained Search touch", "Touched Search");
        c.Releases(early);

        // The tapped window went away (a dialog's Cancel button): it is not cloaked, so the tap does not count,
        // although the field's window now lies under the finger.
        FocusScenario cancel = new() { TapMustHitField = true };
        Windows(cancel, (DialogWindow, new ScreenRect(300, 400, 400, 200)), (NotepadWindow, NotepadRect));
        cancel.SetFocus(() => cancel.Other(UiaIds.Button));
        cancel.Advance(500);
        cancel.Tap(500, 500);
        cancel.Advance(40);
        Windows(cancel, (NotepadWindow, NotepadRect));
        cancel.SetFocus(() => DocIn(cancel, NotepadWindow));
        cancel.Advance(1500);
        c.Events(cancel, "Gained Doc touch");
        c.Releases(cancel);

        // Start is cloaked, but at the place of the tap the hit test finds another window than the field's.
        FocusScenario elsewhere = new() { TapMustHitField = true };
        Windows(elsewhere, (StartWindow, StartRect), (NotepadWindow, NotepadRect));
        elsewhere.SetFocus(() => elsewhere.Other(UiaIds.Pane, processId: 300));
        elsewhere.Advance(500);
        elsewhere.Tap(400, 190);
        elsewhere.Advance(40);
        elsewhere.Cloaked.Add(StartWindow);
        Windows(elsewhere, (SearchWindow, new ScreenRect(0, 500, 990, 500)), (NotepadWindow, NotepadRect));
        elsewhere.SetFocus(() => elsewhere.Edit("Search", SearchBox, processId: 400, root: SearchWindow, processName: "SearchHost"));
        elsewhere.Advance(1500);
        c.Events(elsewhere, "Gained Search touch");
        c.Releases(elsewhere);
    }

    private static void StrictClosingShellWindow(Check c)
    {
        // Start is open over a maximised Notepad. A tap on Notepad's tile: Start closes (it is cloaked, not
        // destroyed) and Notepad comes forward with focus in its text area, which lies under the tile. Only the
        // Search window's own fields may take over from a cloaked window, so the tap does not count.
        FocusScenario tile = new() { TapMustHitField = true };
        Windows(tile, (StartWindow, StartRect), (NotepadWindow, NotepadRect));
        tile.SetFocus(() => tile.Other(UiaIds.ListItem, processId: 300));
        tile.Advance(500);
        tile.Tap(400, 500);
        tile.Advance(60);
        tile.Cloaked.Add(StartWindow);
        Windows(tile, (NotepadWindow, NotepadRect));
        tile.SetFocus(() => DocIn(tile, NotepadWindow));
        tile.Advance(1500);
        c.Events(tile, "Gained Doc touch");
        c.Forwards(tile, "Forward Doc");
        c.Releases(tile);

        // The same, but Start is still shown at the focus event: the look after the lift does not count it either.
        FocusScenario look = new() { TapMustHitField = true };
        Windows(look, (StartWindow, StartRect), (NotepadWindow, NotepadRect));
        look.SetFocus(() => look.Other(UiaIds.ListItem, processId: 300));
        look.Advance(500);
        look.Tap(400, 500);
        look.Advance(60);
        look.SetFocus(() => DocIn(look, NotepadWindow));
        look.Advance(50);
        look.Cloaked.Add(StartWindow);
        Windows(look, (NotepadWindow, NotepadRect));
        look.Advance(1500);
        c.Events(look, "Gained Doc touch");
        c.Releases(look);

        // A notification (a shell window that is cloaked when it goes) over a chat app's compose box.
        const nint Toast = 0x9101;
        const nint Chat = 0x9102;
        FocusScenario toast = new() { TapMustHitField = true };
        Windows(toast, (Toast, new ScreenRect(600, 800, 380, 180)), (Chat, NotepadRect));
        toast.SetFocus(() => toast.Other(UiaIds.Pane, processId: 300));
        toast.Advance(500);
        toast.Tap(800, 930);
        toast.Advance(60);
        toast.Cloaked.Add(Toast);
        Windows(toast, (Chat, NotepadRect));
        toast.SetFocus(() => toast.Edit("Compose", new ScreenRect(300, 900, 680, 60), processId: 500, root: Chat));
        toast.Advance(1500);
        c.Events(toast, "Gained Compose touch");
        c.Releases(toast);
    }

    private static void StrictFoundByLookNotBefore(Check c)
    {
        // A tap of unknown position brings a window forward whose field gets focus without a focus event; the
        // check planned by an earlier focus event finds it. The field dates from that look, not from the
        // earlier event, so it did not have focus before the tap, and the tap does not count.
        FocusScenario check = new() { TapMustHitField = true };
        check.SetFocus(() => check.Other(UiaIds.Button, processId: 300));
        check.Advance(2000);
        check.SetFocus(() => check.Other(UiaIds.Pane, processId: 300));
        check.Advance(60);
        check.TapWithoutPosition(80);
        check.SetFocus(() => check.Edit("A", BoundsA), raiseEvent: false);
        check.Advance(1500);
        c.Events(check, "Gained A");
        c.Releases(check);

        // The late look after an older tap on another window finds the field first; it dates from that look,
        // not from the older tap. A tap after that look counts.
        FocusScenario older = new() { TapMustHitField = true };
        older.WindowAt = point => point.X >= 500 && point.Y >= 500 ? OtherWindow : NotepadWindow;
        older.SetFocus(() => older.Other(UiaIds.Pane, processId: 300));
        older.Advance(500);
        older.Tap(600, 600, 60);
        older.Advance(420);
        older.TapWithoutPosition(80);
        older.SetFocus(() => older.Edit("A", DocRect, root: NotepadWindow), raiseEvent: false);
        older.Advance(1500);
        c.Events(older, "Gained A touch");
        older.TapWithoutPosition(80);
        older.Advance(1000);
        c.Events(older, "Gained A touch", "Touched A");
        c.Releases(older);
    }

    private static void StrictForwardAfterLift(Check c)
    {
        // A long hold on a window's title bar moves focus into its field on the down: the field is brought
        // forward when the finger lifts, not while it is still down.
        FocusScenario hold = new() { TapMustHitField = true };
        hold.SetFocus(() => hold.Other(UiaIds.Pane));
        hold.Advance(200);
        hold.Down(1, TitleBarX, TitleBarY);
        hold.Advance(30);
        hold.SetFocus(() => hold.Edit("A", BoundsA));
        hold.Advance(600);
        c.Forwards(hold);
        hold.Up(1);
        c.ForwardAt(hold, hold.Now, "A");
        hold.Advance(1000);
        c.Events(hold, "Gained A touch");
        c.Forwards(hold, "Forward A");
        c.Releases(hold);

        // A pan that moves focus into a field: brought forward after the lift.
        FocusScenario pan = new() { TapMustHitField = true };
        pan.SetFocus(() => pan.Other(UiaIds.Button));
        pan.Advance(500);
        pan.Down(1, 100, 100);
        pan.Advance(20);
        pan.SetFocus(() => pan.Edit("A", BoundsA));
        pan.Move(1, 100, 160);
        pan.Advance(100);
        c.Forwards(pan);
        pan.Up(1);
        c.ForwardAt(pan, pan.Now, "A");
        pan.Advance(1000);
        c.Events(pan, "Gained A touch");
        c.Forwards(pan, "Forward A");
        c.Releases(pan);

        // Focus arrives after the lift (a button opened a window with a focused field): brought forward at
        // once. When the application moves focus on to a second field, that one is brought forward too.
        FocusScenario after = new() { TapMustHitField = true };
        after.SetFocus(() => after.Other(UiaIds.Button));
        after.Advance(200);
        after.Tap(100, 500);
        after.Advance(60);
        after.SetFocus(() => after.Edit("A", BoundsA));
        c.ForwardAt(after, after.Now, "A");
        after.Advance(100);
        after.SetFocus(() => after.Edit("B", BoundsB));
        after.Advance(1000);
        c.Events(after, "Gained A touch", "Gained B touch");
        c.Forwards(after, "Forward A", "Forward B");
        c.Releases(after);

        // A drag of an inactive window by its title bar moves focus into its field on the down and moves the
        // field: it is brought forward where it is after the lift, not where it was at the down.
        FocusScenario drag = new() { TapMustHitField = true };
        drag.SetFocus(() => drag.Other(UiaIds.Pane));
        drag.Advance(200);
        drag.Down(1, TitleBarX, TitleBarY);
        drag.Advance(30);
        drag.SetFocus(() => drag.Edit("A", BoundsA));
        for (int i = 1; i <= 10; i++)
        {
            drag.Advance(30);
            drag.Move(1, TitleBarX, TitleBarY + (30 * i));
        }

        ScreenRect moved = new(BoundsA.X, BoundsA.Y + 300, BoundsA.Width, BoundsA.Height);
        drag.SetFocus(() => drag.Edit("A", moved), raiseEvent: false);
        drag.Up(1);
        drag.Advance(1000);
        c.Forwards(drag, "Forward A");
        ScreenRect? got = drag.Forwards is [{ Info: { } info }] ? info.Bounds : null;
        c.True(got == moved, $"the drag brings the field forward where it is after the lift {moved}, got {got}");
        c.Releases(drag);

        // The look after a tap finds focus in a field while another finger is down (a pan): held back until
        // that finger lifts.
        FocusScenario held = new() { TapMustHitField = true };
        held.SetFocus(() => held.Other(UiaIds.Button));
        held.Advance(200);
        held.Tap(100, 500);
        held.SetFocus(() => held.Edit("A", BoundsA), raiseEvent: false);
        held.Advance(100);
        held.Down(1, 300, 300);
        held.Advance(100);
        c.Events(held, "Gained A touch");
        c.Forwards(held);
        held.Move(1, 300, 360);
        held.Advance(200);
        held.Up(1);
        c.ForwardAt(held, held.Now, "A");
        held.Advance(1000);
        c.Forwards(held, "Forward A");
        c.Releases(held);

        // The same, but the other finger taps the field itself: that tap counts, nothing is brought forward.
        FocusScenario heldTap = new() { TapMustHitField = true };
        heldTap.SetFocus(() => heldTap.Other(UiaIds.Button));
        heldTap.Advance(200);
        heldTap.Tap(100, 500);
        heldTap.SetFocus(() => heldTap.Edit("A", BoundsA), raiseEvent: false);
        heldTap.Advance(100);
        heldTap.Down(1, BoundsA.X + 20, BoundsA.Y + 20);
        heldTap.Advance(100);
        heldTap.Up(1);
        heldTap.Advance(1000);
        c.Events(heldTap, "Gained A touch", "Touched A");
        c.Forwards(heldTap);
        c.Releases(heldTap);

        // A look planned during a tap right on the field (focus first went to a pane) finds the field after the
        // lift, with the copy of the gesture from before the lift: the tap counts, nothing is brought forward.
        FocusScenario stale = new() { TapMustHitField = true };
        stale.SetFocus(() => stale.Other(UiaIds.Button));
        stale.Advance(500);
        stale.Down(1, BoundsA.X + 20, BoundsA.Y + 20);
        stale.Advance(20);
        stale.SetFocus(() => stale.Other(UiaIds.Pane));
        stale.Advance(40);
        stale.Up(1);
        stale.SetFocus(() => stale.Edit("A", BoundsA), raiseEvent: false);
        stale.Advance(1000);
        c.Events(stale, "Gained A touch", "Touched A");
        c.Forwards(stale);
        c.Releases(stale);

        // A look planned during a pan (focus went to a pane) finds the field only after the lift, without a
        // focus event: brought forward at that look, although the look still holds the gesture as it was then.
        FocusScenario late = new() { TapMustHitField = true };
        late.SetFocus(() => late.Other(UiaIds.Button));
        late.Advance(500);
        late.Down(1, 100, 400);
        late.Advance(20);
        late.SetFocus(() => late.Other(UiaIds.Pane));
        late.Move(1, 100, 460);
        late.Advance(30);
        late.Up(1);
        late.SetFocus(() => late.Edit("A", BoundsA), raiseEvent: false);
        c.Forwards(late);
        late.Advance(1000);
        c.Events(late, "Gained A touch");
        c.Forwards(late, "Forward A");
        c.Releases(late);

        // The same with a touch whose place turns out at the lift to be the keyboard: nothing is brought forward.
        FocusScenario lateKey = new() { TapMustHitField = true, Cursor = new ScreenPoint(300, 300) };
        lateKey.SetFocus(() => lateKey.Other(UiaIds.Button));
        lateKey.Advance(500);
        lateKey.DownWithoutPosition(1);
        lateKey.Advance(20);
        lateKey.SetFocus(() => lateKey.Other(UiaIds.Pane));
        lateKey.Advance(30);
        lateKey.Cursor = new ScreenPoint(FocusScenario.KeyboardLeft + 200, 900);
        lateKey.Up(1);
        lateKey.SetFocus(() => lateKey.Edit("A", BoundsA), raiseEvent: false);
        lateKey.Advance(1000);
        c.True(lateKey.Tracker.Recent is [{ HitIgnoredWindow: true }, ..], "the touch was found on the keyboard at the lift");
        c.Forwards(lateKey);
        c.Releases(lateKey);

        // A key of the keyboard itself (Tab) brings nothing forward.
        FocusScenario key = new() { TapMustHitField = true };
        key.SetFocus(() => key.Edit("A", BoundsA));
        key.Advance(500);
        key.Down(1, 1200, 900);
        key.Advance(30);
        key.SetFocus(() => key.Edit("B", BoundsB));
        key.Advance(50);
        key.Up(1);
        key.Advance(1000);
        c.Events(key, "Gained A", "Gained B");
        c.Forwards(key);
        c.Releases(key);
    }

    private static void ForwardOnlyWithoutTouch(Check c)
    {
        // A tap on the field that counts raises TextFieldTouched only, whether focus moves on the down or after the lift.
        FocusScenario during = new() { TapMustHitField = true };
        during.SetFocus(() => during.Other(UiaIds.Button));
        during.Advance(200);
        during.Down(1, 100, 100);
        during.Advance(30);
        during.SetFocus(() => during.Edit("A", BoundsA));
        during.Advance(300);
        during.Up(1);
        during.Advance(1000);
        c.Events(during, "Gained A touch", "Touched A");
        c.Forwards(during);
        c.Releases(during);

        FocusScenario after = new() { TapMustHitField = true };
        after.SetFocus(() => after.Other(UiaIds.Button));
        after.Advance(200);
        after.Tap(100, 100);
        after.Advance(60);
        after.SetFocus(() => after.Edit("A", BoundsA));
        after.Advance(1000);
        c.Events(after, "Gained A touch", "Touched A");
        c.Forwards(after);
        c.Releases(after);

        // The application then moves focus on to another field: the tap counted, so nothing is brought forward.
        FocusScenario onward = new() { TapMustHitField = true };
        onward.SetFocus(() => onward.Other(UiaIds.Button));
        onward.Advance(200);
        onward.Down(1, 100, 100);
        onward.Advance(30);
        onward.SetFocus(() => onward.Edit("A", BoundsA));
        onward.Advance(50);
        onward.Up(1);
        onward.Advance(100);
        onward.SetFocus(() => onward.Edit("B", BoundsB));
        onward.Advance(1000);
        c.Events(onward, "Gained A touch", "Touched A", "Gained B touch");
        c.Forwards(onward);
        c.Releases(onward);

        // Without the option a tap on the title bar counts as before, and a pan brings nothing forward either.
        FocusScenario titleBar = new();
        titleBar.SetFocus(() => titleBar.Other(UiaIds.Pane));
        titleBar.Advance(200);
        titleBar.Down(1, TitleBarX, TitleBarY);
        titleBar.Advance(30);
        titleBar.SetFocus(() => titleBar.Edit("A", BoundsA));
        titleBar.Advance(50);
        titleBar.Up(1);
        titleBar.Advance(1000);
        c.Events(titleBar, "Gained A touch", "Touched A");
        c.Forwards(titleBar);
        c.Releases(titleBar);

        FocusScenario pan = new();
        pan.SetFocus(() => pan.Other(UiaIds.Button));
        pan.Advance(500);
        pan.Down(1, 100, 100);
        pan.Advance(20);
        pan.SetFocus(() => pan.Edit("A", BoundsA));
        pan.Move(1, 100, 160);
        pan.Advance(100);
        pan.Up(1);
        pan.Advance(1000);
        c.Events(pan, "Gained A touch");
        c.Forwards(pan);
        c.Releases(pan);
    }

    private static void FieldBoundsWantedRule(Check c)
    {
        TimeSpan now = TimeSpan.FromSeconds(100);
        TouchGesture inProgress = new(7, now - TimeSpan.FromMilliseconds(50), null, false, 1, false, new ScreenPoint(10, 10), new ScreenPoint(10, 10), null)
        {
            RootAtDown = 0x111,
        };
        TouchGesture held = inProgress with { Up = now - TimeSpan.FromSeconds(9.9) };
        TouchGesture old = inProgress with { Up = now - FocusThread.FieldBoundsPeriod - TimeSpan.FromMilliseconds(1) };

        c.True(FocusThread.FieldBoundsWanted(now, [inProgress], true), "wanted while a gesture is in progress");
        c.True(FocusThread.FieldBoundsWanted(now, [held], true), "wanted 9.9 s after a gesture (a look held up behind an application that does not answer)");
        c.True(!FocusThread.FieldBoundsWanted(now, [old], true), "not wanted longer than FieldBoundsPeriod after the last gesture");
        c.True(!FocusThread.FieldBoundsWanted(now, [], true), "not wanted without any gesture");
        c.True(!FocusThread.FieldBoundsWanted(now, [inProgress], false), "not wanted while taps need not hit the field");
        c.True(!FocusThread.FieldBoundsWanted(now, [old, held], true), "only the newest gesture counts");
        c.Equal((nint)0x111, FocusThread.TappedRoot(now, [inProgress], true), "the tapped window while field bounds are wanted");
        c.Equal((nint)0, FocusThread.TappedRoot(now, [old], true), "the tapped window long after the gesture");
        c.Equal((nint)0, FocusThread.TappedRoot(now, [inProgress], false), "the tapped window while taps need not hit the field");
    }

    // ---- Contact tracker ------------------------------------------------------------------------

    private static void TrackerTap(Check c)
    {
        TrackerHarness t = new();
        t.Report(1, Contact(1, true, 100, 100));
        t.Advance(80);
        t.Report(1, Contact(1, false));
        if (c.Equal(1, t.Ended.Count, "gestures ended"))
        {
            TouchGesture g = t.Ended[0];
            c.True(g.IsTap, "is a tap");
            c.Equal(1, g.MaxContacts, "max contacts");
            c.Equal(80.0, (g.Up!.Value - g.Down).TotalMilliseconds, "duration ms");
            c.Equal(new ScreenPoint(100, 100), g.DownPoint, "down point");
            c.True(!g.HitIgnoredWindow, "not on the keyboard");
        }
    }

    private static void TrackerDrag(Check c)
    {
        TrackerHarness t = new();
        t.Report(1, Contact(1, true, 100, 100));
        t.Advance(30);
        t.Report(1, Contact(1, true, 100, 125));
        t.Report(1, Contact(1, false));
        if (c.Equal(1, t.Ended.Count, "gestures ended"))
        {
            c.True(t.Ended[0].Moved && !t.Ended[0].IsTap, "moved, not a tap");
            c.Equal(new ScreenPoint(100, 125), t.Ended[0].UpPoint, "up point");
        }
    }

    private static void TrackerJitter(Check c)
    {
        TrackerHarness t = new();
        t.Report(1, Contact(1, true, 100, 100));
        t.Report(1, Contact(1, true, 110, 108));
        t.Report(1, Contact(1, false));
        c.True(t.Ended.Count == 1 && t.Ended[0].IsTap, "still a tap");
    }

    private static void TrackerTwoContacts(Check c)
    {
        TrackerHarness t = new();
        t.Report(1, Contact(1, true, 100, 100));
        t.Report(1, Contact(2, true, 300, 100));
        t.Report(1, Contact(1, false));
        c.Equal(0, t.Ended.Count, "gestures ended while one contact is down");
        t.Report(1, Contact(2, false));
        if (c.Equal(1, t.Ended.Count, "gestures ended"))
        {
            c.True(t.Ended[0].MaxContacts == 2 && !t.Ended[0].IsTap, "two contacts, not a tap");
        }
    }

    private static void TrackerKeyboardByPosition(Check c)
    {
        TrackerHarness t = new() { Cursor = new ScreenPoint(500, 500) };
        t.Report(1, Contact(1, true, 1200, 900));
        c.True(t.Tracker.Recent[0].HitIgnoredWindow, "known at once while the contact is down");
        t.Report(1, Contact(1, false));
        c.True(t.Ended.Count == 1 && t.Ended[0].HitIgnoredWindow, "on the keyboard");
    }

    private static void TrackerStaleCursor(Check c)
    {
        TrackerHarness t = new() { Cursor = new ScreenPoint(1200, 900) };
        t.Report(1, Contact(1, true, 100, 100));
        t.Advance(50);
        t.Report(1, Contact(1, false));
        c.True(t.Ended.Count == 1 && !t.Ended[0].HitIgnoredWindow, "the HID position wins over the stale cursor");
    }

    private static void TrackerCursorFollows(Check c)
    {
        TrackerHarness t = new() { Cursor = new ScreenPoint(1200, 900) };
        t.Report(1, new ContactSample(1, true, null, null));
        t.Advance(20);
        t.Cursor = new ScreenPoint(300, 300);
        t.Report(1, new ContactSample(1, true, null, null));
        t.Advance(40);
        t.Report(1, new ContactSample(1, false, null, null));
        if (c.Equal(1, t.Ended.Count, "gestures ended"))
        {
            c.True(!t.Ended[0].HitIgnoredWindow, "not on the keyboard");
            c.Equal(new ScreenPoint(300, 300), t.Ended[0].CursorPoint, "cursor point");
        }
    }

    private static void TrackerCursorStays(Check c)
    {
        TrackerHarness t = new() { Cursor = new ScreenPoint(1200, 900) };
        t.Report(1, new ContactSample(1, true, null, null));
        t.Advance(60);
        t.Report(1, new ContactSample(1, false, null, null));
        if (c.Equal(1, t.Ended.Count, "gestures ended"))
        {
            c.True(t.Ended[0].HitIgnoredWindow, "a touch where the cursor already was: the keyboard");
            c.Equal(null, t.Ended[0].CursorPoint, "cursor point");
        }
    }

    private static void TrackerCursorMovesAtLift(Check c)
    {
        TrackerHarness t = new() { Cursor = new ScreenPoint(1200, 900) };
        t.Report(1, new ContactSample(1, true, null, null));
        t.Advance(150);
        t.Report(1, new ContactSample(1, true, null, null));
        t.Cursor = new ScreenPoint(300, 300);
        t.Report(1, new ContactSample(1, false, null, null));
        c.True(t.Ended.Count == 1 && !t.Ended[0].HitIgnoredWindow, "the cursor position at the lift decides");
    }

    private static void TrackerLostLift(Check c)
    {
        TrackerHarness t = new();
        t.Report(1, Contact(1, true, 100, 100));
        TimeSpan down = t.Now;
        t.Advance(2999);
        c.Equal(0, t.Ended.Count, "gestures ended before the timeout");
        t.Advance(101);
        if (c.Equal(1, t.Ended.Count, "gestures ended"))
        {
            c.Equal(3000.0, (t.Ended[0].Up!.Value - down).TotalMilliseconds, "ms until the contact counts as lifted");
        }
    }

    private static void TrackerActivity(Check c)
    {
        TrackerHarness t = new();
        t.Tracker.Activity(2, t.Now);
        t.Advance(100);
        t.Tracker.Activity(2, t.Now);
        TimeSpan last = t.Now;
        c.True(t.Tracker.Recent is [{ Up: null }, ..], "a gesture in progress while reports arrive");
        t.Advance(300);
        if (c.Equal(1, t.Ended.Count, "gestures ended"))
        {
            c.Equal(150.0, (t.Ended[0].Up!.Value - last).TotalMilliseconds, "ms of silence until lifted");
        }
    }

    private static void TrackerTwoDevices(Check c)
    {
        TrackerHarness t = new();
        t.Report(1, Contact(1, true, 100, 100));
        t.Report(2, Contact(7, true, 400, 400));
        t.Report(1, Contact(1, false));
        c.Equal(0, t.Ended.Count, "gestures ended while the pen is down");
        t.Report(2, Contact(7, false));
        c.True(t.Ended.Count == 1 && t.Ended[0].MaxContacts == 2, "one gesture with two contacts");
    }

    private static void TrackerDeviceRemoved(Check c)
    {
        TrackerHarness t = new();
        t.Report(1, Contact(1, true, 100, 100));
        t.Tracker.RemoveDevice(1, t.Now);
        c.Equal(1, t.Ended.Count, "gestures ended");
    }

    private static void TrackerRecent(Check c)
    {
        TrackerHarness t = new();
        for (int i = 0; i < 6; i++)
        {
            t.Report(1, Contact(1, true, 100, 100));
            t.Advance(50);
            t.Report(1, Contact(1, false));
            t.Advance(50);
        }

        IReadOnlyList<TouchGesture> recent = t.Tracker.Recent;
        c.Equal(4, recent.Count, "gestures kept");
        c.True(recent[0].Id == 6 && recent[3].Id == 3, $"newest first (ids {string.Join(',', recent.Select(g => g.Id))})");
    }

    private static void TrackerMotionOnly(Check c)
    {
        TrackerHarness t = new();
        t.Report(1, new ContactSample(1, true, null, new ScreenPoint(100, 100)));
        t.Report(1, new ContactSample(1, true, null, new ScreenPoint(100, 140)));
        t.Report(1, new ContactSample(1, false, null, null));
        c.True(t.Ended.Count == 1 && t.Ended[0].Moved, "travel detected");
        c.True(t.Ended.Count == 1 && t.Ended[0].DownPoint is null, "no screen position");
    }

    private static void TrackerAllLifted(Check c)
    {
        TrackerHarness t = new();
        t.Report(1, Contact(1, true, 100, 100), Contact(2, true, 300, 100));
        t.Tracker.Report(1, [], allLifted: true, t.Now);
        c.Equal(1, t.Ended.Count, "gestures ended");
    }

    private static void TrackerWindowAndMargin(Check c)
    {
        static nint Window(ScreenPoint p) => p.X < 500 ? 0x111 : 0x222;
        static int Margin(ScreenPoint p) => p.X < 500 ? 12 : 24;

        // A HID position: known at once, while the contact is down.
        TrackerHarness hid = new() { WindowAt = Window, FieldMarginAt = Margin };
        hid.Report(1, Contact(1, true, 100, 100));
        c.Equal((nint)0x111, hid.Tracker.Recent[0].RootAtDown, "window at once");
        c.Equal(12, hid.Tracker.Recent[0].FieldMargin, "margin at once");
        hid.Report(1, Contact(1, true, 600, 100));
        hid.Report(1, Contact(1, false));
        if (c.Equal(1, hid.Ended.Count, "gestures ended"))
        {
            c.Equal((nint)0x111, hid.Ended[0].RootAtDown, "window where the gesture started, not where it ended");
        }

        // No HID position: from the cursor once it moves with the touch.
        TrackerHarness cursor = new() { Cursor = new ScreenPoint(1200, 900), WindowAt = Window, FieldMarginAt = Margin };
        cursor.Report(1, new ContactSample(1, true, null, null));
        c.Equal((nint)0, cursor.Tracker.Recent[0].RootAtDown, "window while the place is unknown");
        cursor.Advance(20);
        cursor.Cursor = new ScreenPoint(700, 300);
        cursor.Report(1, new ContactSample(1, true, null, null));
        cursor.Report(1, new ContactSample(1, false, null, null));
        if (c.Equal(1, cursor.Ended.Count, "gestures ended"))
        {
            c.Equal((nint)0x222, cursor.Ended[0].RootAtDown, "window at the cursor");
            c.Equal(24, cursor.Ended[0].FieldMargin, "margin at the cursor");
        }

        // A touch where the cursor already was: the place stays unknown, and so do the window and the margin.
        TrackerHarness stays = new() { WindowAt = Window, FieldMarginAt = Margin };
        stays.Report(1, new ContactSample(1, true, null, null));
        stays.Advance(60);
        stays.Report(1, new ContactSample(1, false, null, null));
        if (c.Equal(1, stays.Ended.Count, "gestures ended"))
        {
            c.Equal((nint)0, stays.Ended[0].RootAtDown, "window of an unknown place");
            c.Equal(0, stays.Ended[0].FieldMargin, "margin of an unknown place");
        }
    }

    private static void TrackerPenWithoutPosition(Check c)
    {
        // A pen on a display turned a quarter turn: no screen position, but the hovering pen moved the cursor.
        TrackerHarness pen = new() { Cursor = new ScreenPoint(300, 300), WindowAt = _ => 0x111 };
        pen.PenReport(3, new ContactSample(1, true, null, null));
        c.Equal(new ScreenPoint(300, 300), pen.Tracker.Recent[0].CursorPoint, "the cursor at once");
        pen.Advance(60);
        pen.PenReport(3, new ContactSample(1, false, null, null));
        if (c.Equal(1, pen.Ended.Count, "gestures ended"))
        {
            c.True(pen.Ended[0].IsTap && pen.Ended[0].HasPosition, "a tap with a position");
            c.Equal(new ScreenPoint(300, 300), pen.Ended[0].CursorPoint, "cursor point");
            c.Equal((nint)0x111, pen.Ended[0].RootAtDown, "window");
        }

        // The cursor had not caught up with the pen yet: where it moves at the start decides.
        TrackerHarness late = new() { Cursor = new ScreenPoint(1200, 900) };
        late.PenReport(3, new ContactSample(1, true, null, null));
        c.True(late.Tracker.Recent[0].HitIgnoredWindow, "on the keyboard while the cursor is there");
        late.Advance(20);
        late.Cursor = new ScreenPoint(300, 300);
        late.PenReport(3, new ContactSample(1, true, null, null));
        late.PenReport(3, new ContactSample(1, false, null, null));
        if (c.Equal(1, late.Ended.Count, "gestures ended"))
        {
            c.True(!late.Ended[0].HitIgnoredWindow, "not on the keyboard");
            c.Equal(new ScreenPoint(300, 300), late.Ended[0].CursorPoint, "cursor point");
        }

        // A finger without a screen position still does not trust a cursor that did not move.
        TrackerHarness finger = new() { Cursor = new ScreenPoint(300, 300) };
        finger.Report(1, new ContactSample(1, true, null, null));
        finger.Advance(60);
        finger.Report(1, new ContactSample(1, false, null, null));
        c.True(finger.Ended.Count == 1 && !finger.Ended[0].HasPosition, "a finger's place stays unknown");
    }

    private static void TrackerPenReportsPlace(Check c)
    {
        // A pen tap in portrait whose cursor does not move: its hover place is its place, told once at the lift
        // (TouchedElsewhere, which cancels a pending automatic space).
        TrackerHarness pen = new() { Cursor = new ScreenPoint(300, 300) };
        pen.PenReport(3, new ContactSample(1, true, null, null));
        pen.Advance(60);
        pen.PenReport(3, new ContactSample(1, true, null, null));
        c.Equal(0, pen.Elsewhere.Count, "reports while the pen is down");
        pen.PenReport(3, new ContactSample(1, false, null, null));
        c.Equal(1, pen.Elsewhere.Count, "reports after the lift");

        TrackerHarness key = new() { Cursor = new ScreenPoint(FocusScenario.KeyboardLeft + 200, 300) };
        key.PenReport(3, new ContactSample(1, true, null, null));
        key.Advance(60);
        key.PenReport(3, new ContactSample(1, false, null, null));
        c.Equal(0, key.Elsewhere.Count, "reports of a pen on the keyboard");

        TrackerHarness finger = new() { Cursor = new ScreenPoint(300, 300) };
        finger.Report(1, new ContactSample(1, true, null, null));
        finger.Advance(60);
        finger.Report(1, new ContactSample(1, false, null, null));
        c.Equal(0, finger.Elsewhere.Count, "reports of a finger whose place is unknown");
    }

    private static unsafe void TouchInputTellsPen(Check c)
    {
        // The touch thread hands the reports of a device to the tracker together with whether it is a pen: a
        // pen without screen position (a display turned a quarter turn) then takes the cursor it moved by hovering.
        ScreenPoint cursor = new(300, 300);
        List<TouchGesture> ended = [];
        ContactTracker tracker = new(() => cursor, point => point.X >= FocusScenario.KeyboardLeft, _ => 20, ended.Add);
        TouchInput input = new(tracker, _ => { });
        TimeSpan now = TimeSpan.FromSeconds(5);
        byte report = 0;

        StubReader pen = new(isPen: true) { Next = new ContactSample(1, true, null, null) };
        input.Deliver(3, pen, &report, 1, 1, now);
        c.Equal(cursor, tracker.Recent[0].CursorPoint, "the place of a pen's tap");
        pen.Next = new ContactSample(1, false, null, null);
        input.Deliver(3, pen, &report, 1, 1, now + TimeSpan.FromMilliseconds(60));
        c.True(ended.Count == 1 && ended[0].HasPosition && ended[0].IsTap, "a pen's tap with a position");

        // A finger on the same kind of screen: its place stays unknown while the cursor does not move.
        StubReader finger = new(isPen: false) { Next = new ContactSample(1, true, null, null) };
        input.Deliver(4, finger, &report, 1, 1, now + TimeSpan.FromMilliseconds(500));
        c.Equal(null, tracker.Recent[0].CursorPoint, "the place of a finger's tap");
        finger.Next = new ContactSample(1, false, null, null);
        input.Deliver(4, finger, &report, 1, 1, now + TimeSpan.FromMilliseconds(560));
        c.True(ended.Count == 2 && !ended[1].HasPosition, "a finger's tap without a position");

        // A device whose reports cannot be read counts as touched while it sends them.
        input.Deliver(5, null, &report, 1, 2, now + TimeSpan.FromSeconds(1));
        c.True(tracker.Recent[0] is { Up: null, Id: 3 }, "a gesture in progress for a device that cannot be read");
    }

    // ---- HID mapping, classifier, filter --------------------------------------------------------

    private static void HidMapping(Check c)
    {
        HidDigitizer.ContactSlot slot = new(1, true, true, 0, 1000, 0, 500);
        DisplayMapping landscape = new(new ScreenRect(0, 0, 1920, 1080), User32.DISPLAYCONFIG_ROTATION_IDENTITY);
        DisplayMapping upsideDown = landscape with { Orientation = User32.DISPLAYCONFIG_ROTATION_ROTATE180 };
        DisplayMapping portrait = new(new ScreenRect(0, 0, 1080, 1920), User32.DISPLAYCONFIG_ROTATION_ROTATE90);
        DisplayMapping left = new(new ScreenRect(-1920, 0, 1920, 1080), User32.DISPLAYCONFIG_ROTATION_IDENTITY);

        c.Equal(new ScreenPoint(959, 539), slot.Map(landscape, 500, 250), "landscape centre");
        c.Equal(new ScreenPoint(0, 0), slot.Map(landscape, 0, 0), "landscape origin");
        c.Equal(new ScreenPoint(1919, 1079), slot.Map(landscape, 1000, 500), "landscape far corner");
        c.Equal(new ScreenPoint(1919, 1079), slot.Map(upsideDown, 0, 0), "upside down origin");
        c.Equal(new ScreenPoint(0, 0), slot.Map(upsideDown, 1000, 500), "upside down far corner");
        c.Equal(null, slot.Map(portrait, 500, 250), "quarter turn has no screen position");
        c.Equal(new ScreenPoint(1919, 1079), slot.Motion(portrait, 1000, 500), "quarter turn motion runs along the device axes");
        c.Equal(new ScreenPoint(-1920, 0), slot.Map(left, 0, 0), "display left of the primary");
        c.Equal(new ScreenPoint(1919, 1079), slot.Map(landscape, 4000, 9000), "values beyond the logical range are clamped");
    }

    private static void Classifier(Check c)
    {
        ElementSnapshot edit = new() { ControlTypeId = UiaIds.Edit, IsEnabled = true, IsKeyboardFocusable = true, FrameworkId = "Win32" };
        c.Equal(TextClass.Editable, TextClassifier.Classify(edit), "Edit");
        c.Equal(TextClass.ReadOnlyText, TextClassifier.Classify(edit with { ValuePatternAvailable = true, ValueIsReadOnly = true }), "read-only Edit");
        c.Equal(TextClass.NotText, TextClassifier.Classify(edit with { IsEnabled = false }), "disabled Edit");
        c.Equal(TextClass.NotText, TextClassifier.Classify(edit with { IsKeyboardFocusable = false }), "Edit that is not focusable");
        c.Equal(TextClass.Editable, TextClassifier.Classify(edit with { IsKeyboardFocusable = false, HasKeyboardFocus = true }), "Edit with focus but no focusable flag");
        c.Equal(TextClass.Editable, TextClassifier.Classify(edit with { IsPassword = true, FrameworkId = "WPF" }), "WPF PasswordBox (no ValuePattern)");

        ElementSnapshot document = new() { ControlTypeId = UiaIds.Document, IsEnabled = true, IsKeyboardFocusable = true, FrameworkId = "Chrome" };
        c.Equal(TextClass.ReadOnlyText, TextClassifier.Classify(document with { ValuePatternAvailable = true, ValueIsReadOnly = true, TextPatternAvailable = true }), "web page");
        c.Equal(TextClass.Editable, TextClassifier.Classify(document with { ValuePatternAvailable = true, TextPatternAvailable = true }), "designMode document");
        c.Equal(TextClass.EditableUnlessTextRangeReadOnly, TextClassifier.Classify(document with { TextPatternAvailable = true, FrameworkId = "Gecko" }), "document with a text pattern only");
        ElementSnapshot bareDocument = document with { FrameworkId = "Win32" };
        c.Equal(TextClass.NotText, TextClassifier.Classify(bareDocument), "document without patterns");
        c.True(TextClassifier.IsGeneric(bareDocument), "document without patterns may use the caret fallback");

        ElementSnapshot combo = new() { ControlTypeId = UiaIds.ComboBox, IsEnabled = true, IsKeyboardFocusable = true, ValuePatternAvailable = true, FrameworkId = "Win32" };
        c.Equal(TextClass.EditableIfEditChildWindow, TextClassifier.Classify(combo with { NativeWindowHandle = 0x1234 }), "Win32 combo box: depends on an edit window");
        c.Equal(TextClass.Editable, TextClassifier.Classify(combo with { FrameworkId = "WPF" }), "WPF combo box with a writable value");
        c.Equal(TextClass.NotText, TextClassifier.Classify(combo with { ValueIsReadOnly = true }), "combo box with a read-only value");
        c.Equal(TextClass.NotText, TextClassifier.Classify(combo with { FrameworkId = "Chrome" }), "Chromium <select>");
        c.Equal(TextClass.Editable, TextClassifier.Classify(combo with { FrameworkId = "Chrome", TextPatternAvailable = true }), "Chromium combo box with a text field");

        ElementSnapshot group = new() { ControlTypeId = UiaIds.Group, IsEnabled = true, IsKeyboardFocusable = true, FrameworkId = "Chrome" };
        c.Equal(TextClass.Editable, TextClassifier.Classify(group with { ValuePatternAvailable = true, TextPatternAvailable = true }), "contenteditable");
        c.Equal(TextClass.ReadOnlyText, TextClassifier.Classify(group with { ValuePatternAvailable = true, ValueIsReadOnly = true, TextPatternAvailable = true }), "read-only text group");
        c.Equal(TextClass.NotText, TextClassifier.Classify(group), "plain group");
        c.True(!TextClassifier.IsGeneric(group), "a Chromium group never uses the caret fallback");

        ElementSnapshot text = new() { ControlTypeId = UiaIds.Text, IsEnabled = true, IsKeyboardFocusable = true, TextPatternAvailable = true, FrameworkId = "XAML" };
        c.Equal(TextClass.NotText, TextClassifier.Classify(text), "static text");
        c.Equal(TextClass.Editable, TextClassifier.Classify(text with { ClassName = "TermControl" }), "Windows Terminal");

        ElementSnapshot pane = new() { ControlTypeId = UiaIds.Pane, IsEnabled = true, IsKeyboardFocusable = true, FrameworkId = "Win32", ClassName = "PuTTY" };
        c.Equal(TextClass.Editable, TextClassifier.Classify(pane), "PuTTY window");
        c.True(TextClassifier.IsGeneric(pane with { ClassName = "SunAwtFrame" }), "Win32 pane may use the caret fallback");
        c.True(!TextClassifier.IsGeneric(pane with { FrameworkId = "XAML" }), "XAML pane never uses the caret fallback");
        c.True(TextClassifier.IsTerminalClass("ConsoleWindowClass") && TextClassifier.IsTerminalClass("mintty"), "terminal window classes");
    }

    private static void KeepOpenTypes(Check c)
    {
        int[] keepOpen =
        [
            UiaIds.CheckBox, UiaIds.ComboBox, UiaIds.RadioButton, UiaIds.ScrollBar, UiaIds.Tree, UiaIds.TreeItem,
            UiaIds.Menu, UiaIds.MenuBar, UiaIds.MenuItem, UiaIds.ToolBar, UiaIds.List, UiaIds.ListItem,
        ];
        foreach (int type in keepOpen)
        {
            c.True(UiaIds.KeepsKeyboardOpen(type), $"{UiaIds.ControlTypeName(type)} keeps the keyboard open");
        }

        foreach (int type in new[] { UiaIds.Button, UiaIds.Edit, UiaIds.Document, UiaIds.Pane, UiaIds.Window, UiaIds.Text, UiaIds.Group })
        {
            c.True(!UiaIds.KeepsKeyboardOpen(type), $"{UiaIds.ControlTypeName(type)} does not keep the keyboard open");
        }
    }

    private static void Filter(Check c)
    {
        WindowFilter filter = new();
        c.True(filter.IsIgnoredProcess((uint)Environment.ProcessId), "own process ignored");
        c.True(!filter.IsIgnoredProcess(4), "other process not ignored");
        filter.IgnoreOwnProcess = false;
        c.True(!filter.IsIgnoredProcess((uint)Environment.ProcessId), "own process no longer ignored");
        c.True(!filter.Add(0), "window 0 is not added");
        c.True(filter.Add(0x1234), "window added");
        c.True(!filter.Add(0x1234), "window not added twice");
        c.True(filter.Remove(0x1234), "window removed");
        c.True(!filter.Remove(0x1234), "window not removed twice");
    }

    private static ContactSample Contact(uint id, bool down, int x = 0, int y = 0) =>
        down ? new ContactSample(id, true, new ScreenPoint(x, y), new ScreenPoint(x, y)) : new ContactSample(id, false, null, null);

    /// <summary>Collects the failures of one test.</summary>
    private sealed class Check
    {
        public List<string> Failures { get; } = [];

        public void Fail(string message) => Failures.Add(message);

        public void True(bool condition, string what)
        {
            if (!condition)
            {
                Fail($"expected: {what}");
            }
        }

        public bool Equal<T>(T expected, T actual, string what)
        {
            if (EqualityComparer<T>.Default.Equals(expected, actual))
            {
                return true;
            }

            Fail($"{what}: expected {Show(expected)}, got {Show(actual)}");
            return false;
        }

        public void Events(FocusScenario scenario, params string[] expected)
        {
            string[] actual = scenario.EventNames();
            if (!actual.SequenceEqual(expected))
            {
                Fail($"events: expected [{string.Join(", ", expected)}], got [{string.Join(", ", actual)}]");
            }
        }

        public void Releases(FocusScenario scenario)
        {
            if (scenario.CheckReleases() is { } problem)
            {
                Fail(problem);
            }
        }

        /// <summary>Compares the TextFieldBroughtForward events (<c>Forward A</c>).</summary>
        public void Forwards(FocusScenario scenario, params string[] expected)
        {
            string[] actual = scenario.ForwardNames();
            if (!actual.SequenceEqual(expected))
            {
                Fail($"forwards: expected [{string.Join(", ", expected)}], got [{string.Join(", ", actual)}]");
            }
        }

        /// <summary>Checks that the only TextFieldBroughtForward so far was for <paramref name="name"/>, raised at <paramref name="time"/>.</summary>
        public void ForwardAt(FocusScenario scenario, TimeSpan time, string name)
        {
            Forwards(scenario, $"Forward {name}");
            if (scenario.Forwards is [{ } only] && only.Time != time)
            {
                Fail($"Forward {name} at {only.Time.TotalMilliseconds} ms, expected at {time.TotalMilliseconds} ms");
            }
        }

        private static string Show<T>(T value) => value?.ToString() ?? "null";
    }

    /// <summary>Stands in for a HID parser: every report holds the contact <see cref="Next"/>.</summary>
    private sealed unsafe class StubReader(bool isPen) : IContactReader
    {
        public ContactSample Next { get; set; }

        public bool IsPen => isPen;

        public bool TryParse(byte* report, uint length, TimeSpan now, List<ContactSample> contacts, out bool allLifted)
        {
            contacts.Clear();
            contacts.Add(Next);
            allLifted = false;
            return true;
        }
    }

    /// <summary>A contact tracker with a simulated clock and cursor; x of 1000 and more is the keyboard.</summary>
    private sealed class TrackerHarness
    {
        public TrackerHarness() =>
            Tracker = new ContactTracker(
                () => Cursor,
                point => point.X >= FocusScenario.KeyboardLeft,
                _ => 20,
                Ended.Add,
                Elsewhere.Add,
                windowAt: point => WindowAt?.Invoke(point) ?? 0,
                fieldMargin: point => FieldMarginAt?.Invoke(point) ?? 0);

        public ContactTracker Tracker { get; }

        public List<TouchGesture> Ended { get; } = [];

        /// <summary>The gestures the tracker reported, once each, as having started on another window than the keyboard.</summary>
        public List<TouchGesture> Elsewhere { get; } = [];

        public TimeSpan Now { get; private set; } = TimeSpan.FromSeconds(5);

        public ScreenPoint? Cursor { get; set; } = new(500, 500);

        /// <summary>The top-level window at a screen position; null: 0 everywhere.</summary>
        public Func<ScreenPoint, nint>? WindowAt { get; set; }

        /// <summary>The field margin at a screen position; null: 0 everywhere.</summary>
        public Func<ScreenPoint, int>? FieldMarginAt { get; set; }

        public void Report(nint device, params ContactSample[] contacts) => Tracker.Report(device, contacts, false, Now);

        /// <summary>A report of a pen.</summary>
        public void PenReport(nint device, params ContactSample[] contacts) => Tracker.Report(device, contacts, false, Now, isPen: true);

        public void Advance(double milliseconds)
        {
            TimeSpan end = Now + TimeSpan.FromMilliseconds(milliseconds);
            while (Tracker.NextTick is { } due && due <= end)
            {
                if (due > Now)
                {
                    Now = due;
                }

                Tracker.Tick(Now);
            }

            Now = end;
        }
    }
}
