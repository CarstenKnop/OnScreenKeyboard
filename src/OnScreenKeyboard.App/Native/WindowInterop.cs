using System.Windows;
using static OnScreenKeyboard.App.Native.NativeMethods;

namespace OnScreenKeyboard.App.Native;

/// <summary>Window-level Win32 helpers: no-activate styles, touch feedback, placement in pixels.</summary>
internal static class WindowInterop
{
    /// <summary>
    /// Makes the window one that never takes keyboard focus, stays above normal windows and
    /// does not appear in the taskbar or Alt+Tab.
    /// </summary>
    public static void MakeNoActivate(nint hwnd)
    {
        long style = GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, (nint)(style | WS_EX_NOACTIVATE | WS_EX_TOPMOST | WS_EX_TOOLWINDOW));
    }

    /// <summary>Keeps a window that takes the focus out of Alt+Tab.</summary>
    public static void HideFromAltTab(nint hwnd) =>
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, (nint)(GetWindowLongPtr(hwnd, GWL_EXSTYLE) | WS_EX_TOOLWINDOW));

    /// <summary>The title of a window; empty when it has none.</summary>
    public static string GetTitle(nint hwnd)
    {
        var buffer = new char[200];
        int length = GetWindowTextW(hwnd, buffer, buffer.Length);
        return length > 0 ? new string(buffer, 0, length) : "";
    }

    /// <summary>
    /// Handles the two "may I activate you?" messages. Returns true when the message was answered.
    /// </summary>
    public static bool TryHandleActivation(int message, out nint result)
    {
        if (message is WM_MOUSEACTIVATE or WM_POINTERACTIVATE)
        {
            result = MA_NOACTIVATE;
            return true;
        }

        result = 0;
        return false;
    }

    /// <summary>
    /// Turns off the touch visuals Windows draws on top of a window (contact circles, the
    /// press-and-hold square, tap ripples): on a keyboard they are noise and add latency.
    /// </summary>
    public static void DisableTouchFeedback(nint hwnd)
    {
        int[] feedback =
        [
            FEEDBACK_TOUCH_CONTACTVISUALIZATION,
            FEEDBACK_TOUCH_TAP,
            FEEDBACK_TOUCH_DOUBLETAP,
            FEEDBACK_TOUCH_PRESSANDHOLD,
            FEEDBACK_TOUCH_RIGHTTAP,
            FEEDBACK_GESTURE_PRESSANDTAP,
            FEEDBACK_PEN_BARRELVISUALIZATION,
            FEEDBACK_PEN_TAP,
            FEEDBACK_PEN_DOUBLETAP,
            FEEDBACK_PEN_PRESSANDHOLD,
            FEEDBACK_PEN_RIGHTTAP,
        ];

        foreach (int type in feedback)
        {
            int off = 0;
            SetWindowFeedbackSetting(hwnd, type, 0, sizeof(int), ref off);
        }
    }

    /// <summary>
    /// Keeps the mouse pointer showing while a finger touches the window (or lets touch hide it again, Windows'
    /// default). Windows normally hides the pointer at every touch; a finger resting on the mouse pad would hide it
    /// until the pad next moves it, and a moving finger made it flicker.
    /// </summary>
    public static void KeepPointerOnTouch(nint hwnd, bool keep)
    {
        if (keep)
        {
            int on = 1;
            SetWindowFeedbackSetting(hwnd, FEEDBACK_KEEP_POINTER, 0, sizeof(int), ref on);
        }
        else
        {
            ResetWindowFeedbackSetting(hwnd, FEEDBACK_KEEP_POINTER, 0, 0, 0);
        }
    }

    /// <summary>Asks Windows 11 for rounded corners on a borderless window. Ignored on Windows 10.</summary>
    public static void RoundCorners(nint hwnd)
    {
        int preference = DWMWCP_ROUND;
        _ = DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref preference, sizeof(int));
    }

    /// <summary>Window rectangle in physical screen pixels.</summary>
    public static Int32Rect GetBounds(nint hwnd) =>
        GetWindowRect(hwnd, out RECT r) ? new Int32Rect(r.Left, r.Top, r.Width, r.Height) : Int32Rect.Empty;

    /// <summary>Moves and resizes the window (physical pixels) without activating it.</summary>
    public static void SetBounds(nint hwnd, int x, int y, int width, int height) =>
        SetWindowPos(hwnd, 0, x, y, width, height, SWP_NOZORDER | SWP_NOACTIVATE);

    public static void Move(nint hwnd, int x, int y) =>
        SetWindowPos(hwnd, 0, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);

    public static void Resize(nint hwnd, int width, int height) =>
        SetWindowPos(hwnd, 0, 0, 0, width, height, SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE);

    /// <summary>Work area (the monitor minus taskbar and docked bars) of the window's monitor, in pixels.</summary>
    public static Int32Rect GetWorkArea(nint hwnd)
    {
        var info = new MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        nint monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        return monitor != 0 && GetMonitorInfo(monitor, ref info)
            ? new Int32Rect(info.rcWork.Left, info.rcWork.Top, info.rcWork.Width, info.rcWork.Height)
            : Int32Rect.Empty;
    }

    /// <summary>Scale factor of the window's monitor: 1.0 at 100 %, 1.5 at 150 %.</summary>
    public static double GetScale(nint hwnd)
    {
        uint dpi = hwnd == 0 ? 0 : GetDpiForWindow(hwnd);
        return dpi == 0 ? 1.0 : dpi / 96.0;
    }

    public static Point GetCursor() => GetCursorPos(out POINT p) ? new Point(p.X, p.Y) : default;

    /// <summary>
    /// The monitor that shows most of a rectangle, or of a window when the rectangle is empty
    /// (the primary monitor when neither is known): its full area, its work area and its scale
    /// factor, all in physical pixels.
    /// </summary>
    public static ScreenInfo GetScreen(nint window, Int32Rect area = default)
    {
        nint monitor;
        if (!area.IsEmpty)
        {
            var rect = new RECT { Left = area.X, Top = area.Y, Right = area.X + area.Width, Bottom = area.Y + area.Height };
            monitor = MonitorFromRect(ref rect, MONITOR_DEFAULTTONEAREST);
        }
        else
        {
            monitor = MonitorFromWindow(window, MONITOR_DEFAULTTONEAREST);
        }

        var info = new MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        if (monitor == 0 || !GetMonitorInfo(monitor, ref info))
        {
            return new ScreenInfo(new Int32Rect(0, 0, 1920, 1080), new Int32Rect(0, 0, 1920, 1040), 1.0);
        }

        double scale = GetDpiForMonitor(monitor, MDT_EFFECTIVE_DPI, out uint dpi, out _) == 0 && dpi > 0 ? dpi / 96.0 : 1.0;
        return new ScreenInfo(
            new Int32Rect(info.rcMonitor.Left, info.rcMonitor.Top, info.rcMonitor.Width, info.rcMonitor.Height),
            new Int32Rect(info.rcWork.Left, info.rcWork.Top, info.rcWork.Width, info.rcWork.Height),
            scale);
    }
}

/// <summary>A monitor: its full area and work area in physical pixels, and its scale factor (1.0 = 96 DPI).</summary>
internal readonly record struct ScreenInfo(Int32Rect Monitor, Int32Rect Work, double Scale)
{
    public int WorkBottom => Work.Y + Work.Height;

    public int WorkRight => Work.X + Work.Width;
}
