namespace OnScreenKeyboard.FocusTracking;

/// <summary>Describes the editable text element that has keyboard focus in another process.</summary>
/// <param name="WindowHandle">
/// The top-level window (HWND) that contains the element, or 0 when it could not be determined.
/// </param>
/// <param name="ProcessId">The process that owns the element.</param>
/// <param name="ProcessName">
/// The executable name of that process without extension (for example <c>notepad</c>), or an empty
/// string when the process could not be opened.
/// </param>
/// <param name="ControlType">
/// The UI Automation control type name (<c>Edit</c>, <c>Document</c>, <c>ComboBox</c>, <c>Group</c>, ...).
/// Two values do not come from UI Automation: <c>Caret</c> (a window without useful UI Automation data
/// that owns a system caret) and <c>Terminal</c> (a known terminal window without UI Automation data).
/// </param>
/// <param name="Name">The accessible name of the element (its label), at most 256 characters; may be empty.</param>
/// <param name="IsPassword">True for password boxes: the application should switch word prediction off.</param>
/// <param name="Bounds">
/// The bounding rectangle of the element in physical screen pixels, or null when the provider reports none.
/// </param>
/// <param name="ByTouch">
/// True when a touch or pen contact on a window other than the keyboard was in progress, or ended no
/// longer than <see cref="TextFocusWatcher.TouchWindow"/> before, when this state was detected.
/// </param>
public sealed record TextFocusInfo(
    nint WindowHandle,
    uint ProcessId,
    string ProcessName,
    string ControlType,
    string Name,
    bool IsPassword,
    ScreenRect? Bounds,
    bool ByTouch)
{
    /// <summary>The UI Automation class name of the element (for example <c>Edit</c>, <c>RichEditD2DPT</c>, <c>TermControl</c>); may be empty.</summary>
    public string ClassName { get; init; } = string.Empty;

    /// <summary>The UI Automation framework id (<c>Win32</c>, <c>WPF</c>, <c>XAML</c>, <c>Chrome</c>, ...); may be empty.</summary>
    public string FrameworkId { get; init; } = string.Empty;

    /// <summary>True when the element is a terminal or console (conhost, Windows Terminal, mintty, PuTTY, ConEmu).</summary>
    public bool IsTerminal { get; init; }

    /// <summary>
    /// The system caret of the focused window in physical screen pixels, when that window owns one
    /// (classic Win32 controls do; most modern frameworks do not).
    /// </summary>
    public ScreenRect? CaretBounds { get; init; }

    /// <summary>
    /// For <see cref="TextFocusWatcher.TextFieldTouched"/> and <see cref="TextFocusWatcher.TextFieldBroughtForward"/>:
    /// when the touch went down, as a <see cref="System.Diagnostics.Stopwatch.GetTimestamp"/> value; null for
    /// the other events. The event is raised a moment after the touch, so keys typed in between may already
    /// have gone to where the touch put the caret.
    /// </summary>
    public long? TouchTimestamp { get; init; }

    /// <summary>
    /// For <see cref="TextFocusWatcher.TextFocusGained"/>: when the watcher saw focus move, as a
    /// <see cref="System.Diagnostics.Stopwatch.GetTimestamp"/> value: the arrival of the focus event,
    /// the touch that moved focus, or, for a field found without an event of its own, the latest
    /// event before it. Null for the field that had focus when the watcher started. Focus really
    /// moved somewhat earlier (a focus event takes a moment to arrive), and keys typed since then
    /// went to the new field.
    /// </summary>
    public long? FocusTimestamp { get; init; }
}
