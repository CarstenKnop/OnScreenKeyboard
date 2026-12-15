using System.Runtime.InteropServices;

// Every DLL this assembly imports from is part of Windows: look for them in System32 only, never in the program's
// folder or the current directory.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace OnScreenKeyboard.Docking.Interop;

/// <summary>
/// The Win32 declarations the appbar code needs (shellapi.h and winuser.h of the Windows SDK 10.0.26100.0).
/// </summary>
internal static partial class NativeMethods
{
    // SHAppBarMessage: messages sent to the shell.
    internal const uint ABM_NEW = 0x00000000;
    internal const uint ABM_REMOVE = 0x00000001;
    internal const uint ABM_QUERYPOS = 0x00000002;
    internal const uint ABM_SETPOS = 0x00000003;
    internal const uint ABM_ACTIVATE = 0x00000006;
    internal const uint ABM_WINDOWPOSCHANGED = 0x00000009;

    // SHAppBarMessage: notification codes the shell puts in wParam of the callback message.
    internal const uint ABN_STATECHANGE = 0x00000000;
    internal const uint ABN_POSCHANGED = 0x00000001;
    internal const uint ABN_FULLSCREENAPP = 0x00000002;

    internal const uint WM_NULL = 0x0000;
    internal const uint WM_DESTROY = 0x0002;
    internal const uint WM_ACTIVATE = 0x0006;
    internal const uint WM_SETTINGCHANGE = 0x001A;
    internal const uint WM_WINDOWPOSCHANGED = 0x0047;
    internal const uint WM_DISPLAYCHANGE = 0x007E;
    internal const uint WM_DPICHANGED = 0x02E0;

    internal const uint WA_INACTIVE = 0;
    internal const uint SPI_SETWORKAREA = 0x002F;
    internal const uint MONITOR_DEFAULTTONEAREST = 0x00000002;

    internal const uint MSGFLT_RESET = 0;
    internal const uint MSGFLT_ALLOW = 1;

    // SendMessageTimeout: return at once when the receiving thread is considered hung.
    internal const uint SMTO_ABORTIFHUNG = 0x0002;

    /// <summary>The Win32 <c>RECT</c>: edges, with right and bottom exclusive.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    /// <summary>
    /// The Win32 <c>APPBARDATA</c>. shellapi.h packs it to one byte only when <c>_WIN64</c> is not defined,
    /// so on 64-bit Windows it has natural alignment: 48 bytes, with <c>hWnd</c> at offset 8,
    /// <c>uCallbackMessage</c> at 16, <c>uEdge</c> at 20, <c>rc</c> at 24 and <c>lParam</c> at 40.
    /// On 32-bit Windows natural alignment and one-byte packing both give 36 bytes, so the sequential
    /// layout below is right for every architecture.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct APPBARDATA
    {
        public uint cbSize;
        public nint hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public RECT rc;
        public nint lParam;
    }

    /// <summary>The Win32 <c>MONITORINFO</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct MONITORINFO
    {
        public uint cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [LibraryImport("shell32.dll")]
    internal static partial nuint SHAppBarMessage(uint dwMessage, ref APPBARDATA pData);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint RegisterWindowMessageW(string lpString);

    [LibraryImport("user32.dll")]
    internal static partial nint MonitorFromWindow(nint hwnd, uint dwFlags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetMonitorInfoW(nint hMonitor, ref MONITORINFO lpmi);

    [LibraryImport("user32.dll")]
    internal static partial uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

    [LibraryImport("kernel32.dll")]
    internal static partial uint GetCurrentThreadId();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ChangeWindowMessageFilterEx(nint hwnd, uint message, uint action, nint pChangeFilterStruct);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint FindWindowW(string? lpClassName, string? lpWindowName);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsHungAppWindow(nint hwnd);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial nint SendMessageTimeoutW(nint hWnd, uint msg, nint wParam, nint lParam, uint fuFlags, uint uTimeout, out nint lpdwResult);

    [LibraryImport("user32.dll")]
    internal static partial nint GetWindowDpiAwarenessContext(nint hwnd);

    [LibraryImport("user32.dll")]
    internal static partial nint SetThreadDpiAwarenessContext(nint dpiContext);
}
