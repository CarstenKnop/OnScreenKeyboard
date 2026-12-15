namespace OnScreenKeyboard.FocusTracking.Internal;

/// <summary>The UI Automation properties of the focused element that decide whether it is editable text.</summary>
internal sealed record ElementSnapshot
{
    public int ControlTypeId { get; init; }

    public bool IsKeyboardFocusable { get; init; }

    public bool HasKeyboardFocus { get; init; }

    public bool IsEnabled { get; init; }

    public bool IsPassword { get; init; }

    public nint NativeWindowHandle { get; init; }

    public uint ProcessId { get; init; }

    public string Name { get; init; } = string.Empty;

    public string ClassName { get; init; } = string.Empty;

    public string FrameworkId { get; init; } = string.Empty;

    public ScreenRect? Bounds { get; init; }

    public bool ValuePatternAvailable { get; init; }

    public bool ValueIsReadOnly { get; init; }

    public bool TextPatternAvailable { get; init; }

    public bool TextEditPatternAvailable { get; init; }

    /// <summary>The runtime id as text, or an empty string when the provider gave none.</summary>
    public string RuntimeId { get; init; } = string.Empty;
}

/// <summary>What the classifier concluded about an element.</summary>
internal enum TextClass
{
    /// <summary>Not a text element (button, list, pane, ...). A system caret in the window may still make it editable.</summary>
    NotText,

    /// <summary>A text element that cannot be edited. The caret fallback must not override this.</summary>
    ReadOnlyText,

    /// <summary>Editable text.</summary>
    Editable,

    /// <summary>
    /// A document without a ValuePattern but with a TextPattern: editable unless the text range at the
    /// caret says it is read-only, which takes a cross-process call to find out.
    /// </summary>
    EditableUnlessTextRangeReadOnly,

    /// <summary>
    /// A Win32 combo box with a writable value: editable only when it has an edit window inside.
    /// Drop-down lists (CBS_DROPDOWNLIST) report a writable value too, and their cached UI
    /// Automation properties are identical to those of an editable combo box.
    /// </summary>
    EditableIfEditChildWindow,
}

/// <summary>The rules that decide whether a focused UI Automation element is editable text. Pure logic, no I/O.</summary>
internal static class TextClassifier
{
    /// <summary>The UI Automation class name of the terminal control of Windows Terminal.</summary>
    public const string WindowsTerminalControlClass = "TermControl";

    /// <summary>The framework id Chromium (Chrome, Edge, Electron, WebView2) reports.</summary>
    public const string ChromiumFramework = "Chrome";

    private static readonly HashSet<string> s_terminalWindowClasses = new(StringComparer.Ordinal)
    {
        "ConsoleWindowClass",   // conhost
        "mintty",               // Git Bash, Cygwin, MSYS2
        "PuTTY",
        "VirtualConsoleClass",  // ConEmu
    };

    private static readonly HashSet<string> s_win32Frameworks = new(StringComparer.Ordinal) { string.Empty, "Win32", "WinForm" };

    /// <summary>True when a window class (or UI Automation class name) belongs to a terminal emulator.</summary>
    public static bool IsTerminalClass(string className) =>
        className == WindowsTerminalControlClass || s_terminalWindowClasses.Contains(className);

    /// <summary>
    /// True when UI Automation describes the element only as a generic Win32 container (pane, window,
    /// custom, group, or a document without text patterns): the window may draw its own text field,
    /// and a system caret in it is the better evidence. Frameworks with real UI Automation support
    /// (XAML, WPF, Chromium, DirectUI) never qualify, so a stray caret there cannot fake a text field.
    /// </summary>
    public static bool IsGeneric(ElementSnapshot element) =>
        s_win32Frameworks.Contains(element.FrameworkId)
        && (element.ControlTypeId is UiaIds.Pane or UiaIds.Window or UiaIds.Custom or UiaIds.Group
            || (element.ControlTypeId == UiaIds.Document && !element.ValuePatternAvailable && !element.TextPatternAvailable));

    /// <summary>Classifies the focused element.</summary>
    public static TextClass Classify(ElementSnapshot element)
    {
        // The element came from a focus event or from GetFocusedElement, so a provider that forgets
        // to set IsKeyboardFocusable but reports HasKeyboardFocus is still accepted.
        if (!element.IsEnabled || !(element.IsKeyboardFocusable || element.HasKeyboardFocus))
        {
            return TextClass.NotText;
        }

        if (IsTerminalClass(element.ClassName))
        {
            return TextClass.Editable;
        }

        bool writableValue = element.ValuePatternAvailable && !element.ValueIsReadOnly;
        bool readOnlyValue = element.ValuePatternAvailable && element.ValueIsReadOnly;
        bool textual = element.TextPatternAvailable || element.TextEditPatternAvailable;

        switch (element.ControlTypeId)
        {
            case UiaIds.Edit:
                // Deviation from "every Edit": an Edit that says it is read-only (ES_READONLY,
                // <input readonly>, TextBox.IsReadOnly) takes no typing. Password boxes without a
                // ValuePattern (WPF PasswordBox) stay editable.
                return readOnlyValue ? TextClass.ReadOnlyText : TextClass.Editable;

            case UiaIds.Document:
                if (element.ValuePatternAvailable)
                {
                    // Chromium reports a read-only ValuePattern for ordinary web pages and a
                    // writable one for designMode / contenteditable documents.
                    return readOnlyValue ? TextClass.ReadOnlyText : TextClass.Editable;
                }

                // A document that offers neither pattern tells nothing about its text: the
                // caret fallback decides (see IsGeneric).
                return element.TextPatternAvailable ? TextClass.EditableUnlessTextRangeReadOnly : TextClass.NotText;

            case UiaIds.ComboBox:
                if (!writableValue)
                {
                    return TextClass.NotText;
                }

                if (textual)
                {
                    return TextClass.Editable;
                }

                // Win32 drop-down lists and Chromium <select> report a writable value as well,
                // although they take no typing. A Win32 combo box shows whether it has an edit
                // window; a Chromium combo box with a text field exposes a text pattern.
                if (element.NativeWindowHandle != 0 && s_win32Frameworks.Contains(element.FrameworkId))
                {
                    return TextClass.EditableIfEditChildWindow;
                }

                return element.FrameworkId == ChromiumFramework ? TextClass.NotText : TextClass.Editable;

            default:
                // contenteditable regions (Group), rich text boxes exposed as Custom, spreadsheet cells.
                if (writableValue && textual)
                {
                    return TextClass.Editable;
                }

                return readOnlyValue && textual ? TextClass.ReadOnlyText : TextClass.NotText;
        }
    }
}
