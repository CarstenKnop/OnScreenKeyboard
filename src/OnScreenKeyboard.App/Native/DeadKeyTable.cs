using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using static OnScreenKeyboard.App.Native.NativeMethods;

namespace OnScreenKeyboard.App.Native;

/// <summary>
/// The accent (dead key) table of a Windows keyboard layout, read from the layout's own DLL: which
/// character an accent followed by another character gives (acute + e gives é, acute + space the
/// acute itself). A pair that is not in the table is typed as both characters.
/// </summary>
/// <remarks>
/// Asking ToUnicodeEx instead is not an option. The accent it holds between two calls is shared
/// with other threads (checked: an accent "pressed" on one thread turned the next "e" of another
/// thread into "é"), so the keyboard could change what the application being typed into receives.
/// Reading the table changes nothing. For the Danish layout it was checked against ToUnicodeEx for
/// every key, with and without Shift and AltGr, after each of the five accents (545 pairs): they agree.
/// </remarks>
internal static class DeadKeyTable
{
    private const string LayoutsKey = @"SYSTEM\CurrentControlSet\Control\Keyboard Layouts";

    /// <summary>DEADKEY.uFlags: the combination is itself an accent that waits for the next key.</summary>
    private const ushort DKF_DEAD = 0x0001;

    /// <summary>Real tables have a few hundred entries at most; this only stops a runaway read.</summary>
    private const int MaxEntries = 10_000;

    /// <summary>The tables read so far, by the device half of the layout handle (one per layout, also for variant layouts).</summary>
    private static readonly Dictionary<ushort, IReadOnlyDictionary<uint, Entry>?> Cache = [];

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate nint LayerDescriptor();

    /// <summary>One combination: the character it gives, and whether that is an accent that waits again.</summary>
    internal readonly record struct Entry(char Composed, bool IsDead);

    /// <summary>The key of a pair in the table: the accent in the high word, the next character in the low word.</summary>
    public static uint Key(char accent, char next) => ((uint)accent << 16) | next;

    /// <summary>The accent table of the layout <paramref name="hkl"/>; null when it cannot be read.</summary>
    public static IReadOnlyDictionary<uint, Entry>? For(nint hkl)
    {
        if (hkl == 0)
        {
            return null;
        }

        ushort device = InputLanguage.DeviceOf(hkl);
        lock (Cache)
        {
            if (!Cache.TryGetValue(device, out IReadOnlyDictionary<uint, Entry>? table))
            {
                string klid = KlidOf(hkl);
                table = klid.Length == 0 ? null : Read(klid);
                Cache[device] = table;
            }

            return table;
        }
    }

    /// <summary>The KLID of a layout handle, variant layouts (Dvorak and friends) included; empty when unknown.</summary>
    private static string KlidOf(nint hkl)
    {
        string klid = InputLanguage.KlidOf(hkl);
        if (klid.Length > 0)
        {
            return klid;
        }

        // A variant layout: the device half of its handle is 0xF000 | the "Layout Id" of its registry key.
        string layoutId = $"{InputLanguage.DeviceOf(hkl) & 0x0FFF:X4}";
        try
        {
            using RegistryKey? layouts = Registry.LocalMachine.OpenSubKey(LayoutsKey);
            if (layouts is null)
            {
                return "";
            }

            foreach (string name in layouts.GetSubKeyNames())
            {
                using RegistryKey? layout = layouts.OpenSubKey(name);
                if (string.Equals(layout?.GetValue("Layout Id") as string, layoutId, StringComparison.OrdinalIgnoreCase))
                {
                    return name;
                }
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            // Unknown: the caller falls back to the usual combinations.
        }

        return "";
    }

    private static IReadOnlyDictionary<uint, Entry>? Read(string klid)
    {
        string? file;
        try
        {
            using RegistryKey? layout = Registry.LocalMachine.OpenSubKey($@"{LayoutsKey}\{klid}");
            file = layout?.GetValue("Layout File") as string;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }

        // Only a plain DLL name: layout DLLs live in System32, and nothing is loaded from anywhere else.
        if (string.IsNullOrEmpty(file) || Path.GetFileName(file) != file || !file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        nint module = LoadLibraryExW(file, 0, LOAD_LIBRARY_SEARCH_SYSTEM32);
        if (module == 0)
        {
            return null;
        }

        try
        {
            nint descriptor = GetProcAddress(module, "KbdLayerDescriptor");
            if (descriptor == 0)
            {
                return null;
            }

            nint tables = Marshal.GetDelegateForFunctionPointer<LayerDescriptor>(descriptor)();
            if (tables == 0)
            {
                return null;
            }

            // KBDTABLES (kbd.h) starts with three pointers: pCharModifiers, pVkToWcharTable, pDeadKey.
            nint deadKeys = Marshal.ReadIntPtr(tables, 2 * IntPtr.Size);
            var table = new Dictionary<uint, Entry>();
            for (int i = 0; deadKeys != 0 && i < MaxEntries; i++)
            {
                // DEADKEY: DWORD dwBoth = MAKELONG(character, accent); WCHAR wchComposed; USHORT uFlags. A zero dwBoth ends the table.
                int offset = i * 8;
                uint both = unchecked((uint)Marshal.ReadInt32(deadKeys, offset));
                if (both == 0)
                {
                    break;
                }

                char composed = (char)(ushort)Marshal.ReadInt16(deadKeys, offset + 4);
                ushort flags = (ushort)Marshal.ReadInt16(deadKeys, offset + 6);
                table.TryAdd(both, new Entry(composed, (flags & DKF_DEAD) != 0));
            }

            return table;
        }
        finally
        {
            FreeLibrary(module);
        }
    }
}
