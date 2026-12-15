namespace OnScreenKeyboard.FocusTracking.Internal;

/// <summary>
/// The verdict on what currently has keyboard focus. An evaluation may hold a UI Automation element;
/// whoever ends up owning the evaluation hands it to <see cref="IFocusEnvironment.Release"/>.
/// </summary>
internal sealed class FocusEvaluation
{
    /// <summary>The focus is in our own process or in a window the application registered: nothing to report.</summary>
    public bool IsIgnored { get; init; }

    /// <summary>
    /// The element does not claim keyboard focus and belongs to another process than the window with
    /// Win32 keyboard focus. Some providers (rich edit controls, for one) raise focus events for such
    /// elements; such an event is only a reason to look at the real focus.
    /// </summary>
    public bool IsUnconfirmed { get; init; }

    /// <summary>The focused element is editable text; <see cref="Info"/> is set.</summary>
    public bool IsEditable => Info is not null;

    /// <summary>The description handed to the application, with <see cref="TextFocusInfo.ByTouch"/> still false.</summary>
    public TextFocusInfo? Info { get; init; }

    /// <summary>Identifies the element: equal keys mean "the same text field as before".</summary>
    public string Key { get; init; } = string.Empty;

    /// <summary>The UI Automation control type id of the focused element, or 0 when UI Automation gave none.</summary>
    public int ControlTypeId { get; init; }

    /// <summary>The process that owns the focused element, or 0 when unknown.</summary>
    public uint ProcessId { get; init; }

    /// <summary>The executable name of <see cref="ProcessId"/> without extension; may be empty.</summary>
    public string ProcessName { get; init; } = string.Empty;

    /// <summary>
    /// The top-level window that contains the focus, or 0: that of the element's own window, else that of
    /// the window with Win32 keyboard focus, else the foreground window. This is what the application gets
    /// (<see cref="TextFocusInfo.WindowHandle"/>).
    /// </summary>
    public nint RootWindow { get; init; }

    /// <summary>
    /// The top-level window that really holds an element without a window of its own, found by walking up
    /// its UI Automation parents to the first one with a window; 0 when it was not looked up or not found.
    /// It differs from <see cref="RootWindow"/> for a field in a pop-up window that does not take the Win32
    /// focus (a WPF Popup): the focus stays on the owner window, but a tap on the field hits the pop-up.
    /// Only looked up while <see cref="FieldBounds"/> is worked out and the newest tap went to another
    /// top-level window than <see cref="RootWindow"/>.
    /// </summary>
    public nint FieldRootWindow { get; init; }

    /// <summary>The window that has Win32 keyboard focus in the foreground thread, or 0.</summary>
    public nint FocusWindow { get; init; }

    /// <summary>The rectangle a tap has to land in to count as "touched this element"; null when unknown.</summary>
    public ScreenRect? HitBounds { get; init; }

    /// <summary>
    /// The rectangle a tap has to land in while every tap must hit the field
    /// (<see cref="IFocusEnvironment.TapMustHitField"/>): the element itself; for an input proxy of (nearly)
    /// no size, the editor around it; for a window that stands in for the text field (a terminal, a window
    /// with only a system caret), its client area. Null when unknown: an element whose surroundings could
    /// not be read counts no tap. Also null whenever it is not worked out: while taps need not hit the field,
    /// and while no touch gesture is in progress or ended within <see cref="FocusThread.FieldBoundsPeriod"/>.
    /// </summary>
    public ScreenRect? FieldBounds { get; init; }

    /// <summary>The UI Automation element behind an editable evaluation, kept to ask later whether it still exists.</summary>
    public IDisposable? Element { get; init; }

    /// <summary>A one-line description for diagnostics; never contains element names or values.</summary>
    public string Description { get; init; } = string.Empty;
}

/// <summary>Whether the text field that had focus is still the place typing goes to.</summary>
internal enum TextLiveness
{
    /// <summary>Focus really left the text field.</summary>
    Lost,

    /// <summary>The text field still exists in the process that now has focus, so typing can go on.</summary>
    Active,

    /// <summary>Could not be determined right now (the application did not answer); ask again shortly.</summary>
    Unknown,
}

/// <summary>What <see cref="FocusStateMachine"/> needs from the outside world.</summary>
internal interface IFocusEnvironment
{
    /// <summary>How close in time a touch and a focus change must be to belong together.</summary>
    TimeSpan TouchWindow { get; }

    /// <summary>Whether a tap on an already focused field must land on the field to count as touching it.</summary>
    bool RequireTapInsideElement { get; }

    /// <summary>
    /// Whether every tap that counts as touching a field must land on <see cref="FocusEvaluation.FieldBounds"/>
    /// (with a margin of 12 device-independent pixels) and go to the top-level window that holds the field,
    /// also a tap that moves focus into the field. A field whose place is unknown counts no tap. A tap whose
    /// position is unknown counts only on a field that had focus before the tap began.
    /// </summary>
    bool TapMustHitField { get; }

    /// <summary>The most recent gestures, newest first, including one in progress.</summary>
    IReadOnlyList<TouchGesture> RecentGestures { get; }

    /// <summary>
    /// Whether the top-level window a tap went to (<paramref name="tappedRoot"/>) has given way to the window
    /// that holds the field (<paramref name="fieldRoot"/>) at <paramref name="place"/>: it still exists but is
    /// cloaked now, and the field's window lies at that place. Start does this when its search box hands over
    /// to the box of the Search window; it is asked only for fields of the Search window, because shell
    /// windows also cloak themselves when they close. Answered without sending messages to other threads.
    /// </summary>
    bool TappedWindowGaveWay(nint tappedRoot, ScreenPoint place, nint fieldRoot);

    /// <summary>Asks the system what has keyboard focus right now. Never returns null and never throws.</summary>
    FocusEvaluation QueryFocus();

    /// <summary>
    /// Decides whether <paramref name="text"/> can still receive typing although focus moved to
    /// <paramref name="current"/>, which is not editable.
    /// </summary>
    TextLiveness IsTextStillActive(FocusEvaluation text, FocusEvaluation current);

    /// <summary>Releases the resources of an evaluation that is no longer needed.</summary>
    void Release(FocusEvaluation evaluation);

    /// <summary>Reports that focus entered editable text.</summary>
    void RaiseGained(TextFocusInfo info);

    /// <summary>Reports that the user touched editable text.</summary>
    void RaiseTouched(TextFocusInfo info);

    /// <summary>
    /// Reports, after the gesture ended, that a touch moved focus into editable text without touching it
    /// (<see cref="TextFocusWatcher.TextFieldBroughtForward"/>).
    /// </summary>
    void RaiseBroughtForward(TextFocusInfo info);

    /// <summary>Reports that focus left editable text.</summary>
    void RaiseLost();
}
