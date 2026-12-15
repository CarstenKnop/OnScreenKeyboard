using System.Runtime.InteropServices;

namespace FocusProbe;

/// <summary>The few Win32 functions the probe needs besides the library.</summary>
internal static unsafe partial class NativeMethods
{
    internal const uint EVENT_OBJECT_FOCUS = 0x8005;
    internal const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    internal const uint WINEVENT_SKIPOWNPROCESS = 0x0002;
    internal const uint WM_QUIT = 0x0012;
    internal static readonly nint DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = -4;

    internal const uint WS_POPUP = 0x80000000;
    internal const uint WS_CHILD = 0x40000000;
    internal const uint WS_VISIBLE = 0x10000000;
    internal const uint WS_DISABLED = 0x08000000;
    internal const uint WS_CAPTION = 0x00C00000;
    internal const uint WS_BORDER = 0x00800000;
    internal const uint WS_VSCROLL = 0x00200000;
    internal const uint WS_TABSTOP = 0x00010000;
    internal const uint WS_EX_TOOLWINDOW = 0x00000080;
    internal const uint WS_EX_NOACTIVATE = 0x08000000;
    internal const uint ES_MULTILINE = 0x0004;
    internal const uint ES_PASSWORD = 0x0020;
    internal const uint ES_AUTOHSCROLL = 0x0080;
    internal const uint ES_READONLY = 0x0800;
    internal const uint BS_PUSHBUTTON = 0x0000;
    internal const uint BS_AUTOCHECKBOX = 0x0003;
    internal const uint CBS_DROPDOWN = 0x0002;
    internal const uint CBS_DROPDOWNLIST = 0x0003;
    internal const uint LBS_NOTIFY = 0x0001;
    internal const int SW_SHOWNA = 8;

    [StructLayout(LayoutKind.Sequential)]
    internal struct MSG
    {
        public nint hwnd;
        public uint message;
        public nuint wParam;
        public nint lParam;
        public uint time;
        public int ptX;
        public int ptY;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetProcessDpiAwarenessContext(nint context);

    [LibraryImport("user32.dll")]
    internal static partial nint SetWinEventHook(
        uint eventMin, uint eventMax, nint module,
        delegate* unmanaged[Stdcall]<nint, uint, nint, int, int, uint, uint, void> callback,
        uint processId, uint threadId, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool UnhookWinEvent(nint hook);

    [LibraryImport("user32.dll")]
    internal static partial int GetMessageW(out MSG msg, nint hwnd, uint filterMin, uint filterMax);

    [LibraryImport("user32.dll")]
    internal static partial nint DispatchMessageW(in MSG msg);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool PostThreadMessageW(uint threadId, uint message, nuint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    internal static partial uint GetWindowThreadProcessId(nint hwnd, out uint processId);

    [LibraryImport("kernel32.dll")]
    internal static partial uint GetCurrentThreadId();

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    internal static partial nint CreateWindowExW(
        uint exStyle, string className, string? windowName, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ShowWindow(nint hwnd, int command);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DestroyWindow(nint hwnd);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint FindWindowExW(nint parent, nint childAfter, string? className, string? windowName);

    internal const uint WM_CLOSE = 0x0010;
    internal const uint MONITOR_DEFAULTTOPRIMARY = 1;
    internal const ushort VT_I4 = 3;

    [LibraryImport("user32.dll")]
    internal static partial nint SendMessageW(nint hwnd, uint message, nuint wParam, nint lParam);

    [LibraryImport("oleaut32.dll")]
    internal static partial nint SafeArrayCreateVector(ushort variantType, int lowerBound, uint count);

    [LibraryImport("uiautomationcore.dll")]
    internal static partial nint UiaReturnRawElementProvider(nint hwnd, nuint wParam, nint lParam, nint provider);

    [LibraryImport("uiautomationcore.dll")]
    internal static partial int UiaHostProviderFromHwnd(nint hwnd, out nint provider);

    /// <summary>Cloaks a window of this process (DwmSetWindowAttribute): DWM still composes it, but nobody sees it.</summary>
    internal const int DWMWA_CLOAK = 13;

    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmSetWindowAttribute(nint hwnd, int attribute, in int value, int size);
}
