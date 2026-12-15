namespace OnScreenKeyboard.FocusTracking.Internal;

/// <summary>
/// Decides whether the focused element is editable text: UI Automation first, then the Win32 focus
/// window (known terminal windows) and its system caret for windows that tell UI Automation nothing
/// useful. Used on the focus thread only; never throws for an element that disappeared.
/// </summary>
internal sealed class FocusEvaluator
{
    /// <summary>The control type reported for a window that owns a system caret but tells UI Automation nothing useful.</summary>
    public const string CaretControlType = "Caret";

    /// <summary>The control type reported for a known terminal window that tells UI Automation nothing useful.</summary>
    public const string TerminalControlType = "Terminal";

    /// <summary>Elements narrower or lower than this many pixels are input proxies, not places a tap can land on.</summary>
    internal const int MinHitTargetSize = 4;

    /// <summary>How many levels up from an input proxy the editor around it is looked for.</summary>
    internal const int MaxEnclosingLevels = 4;

    /// <summary>How many levels up from an element without a window of its own the window that holds it is looked for.</summary>
    internal const int MaxWindowLevels = 8;

    private const int MaxDescribedClassLength = 40;

    private readonly WindowFilter _filter;
    private readonly Func<UiaElement, UiaElement?>? _parentOf;
    private readonly Func<bool>? _fieldBoundsWanted;
    private readonly Func<nint>? _tappedRoot;
    private readonly Func<GuiFocus> _guiFocus;

    /// <summary>Creates the evaluator.</summary>
    /// <param name="filter">The windows to ignore.</param>
    /// <param name="parentOf">
    /// Returns the parent of an element with its properties cached, or null (a cross-process call). Only used
    /// while <see cref="FocusEvaluation.FieldBounds"/> is worked out: to find the editor around an input proxy,
    /// and the window that holds an element without a window of its own (<see cref="FocusEvaluation.FieldRootWindow"/>).
    /// </param>
    /// <param name="fieldBoundsWanted">
    /// Tells whether <see cref="FocusEvaluation.FieldBounds"/> is to be worked out now: while every tap must hit
    /// the field (<see cref="TextFocusWatcher.TapMustHitField"/>) and a tap may be judged against it.
    /// </param>
    /// <param name="tappedRoot">
    /// Returns the top-level window the newest tap went to (<see cref="TouchGesture.RootAtDown"/>) while
    /// <see cref="FocusEvaluation.FieldBounds"/> is wanted, else 0. When it differs from the top-level window of
    /// the Win32 focus, <see cref="FocusEvaluation.FieldRootWindow"/> is looked up.
    /// </param>
    /// <param name="guiFocus">Returns the Win32 focus state; by default <see cref="Win32Focus.Capture"/>. The probe tool sets its own.</param>
    public FocusEvaluator(
        WindowFilter filter,
        Func<UiaElement, UiaElement?>? parentOf = null,
        Func<bool>? fieldBoundsWanted = null,
        Func<nint>? tappedRoot = null,
        Func<GuiFocus>? guiFocus = null)
    {
        _filter = filter;
        _parentOf = parentOf;
        _fieldBoundsWanted = fieldBoundsWanted;
        _tappedRoot = tappedRoot;
        _guiFocus = guiFocus ?? Win32Focus.Capture;
    }

    /// <summary>Evaluates a focused element. Takes ownership of <paramref name="element"/>.</summary>
    /// <param name="element">The element from a focus event or from GetFocusedElement; null when UI Automation had none.</param>
    public FocusEvaluation Evaluate(UiaElement? element)
    {
        GuiFocus gui = _guiFocus();
        ElementSnapshot? snapshot = element?.ReadSnapshot();
        if (snapshot is null && element is not null)
        {
            element.Dispose();
            element = null;
        }

        nint elementWindow = snapshot?.NativeWindowHandle ?? 0;
        nint window = elementWindow != 0 ? elementWindow : gui.FocusWindow != 0 ? gui.FocusWindow : gui.Foreground;
        nint root = Win32Focus.RootOf(window);
        uint processId = snapshot is { ProcessId: not 0 } ? snapshot.ProcessId : Win32Focus.ProcessOf(window);
        string processName = Win32Focus.ProcessNameOf(processId);

        if (IsIgnored(snapshot, elementWindow, gui, processId))
        {
            element?.Dispose();
            return new FocusEvaluation
            {
                IsIgnored = true,
                ControlTypeId = snapshot?.ControlTypeId ?? 0,
                ProcessId = processId,
                ProcessName = processName,
                RootWindow = root,
                FocusWindow = gui.FocusWindow,
                Description = $"ignored: keyboard or own process ({Describe(snapshot, processName, processId)})",
            };
        }

        bool unconfirmed = snapshot is { HasKeyboardFocus: false } && gui.FocusWindow != 0 && gui.FocusProcessId != processId;
        TextClass textClass = snapshot is null ? TextClass.NotText : TextClassifier.Classify(snapshot);
        if (textClass == TextClass.EditableUnlessTextRangeReadOnly)
        {
            // The only cross-process call of an evaluation, and only for documents without a
            // ValuePattern (Firefox pages, Word, the console text area).
            textClass = element!.IsTextReadOnly() == true ? TextClass.ReadOnlyText : TextClass.Editable;
        }
        else if (textClass == TextClass.EditableIfEditChildWindow)
        {
            textClass = Win32Focus.HasEditChild(snapshot!.NativeWindowHandle) ? TextClass.Editable : TextClass.NotText;
        }

        // The Win32 focus only says something about the element when both belong to the same process
        // (a focus event can describe a window that already lost focus again).
        bool focusMatches = gui.FocusWindow != 0 && (snapshot is null || gui.FocusProcessId == processId);
        string focusClass = focusMatches ? Win32Focus.ClassNameOf(gui.FocusWindow) : string.Empty;
        bool terminalWindow = focusMatches
            && (TextClassifier.IsTerminalClass(focusClass)
                || TextClassifier.IsTerminalClass(Win32Focus.ClassNameOf(Win32Focus.RootOf(gui.FocusWindow))));
        bool generic = snapshot is null || TextClassifier.IsGeneric(snapshot);
        bool hasCaret = focusMatches && gui.HasCaretInFocusWindow;

        string? fallbackType = null;
        if (textClass != TextClass.Editable && terminalWindow)
        {
            // conhost, mintty, PuTTY, ConEmu: the whole window is the terminal, whatever its UI Automation says.
            textClass = TextClass.Editable;
            fallbackType = generic ? TerminalControlType : null;
        }
        else if (textClass == TextClass.NotText && generic && hasCaret)
        {
            textClass = TextClass.Editable;
            fallbackType = CaretControlType;
        }

        string controlType = fallbackType ?? (snapshot is null ? "Unknown" : UiaIds.ControlTypeName(snapshot.ControlTypeId));
        string description = Describe(snapshot, processName, processId, fallbackType);
        if (textClass != TextClass.Editable)
        {
            element?.Dispose();
            return new FocusEvaluation
            {
                IsUnconfirmed = unconfirmed,
                ControlTypeId = snapshot?.ControlTypeId ?? 0,
                ProcessId = processId,
                ProcessName = processName,
                RootWindow = root,
                FocusWindow = gui.FocusWindow,
                Description = description,
            };
        }

        ScreenRect? bounds = snapshot?.Bounds;
        if (fallbackType is not null || bounds is null)
        {
            bounds = (focusMatches ? Win32Focus.BoundsOf(gui.FocusWindow) : null) ?? bounds;
        }

        // Only while taps must hit the field and a tap may be judged: the walks up the tree make cross-process
        // calls. An element that stands in for a window (terminal, caret) has nothing to walk up from; its
        // window's client area is the field, and that window holds it.
        ScreenRect? fieldBounds = null;
        nint fieldRoot = 0;
        if (_fieldBoundsWanted?.Invoke() == true)
        {
            UiaElement? realElement = fallbackType is null ? element : null;
            fieldBounds = FieldTarget(realElement, fallbackType is null ? snapshot?.Bounds : null, processId, focusMatches ? gui.FocusWindow : 0);

            // A tap that went to another top-level window than the one with the Win32 focus may still have
            // hit the field: one in a pop-up window that does not take the Win32 focus (a WPF Popup).
            nint tappedRoot = _tappedRoot?.Invoke() ?? 0;
            if (realElement is not null && elementWindow == 0 && tappedRoot != 0 && tappedRoot != root
                && Win32Focus.ProcessOf(tappedRoot) == processId)
            {
                fieldRoot = WindowHolding(realElement, processId);
            }
        }

        string className = snapshot is { ClassName.Length: > 0 } ? snapshot.ClassName : focusClass;
        TextFocusInfo info = new(
            root,
            processId,
            processName,
            controlType,
            snapshot?.Name ?? string.Empty,
            snapshot?.IsPassword ?? false,
            bounds,
            ByTouch: false)
        {
            ClassName = className,
            FrameworkId = snapshot?.FrameworkId ?? string.Empty,
            IsTerminal = terminalWindow || TextClassifier.IsTerminalClass(className),
            CaretBounds = hasCaret ? gui.CaretBounds : null,
        };

        string key = fallbackType is null && snapshot is { RuntimeId.Length: > 0 }
            ? $"{processId}:{snapshot.RuntimeId}"
            : $"{processId}:{controlType}:{(elementWindow != 0 ? elementWindow : gui.FocusWindow):X}";

        return new FocusEvaluation
        {
            IsUnconfirmed = unconfirmed,
            Info = info,
            Key = key,
            ControlTypeId = snapshot?.ControlTypeId ?? 0,
            ProcessId = processId,
            ProcessName = processName,
            RootWindow = root,
            FieldRootWindow = fieldRoot,
            FocusWindow = gui.FocusWindow,
            HitBounds = HitTarget(bounds),
            FieldBounds = fieldBounds,
            Element = element,
            Description = description,
        };
    }

    /// <summary>
    /// Where a tap has to land while every tap must hit the field (<see cref="FocusEvaluation.FieldBounds"/>):
    /// the element's own rectangle; for an input proxy of (nearly) no size or an element without a
    /// rectangle, the nearest enclosing element that has one (the editor around a hidden text area). Null
    /// (unknown) when that walk up finds nothing: an unknown field counts no tap, which is better than the
    /// whole client area of a window that may draw its own title bar and tab strip inside it (Chromium,
    /// Electron). Only without an element, or for an element that stands in for a window (a terminal, a
    /// window with only a system caret), is the field the client area of the window with keyboard focus,
    /// which leaves out its title bar and borders.
    /// </summary>
    /// <param name="element">The focused element; null when there is none or it stands in for a window.</param>
    /// <param name="ownBounds">The element's own rectangle; null when it has none or stands in for a window.</param>
    /// <param name="processId">The process of the element: the walk up does not leave it.</param>
    /// <param name="focusWindow">The window with keyboard focus when it belongs to that process, else 0.</param>
    private ScreenRect? FieldTarget(UiaElement? element, ScreenRect? ownBounds, uint processId, nint focusWindow)
    {
        if (HitTarget(ownBounds) is { } own)
        {
            return own;
        }

        return element is not null
            ? EnclosingTarget(element, processId)
            : HitTarget(Win32Focus.ClientBoundsOf(focusWindow));
    }

    /// <summary>
    /// The rectangle of the nearest enclosing element that is big enough to tap (the editor around a
    /// hidden text area), or null. Stops at a window (a Window element, or any top-level window whatever
    /// UI Automation calls it: its rectangle includes the title bar), at another process, after
    /// <see cref="MaxEnclosingLevels"/> levels, and where the walk finds no parent (the application did not
    /// answer, or the element is gone: UI Automation reports no parent, not an error, for a destroyed
    /// window). Makes cross-process calls.
    /// </summary>
    private ScreenRect? EnclosingTarget(UiaElement element, uint processId)
    {
        if (_parentOf is null || processId == 0)
        {
            return null;
        }

        UiaElement? next = _parentOf(element);
        for (int level = 1; next is not null; level++)
        {
            using UiaElement current = next;
            ElementSnapshot? snapshot = current.ReadSnapshot();
            if (snapshot is null
                || snapshot.ProcessId != processId
                || snapshot.ControlTypeId == UiaIds.Window
                || Win32Focus.IsTopLevel(snapshot.NativeWindowHandle))
            {
                return null;
            }

            if (HitTarget(snapshot.Bounds) is { } target)
            {
                return target;
            }

            if (level >= MaxEnclosingLevels)
            {
                return null;
            }

            next = _parentOf(current);
        }

        return null;
    }

    /// <summary>
    /// The top-level window that holds an element without a window of its own
    /// (<see cref="FocusEvaluation.FieldRootWindow"/>): that of the nearest UI Automation ancestor that has a
    /// window. 0 when the walk meets another process, finds no parent, or goes up more than
    /// <see cref="MaxWindowLevels"/> levels. Makes cross-process calls.
    /// </summary>
    private nint WindowHolding(UiaElement element, uint processId)
    {
        if (_parentOf is null)
        {
            return 0;
        }

        UiaElement? next = _parentOf(element);
        for (int level = 1; next is not null; level++)
        {
            using UiaElement current = next;
            ElementSnapshot? snapshot = current.ReadSnapshot();
            if (snapshot is null || snapshot.ProcessId != processId)
            {
                return 0;
            }

            if (snapshot.NativeWindowHandle != 0)
            {
                return Win32Focus.RootOf(snapshot.NativeWindowHandle);
            }

            if (level >= MaxWindowLevels)
            {
                return 0;
            }

            next = _parentOf(current);
        }

        return 0;
    }

    /// <summary>
    /// The rectangle a tap has to land in to count as touching the element, or null when any tap
    /// counts. Code editors and terminal emulators in browsers and Electron take text through a hidden
    /// text area of (nearly) no size at the caret, which tells nothing about where the editor is.
    /// </summary>
    internal static ScreenRect? HitTarget(ScreenRect? bounds) =>
        bounds is { } rect && rect.Width >= MinHitTargetSize && rect.Height >= MinHitTargetSize ? rect : null;

    private bool IsIgnored(ElementSnapshot? snapshot, nint elementWindow, GuiFocus gui, uint processId)
    {
        if (_filter.IsIgnoredProcess(processId))
        {
            return true;
        }

        if (elementWindow != 0)
        {
            return _filter.IsIgnoredWindow(elementWindow);
        }

        // An element without a window of its own (XAML, WPF, Chromium content) is judged by the
        // window that has keyboard focus, when that belongs to the same process.
        nint focus = gui.FocusWindow != 0 ? gui.FocusWindow : gui.Foreground;
        return focus != 0
            && (snapshot is null || Win32Focus.ProcessOf(focus) == processId)
            && _filter.IsIgnoredWindow(focus);
    }

    private static string Describe(ElementSnapshot? snapshot, string processName, uint processId, string? fallbackType = null)
    {
        string process = processName.Length > 0 ? $"{processName} pid={processId}" : $"pid={processId}";
        if (snapshot is null)
        {
            return $"{fallbackType ?? "no UI Automation element"} in {process}";
        }

        string type = UiaIds.ControlTypeName(snapshot.ControlTypeId);
        string patterns = (snapshot.ValuePatternAvailable ? (snapshot.ValueIsReadOnly ? " value(read-only)" : " value") : string.Empty)
            + (snapshot.TextPatternAvailable ? " text" : string.Empty)
            + (snapshot.IsPassword ? " password" : string.Empty)
            + (!snapshot.IsEnabled ? " disabled" : string.Empty)
            + (!snapshot.IsKeyboardFocusable ? " not-focusable" : string.Empty)
            + (!snapshot.HasKeyboardFocus ? " unfocused" : string.Empty);
        string via = fallbackType is null ? string.Empty : $" -> {fallbackType}";

        // Chromium reports the HTML class attribute, which can run to hundreds of characters.
        string className = snapshot.ClassName.Length > MaxDescribedClassLength
            ? string.Concat(snapshot.ClassName.AsSpan(0, MaxDescribedClassLength), "...")
            : snapshot.ClassName;
        return $"{type} [{snapshot.FrameworkId}/{className}]{patterns}{via} in {process}";
    }
}
