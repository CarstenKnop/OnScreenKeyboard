using System.Runtime.InteropServices;

namespace OnScreenKeyboard.App.Native;

/// <summary>Win32 declarations for the mouse pad: the frame of a touch, and Windows' virtual input devices.</summary>
internal static partial class NativeMethods
{
    /// <summary>POINTER_FLAG_INCONTACT: the finger touches the screen.</summary>
    public const uint POINTER_FLAG_INCONTACT = 0x0004;

    /// <summary>POINTER_FLAG_CANCELED: the touch ends without having been meant (Windows took it for something else).</summary>
    public const uint POINTER_FLAG_CANCELED = 0x8000;

    public const int VK_LBUTTON = 0x01;
    public const int VK_RBUTTON = 0x02;

    /// <summary>QS_TOUCH and QS_POINTER: touch input waits in the thread's message queue.</summary>
    public const uint QS_TOUCH = 0x0800;
    public const uint QS_POINTER = 0x1000;

    /// <summary>HID usage page "Digitizers".</summary>
    public const ushort HID_PAGE_DIGITIZER = 0x0D;

    /// <summary>HID usage "Touch Pad" of the digitizer page.</summary>
    public const ushort HID_USAGE_TOUCH_PAD = 0x05;

    /// <summary>One pointer of a frame (POINTER_INFO).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct POINTER_INFO
    {
        public uint pointerType;
        public uint pointerId;
        public uint frameId;
        public uint pointerFlags;
        public nint sourceDevice;
        public nint hwndTarget;

        /// <summary>Where Windows expects the finger to be by the time the picture shows: ahead of the finger while it moves.</summary>
        public POINT ptPixelLocation;
        public POINT ptHimetricLocation;

        /// <summary>Where the screen measured the finger.</summary>
        public POINT ptPixelLocationRaw;
        public POINT ptHimetricLocationRaw;
        public uint dwTime;
        public uint historyCount;
        public int InputData;
        public uint dwKeyStates;

        /// <summary>When Windows received the frame, in ticks of the performance counter; 0 when unknown.</summary>
        public ulong PerformanceCount;
        public int ButtonChangeType;
    }

    /// <summary>
    /// One value a virtual input device reports, with its range: 32 bytes, as Windows' own on-screen touchpad
    /// (Docking.VirtualInput.dll) passes them.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct INJECTION_PROPERTY
    {
        public ushort Collection;
        public ushort UsagePage;
        public ushort Usage;
        public ushort Reserved;
        public int LogicalMin;
        public int LogicalMax;
        public ushort Unit;
        public ushort UnitExponent;

        /// <summary>1 in every entry of Windows' own pad.</summary>
        public uint One;
        public int PhysicalMin;
        public int PhysicalMax;
    }

    /// <summary>One value of a frame of a virtual input device: 12 bytes.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct INJECTION_VALUE
    {
        public ushort UsagePage;
        public ushort Usage;
        public int Value;
        public ushort Collection;
        public ushort Reserved;
    }

    /// <summary>All pointers of the frame the current pointer message belongs to.</summary>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetPointerFrameInfo(uint pointerId, ref uint pointerCount, [In, Out] POINTER_INFO[] pointerInfo);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetClipCursor(out RECT rect);

    /// <summary>Where the pointer is and whether it shows (CURSORINFO).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct CURSORINFO
    {
        public uint cbSize;

        /// <summary>1 showing, 2 hidden because a finger touched the screen, 0 hidden.</summary>
        public uint flags;
        public nint hCursor;
        public POINT ptScreenPos;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetCursorInfo(ref CURSORINFO info);

    /// <summary>The kinds of messages in the calling thread's queue: in the high word those that wait now.</summary>
    [DllImport("user32.dll")]
    public static extern uint GetQueueStatus(uint flags);

    /// <summary>
    /// Registers an input device that does not exist as hardware. Not documented: it is what Windows' own on-screen
    /// touchpad calls. <paramref name="mode"/> is 1 there.
    /// </summary>
    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool InitializeInputDeviceInjection(
        ushort usagePage,
        ushort usage,
        [In] INJECTION_PROPERTY[] properties,
        uint count,
        nint monitor,
        uint mode,
        out nint device);

    /// <summary>Reports one frame of a virtual input device.</summary>
    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool InjectDeviceInput(nint device, [In] INJECTION_VALUE[] values, uint count);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool RemoveInjectionDevice(nint device);
}
