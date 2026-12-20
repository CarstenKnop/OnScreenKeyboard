using System.Runtime.InteropServices;

namespace OnScreenKeyboard.App.Native;

/// <summary>Win32 declarations for asking what an input message was made from.</summary>
internal static partial class NativeMethods
{
    /// <summary>What an input message was made from, and who put it into the system (INPUT_MESSAGE_SOURCE).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT_MESSAGE_SOURCE
    {
        /// <summary>INPUT_MESSAGE_DEVICE_TYPE: 1 keyboard, 2 mouse, 4 touch, 8 pen, 16 touchpad; 0 when Windows does not say.</summary>
        public uint deviceType;

        /// <summary>INPUT_MESSAGE_ORIGIN_ID: 1 a device, 2 a program that sends input, 4 Windows itself; 0 when Windows does not say.</summary>
        public uint originId;
    }

    /// <summary>
    /// What the input message that the calling thread is handling was made from. Outside the handling of an input
    /// message both values are 0.
    /// </summary>
    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetCurrentInputMessageSource(out INPUT_MESSAGE_SOURCE source);

    /// <summary>The extra information of the message that the calling thread took from its queue last.</summary>
    [DllImport("user32.dll", ExactSpelling = true)]
    public static extern nint GetMessageExtraInfo();
}
