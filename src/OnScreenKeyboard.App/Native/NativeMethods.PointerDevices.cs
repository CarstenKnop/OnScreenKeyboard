using System.Runtime.InteropServices;

namespace OnScreenKeyboard.App.Native;

/// <summary>Win32 declarations for the pens and touch screens of the PC, and the values they report.</summary>
internal static partial class NativeMethods
{
    /// <summary>A pen, touch screen or touchpad (POINTER_DEVICE_INFO).</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct POINTER_DEVICE_INFO
    {
        public uint displayOrientation;
        public nint device;
        public uint pointerDeviceType;
        public nint monitor;
        public uint startingCursorId;
        public ushort maxActiveContacts;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 520)]
        public string productString;
    }

    /// <summary>One value a pointer device reports, with its range (POINTER_DEVICE_PROPERTY).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct POINTER_DEVICE_PROPERTY
    {
        public int logicalMin;
        public int logicalMax;
        public int physicalMin;
        public int physicalMax;
        public uint unit;
        public uint unitExponent;
        public ushort usagePageId;
        public ushort usageId;
    }

    /// <summary>The pointer devices of the PC. Without an array, only their number.</summary>
    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetPointerDevices(ref uint deviceCount, [In, Out] POINTER_DEVICE_INFO[]? pointerDevices);

    /// <summary>The values a pointer device reports. Without an array, only their number.</summary>
    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetPointerDeviceProperties(nint device, ref uint propertyCount, [In, Out] POINTER_DEVICE_PROPERTY[]? pointerProperties);
}
