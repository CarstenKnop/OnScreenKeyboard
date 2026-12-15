using System.Runtime.InteropServices;

namespace OnScreenKeyboard.App.Native;

/// <summary>
/// Where the keyboard runs: its desktop and Explorer's window for the start-up check (<see cref="StartupCheck"/>),
/// and the notification that the session was locked or unlocked (<see cref="App"/>).
/// </summary>
internal static partial class NativeMethods
{
    /// <summary>GetUserObjectInformation: the name of a window station or desktop.</summary>
    public const int UOI_NAME = 2;

    // WTSRegisterSessionNotification
    public const uint NOTIFY_FOR_THIS_SESSION = 0;
    public const int WM_WTSSESSION_CHANGE = 0x02B1;
    public const int WTS_SESSION_LOCK = 0x7;
    public const int WTS_SESSION_UNLOCK = 0x8;

    [DllImport("kernel32.dll")]
    public static extern uint GetCurrentThreadId();

    /// <summary>The desktop of a thread. The handle needs no closing.</summary>
    [DllImport("user32.dll", SetLastError = true)]
    public static extern nint GetThreadDesktop(uint threadId);

    /// <summary>The window station of this process. The handle needs no closing.</summary>
    [DllImport("user32.dll", SetLastError = true)]
    public static extern nint GetProcessWindowStation();

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetUserObjectInformationW(nint handle, int index, nint info, int length, out int lengthNeeded);

    /// <summary>The desktop window of Explorer, the shell; 0 when no shell runs.</summary>
    [DllImport("user32.dll")]
    public static extern nint GetShellWindow();

    [DllImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool WTSRegisterSessionNotification(nint hWnd, uint flags);

    [DllImport("wtsapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool WTSUnRegisterSessionNotification(nint hWnd);
}
