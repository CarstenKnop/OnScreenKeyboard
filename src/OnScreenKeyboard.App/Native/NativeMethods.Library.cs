using System.Runtime.InteropServices;

namespace OnScreenKeyboard.App.Native;

/// <summary>
/// Where Windows looks for DLLs (set first thing in <see cref="Program"/>), and loading a DLL to read data from it
/// (the keyboard layout DLLs, see <see cref="DeadKeyTable"/>).
/// </summary>
internal static partial class NativeMethods
{
    /// <summary>LoadLibraryEx: look in System32 only.</summary>
    public const uint LOAD_LIBRARY_SEARCH_SYSTEM32 = 0x00000800;

    /// <summary>SetDefaultDllDirectories: the program's folder, System32 and folders added with AddDllDirectory.</summary>
    public const uint LOAD_LIBRARY_SEARCH_DEFAULT_DIRS = 0x00001000;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern nint LoadLibraryExW(string fileName, nint file, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true, ExactSpelling = true)]
    public static extern nint GetProcAddress(nint module, [MarshalAs(UnmanagedType.LPStr)] string procName);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool FreeLibrary(nint module);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetDefaultDllDirectories(uint directoryFlags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetDllDirectoryW(string? pathName);
}
