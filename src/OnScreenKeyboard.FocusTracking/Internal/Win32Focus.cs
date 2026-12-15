using OnScreenKeyboard.FocusTracking.Interop;

namespace OnScreenKeyboard.FocusTracking.Internal;

/// <summary>What Win32 knows about keyboard focus in the foreground thread (GetGUIThreadInfo).</summary>
/// <param name="Foreground">The foreground window, or 0.</param>
/// <param name="FocusWindow">The window with keyboard focus in the foreground thread, or 0.</param>
/// <param name="FocusProcessId">The process that owns <paramref name="FocusWindow"/>.</param>
/// <param name="CaretWindow">The window that owns the system caret, or 0 when the thread has none.</param>
/// <param name="CaretBounds">The caret rectangle in physical screen pixels, when there is a caret.</param>
internal readonly record struct GuiFocus(
    nint Foreground,
    nint FocusWindow,
    uint FocusProcessId,
    nint CaretWindow,
    ScreenRect? CaretBounds)
{
    /// <summary>
    /// True when the focused window (or a relative of it) owns a system caret: the classic sign of a
    /// text insertion point in windows that tell UI Automation nothing useful.
    /// </summary>
    public bool HasCaretInFocusWindow =>
        CaretWindow != 0
        && (FocusWindow == 0
            || CaretWindow == FocusWindow
            || User32.IsChild(FocusWindow, CaretWindow)
            || User32.IsChild(CaretWindow, FocusWindow));
}

/// <summary>Win32 queries about windows of other processes. Nothing here throws.</summary>
internal static unsafe class Win32Focus
{
    /// <summary>Captures the focus state of the foreground thread.</summary>
    public static GuiFocus Capture()
    {
        nint foreground = User32.GetForegroundWindow();
        if (foreground == 0)
        {
            return default;
        }

        uint thread = User32.GetWindowThreadProcessId(foreground, out _);
        GUITHREADINFO info = new() { cbSize = (uint)sizeof(GUITHREADINFO) };
        if (thread == 0 || !User32.GetGUIThreadInfo(thread, ref info))
        {
            return new GuiFocus(foreground, 0, 0, 0, null);
        }

        uint focusProcess = 0;
        if (info.hwndFocus != 0)
        {
            User32.GetWindowThreadProcessId(info.hwndFocus, out focusProcess);
        }

        ScreenRect? caret = null;
        if (info.hwndCaret != 0)
        {
            POINT* corners = stackalloc POINT[2];
            corners[0] = new POINT(info.rcCaret.Left, info.rcCaret.Top);
            corners[1] = new POINT(info.rcCaret.Right, info.rcCaret.Bottom);
            User32.MapWindowPoints(info.hwndCaret, 0, corners, 2);
            int left = Math.Min(corners[0].X, corners[1].X);
            int top = Math.Min(corners[0].Y, corners[1].Y);
            int width = Math.Max(1, Math.Abs(corners[1].X - corners[0].X));
            int height = Math.Max(1, Math.Abs(corners[1].Y - corners[0].Y));
            caret = new ScreenRect(left, top, width, height);
        }

        return new GuiFocus(foreground, info.hwndFocus, focusProcess, info.hwndCaret, caret);
    }

    /// <summary>The top-level window that contains <paramref name="hwnd"/>, or 0.</summary>
    public static nint RootOf(nint hwnd) => hwnd == 0 ? 0 : User32.GetAncestor(hwnd, User32.GA_ROOT);

    /// <summary>
    /// The top-level window at a screen position by WindowFromPoint, or 0. Passes over hidden, click-through
    /// (layered + WS_EX_TRANSPARENT), fully transparent layered and cloaked windows. It returns disabled
    /// top-level windows (input there goes nowhere) and, unlike real input, windows of other threads that
    /// answer HTTRANSPARENT. Sends no message to other threads.
    /// </summary>
    public static nint RootAt(ScreenPoint point) => RootOf(User32.WindowFromPoint(new POINT(point.X, point.Y)));

    /// <summary>
    /// Whether the top-level window <paramref name="tappedRoot"/>, which a tap at <paramref name="place"/> went
    /// to, has given way to <paramref name="fieldRoot"/>, the top-level window that now holds the focused field:
    /// the tapped window still exists but is cloaked now, and the field's window lies at the place. Start does
    /// this when its search box hands over to the box of the Search window, another top-level window of
    /// another process. A window that was destroyed or hidden (a dialog's Cancel button, a menu) did not give
    /// way. Start and other shell windows are also cloaked whenever they close, so the caller asks this only
    /// for a field of the Search window. Sends no message to other threads.
    /// </summary>
    public static bool TappedWindowGaveWay(nint tappedRoot, ScreenPoint place, nint fieldRoot) =>
        tappedRoot != 0 && fieldRoot != 0 && User32.IsWindow(tappedRoot) && IsCloaked(tappedRoot) && RootAt(place) == fieldRoot;

    /// <summary>True when the desktop window manager hides the window (cloaked), as it does with Start while it is closed.</summary>
    public static bool IsCloaked(nint hwnd) =>
        hwnd != 0 && Dwmapi.DwmGetWindowAttribute(hwnd, Dwmapi.DWMWA_CLOAKED, out uint cloaked, sizeof(uint)) >= 0 && cloaked != 0;

    /// <summary>True when <paramref name="hwnd"/> is a top-level window (its rectangle includes any title bar).</summary>
    public static bool IsTopLevel(nint hwnd) => hwnd != 0 && RootOf(hwnd) == hwnd;

    /// <summary>The process that owns <paramref name="hwnd"/>, or 0.</summary>
    public static uint ProcessOf(nint hwnd)
    {
        if (hwnd == 0)
        {
            return 0;
        }

        User32.GetWindowThreadProcessId(hwnd, out uint process);
        return process;
    }

    /// <summary>The window rectangle in physical screen pixels, or null.</summary>
    public static ScreenRect? BoundsOf(nint hwnd) =>
        hwnd != 0 && User32.GetWindowRect(hwnd, out RECT rect) ? rect.ToScreenRect() : null;

    /// <summary>
    /// The client area of the window (without its title bar and borders) in physical screen pixels, or
    /// null. Sends no message, so it cannot block on a hung application.
    /// </summary>
    public static ScreenRect? ClientBoundsOf(nint hwnd)
    {
        if (hwnd == 0 || !User32.GetWindowRect(hwnd, out RECT window) || !User32.GetClientRect(hwnd, out RECT client))
        {
            return null;
        }

        POINT* corners = stackalloc POINT[2];
        corners[0] = new POINT(client.Left, client.Top);
        corners[1] = new POINT(client.Right, client.Bottom);
        User32.MapWindowPoints(hwnd, 0, corners, 2);
        int left = Math.Min(corners[0].X, corners[1].X);
        int top = Math.Min(corners[0].Y, corners[1].Y);
        int right = Math.Max(corners[0].X, corners[1].X);
        int bottom = Math.Max(corners[0].Y, corners[1].Y);

        // A window that went away in between leaves the corners unmapped (MapWindowPoints may return 0
        // for a good window too, so its result tells nothing): the window must still exist, and the client
        // area must lie inside its rectangle.
        if (!User32.GetWindowRect(hwnd, out _)
            || right <= left || bottom <= top || left < window.Left || top < window.Top || right > window.Right || bottom > window.Bottom)
        {
            return null;
        }

        return new ScreenRect(left, top, right - left, bottom - top);
    }

    /// <summary>
    /// True when the window has a child window of the class Edit, as a Win32 combo box with a text field
    /// has. Enumerates child windows only; sends no message, so it cannot block on a hung application.
    /// </summary>
    public static bool HasEditChild(nint hwnd) => hwnd != 0 && User32.FindWindowExW(hwnd, 0, "Edit", null) != 0;

    /// <summary>The window class name, or an empty string.</summary>
    public static string ClassNameOf(nint hwnd)
    {
        if (hwnd == 0)
        {
            return string.Empty;
        }

        const int Capacity = 256;
        char* buffer = stackalloc char[Capacity];
        int length = User32.GetClassNameW(hwnd, buffer, Capacity);
        return length > 0 ? new string(buffer, 0, length) : string.Empty;
    }

    /// <summary>The executable name of a process without extension, or an empty string when it cannot be opened.</summary>
    public static string ProcessNameOf(uint processId)
    {
        if (processId == 0)
        {
            return string.Empty;
        }

        nint process = Kernel32.OpenProcess(Kernel32.PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (process == 0)
        {
            return string.Empty;
        }

        try
        {
            const int Capacity = 1024;
            char* buffer = stackalloc char[Capacity];
            uint length = Capacity;
            if (!Kernel32.QueryFullProcessImageNameW(process, 0, buffer, ref length) || length == 0)
            {
                return string.Empty;
            }

            ReadOnlySpan<char> path = new(buffer, (int)length);
            return Path.GetFileNameWithoutExtension(path).ToString();
        }
        finally
        {
            Kernel32.CloseHandle(process);
        }
    }

    /// <summary>The system cursor position in physical pixels; touch input moves the (hidden) cursor along.</summary>
    public static ScreenPoint? CursorPosition() =>
        User32.GetCursorPos(out POINT point) ? new ScreenPoint(point.X, point.Y) : null;

    /// <summary>How far a contact at <paramref name="point"/> may travel and still be a tap: 20 device-independent pixels.</summary>
    public static int TapTolerance(ScreenPoint point) => (int)(20 * DpiAt(point) / 96);

    /// <summary>
    /// How far beside a field a tap at <paramref name="point"/> still counts as a tap on it while taps must
    /// hit the field: 12 device-independent pixels (24 pixels at 200 %).
    /// </summary>
    public static int FieldMargin(ScreenPoint point) => (int)(12 * DpiAt(point) / 96);

    /// <summary>The effective DPI of the monitor at <paramref name="point"/> (or the nearest one); 96 when unknown.</summary>
    private static uint DpiAt(ScreenPoint point)
    {
        nint monitor = User32.MonitorFromPoint(new POINT(point.X, point.Y), User32.MONITOR_DEFAULTTONEAREST);
        return monitor != 0 && Shcore.GetDpiForMonitor(monitor, Shcore.MDT_EFFECTIVE_DPI, out uint dpiX, out _) >= 0 && dpiX > 0 ? dpiX : 96;
    }
}
