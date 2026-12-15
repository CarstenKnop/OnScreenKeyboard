using static OnScreenKeyboard.App.Native.NativeMethods;

namespace OnScreenKeyboard.App.Native;

/// <summary>
/// Follows which window the user is working in. The keyboard needs it for two things: to notice
/// straight away that the target of the typing changed, and to hand focus back to the right
/// window after the user tapped the tray icon (which makes the taskbar the foreground window).
/// </summary>
internal sealed class ForegroundTracker : IDisposable
{
    private static readonly HashSet<string> ShellClasses = new(StringComparer.Ordinal)
    {
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "NotifyIconOverflowWindow",
        "TopLevelWindowForOverflowXamlIsland",
        "XamlExplorerHostIslandWindow",
        "Windows.UI.Core.CoreWindow",
    };

    private static readonly uint OwnProcess = (uint)Environment.ProcessId;

    // The delegate must stay referenced for as long as the hook lives.
    private readonly WinEventProc _callback;
    private nint _hook;

    public ForegroundTracker()
    {
        _callback = OnWinEvent;

        // Out-of-context: the callback is delivered through this thread's message loop.
        _hook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, 0, _callback, 0, 0, WINEVENT_OUTOFCONTEXT);
        Remember(GetForegroundWindow());
    }

    /// <summary>Raised on the UI thread whenever another window comes to the foreground.</summary>
    public event Action<nint>? Changed;

    /// <summary>The last foreground window that was an application window (not the taskbar, not ours).</summary>
    public nint LastApplicationWindow { get; private set; }

    /// <summary>
    /// Gives focus back to the last application window when the taskbar or one of our own
    /// windows has it. Works right after a tray click, when Windows lets this process do so.
    /// </summary>
    public void RestoreApplicationWindow()
    {
        nint current = GetForegroundWindow();
        nint target = LastApplicationWindow;
        if (target == 0 || target == current || !IsWindow(target) || !IsWindowVisible(target) || IsIconic(target))
        {
            return;
        }

        if (current == 0 || !IsApplicationWindow(current))
        {
            SetForegroundWindow(target);
        }
    }

    public void Dispose()
    {
        if (_hook != 0)
        {
            UnhookWinEvent(_hook);
            _hook = 0;
        }
    }

    private void OnWinEvent(nint hook, uint eventId, nint hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (hwnd == 0)
        {
            return;
        }

        Remember(hwnd);
        Changed?.Invoke(hwnd);
    }

    private void Remember(nint hwnd)
    {
        if (hwnd != 0 && IsApplicationWindow(hwnd))
        {
            LastApplicationWindow = hwnd;
        }
    }

    /// <summary>True for the desktop (the wallpaper and its icons): it covers the whole screen without being a full-screen application.</summary>
    public static bool IsDesktop(nint hwnd)
    {
        var buffer = new char[16];
        int length = GetClassNameW(hwnd, buffer, buffer.Length);
        return length > 0 && new string(buffer, 0, length) is "Progman" or "WorkerW";
    }

    /// <summary>True for a window of another program that is not part of the shell (taskbar, Start, flyouts).</summary>
    public static bool IsApplicationWindow(nint hwnd)
    {
        GetWindowThreadProcessId(hwnd, out uint processId);
        if (processId == OwnProcess)
        {
            return false;
        }

        var buffer = new char[128];
        int length = GetClassNameW(hwnd, buffer, buffer.Length);
        return length <= 0 || !ShellClasses.Contains(new string(buffer, 0, length));
    }
}
