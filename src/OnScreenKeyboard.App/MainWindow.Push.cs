using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using OnScreenKeyboard.App.Native;
using static OnScreenKeyboard.App.Native.NativeMethods;

namespace OnScreenKeyboard.App;

/// <summary>
/// "Push the screen up": besides reserving the bottom of the screen (which makes the shell shrink
/// maximised windows), a normal window that would still be hidden behind the keyboard is moved up,
/// and moved back when the keyboard closes, the way the Windows touch keyboard does it.
/// </summary>
/// <remarks>
/// Other programs' windows are only ever moved with SWP_ASYNCWINDOWPOS (and placed with
/// WPF_ASYNCWINDOWPLACEMENT): a busy or hung program must never freeze the keyboard while the
/// user may be holding a key. All calls used to move a window back are safe on any thread, so
/// the crash handlers can do it too.
/// </remarks>
internal sealed partial class MainWindow
{
    private DispatcherTimer? _pushTimer;
    private Int32Rect? _pushField;
    private nint _pushWindow;

    /// <summary>
    /// The window the keyboard last moved back. A busy program may not have carried that out yet when
    /// the keyboard opens again: the window is then still where the keyboard had put it.
    /// </summary>
    private PushedWindow? _lastRestored;

    /// <summary>Moves the window of the touched field (or the application window) out of the keyboard's way a moment from now.</summary>
    /// <param name="field">The touched field in screen pixels; null to uncover the whole window.</param>
    /// <param name="window">The window that contains the field; 0 for the last application window.</param>
    private void SchedulePush(Int32Rect? field, nint window = 0)
    {
        _pushField = field;
        _pushWindow = window;
        if (_pushTimer is null)
        {
            _pushTimer = new DispatcherTimer { Interval = PushDelay };
            _pushTimer.Tick += (_, _) =>
            {
                _pushTimer.Stop();
                if (_shown && _placement == Placement.Push)
                {
                    PushApplicationWindow(_pushField, _pushWindow);
                }
            };
        }

        _pushTimer.Stop();
        _pushTimer.Start();
    }

    /// <summary>The window to move: the top-level window of the touched field, else the last application window.</summary>
    private nint PushTarget(nint fieldWindow)
    {
        if (fieldWindow == 0)
        {
            return _foreground?.LastApplicationWindow ?? 0;
        }

        nint root = GetAncestor(fieldWindow, GA_ROOT);
        if (root == 0)
        {
            root = fieldWindow;
        }

        // A field in the taskbar, a shell flyout or the keyboard itself: no application window to move.
        return ForegroundTracker.IsApplicationWindow(root) ? root : 0;
    }

    private void PushApplicationWindow(Int32Rect? field, nint fieldWindow)
    {
        if (_options.TestMode && !_options.AutoShow)
        {
            // Test runs leave the windows on the desktop alone, unless the test is about this.
            return;
        }

        nint target = PushTarget(fieldWindow);
        if (target == 0 || !IsWindow(target) || !IsWindowVisible(target) || IsIconic(target) || IsZoomed(target) || IsHungAppWindow(target))
        {
            // Maximised windows were already made smaller by the shell; a hung program is left alone.
            return;
        }

        // The keyboard does not cover a field or window on another monitor. A window that spans two
        // monitors counts as being on the one with the touched field, not the one with most of it.
        nint keyboardMonitor = MonitorFromWindow(_hwnd, MONITOR_DEFAULTTONEAREST);
        if (field is { IsEmpty: false } touched)
        {
            var fieldRect = new RECT { Left = touched.X, Top = touched.Y, Right = touched.X + touched.Width, Bottom = touched.Y + touched.Height };
            if (MonitorFromRect(ref fieldRect, MONITOR_DEFAULTTONEAREST) != keyboardMonitor)
            {
                return;
            }
        }
        else if (MonitorFromWindow(target, MONITOR_DEFAULTTONEAREST) != keyboardMonitor)
        {
            return;
        }

        if (_pushed is { } previous && previous.Handle != target)
        {
            RestorePushedWindow();
        }

        Int32Rect window = WindowInterop.GetBounds(target);
        Int32Rect keyboard = WindowInterop.GetBounds(_hwnd);
        if (window.IsEmpty || keyboard.IsEmpty || window.Equals(WindowInterop.GetScreen(target).Monitor))
        {
            // Unknown, or a full-screen window: leave it alone.
            return;
        }

        // What was measured, before the corrections below: the next push compares with these.
        Int32Rect? measuredField = field;
        Int32Rect seen = window;

        // The same field as the last push of this window, measured before that push (one touch can report the
        // field twice, the second time with the place it was read at first). Never push twice for one measurement:
        // while the program has not carried out the move yet, that move is enough; once it has, the field went up
        // with the window.
        if (_pushed is { } earlier && earlier.Handle == target && field is { IsEmpty: false } again && earlier.Measured is { } before && again.Equals(before))
        {
            if (window.Equals(earlier.Seen))
            {
                return;
            }

            if (window.Equals(earlier.Moved))
            {
                field = earlier.Field;
            }
        }

        // Moved back when the keyboard closed a moment ago, but the program has not done it yet: it is
        // on its way back to where it was. Work from there (the field goes along), and the move below
        // runs after the move back, as both are posted to the program in order.
        if (_pushed is null && _lastRestored is { } last && last.Handle == target && window.Equals(last.Moved))
        {
            int back = last.Original.Y - window.Y;
            window = last.Original;
            field = field is { IsEmpty: false } measured ? new Int32Rect(measured.X, measured.Y + back, measured.Width, measured.Height) : field;
        }

        // The keyboard's monitor: its scale for the margin, the top of its work area as the limit.
        ScreenInfo screen = WindowInterop.GetScreen(_hwnd);

        int margin = (int)Math.Round(FieldMarginDip * screen.Scale);
        int overlap = field is { IsEmpty: false } f && f.X < keyboard.X + keyboard.Width && keyboard.X < f.X + f.Width
            ? f.Y + f.Height + margin - keyboard.Y
            : window.Y + window.Height - keyboard.Y;
        if (field is { IsEmpty: false } && overlap <= 0)
        {
            return;
        }

        int newY = Math.Max(screen.Work.Y, window.Y - Math.Max(0, overlap));
        if (newY >= window.Y)
        {
            return;
        }

        if (SetWindowPos(target, 0, window.X, newY, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER | SWP_ASYNCWINDOWPOS))
        {
            // The move completes later: remember where it was asked to go.
            var moved = new Int32Rect(window.X, newY, window.Width, window.Height);
            int dy = newY - window.Y;
            Int32Rect? fieldNow = field is { IsEmpty: false } g ? new Int32Rect(g.X, g.Y + dy, g.Width, g.Height) : null;

            // Pushed again while still where the keyboard put it: it goes back to where it was first.
            // If the user moved it in between, back to where the user put it.
            Int32Rect original = _pushed is { } same && same.Handle == target && window.Equals(same.Moved) ? same.Original : window;
            _pushed = new PushedWindow(target, original, moved, fieldNow, seen, measuredField);
        }
    }

    /// <summary>Moves a window that was pushed up back, unless the user has moved it since.</summary>
    private void RestorePushedWindow()
    {
        if (Interlocked.Exchange(ref _pushed, null) is { } pushed)
        {
            RestoreWindow(pushed);
            _lastRestored = pushed;
        }
    }

    /// <summary>
    /// Moves a pushed window back. Safe on any thread. A busy or hung program is moved back too:
    /// like the push, the move is only posted to it, so nothing here waits for it.
    /// </summary>
    private static void RestoreWindow(PushedWindow pushed)
    {
        nint hwnd = pushed.Handle;
        if (!IsWindow(hwnd))
        {
            return;
        }

        if (IsIconic(hwnd) || IsZoomed(hwnd))
        {
            // Minimised or maximised since: its restored position is still the pushed one.
            RestoreNormalPosition(pushed);
            return;
        }

        // Where the keyboard put it: back to where it was. Still where it was: the program has not
        // carried out the push yet (it is busy). Posted moves run in order, so the push runs first
        // and this one then undoes it. Anywhere else, the user moved it: it stays there.
        Int32Rect now = WindowInterop.GetBounds(hwnd);
        if (now.Equals(pushed.Moved) || now.Equals(pushed.Original))
        {
            SetWindowPos(hwnd, 0, pushed.Original.X, pushed.Original.Y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER | SWP_ASYNCWINDOWPOS);
        }
    }

    /// <summary>Corrects the restored ("normal") position of a minimised or maximised window that was pushed up.</summary>
    private static void RestoreNormalPosition(PushedWindow pushed)
    {
        nint hwnd = pushed.Handle;
        if (!IsWindowVisible(hwnd))
        {
            // Hidden (minimised to the tray, for example): setting its placement would show it again.
            return;
        }

        var placement = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
        if (!GetWindowPlacement(hwnd, ref placement))
        {
            return;
        }

        bool minimized = IsIconic(hwnd);

        // The normal position is in workspace coordinates: screen coordinates shifted by the
        // taskbar of the window's monitor (unless the window is a tool window).
        int dx = 0;
        int dy = 0;
        if ((GetWindowLongPtr(hwnd, GWL_EXSTYLE) & WS_EX_TOOLWINDOW) == 0)
        {
            ScreenInfo screen = WindowInterop.GetScreen(hwnd);
            dx = screen.Work.X - screen.Monitor.X;
            dy = screen.Work.Y - screen.Monitor.Y;
        }

        RECT normal = placement.rcNormalPosition;
        if (normal.Left + dx != pushed.Moved.X || normal.Top + dy != pushed.Moved.Y || normal.Width != pushed.Moved.Width || normal.Height != pushed.Moved.Height)
        {
            // The user put it somewhere else since.
            return;
        }

        int left = pushed.Original.X - dx;
        int top = pushed.Original.Y - dy;
        placement.rcNormalPosition = new RECT { Left = left, Top = top, Right = left + normal.Width, Bottom = top + normal.Height };
        // The window keeps its state and is not activated: minimised stays minimised, maximised
        // stays maximised (SW_SHOWNA: "in its current state"); only the restored position changes.
        placement.showCmd = minimized ? SW_SHOWMINNOACTIVE : SW_SHOWNA;
        placement.flags |= WPF_ASYNCWINDOWPLACEMENT;
        SetWindowPlacement(hwnd, ref placement);
    }

    /// <summary>
    /// A window the keyboard moved: where it was, where the keyboard put it, and where the touched
    /// field is since the move (null when the whole window was uncovered). <paramref name="Seen"/> and
    /// <paramref name="Measured"/> are the window and field as the last push read them, before it moved
    /// the window: a second push for the same measurement is not made (see PushApplicationWindow).
    /// </summary>
    private sealed record PushedWindow(nint Handle, Int32Rect Original, Int32Rect Moved, Int32Rect? Field, Int32Rect Seen, Int32Rect? Measured);
}
