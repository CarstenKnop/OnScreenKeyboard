using System.Diagnostics;
using System.Runtime.InteropServices;
using OnScreenKeyboard.FocusTracking;
using OnScreenKeyboard.FocusTracking.Internal;
using OnScreenKeyboard.FocusTracking.Interop;

namespace FocusProbe;

/// <summary>
/// Checks the UI Automation element wrapper and the focus evaluator against real providers: standard
/// Win32 controls in a tool window of this process that lies far off screen and is never activated.
/// Elements are fetched by window handle, so keyboard focus does not move anywhere.
/// </summary>
/// <remarks>
/// Rich edit controls (msftedit.dll) are left out on purpose: they raised a UI Automation
/// focus-changed event for themselves during the check although nothing had focus, and other UI
/// Automation clients (Narrator, the touch keyboard) act on such events.
/// </remarks>
internal static class ProviderCheck
{
    private const uint StandardEditStyle = NativeMethods.WS_BORDER | NativeMethods.WS_TABSTOP | NativeMethods.ES_AUTOHSCROLL;
    private const uint MultiLineStyle = NativeMethods.WS_BORDER | NativeMethods.WS_TABSTOP | NativeMethods.WS_VSCROLL | NativeMethods.ES_MULTILINE;

    private static readonly ControlSpec[] s_controls =
    [
        new("edit", "EDIT", StandardEditStyle, "text", 28, Editable: true) { TextReadOnly = false },
        new("password edit", "EDIT", StandardEditStyle | NativeMethods.ES_PASSWORD, "text", 28, Editable: true) { Password = true },
        new("read-only edit", "EDIT", StandardEditStyle | NativeMethods.ES_READONLY, "text", 28, Editable: false) { TextReadOnly = true },
        new("disabled edit", "EDIT", StandardEditStyle | NativeMethods.WS_DISABLED, "text", 28, Editable: false),
        new("multi-line edit", "EDIT", MultiLineStyle, "text", 60, Editable: true) { TextReadOnly = false },
        new("read-only multi-line edit", "EDIT", MultiLineStyle | NativeMethods.ES_READONLY, "text", 60, Editable: false) { TextReadOnly = true },
        new("push button", "BUTTON", NativeMethods.WS_TABSTOP | NativeMethods.BS_PUSHBUTTON, "OK", 28, Editable: false) { KeepsOpen = false },
        new("check box", "BUTTON", NativeMethods.WS_TABSTOP | NativeMethods.BS_AUTOCHECKBOX, "Check", 28, Editable: false) { KeepsOpen = true },
        new("editable combo box", "COMBOBOX", NativeMethods.WS_TABSTOP | NativeMethods.WS_VSCROLL | NativeMethods.CBS_DROPDOWN, string.Empty, 160, Editable: true),
        new("edit inside the editable combo box", "COMBOBOX", NativeMethods.WS_TABSTOP | NativeMethods.WS_VSCROLL | NativeMethods.CBS_DROPDOWN, string.Empty, 160, Editable: true) { InnerEdit = true },
        new("drop-down list", "COMBOBOX", NativeMethods.WS_TABSTOP | NativeMethods.WS_VSCROLL | NativeMethods.CBS_DROPDOWNLIST, string.Empty, 160, Editable: false) { KeepsOpen = true },
        new("list box", "LISTBOX", NativeMethods.WS_TABSTOP | NativeMethods.WS_BORDER | NativeMethods.WS_VSCROLL | NativeMethods.LBS_NOTIFY, string.Empty, 60, Editable: false) { KeepsOpen = true },
    ];

    /// <summary>Runs the check and prints one line per control.</summary>
    /// <returns>0 when every control was evaluated as expected, 1 otherwise.</returns>
    public static int Run()
    {
        long started = Stopwatch.GetTimestamp();
        int comResult = Ole32.CoInitializeEx(0, Ole32.COINIT_MULTITHREADED);
        try
        {
            int failed = RunChecks();
            Console.WriteLine();
            Console.WriteLine(failed == 0
                ? $"uia-check: all checks passed in {Stopwatch.GetElapsedTime(started).TotalMilliseconds:0} ms"
                : $"uia-check: {failed} check(s) FAILED");
            return failed == 0 ? 0 : 1;
        }
        finally
        {
            if (comResult >= 0)
            {
                Ole32.CoUninitialize();
            }
        }
    }

    private static int RunChecks()
    {
        using UiaAutomation? automation = UiaAutomation.TryCreate(out string error);
        if (automation is null)
        {
            Console.WriteLine($"FAIL  UI Automation client: {error}");
            return 1;
        }

        ControlWindow window = new(s_controls);
        UiaElement? survivor = null;
        int failed = 0;
        try
        {
            if (window.Root == 0)
            {
                Console.WriteLine("FAIL  the off-screen test window could not be created");
                return 1;
            }

            FocusEvaluator evaluator = new(new WindowFilter { IgnoreOwnProcess = false });
            for (int i = 0; i < s_controls.Length; i++)
            {
                ControlSpec spec = s_controls[i];
                nint hwnd = spec.InnerEdit ? NativeMethods.FindWindowExW(window.Handles[i], 0, "Edit", null) : window.Handles[i];
                List<string> problems = [];
                string detail = CheckControl(automation, evaluator, window.Root, hwnd, spec, problems);
                failed += Report(spec.Label, detail, problems);
            }

            failed += CheckIgnored(automation, window);
            failed += CheckFieldBounds(automation, window);
            failed += CheckWindows(window);
            failed += CheckFieldInPopup(automation, window);

            survivor = automation.ElementFromHandle(window.Handles[0], out _);
            bool? aliveBefore = survivor?.IsAlive();
            window.Dispose();
            bool? aliveAfter = survivor?.IsAlive();
            List<string> aliveProblems = [];
            Expect(aliveProblems, aliveBefore == true, $"IsAlive while the window exists returned {Show(aliveBefore)}");
            Expect(aliveProblems, aliveAfter == false, $"IsAlive after the window was destroyed returned {Show(aliveAfter)}");

            // An element whose window is gone has no parent (UI Automation reports none, not an error): the
            // walk up ends there, and the evaluator takes that for an unknown field.
            bool parentAfter;
            using (UiaElement? parentOfDead = survivor is null ? null : automation.GetParent(survivor))
            {
                parentAfter = parentOfDead is not null;
                Expect(aliveProblems, survivor is not null && !parentAfter, "the element of a destroyed window still has a parent");
            }

            failed += Report(
                "element liveness",
                $"IsAlive {Show(aliveBefore)} before and {Show(aliveAfter)} after DestroyWindow, then {(parentAfter ? "a parent" : "no parent")}",
                aliveProblems);
            return failed;
        }
        finally
        {
            survivor?.Dispose();
            window.Dispose();
        }
    }

    private static string CheckControl(UiaAutomation automation, FocusEvaluator evaluator, nint root, nint hwnd, ControlSpec spec, List<string> problems)
    {
        if (hwnd == 0)
        {
            problems.Add("the control could not be created");
            return string.Empty;
        }

        UiaElement? element = automation.ElementFromHandle(hwnd, out int hr);
        if (element is null)
        {
            problems.Add($"IUIAutomation::ElementFromHandleBuildCache failed with 0x{hr:X8}");
            return string.Empty;
        }

        ElementSnapshot? snapshot = element.ReadSnapshot();
        if (snapshot is null)
        {
            element.Dispose();
            problems.Add("the element carries no cached properties");
            return string.Empty;
        }

        bool? textReadOnly = snapshot.TextPatternAvailable ? element.IsTextReadOnly() : null;
        ScreenRect? windowBounds = Win32Focus.BoundsOf(hwnd);
        FocusEvaluation evaluation = evaluator.Evaluate(element);
        evaluation.Element?.Dispose();

        uint ownProcessId = (uint)Environment.ProcessId;
        Expect(problems, snapshot.ProcessId == ownProcessId, $"cached process id {snapshot.ProcessId}");
        Expect(problems, snapshot.NativeWindowHandle == hwnd, $"cached native window handle 0x{snapshot.NativeWindowHandle:X}");
        Expect(problems, snapshot.Bounds == windowBounds, $"cached bounds {Show(snapshot.Bounds)}, window rectangle {Show(windowBounds)}");
        Expect(problems, snapshot.RuntimeId.Length > 0, "no runtime id");
        Expect(problems, snapshot.IsPassword == spec.Password, $"cached IsPassword {snapshot.IsPassword}");
        if (spec.TextReadOnly is { } expectedReadOnly)
        {
            Expect(problems, textReadOnly == expectedReadOnly, $"text range read-only {Show(textReadOnly)}");
        }

        if (spec.KeepsOpen is { } keepsOpen)
        {
            Expect(problems, UiaIds.KeepsKeyboardOpen(snapshot.ControlTypeId) == keepsOpen,
                $"{UiaIds.ControlTypeName(snapshot.ControlTypeId)} {(keepsOpen ? "does not keep" : "keeps")} the keyboard open");
        }

        Expect(problems, !evaluation.IsIgnored, "evaluated as ignored");
        Expect(problems, evaluation.IsEditable == spec.Editable, spec.Editable ? "not evaluated as editable" : "evaluated as editable");
        if (evaluation.Info is { } info)
        {
            Expect(problems, info.WindowHandle == root, $"TextFocusInfo.WindowHandle 0x{info.WindowHandle:X} is not the top-level window");
            Expect(problems, info.ProcessId == ownProcessId, $"TextFocusInfo.ProcessId {info.ProcessId}");
            Expect(problems, info.Bounds == windowBounds, $"TextFocusInfo.Bounds {Show(info.Bounds)}");
            Expect(problems, info.IsPassword == spec.Password, $"TextFocusInfo.IsPassword {info.IsPassword}");
        }

        string readOnlyText = textReadOnly is { } value ? $", text range read-only={value}" : string.Empty;
        string verdict = evaluation.Info is { } editable ? $"editable ({editable.ControlType})" : "not editable";
        return $"{evaluation.Description}{readOnlyText}, bounds {Show(snapshot.Bounds)}, runtime id {snapshot.RuntimeId} -> {verdict}";
    }

    private static int CheckIgnored(UiaAutomation automation, ControlWindow window)
    {
        WindowFilter keyboardFilter = new() { IgnoreOwnProcess = false };
        keyboardFilter.Add(window.Root);
        (string Label, FocusEvaluator Evaluator)[] cases =
        [
            ("own process ignored", new FocusEvaluator(new WindowFilter())),
            ("registered window ignored", new FocusEvaluator(keyboardFilter)),
        ];

        int failed = 0;
        foreach ((string label, FocusEvaluator evaluator) in cases)
        {
            List<string> problems = [];
            UiaElement? element = automation.ElementFromHandle(window.Handles[0], out int hr);
            if (element is null)
            {
                problems.Add($"IUIAutomation::ElementFromHandleBuildCache failed with 0x{hr:X8}");
                failed += Report(label, string.Empty, problems);
                continue;
            }

            FocusEvaluation evaluation = evaluator.Evaluate(element);
            evaluation.Element?.Dispose();
            Expect(problems, evaluation.IsIgnored && !evaluation.IsEditable, "the edit control was not ignored");
            failed += Report(label, evaluation.Description, problems);
        }

        return failed;
    }

    /// <summary>
    /// What the evaluator gives as the field while taps must hit the field (FocusEvaluation.FieldBounds):
    /// an edit's own rectangle; for a 1 x 1 edit (an input proxy) the container around it, found with
    /// the UI Automation tree walker, and nothing (unknown) when the walk finds none; the client area of
    /// the window with keyboard focus only for a window with just a system caret.
    /// </summary>
    private static int CheckFieldBounds(UiaAutomation automation, ControlWindow window)
    {
        FocusEvaluator strict = new(new WindowFilter { IgnoreOwnProcess = false }, automation.GetParent, () => true);
        FocusEvaluator lenient = new(new WindowFilter { IgnoreOwnProcess = false }, automation.GetParent, () => false);

        // The real keyboard focus is in another process. This evaluator believes it is in the window with
        // a title bar, so that its client area would stand in for the field if the evaluator still let it.
        GuiFocus captionedFocus = new(window.Captioned, window.Captioned, (uint)Environment.ProcessId, 0, null);
        FocusEvaluator ownFocus = new(new WindowFilter { IgnoreOwnProcess = false }, automation.GetParent, () => true, guiFocus: () => captionedFocus);
        int failed = 0;

        // An edit of normal size: its own rectangle; nothing is worked out while taps need not hit the field.
        List<string> own = [];
        ScreenRect? editBounds = Win32Focus.BoundsOf(window.Handles[0]);
        FocusEvaluation? edit = Evaluate(automation, strict, window.Handles[0], own);
        FocusEvaluation? editLenient = Evaluate(automation, lenient, window.Handles[0], own);
        Expect(own, edit?.FieldBounds == editBounds, $"field {Show(edit?.FieldBounds)}, edit rectangle {Show(editBounds)}");
        Expect(own, editLenient is { FieldBounds: null }, $"field {Show(editLenient?.FieldBounds)} while taps need not hit the field");
        failed += Report("field of an edit", $"field {Show(edit?.FieldBounds)}", own);

        // A 1 x 1 edit inside a container: the container's rectangle.
        List<string> proxy = [];
        ScreenRect? containerBounds = Win32Focus.BoundsOf(window.ProxyContainer);
        FocusEvaluation? hidden = Evaluate(automation, strict, window.Proxy, proxy);
        Expect(proxy, window.Proxy != 0 && window.ProxyContainer != 0, "the container or the 1 x 1 edit could not be created");
        Expect(proxy, hidden is { IsEditable: true }, "the 1 x 1 edit was not evaluated as editable");
        Expect(proxy, hidden is { HitBounds: null }, $"hit bounds {Show(hidden?.HitBounds)} for a 1 x 1 edit");
        Expect(proxy, hidden?.FieldBounds is not null && hidden.FieldBounds == containerBounds,
            $"field {Show(hidden?.FieldBounds)}, container rectangle {Show(containerBounds)}");
        failed += Report("field of a 1 x 1 input proxy", $"field {Show(hidden?.FieldBounds)} (container {Show(containerBounds)})", proxy);

        // The tree walker itself: the parent of the 1 x 1 edit is the container, and the top of the tree
        // (the desktop, which has no parent) is a few levels up.
        List<string> walker = [];
        using (UiaElement? element = automation.ElementFromHandle(window.Proxy, out int hr))
        {
            using UiaElement? parent = element is null ? null : automation.GetParent(element);
            ElementSnapshot? snapshot = parent?.ReadSnapshot();
            Expect(walker, element is not null, $"IUIAutomation::ElementFromHandleBuildCache failed with 0x{hr:X8}");
            Expect(walker, snapshot is not null, "GetParentElementBuildCache gave no element with cached properties");
            Expect(walker, snapshot?.NativeWindowHandle == window.ProxyContainer,
                $"parent window 0x{snapshot?.NativeWindowHandle ?? 0:X}, container 0x{window.ProxyContainer:X}");

            int levelsUp = 0;
            UiaElement? current = element is null ? null : automation.GetParent(element);
            while (current is not null && levelsUp < 20)
            {
                levelsUp++;
                UiaElement? next = automation.GetParent(current);
                current.Dispose();
                current = next;
            }

            current?.Dispose();
            Expect(walker, levelsUp is > 1 and < 20, $"the walk to the top of the tree took {levelsUp} levels");
            failed += Report(
                "tree walker parent",
                $"{(snapshot is null ? "none" : $"{UiaIds.ControlTypeName(snapshot.ControlTypeId)} 0x{snapshot.NativeWindowHandle:X}")}, top of the tree {levelsUp} levels up",
                walker);
        }

        // The walk up gives up after MaxEnclosingLevels levels, and stops at a top-level window (a Window
        // element or not), whose rectangle includes its title bar. The field is then unknown, also while
        // the keyboard focus is in a window of the same process: its client area does not stand in.
        List<string> levels = [];
        ScreenRect? deepContainer = Win32Focus.BoundsOf(window.DeepContainer);
        FocusEvaluation? deep = Evaluate(automation, ownFocus, window.DeepProxy, levels);
        FocusEvaluation? tooDeep = Evaluate(automation, ownFocus, window.TooDeepProxy, levels);
        Expect(levels, window.DeepProxy != 0 && window.TooDeepProxy != 0, "the nested 1 x 1 edits could not be created");
        Expect(levels, deep?.FieldBounds is not null && deep.FieldBounds == deepContainer,
            $"field {Show(deep?.FieldBounds)} {FocusEvaluator.MaxEnclosingLevels} levels below the container {Show(deepContainer)}");
        Expect(levels, tooDeep is { IsEditable: true, FieldBounds: null },
            $"field {Show(tooDeep?.FieldBounds)} {FocusEvaluator.MaxEnclosingLevels + 1} levels below the container");
        failed += Report("walk up: level limit", $"{FocusEvaluator.MaxEnclosingLevels} up {Show(deep?.FieldBounds)}, one more {Show(tooDeep?.FieldBounds)}", levels);

        List<string> top = [];
        FocusEvaluation? inStatic = Evaluate(automation, ownFocus, window.TopLevelProxy, top);
        FocusEvaluation? inWindow = Evaluate(automation, ownFocus, window.WindowProxy, top);
        Expect(top, window.TopLevelProxy != 0 && window.WindowProxy != 0, "the 1 x 1 edits in top-level windows could not be created");
        Expect(top, inStatic is { IsEditable: true, FieldBounds: null }, $"field {Show(inStatic?.FieldBounds)} in a top-level static window with a title bar");
        Expect(top, inWindow is { IsEditable: true, FieldBounds: null }, $"field {Show(inWindow?.FieldBounds)} in a top-level window element");
        failed += Report("walk up: stops at top-level windows", $"static window {Show(inStatic?.FieldBounds)}, window element {Show(inWindow?.FieldBounds)}", top);

        // The client area of a window with a title bar leaves the title bar out.
        List<string> client = [];
        ScreenRect? outer = Win32Focus.BoundsOf(window.Captioned);
        ScreenRect? inner = Win32Focus.ClientBoundsOf(window.Captioned);
        bool sized = User32.GetClientRect(window.Captioned, out RECT clientRect);
        Expect(client, outer is not null && inner is not null && sized, "no window or client rectangle");
        if (outer is { } o && inner is { } i)
        {
            Expect(client, i.X >= o.X && i.Y > o.Y && i.X + i.Width <= o.X + o.Width && i.Y + i.Height <= o.Y + o.Height,
                $"client area {Show(inner)} does not lie below the title bar inside the window {Show(outer)}");
            Expect(client, i.Width == clientRect.Right - clientRect.Left && i.Height == clientRect.Bottom - clientRect.Top,
                $"client area {Show(inner)} does not have the size GetClientRect gives ({clientRect.Right - clientRect.Left}x{clientRect.Bottom - clientRect.Top})");
        }

        Expect(client, Win32Focus.ClientBoundsOf(0) is null, "a client area for window 0");
        failed += Report("client area of a window with a title bar", $"window {Show(outer)}, client area {Show(inner)}", client);

        // A window that only shows a system caret and tells UI Automation nothing: its client area is the field.
        List<string> caret = [];
        GuiFocus caretFocus = captionedFocus with { CaretWindow = window.Captioned, CaretBounds = new ScreenRect(-19990, -20990, 1, 16) };
        FocusEvaluator caretEvaluator = new(new WindowFilter { IgnoreOwnProcess = false }, automation.GetParent, () => true, guiFocus: () => caretFocus);
        FocusEvaluation stand = caretEvaluator.Evaluate(null);
        stand.Element?.Dispose();
        Expect(caret, stand.Info?.ControlType == FocusEvaluator.CaretControlType, $"evaluated as {stand.Description}");
        Expect(caret, stand.FieldBounds is not null && stand.FieldBounds == inner, $"field {Show(stand.FieldBounds)}, client area {Show(inner)}");
        failed += Report("field of a window with only a system caret", $"field {Show(stand.FieldBounds)}", caret);

        // The application goes away while the walk up is still to come: UI Automation finds no parent and
        // the field is unknown, not the client area of the window with keyboard focus.
        List<string> gone = [];
        Expect(gone, window.GoneProxy != 0, "the 1 x 1 edit could not be created");
        UiaElement? orphan = window.GoneProxy == 0 ? null : automation.ElementFromHandle(window.GoneProxy, out _);
        Expect(gone, orphan is not null, "no element for the 1 x 1 edit");
        NativeMethods.SendMessageW(window.GoneContainer, NativeMethods.WM_CLOSE, 0, 0);
        Expect(gone, !User32.IsWindow(window.GoneContainer), "the container was not destroyed");
        FocusEvaluation? orphaned = orphan is null ? null : ownFocus.Evaluate(orphan);
        orphaned?.Element?.Dispose();
        Expect(gone, orphaned is { IsEditable: true, FieldBounds: null }, $"field {Show(orphaned?.FieldBounds)} after the container was destroyed");
        failed += Report("walk up: the container is gone", $"field {Show(orphaned?.FieldBounds)}", gone);
        return failed;
    }

    /// <summary>
    /// The window a tap goes to (Win32Focus.RootAt), the margin a tap may land beside a field
    /// (Win32Focus.FieldMargin), and when a tapped window gave way to the field's window
    /// (Win32Focus.TappedWindowGaveWay).
    /// </summary>
    private static int CheckWindows(ControlWindow window)
    {
        List<string> problems = [];
        ScreenRect? edit = Win32Focus.BoundsOf(window.Handles[0]);
        ScreenPoint onEdit = edit is { } e ? new ScreenPoint(e.X + (e.Width / 2), e.Y + (e.Height / 2)) : default;
        nint overChild = edit is null ? 0 : Win32Focus.RootAt(onEdit);
        Expect(problems, overChild == window.Root, $"the window over an edit is 0x{overChild:X}, not its top-level window 0x{window.Root:X}");

        ScreenRect? popup = Win32Focus.BoundsOf(window.FragmentPopup);
        nint overPopup = popup is { } p ? Win32Focus.RootAt(new ScreenPoint(p.X + 5, p.Y + 5)) : 0;
        Expect(problems, window.FragmentPopup != 0 && overPopup == window.FragmentPopup,
            $"the window over a pop-up is 0x{overPopup:X}, not the pop-up 0x{window.FragmentPopup:X} (its owner is 0x{window.Root:X})");

        ScreenPoint origin = new(0, 0);
        nint primary = User32.MonitorFromPoint(new POINT(0, 0), NativeMethods.MONITOR_DEFAULTTOPRIMARY);
        uint dpi = primary != 0 && Shcore.GetDpiForMonitor(primary, Shcore.MDT_EFFECTIVE_DPI, out uint dpiX, out _) >= 0 ? dpiX : 0;
        int margin = Win32Focus.FieldMargin(origin);
        Expect(problems, dpi > 0, "no DPI for the primary monitor");
        Expect(problems, margin >= 12 && margin == (int)(12 * dpi / 96), $"field margin {margin} pixels at {dpi} DPI");
        int failed = Report("window under a tap, field margin", $"over an edit 0x{overChild:X}, over a pop-up 0x{overPopup:X}, margin {margin} px at {dpi} DPI", problems);

        // A tapped window gave way to the field's window only when it is cloaked (as Start is when it hands
        // over to Search) and the field's window now lies at the place of the tap. The window with a title
        // bar stands in for the tapped window; cloaking it shows nothing and changes nothing else.
        List<string> gaveWay = [];
        bool visible = Win32Focus.TappedWindowGaveWay(window.Captioned, onEdit, window.Root);
        int cloak = NativeMethods.DwmSetWindowAttribute(window.Captioned, NativeMethods.DWMWA_CLOAK, 1, sizeof(int));
        bool cloaked = Win32Focus.IsCloaked(window.Captioned);
        bool sameWindow = Win32Focus.TappedWindowGaveWay(window.Captioned, onEdit, window.Root);
        bool otherWindow = Win32Focus.TappedWindowGaveWay(window.Captioned, onEdit, window.FragmentPopup);
        bool gone = Win32Focus.TappedWindowGaveWay(window.GoneContainer, onEdit, window.Root);
        NativeMethods.DwmSetWindowAttribute(window.Captioned, NativeMethods.DWMWA_CLOAK, 0, sizeof(int));
        Expect(gaveWay, !visible, "a window that is not cloaked gave way");
        Expect(gaveWay, cloak >= 0 && cloaked, $"the window could not be cloaked (0x{cloak:X8}) or does not count as cloaked");
        Expect(gaveWay, sameWindow, "a cloaked window did not give way to the window at the place of the tap");
        Expect(gaveWay, !otherWindow, "a cloaked window gave way to a window that does not lie at the place of the tap");
        Expect(gaveWay, !gone, "a destroyed window gave way");
        failed += Report(
            "tapped window gave way",
            $"not cloaked {visible}, cloaked {sameWindow}, cloaked but another window there {otherWindow}, destroyed {gone}",
            gaveWay);
        return failed;
    }

    /// <summary>
    /// An edit without a window of its own in a pop-up window that does not take the Win32 focus (like a
    /// TextBox in a WPF Popup): when the tap went to the pop-up, FocusEvaluation.FieldRootWindow is the
    /// pop-up, found by walking up the UI Automation tree; RootWindow stays the owner with the Win32 focus.
    /// </summary>
    private static int CheckFieldInPopup(UiaAutomation automation, ControlWindow window)
    {
        List<string> problems = [];
        uint ownProcess = (uint)Environment.ProcessId;
        GuiFocus ownerFocus = new(window.Root, window.Root, ownProcess, 0, null);
        nint tapped = window.FragmentPopup;
        FocusEvaluator evaluator = new(
            new WindowFilter { IgnoreOwnProcess = false }, automation.GetParent, () => true, () => tapped, () => ownerFocus);

        ElementSnapshot? snapshot;
        using (UiaElement? edit = FragmentEdit(automation, window, problems))
        {
            snapshot = edit?.ReadSnapshot();
        }

        Expect(problems, snapshot is { ControlTypeId: UiaIds.Edit, NativeWindowHandle: 0 },
            $"the pop-up's child is {(snapshot is null ? "missing" : $"{UiaIds.ControlTypeName(snapshot.ControlTypeId)} with window 0x{snapshot.NativeWindowHandle:X}")}");
        Expect(problems, snapshot?.Bounds == window.FragmentEditBounds, $"its rectangle {Show(snapshot?.Bounds)}, expected {Show(window.FragmentEditBounds)}");

        FocusEvaluation? inPopup = EvaluateFragment(automation, window, evaluator, problems);
        Expect(problems, inPopup is { IsEditable: true }, $"evaluated as {inPopup?.Description}");
        Expect(problems, inPopup?.RootWindow == window.Root, $"RootWindow 0x{inPopup?.RootWindow ?? 0:X}, the owner is 0x{window.Root:X}");
        Expect(problems, inPopup?.FieldRootWindow == window.FragmentPopup,
            $"FieldRootWindow 0x{inPopup?.FieldRootWindow ?? 0:X}, the pop-up is 0x{window.FragmentPopup:X}");
        Expect(problems, inPopup?.FieldBounds == window.FragmentEditBounds, $"field {Show(inPopup?.FieldBounds)}");

        // A tap on the owner itself, or none: no walk, no field window.
        tapped = window.Root;
        FocusEvaluation? onOwner = EvaluateFragment(automation, window, evaluator, problems);
        tapped = 0;
        FocusEvaluation? noTap = EvaluateFragment(automation, window, evaluator, problems);
        Expect(problems, onOwner is { FieldRootWindow: 0 } && noTap is { FieldRootWindow: 0 },
            $"FieldRootWindow 0x{onOwner?.FieldRootWindow ?? 0:X} after a tap on the owner, 0x{noTap?.FieldRootWindow ?? 0:X} without a tap");

        // The edit hosted by a child window inside a pop-up: the field's window is the pop-up (the top-level
        // window of the child window that holds it), not the child window.
        tapped = window.ChildFragmentPopup;
        FocusEvaluation? inChild = null;
        if (window.ChildFragmentHost == 0)
        {
            problems.Add("the pop-up with a child window could not be created");
        }
        else
        {
            using UiaElement? host = automation.ElementFromHandle(window.ChildFragmentHost, out int hr);
            UiaElement? childEdit = host is null ? null : automation.GetFirstChild(host); // the evaluation takes it over
            Expect(problems, childEdit is not null, $"no edit in the child window (0x{hr:X8})");
            inChild = childEdit is null ? null : evaluator.Evaluate(childEdit);
            inChild?.Element?.Dispose();
        }

        tapped = 0;
        Expect(problems, inChild?.FieldRootWindow == window.ChildFragmentPopup,
            $"in a child window: FieldRootWindow 0x{inChild?.FieldRootWindow ?? 0:X}, the pop-up is 0x{window.ChildFragmentPopup:X} (the child window 0x{window.ChildFragmentHost:X})");

        return Report(
            "field in a pop-up without the Win32 focus",
            $"RootWindow 0x{inPopup?.RootWindow ?? 0:X}, FieldRootWindow 0x{inPopup?.FieldRootWindow ?? 0:X} (pop-up 0x{window.FragmentPopup:X}), field {Show(inPopup?.FieldBounds)}",
            problems);
    }

    /// <summary>The edit element inside the pop-up of <paramref name="window"/>, or null.</summary>
    private static UiaElement? FragmentEdit(UiaAutomation automation, ControlWindow window, List<string> problems)
    {
        if (window.FragmentPopup == 0)
        {
            problems.Add("the pop-up could not be created");
            return null;
        }

        using UiaElement? popup = automation.ElementFromHandle(window.FragmentPopup, out int hr);
        if (popup is null)
        {
            problems.Add($"IUIAutomation::ElementFromHandleBuildCache failed with 0x{hr:X8} for the pop-up");
            return null;
        }

        return automation.GetFirstChild(popup);
    }

    /// <summary>Evaluates the edit element inside the pop-up; releases the element. Null when there is none.</summary>
    private static FocusEvaluation? EvaluateFragment(UiaAutomation automation, ControlWindow window, FocusEvaluator evaluator, List<string> problems)
    {
        UiaElement? edit = FragmentEdit(automation, window, problems);
        if (edit is null)
        {
            return null;
        }

        FocusEvaluation evaluation = evaluator.Evaluate(edit);
        evaluation.Element?.Dispose();
        return evaluation;
    }

    /// <summary>Evaluates the element of a window; releases the element. Null when there is none.</summary>
    private static FocusEvaluation? Evaluate(UiaAutomation automation, FocusEvaluator evaluator, nint hwnd, List<string> problems)
    {
        if (hwnd == 0)
        {
            return null;
        }

        UiaElement? element = automation.ElementFromHandle(hwnd, out int hr);
        if (element is null)
        {
            problems.Add($"IUIAutomation::ElementFromHandleBuildCache failed with 0x{hr:X8}");
            return null;
        }

        FocusEvaluation evaluation = evaluator.Evaluate(element);
        evaluation.Element?.Dispose();
        return evaluation;
    }

    private static int Report(string label, string detail, List<string> problems)
    {
        Console.WriteLine($"{(problems.Count == 0 ? "PASS" : "FAIL")}  {label}: {detail}");
        foreach (string problem in problems)
        {
            Console.WriteLine($"        {problem}");
        }

        return problems.Count == 0 ? 0 : 1;
    }

    private static void Expect(List<string> problems, bool condition, string problem)
    {
        if (!condition)
        {
            problems.Add(problem);
        }
    }

    private static string Show(ScreenRect? rect) => rect is { } r ? $"({r.X},{r.Y} {r.Width}x{r.Height})" : "none";

    private static string Show(bool? value) => value?.ToString() ?? "null";

    /// <summary>A control to create and what the evaluator should make of it.</summary>
    /// <param name="Label">The name printed for the check.</param>
    /// <param name="ClassName">The Win32 window class.</param>
    /// <param name="Style">The window style besides WS_CHILD and WS_VISIBLE.</param>
    /// <param name="Text">The window text.</param>
    /// <param name="Height">The height in pixels (for combo boxes including the drop-down list).</param>
    /// <param name="Editable">Whether the evaluator must report editable text.</param>
    private sealed record ControlSpec(string Label, string ClassName, uint Style, string Text, int Height, bool Editable)
    {
        /// <summary>Whether the control is a password field.</summary>
        public bool Password { get; init; }

        /// <summary>What the text pattern must say about read-only text, when it must say anything.</summary>
        public bool? TextReadOnly { get; init; }

        /// <summary>Whether the control type must keep the keyboard open, when it matters.</summary>
        public bool? KeepsOpen { get; init; }

        /// <summary>Check the edit window inside the control instead of the control itself.</summary>
        public bool InnerEdit { get; init; }
    }

    /// <summary>
    /// The test controls in a non-activating tool window far off screen, created by and pumped on a
    /// thread of their own so that UI Automation calls from the checking thread get answered.
    /// </summary>
    private sealed class ControlWindow : IDisposable
    {
        private const int Left = -20000;
        private const int Top = -20000;
        private const int Width = 360;
        private const int Margin = 8;
        private const int ContainerHeight = 60;

        private readonly ControlSpec[] _specs;
        private readonly Thread _thread;
        private readonly ManualResetEventSlim _ready = new();
        private uint _threadId;
        private bool _disposed;

        public ControlWindow(ControlSpec[] specs)
        {
            _specs = specs;
            Handles = new nint[specs.Length];
            _thread = new Thread(Run) { IsBackground = true, Name = "FocusProbe test controls" };
            _thread.Start();
            _ready.Wait(TimeSpan.FromSeconds(5));
        }

        /// <summary>The top-level window, or 0 when it could not be created.</summary>
        public nint Root { get; private set; }

        /// <summary>The controls, in the order of the specifications; 0 for a control that could not be created.</summary>
        public nint[] Handles { get; }

        /// <summary>A static control that holds <see cref="Proxy"/>, below the controls; 0 when it could not be created.</summary>
        public nint ProxyContainer { get; private set; }

        /// <summary>A 1 x 1 edit inside <see cref="ProxyContainer"/>, like the hidden text area of a code editor; or 0.</summary>
        public nint Proxy { get; private set; }

        /// <summary>A second off-screen, never activated top-level window, with a title bar; or 0.</summary>
        public nint Captioned { get; private set; }

        /// <summary>A static control with a 1 x 1 edit <see cref="FocusEvaluator.MaxEnclosingLevels"/> levels down (<see cref="DeepProxy"/>); or 0.</summary>
        public nint DeepContainer { get; private set; }

        /// <summary>The 1 x 1 edit in <see cref="DeepContainer"/>, under zero-size static controls; or 0.</summary>
        public nint DeepProxy { get; private set; }

        /// <summary>Like <see cref="DeepProxy"/>, one level further down from its container; or 0.</summary>
        public nint TooDeepProxy { get; private set; }

        /// <summary>A 1 x 1 edit right in <see cref="Captioned"/> (a top-level static window); or 0.</summary>
        public nint TopLevelProxy { get; private set; }

        /// <summary>A 1 x 1 edit right in a top-level window of a class of its own, which UI Automation calls a window; or 0.</summary>
        public nint WindowProxy { get; private set; }

        /// <summary>A static control holding <see cref="GoneProxy"/>, which the check destroys; or 0.</summary>
        public nint GoneContainer { get; private set; }

        /// <summary>A 1 x 1 edit inside <see cref="GoneContainer"/>; or 0.</summary>
        public nint GoneProxy { get; private set; }

        /// <summary>
        /// A pop-up window owned by <see cref="Root"/> that does not take the focus, hosting an Edit element without
        /// a window of its own at <see cref="FragmentEditBounds"/> (<see cref="FragmentHost"/>); or 0.
        /// </summary>
        public nint FragmentPopup { get; private set; }

        /// <summary>Where the edit element of <see cref="FragmentPopup"/> lies.</summary>
        public ScreenRect FragmentEditBounds { get; } = new(Left + 10, Top - 3000 + 10, 200, 24);

        /// <summary>
        /// A second pop-up owned by <see cref="Root"/> that does not take the focus, holding a child window
        /// (<see cref="ChildFragmentHost"/>) that hosts an Edit element without a window of its own; or 0.
        /// </summary>
        public nint ChildFragmentPopup { get; private set; }

        /// <summary>The child window inside <see cref="ChildFragmentPopup"/> that hosts the edit; or 0.</summary>
        public nint ChildFragmentHost { get; private set; }

        /// <summary>Where the edit element of <see cref="ChildFragmentHost"/> lies.</summary>
        public ScreenRect ChildFragmentEditBounds { get; } = new(Left + 10, Top - 4000 + 10, 200, 24);

        private nint WindowTop { get; set; }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_threadId != 0)
            {
                NativeMethods.PostThreadMessageW(_threadId, NativeMethods.WM_QUIT, 0, 0);
            }

            if (_thread.Join(TimeSpan.FromSeconds(2)))
            {
                _ready.Dispose();
            }
        }

        private void Run()
        {
            try
            {
                _threadId = NativeMethods.GetCurrentThreadId();
                int height = Margin + _specs.Sum(spec => Math.Min(spec.Height, 60) + Margin) + (4 * (ContainerHeight + Margin));
                Root = NativeMethods.CreateWindowExW(
                    NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOOLWINDOW, "STATIC", "FocusProbe UI Automation check",
                    NativeMethods.WS_POPUP, Left, Top, Width, height, 0, 0, 0, 0);
                if (Root != 0)
                {
                    int y = Margin;
                    for (int i = 0; i < _specs.Length; i++)
                    {
                        ControlSpec spec = _specs[i];
                        Handles[i] = NativeMethods.CreateWindowExW(
                            0, spec.ClassName, spec.Text, NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | spec.Style,
                            Margin, y, Width - (2 * Margin), spec.Height, Root, 100 + i, 0, 0);
                        y += Math.Min(spec.Height, 60) + Margin;
                    }

                    ProxyContainer = NativeMethods.CreateWindowExW(
                        0, "STATIC", "editor", NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE,
                        Margin, y, Width - (2 * Margin), ContainerHeight, Root, 200, 0, 0);
                    if (ProxyContainer != 0)
                    {
                        Proxy = NativeMethods.CreateWindowExW(
                            0, "EDIT", string.Empty, NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.ES_AUTOHSCROLL,
                            10, 10, 1, 1, ProxyContainer, 201, 0, 0);
                    }

                    y += ContainerHeight + Margin;
                    (DeepContainer, DeepProxy) = NestedProxy(Root, y, FocusEvaluator.MaxEnclosingLevels - 1, 300);
                    y += ContainerHeight + Margin;
                    (_, TooDeepProxy) = NestedProxy(Root, y, FocusEvaluator.MaxEnclosingLevels, 310);
                    y += ContainerHeight + Margin;
                    (GoneContainer, GoneProxy) = NestedProxy(Root, y, 0, 320);

                    // Visible like a real text field, but off screen and never activated.
                    NativeMethods.ShowWindow(Root, NativeMethods.SW_SHOWNA);

                    FragmentPopup = FragmentHost.Create(Root, new ScreenRect(Left, Top - 3000, 300, 100), FragmentEditBounds);
                    if (FragmentPopup != 0)
                    {
                        NativeMethods.ShowWindow(FragmentPopup, NativeMethods.SW_SHOWNA);
                    }

                    ChildFragmentPopup = NativeMethods.CreateWindowExW(
                        NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOOLWINDOW, "STATIC", "FocusProbe pop-up with a child window",
                        NativeMethods.WS_POPUP, Left, Top - 4000, 300, 100, Root, 0, 0, 0);
                    if (ChildFragmentPopup != 0)
                    {
                        ChildFragmentHost = FragmentHost.Create(ChildFragmentPopup, new ScreenRect(0, 0, 300, 100), ChildFragmentEditBounds, child: true);
                        NativeMethods.ShowWindow(ChildFragmentPopup, NativeMethods.SW_SHOWNA);
                    }
                }

                Captioned = NativeMethods.CreateWindowExW(
                    NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOOLWINDOW, "STATIC", "FocusProbe title bar check",
                    NativeMethods.WS_POPUP | NativeMethods.WS_CAPTION, Left, Top - 1000, Width, 200, 0, 0, 0, 0);
                if (Captioned != 0)
                {
                    TopLevelProxy = Edit1x1(Captioned, 401);
                    NativeMethods.ShowWindow(Captioned, NativeMethods.SW_SHOWNA);
                }

                if (RegisterWindowClass())
                {
                    WindowTop = NativeMethods.CreateWindowExW(
                        NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOOLWINDOW, WindowClassName, "FocusProbe window element check",
                        NativeMethods.WS_POPUP | NativeMethods.WS_CAPTION, Left, Top - 2000, Width, 200, 0, 0, 0, 0);
                    if (WindowTop != 0)
                    {
                        WindowProxy = Edit1x1(WindowTop, 402);
                        NativeMethods.ShowWindow(WindowTop, NativeMethods.SW_SHOWNA);
                    }
                }
            }
            finally
            {
                _ready.Set();
            }

            if (Root == 0)
            {
                return;
            }

            while (NativeMethods.GetMessageW(out NativeMethods.MSG message, 0, 0, 0) > 0)
            {
                NativeMethods.DispatchMessageW(in message);
            }

            if (Captioned != 0)
            {
                NativeMethods.DestroyWindow(Captioned);
            }

            if (WindowTop != 0)
            {
                NativeMethods.DestroyWindow(WindowTop);
            }

            if (FragmentPopup != 0)
            {
                NativeMethods.DestroyWindow(FragmentPopup);
            }

            if (ChildFragmentPopup != 0)
            {
                NativeMethods.DestroyWindow(ChildFragmentPopup);
            }

            NativeMethods.DestroyWindow(Root);
        }

        private const string WindowClassName = "FocusProbeWindowElementCheck";

        /// <summary>A 1 x 1 edit at (10, 10) in <paramref name="parent"/>, like the hidden text area of a code editor; or 0.</summary>
        private static nint Edit1x1(nint parent, int id) =>
            NativeMethods.CreateWindowExW(
                0, "EDIT", string.Empty, NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.ES_AUTOHSCROLL,
                10, 10, 1, 1, parent, id, 0, 0);

        /// <summary>
        /// A static control at <paramref name="y"/> in <paramref name="parent"/>, with <paramref name="levels"/>
        /// nested static controls of no size in it and a 1 x 1 edit in the innermost: the edit is
        /// <paramref name="levels"/> + 1 levels below the container.
        /// </summary>
        private static (nint Container, nint Proxy) NestedProxy(nint parent, int y, int levels, int id)
        {
            nint container = NativeMethods.CreateWindowExW(
                0, "STATIC", "editor", NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE,
                Margin, y, Width - (2 * Margin), ContainerHeight, parent, id, 0, 0);
            nint inner = container;
            for (int i = 0; inner != 0 && i < levels; i++)
            {
                inner = NativeMethods.CreateWindowExW(
                    0, "STATIC", string.Empty, NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE, 5, 5, 0, 0, inner, id + 1 + i, 0, 0);
            }

            return (container, inner == 0 ? 0 : Edit1x1(inner, id + 9));
        }

        /// <summary>Registers a window class of this process with the default window procedure; true when it exists.</summary>
        private static unsafe bool RegisterWindowClass()
        {
            nint defWindowProc = NativeLibrary.GetExport(NativeLibrary.Load("user32.dll"), "DefWindowProcW");
            fixed (char* name = WindowClassName)
            {
                WNDCLASSEXW windowClass = new() { cbSize = (uint)sizeof(WNDCLASSEXW), lpfnWndProc = defWindowProc, lpszClassName = name };
                const int ErrorClassAlreadyExists = 1410;
                return User32.RegisterClassExW(&windowClass) != 0 || Marshal.GetLastPInvokeError() == ErrorClassAlreadyExists;
            }
        }
    }
}
