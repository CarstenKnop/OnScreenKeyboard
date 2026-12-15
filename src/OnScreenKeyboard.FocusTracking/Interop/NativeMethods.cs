using System.Runtime.InteropServices;

// Every DLL this assembly imports from is part of Windows (hid.dll in Interop/Hid.cs too): look for them in System32
// only, never in the program's folder or the current directory.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace OnScreenKeyboard.FocusTracking.Interop;

[StructLayout(LayoutKind.Sequential)]
internal struct POINT
{
    public int X;
    public int Y;

    public POINT(int x, int y)
    {
        X = x;
        Y = y;
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct RECT
{
    public int Left;
    public int Top;
    public int Right;
    public int Bottom;

    public readonly ScreenRect? ToScreenRect() =>
        Right > Left && Bottom > Top ? new ScreenRect(Left, Top, Right - Left, Bottom - Top) : null;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WNDCLASSEXW
{
    public uint cbSize;
    public uint style;
    public nint lpfnWndProc;
    public int cbClsExtra;
    public int cbWndExtra;
    public nint hInstance;
    public nint hIcon;
    public nint hCursor;
    public nint hbrBackground;
    public char* lpszMenuName;
    public char* lpszClassName;
    public nint hIconSm;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MSG
{
    public nint hwnd;
    public uint message;
    public nuint wParam;
    public nint lParam;
    public uint time;
    public POINT pt;
}

[StructLayout(LayoutKind.Sequential)]
internal struct GUITHREADINFO
{
    public uint cbSize;
    public uint flags;
    public nint hwndActive;
    public nint hwndFocus;
    public nint hwndCapture;
    public nint hwndMenuOwner;
    public nint hwndMoveSize;
    public nint hwndCaret;
    public RECT rcCaret;
}

[StructLayout(LayoutKind.Sequential)]
internal struct RAWINPUTDEVICE
{
    public ushort usUsagePage;
    public ushort usUsage;
    public uint dwFlags;
    public nint hwndTarget;
}

[StructLayout(LayoutKind.Sequential)]
internal struct RAWINPUTHEADER
{
    public uint dwType;
    public uint dwSize;
    public nint hDevice;
    public nint wParam;
}

[StructLayout(LayoutKind.Sequential)]
internal struct RAWINPUTDEVICELIST
{
    public nint hDevice;
    public uint dwType;
}

/// <summary>RID_DEVICE_INFO with the HID member of its union (the mouse and keyboard members are not used).</summary>
[StructLayout(LayoutKind.Explicit, Size = 32)]
internal struct RID_DEVICE_INFO
{
    [FieldOffset(0)] public uint cbSize;
    [FieldOffset(4)] public uint dwType;
    [FieldOffset(8)] public uint dwVendorId;
    [FieldOffset(12)] public uint dwProductId;
    [FieldOffset(16)] public uint dwVersionNumber;
    [FieldOffset(20)] public ushort usUsagePage;
    [FieldOffset(22)] public ushort usUsage;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct POINTER_DEVICE_INFO
{
    public uint displayOrientation;
    public nint device;
    public uint pointerDeviceType;
    public nint monitor;
    public uint startingCursorId;
    public ushort maxActiveContacts;
    public fixed char productString[520];
}

/// <summary>The OLE Automation VARIANT: 24 bytes in a 64-bit process, 16 bytes in a 32-bit one.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct VARIANT
{
    public const ushort VT_I4 = 3;
    public const ushort VT_BOOL = 11;
    public const ushort VT_ARRAY = 0x2000;

    public ushort vt;
    public ushort wReserved1;
    public ushort wReserved2;
    public ushort wReserved3;

    /// <summary>The first pointer-sized part of the value union (boolVal, lVal, parray, ...).</summary>
    public nint data;

    /// <summary>The second pointer-sized part of the value union; only BRECORD uses it.</summary>
    public nint data2;

    /// <summary>The value of a VT_BOOL variant, or null for any other type.</summary>
    public readonly bool? AsBoolean => vt == VT_BOOL ? unchecked((short)data) != 0 : null;
}

internal static unsafe partial class User32
{
    private const string Lib = "user32.dll";

    internal const uint WM_QUIT = 0x0012;
    internal const uint WM_INPUT_DEVICE_CHANGE = 0x00FE;
    internal const uint WM_INPUT = 0x00FF;

    internal const uint RIDEV_REMOVE = 0x00000001;
    internal const uint RIDEV_INPUTSINK = 0x00000100;
    internal const uint RIDEV_DEVNOTIFY = 0x00002000;
    internal const uint RID_INPUT = 0x10000003;
    internal const uint RIDI_PREPARSEDDATA = 0x20000005;
    internal const uint RIDI_DEVICENAME = 0x20000007;
    internal const uint RIDI_DEVICEINFO = 0x2000000B;
    internal const uint RIM_TYPEHID = 2;
    internal const nuint GIDC_ARRIVAL = 1;
    internal const nuint GIDC_REMOVAL = 2;

    internal const uint QS_ALLINPUT = 0x1CFF;
    internal const uint MWMO_INPUTAVAILABLE = 0x0004;
    internal const uint WAIT_OBJECT_0 = 0;
    internal const uint WAIT_FAILED = 0xFFFFFFFF;
    internal const uint PM_REMOVE = 0x0001;
    internal const uint INFINITE = 0xFFFFFFFF;

    internal const uint GA_ROOT = 2;
    internal const uint MONITOR_DEFAULTTONEAREST = 2;
    internal const uint DISPLAYCONFIG_ROTATION_IDENTITY = 1;
    internal const uint DISPLAYCONFIG_ROTATION_ROTATE90 = 2;
    internal const uint DISPLAYCONFIG_ROTATION_ROTATE180 = 3;
    internal const uint DISPLAYCONFIG_ROTATION_ROTATE270 = 4;
    internal const int ERROR_CLASS_ALREADY_EXISTS = 1410;

    internal static readonly nint HWND_MESSAGE = -3;
    internal static readonly nint DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = -4;

    [LibraryImport(Lib, SetLastError = true)]
    internal static partial ushort RegisterClassExW(WNDCLASSEXW* wndClass);

    [LibraryImport(Lib, SetLastError = true)]
    internal static partial nint CreateWindowExW(
        uint exStyle, char* className, char* windowName, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);

    [LibraryImport(Lib)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DestroyWindow(nint hwnd);

    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint FindWindowExW(nint parent, nint childAfter, string? className, string? windowName);

    [LibraryImport(Lib)]
    internal static partial nint DefWindowProcW(nint hwnd, uint message, nuint wParam, nint lParam);

    [LibraryImport(Lib, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool RegisterRawInputDevices(RAWINPUTDEVICE* devices, uint count, uint size);

    [LibraryImport(Lib)]
    internal static partial uint GetRawInputData(nint rawInput, uint command, void* data, ref uint size, uint headerSize);

    [LibraryImport(Lib)]
    internal static partial uint GetRawInputDeviceList(RAWINPUTDEVICELIST* list, ref uint count, uint size);

    [LibraryImport(Lib)]
    internal static partial uint GetRawInputDeviceInfoW(nint device, uint command, void* data, ref uint size);

    [LibraryImport(Lib)]
    internal static partial uint MsgWaitForMultipleObjectsEx(uint count, nint* handles, uint milliseconds, uint wakeMask, uint flags);

    [LibraryImport(Lib)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool PeekMessageW(out MSG msg, nint hwnd, uint filterMin, uint filterMax, uint remove);

    [LibraryImport(Lib)]
    internal static partial nint DispatchMessageW(in MSG msg);

    [LibraryImport(Lib)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetCursorPos(out POINT point);

    [LibraryImport(Lib)]
    internal static partial nint WindowFromPoint(POINT point);

    [LibraryImport(Lib)]
    internal static partial nint MonitorFromPoint(POINT point, uint flags);

    [LibraryImport(Lib)]
    internal static partial nint GetAncestor(nint hwnd, uint flags);

    [LibraryImport(Lib)]
    internal static partial uint GetWindowThreadProcessId(nint hwnd, out uint processId);

    [LibraryImport(Lib)]
    internal static partial nint GetForegroundWindow();

    [LibraryImport(Lib)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetGUIThreadInfo(uint threadId, ref GUITHREADINFO info);

    [LibraryImport(Lib)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetWindowRect(nint hwnd, out RECT rect);

    [LibraryImport(Lib)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetClientRect(nint hwnd, out RECT rect);

    [LibraryImport(Lib)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsChild(nint parent, nint hwnd);

    [LibraryImport(Lib)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsWindow(nint hwnd);

    [LibraryImport(Lib)]
    internal static partial int GetClassNameW(nint hwnd, char* className, int maxCount);

    [LibraryImport(Lib)]
    internal static partial int MapWindowPoints(nint from, nint to, POINT* points, uint count);

    [LibraryImport(Lib)]
    internal static partial nint SetThreadDpiAwarenessContext(nint context);

    [LibraryImport(Lib)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetPointerDevices(ref uint count, POINTER_DEVICE_INFO* devices);

    [LibraryImport(Lib)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetPointerDeviceRects(nint device, out RECT pointerDeviceRect, out RECT displayRect);
}

internal static unsafe partial class Kernel32
{
    private const string Lib = "kernel32.dll";

    internal const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    [LibraryImport(Lib)]
    internal static partial nint GetModuleHandleW(char* moduleName);

    [LibraryImport(Lib)]
    internal static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);

    [LibraryImport(Lib)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool QueryFullProcessImageNameW(nint process, uint flags, char* name, ref uint size);

    [LibraryImport(Lib)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CloseHandle(nint handle);
}

internal static partial class Shcore
{
    internal const int MDT_EFFECTIVE_DPI = 0;

    [LibraryImport("shcore.dll")]
    internal static partial int GetDpiForMonitor(nint monitor, int dpiType, out uint dpiX, out uint dpiY);
}

internal static partial class Dwmapi
{
    internal const int DWMWA_CLOAKED = 14;

    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmGetWindowAttribute(nint hwnd, int attribute, out uint value, int size);
}

internal static partial class Ole32
{
    private const string Lib = "ole32.dll";

    internal const uint CLSCTX_INPROC_SERVER = 1;
    internal const uint COINIT_MULTITHREADED = 0;

    [LibraryImport(Lib)]
    internal static partial int CoInitializeEx(nint reserved, uint concurrencyModel);

    [LibraryImport(Lib)]
    internal static partial void CoUninitialize();

    [LibraryImport(Lib)]
    internal static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint instance);
}

internal static unsafe partial class OleAut32
{
    private const string Lib = "oleaut32.dll";

    [LibraryImport(Lib)]
    internal static partial int SafeArrayGetLBound(nint array, uint dimension, out int bound);

    [LibraryImport(Lib)]
    internal static partial int SafeArrayGetUBound(nint array, uint dimension, out int bound);

    [LibraryImport(Lib)]
    internal static partial int SafeArrayAccessData(nint array, out void* data);

    [LibraryImport(Lib)]
    internal static partial int SafeArrayUnaccessData(nint array);

    [LibraryImport(Lib)]
    internal static partial int VariantClear(VARIANT* variant);
}
