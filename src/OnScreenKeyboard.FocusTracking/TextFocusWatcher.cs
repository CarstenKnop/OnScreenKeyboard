using OnScreenKeyboard.FocusTracking.Internal;

namespace OnScreenKeyboard.FocusTracking;

/// <summary>
/// Tells when the user touches an editable text field in another application, so that an on-screen
/// keyboard can show itself, and when keyboard focus leaves editable text. Does not depend on the
/// Windows touch keyboard (TabTip, TextInputHost).
/// </summary>
/// <remarks>
/// <para>
/// Touch: Raw Input of every touch screen and pen (HID usage page 0x0D, usages 0x04 and 0x02) with
/// RIDEV_INPUTSINK on a message-only window of the watcher, so contacts are seen while other
/// applications have the focus. No hook is installed; no input is delayed or swallowed.
/// </para>
/// <para>
/// Focus: UI Automation focus-changed events (IUIAutomation, CUIAutomation8) on a multithreaded
/// apartment thread of the watcher. For windows that tell UI Automation nothing useful, known terminal
/// window classes and the system caret of the focused window (GetGUIThreadInfo) count as editable text.
/// A focus event for an element that does not have keyboard focus (some providers raise such events)
/// only makes the watcher look at the real focus.
/// </para>
/// <para>
/// Threading: all events are raised on background threads of the watcher, one at a time, never
/// concurrently and never after <see cref="Stop"/> has returned. Marshal them to the UI thread without
/// waiting (for example Dispatcher.BeginInvoke); a handler that blocks on a thread that calls
/// <see cref="Stop"/> delays Stop by up to a quarter of a second. Exceptions thrown by handlers are
/// caught and reported through <see cref="DiagnosticMessage"/>.
/// </para>
/// <para>
/// Use one started watcher per process: Raw Input registrations belong to the process. Bounds are in
/// physical pixels when the process is per-monitor DPI aware (v2), as the application manifest declares.
/// </para>
/// </remarks>
public sealed class TextFocusWatcher : IDisposable
{
    private static readonly TimeSpan DefaultTouchWindow = TimeSpan.FromMilliseconds(700);
    private static readonly TimeSpan MaxTouchWindow = TimeSpan.FromSeconds(10);

    /// <summary>How long Stop waits for the background threads to end.</summary>
    private static readonly TimeSpan StopBudget = TimeSpan.FromMilliseconds(900);

    private readonly object _gate = new();
    private readonly WindowFilter _filter = new();
    private long _touchWindowTicks = DefaultTouchWindow.Ticks;
    private volatile bool _requireTapInsideElement = true;
    private volatile bool _tapMustHitField;
    private volatile bool _isTextFocused;
    private WatcherSession? _session;
    private bool _disposed;

    /// <summary>Creates a watcher. May be called on any thread; nothing runs before <see cref="Start"/>.</summary>
    public TextFocusWatcher()
    {
    }

    /// <summary>The user touched an editable text field: show the keyboard.</summary>
    /// <remarks>
    /// Raised when a tap (one contact that did not travel) on another window than the keyboard moved
    /// focus into editable text, or landed on the editable element that already had focus. With
    /// <see cref="TapMustHitField"/>, only when the tap landed on the field. Raised on a background
    /// thread; <see cref="TextFocusInfo.ByTouch"/> is always true.
    /// </remarks>
    public event Action<TextFocusInfo>? TextFieldTouched;

    /// <summary>
    /// A touch moved focus into an editable text field without touching it: a keyboard that is already open
    /// may follow the field. Only raised while <see cref="TapMustHitField"/> is set.
    /// </summary>
    /// <remarks>
    /// Raised once per gesture and field (a tap, a pan or any other touch on another window than the keyboard)
    /// that moved focus into editable text and raised no <see cref="TextFieldTouched"/>: a tap on a window's
    /// title bar or taskbar button, on a button that opens a window with a focused field, or a pan. Raised only
    /// after the gesture ended and no other touch is down, so that a window moved out of the keyboard's way
    /// does not move under a finger; at once when focus arrives after the lift. After a pan or a drag the
    /// field's bounds are read again at the lift, since the gesture may have moved it. The tap may still turn out to have hit
    /// the field when the watcher looks again shortly after it: <see cref="TextFieldTouched"/> then follows
    /// within a fraction of a second. Raised on a background thread; <see cref="TextFocusInfo.ByTouch"/> is
    /// always true.
    /// </remarks>
    public event Action<TextFocusInfo>? TextFieldBroughtForward;

    /// <summary>Keyboard focus entered editable text, by any means; <see cref="TextFocusInfo.ByTouch"/> tells which.</summary>
    /// <remarks>
    /// Raised once per element: moving from one text field to another raises it again, tapping the
    /// same field does not. Also raised shortly after <see cref="Start"/> when a text field already has
    /// focus, then with ByTouch false. Raised on a background thread.
    /// </remarks>
    public event Action<TextFocusInfo>? TextFocusGained;

    /// <summary>Keyboard focus moved to something that is not editable text.</summary>
    /// <remarks>
    /// Raised once focus has rested about 150 ms outside editable text, or about one second when it
    /// rests on an element the Windows touch keyboard stays open for (list, list item, menu, menu item,
    /// menu bar, tree, tree item, combo box, check box, radio button, scroll bar, toolbar). When a tap
    /// on the keyboard itself (an arrow or Tab key) moved focus to such an element and the text field
    /// still exists in the same process, as in a suggestion list, it is not raised until focus moves on.
    /// Focus moving to the keyboard or to another window of this process changes nothing. Raised on a
    /// background thread.
    /// </remarks>
    public event Action? TextFocusLost;

    /// <summary>A touch or pen contact went down on another window than the keyboard.</summary>
    /// <remarks>
    /// Such a contact may move the caret or select text without any focus change, so text typed before
    /// it may no longer be in front of the caret. Raised once per gesture (taps, drags, pinches), as
    /// soon as its place is known: at once when the device reports where the contact went down, else
    /// when the hidden cursor moves with it; not raised when the place cannot be seen. Raised on a
    /// background thread.
    /// </remarks>
    public event Action? TouchedElsewhere;

    /// <summary>One line of diagnostics (registration results, failures); raised on a background thread.</summary>
    public event Action<string>? DiagnosticMessage;

    /// <summary>Every focus evaluation, for the probe tool; raised on the focus thread.</summary>
    internal event Action<FocusTrace>? FocusTraced;

    /// <summary>Every finished touch gesture, for the probe tool; raised on the focus thread.</summary>
    internal event Action<TouchGesture>? GestureTraced;

    /// <summary>
    /// How close in time a touch and a focus change must be to count as "touched a text field":
    /// a contact in progress, or one that ended at most this long before the focus change.
    /// Default 700 ms; between zero and 10 seconds. May be changed while the watcher runs.
    /// </summary>
    public TimeSpan TouchWindow
    {
        get => TimeSpan.FromTicks(Interlocked.Read(ref _touchWindowTicks));
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, TimeSpan.Zero);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, MaxTouchWindow);
            Interlocked.Exchange(ref _touchWindowTicks, value.Ticks);
        }
    }

    /// <summary>
    /// Whether a tap on the text field that already has focus must land on the field (12 pixels of
    /// margin) to raise <see cref="TextFieldTouched"/>, so that a tap on a toolbar, an empty area or the
    /// title bar does not bring the keyboard back. Only applies when the tap position and a usable field
    /// rectangle are known: the hidden, (nearly) zero-size text areas of browser-based code editors and
    /// terminals accept a tap anywhere. A tap that moves focus into a field counts wherever it landed
    /// (labels move focus too). Default true.
    /// </summary>
    public bool RequireTapInsideElement
    {
        get => _requireTapInsideElement;
        set => _requireTapInsideElement = value;
    }

    /// <summary>
    /// Whether every tap that raises <see cref="TextFieldTouched"/> must land on the text field and go to the
    /// top-level window that holds it, also a tap that moves focus into a field. Without it such a tap counts
    /// wherever it landed, so a tap that only brings a window forward (its title bar, its taskbar button, a
    /// button that opens a window) counts when that window puts focus in a text field.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A tap may land up to 12 device-independent pixels beside the field (24 pixels at 200 %). A tap on
    /// another window lying over the field (a dialog, a menu, the taskbar) does not count. One exception:
    /// Start hands its search box over to the Search window, so a tap on Start counts for a field of the
    /// Search window when Start is cloaked by the time the tap is judged and the Search window lies at the
    /// tap. (Start and other shell windows also cloak themselves when they close, so other fields do not
    /// get this exception.) For a field in a pop-up window
    /// that does not take the keyboard focus (a WPF Popup), the pop-up is found with a few cross-process UI
    /// Automation calls.
    /// </para>
    /// <para>
    /// For a field of (nearly) no size, such as the hidden text area of a browser-based code editor or
    /// terminal, the nearest enclosing element with a size counts (found with a few cross-process UI
    /// Automation calls); when no such element can be read, the field is unknown and no tap counts. For a
    /// terminal or a window with only a system caret, the window's client area counts. A tap whose position
    /// is unknown counts only on a field that had focus before the tap began.
    /// </para>
    /// <para>
    /// A touch that moves focus into a field without touching it raises <see cref="TextFieldBroughtForward"/>
    /// instead, after the gesture ended. Overrides <see cref="RequireTapInsideElement"/> while set. Default
    /// false. May be changed while the watcher runs; a field that had focus before the change is judged anew
    /// at the next tap.
    /// </para>
    /// </remarks>
    public bool TapMustHitField
    {
        get => _tapMustHitField;
        set => _tapMustHitField = value;
    }

    /// <summary>Whether windows of this process are ignored like the windows passed to <see cref="IgnoreWindow"/>. Default true.</summary>
    public bool IgnoreOwnProcess
    {
        get => _filter.IgnoreOwnProcess;
        set => _filter.IgnoreOwnProcess = value;
    }

    /// <summary>The latest known state: true between <see cref="TextFocusGained"/> and <see cref="TextFocusLost"/>; false when stopped.</summary>
    public bool IsTextFocused => _isTextFocused;

    /// <summary>True between <see cref="Start"/> and <see cref="Stop"/>.</summary>
    public bool IsRunning
    {
        get
        {
            lock (_gate)
            {
                return _session is not null;
            }
        }
    }

    /// <summary>True when Raw Input for touch screens and pens is registered (shortly after <see cref="Start"/>).</summary>
    public bool IsTouchInputActive => CurrentSession?.Touch.State == WatcherComponentState.Running;

    /// <summary>True when the UI Automation focus-changed handler is registered (shortly after <see cref="Start"/>).</summary>
    public bool IsUIAutomationActive => CurrentSession?.Focus.State == WatcherComponentState.Running;

    /// <summary>What the last <see cref="Stop"/> found, for the probe tool.</summary>
    internal StopReport? LastStopReport { get; private set; }

    private WatcherSession? CurrentSession
    {
        get
        {
            lock (_gate)
            {
                return _session;
            }
        }
    }

    /// <summary>Lists the touch screens and pens Raw Input knows (GetRawInputDeviceList). For diagnostics; never throws.</summary>
    public static IReadOnlyList<TouchDeviceInfo> GetTouchDevices() => TouchDevices.Enumerate();

    /// <summary>
    /// Starts the background threads and returns at once; does nothing when already started.
    /// Registration results arrive through <see cref="DiagnosticMessage"/>.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The watcher was disposed.</exception>
    public void Start()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_session is not null)
            {
                return;
            }

            _session = new WatcherSession(this, _filter);

            // An application that exits without stopping the watcher still removes its UI Automation
            // handler, so that no callback runs into a runtime that is shutting down.
            AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
            _session.Start();
        }
    }

    /// <summary>
    /// Stops watching. Returns promptly (in under a second, also when an application does not answer
    /// UI Automation); no event is raised after it returns. May be called from an event handler.
    /// </summary>
    public void Stop()
    {
        WatcherSession? session;
        lock (_gate)
        {
            session = _session;
            _session = null;
            if (session is null)
            {
                return;
            }

            AppDomain.CurrentDomain.ProcessExit -= OnProcessExit;
        }

        LastStopReport = session.Stop(StopBudget);
        _isTextFocused = false;
    }

    /// <summary>
    /// Ignores a window: touches on it and focus inside it are not reported. Pass the keyboard's own
    /// window. Child windows of an ignored window are ignored too. May be called at any time.
    /// </summary>
    /// <param name="hwnd">The window handle; 0 is ignored.</param>
    public void IgnoreWindow(nint hwnd) => _filter.Add(hwnd);

    /// <summary>Undoes <see cref="IgnoreWindow"/>, for example before the window is destroyed.</summary>
    /// <param name="hwnd">The window handle.</param>
    public void RemoveIgnoredWindow(nint hwnd) => _filter.Remove(hwnd);

    /// <summary>Stops the watcher (see <see cref="Stop"/>); it cannot be started again.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
        }

        Stop();
    }

    /// <summary>Called by the session under its gate.</summary>
    internal void OnGained(TextFocusInfo info)
    {
        _isTextFocused = true;
        Invoke(TextFocusGained, info, nameof(TextFocusGained));
    }

    /// <summary>Called by the session under its gate.</summary>
    internal void OnTouched(TextFocusInfo info)
    {
        _isTextFocused = true;
        Invoke(TextFieldTouched, info, nameof(TextFieldTouched));
    }

    /// <summary>Called by the session under its gate.</summary>
    internal void OnBroughtForward(TextFocusInfo info) => Invoke(TextFieldBroughtForward, info, nameof(TextFieldBroughtForward));

    /// <summary>Called by the session under its gate.</summary>
    internal void OnLost()
    {
        _isTextFocused = false;
        Invoke(TextFocusLost, nameof(TextFocusLost));
    }

    /// <summary>Called by the session under its gate, on the touch thread.</summary>
    internal void OnTouchedElsewhere() => Invoke(TouchedElsewhere, nameof(TouchedElsewhere));

    /// <summary>Called by the session under its gate.</summary>
    internal void OnDiagnostic(string message)
    {
        foreach (Delegate handler in DiagnosticMessage?.GetInvocationList() ?? [])
        {
            try
            {
                ((Action<string>)handler)(message);
            }
            catch (Exception)
            {
                // A failing diagnostics handler has nowhere to report to.
            }
        }
    }

    /// <summary>Called by the session under its gate.</summary>
    internal void OnTrace(FocusTrace trace) => Invoke(FocusTraced, trace, nameof(FocusTraced));

    /// <summary>Called by the session under its gate.</summary>
    internal void OnGestureTrace(TouchGesture gesture) => Invoke(GestureTraced, gesture, nameof(GestureTraced));

    private void Invoke(Action? handlers, string eventName)
    {
        foreach (Delegate handler in handlers?.GetInvocationList() ?? [])
        {
            try
            {
                ((Action)handler)();
            }
            catch (Exception ex)
            {
                ReportHandlerFailure(eventName, ex);
            }
        }
    }

    private void Invoke<T>(Action<T>? handlers, T argument, string eventName)
    {
        foreach (Delegate handler in handlers?.GetInvocationList() ?? [])
        {
            try
            {
                ((Action<T>)handler)(argument);
            }
            catch (Exception ex)
            {
                ReportHandlerFailure(eventName, ex);
            }
        }
    }

    private void ReportHandlerFailure(string eventName, Exception ex) =>
        OnDiagnostic($"watcher: a {eventName} handler threw {ex.GetType().Name}: {ex.Message}");

    private void OnProcessExit(object? sender, EventArgs e) => Stop();
}
