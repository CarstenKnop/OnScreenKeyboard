using System.Runtime.InteropServices;

namespace OnScreenKeyboard.LayoutGen;

/// <summary>The user32 keyboard layout functions the tool calls.</summary>
internal static unsafe partial class NativeMethods
{
    /// <summary>LoadKeyboardLayout flag: do not tell the shell that a layout was loaded.</summary>
    internal const uint KLF_NOTELLSHELL = 0x00000080;

    /// <summary>MapVirtualKeyEx mode: scan code to virtual key, telling left and right keys apart.</summary>
    internal const uint MAPVK_VSC_TO_VK_EX = 3;

    /// <summary>
    /// ToUnicodeEx flag (bit 2): translate without changing the kernel keyboard state, so a dead key
    /// is reported but not left pending. Windows 10 version 1607 and later.
    /// </summary>
    internal const uint TOUNICODE_KEEP_STATE = 0x4;

    /// <summary>Loads the layout named by an eight digit KLID and returns its handle, or zero.</summary>
    [LibraryImport("user32.dll", EntryPoint = "LoadKeyboardLayoutW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint LoadKeyboardLayout(string klid, uint flags);

    /// <summary>Unloads a layout handle.</summary>
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool UnloadKeyboardLayout(nint hkl);

    /// <summary>Copies the loaded layout handles; with a zero count it returns how many there are.</summary>
    [LibraryImport("user32.dll")]
    internal static partial int GetKeyboardLayoutList(int count, nint* list);

    /// <summary>Maps between scan codes and virtual keys for one layout.</summary>
    [LibraryImport("user32.dll", EntryPoint = "MapVirtualKeyExW")]
    internal static partial uint MapVirtualKeyEx(uint code, uint mapType, nint hkl);

    /// <summary>
    /// Translates a key press to text. Returns the number of UTF-16 units written, zero when the key
    /// produces nothing, or a negative number when the key is a dead key.
    /// </summary>
    [LibraryImport("user32.dll")]
    internal static partial int ToUnicodeEx(uint virtualKey, uint scanCode, byte* keyState, char* buffer, int capacity, uint flags, nint hkl);
}
