using System.Runtime.InteropServices;
using static OnScreenKeyboard.App.Native.NativeMethods;

namespace OnScreenKeyboard.App.Native;

/// <summary>
/// Detects windows the keyboard cannot type into. Windows silently drops input that a normal
/// process injects into a window of a process with a higher integrity level (an elevated
/// PowerShell, Task Manager, ...), unless the injecting process has UI access. Also reads how the
/// keyboard itself runs, for the start-up check (<see cref="StartupCheck"/>).
/// </summary>
internal static class ProcessIntegrity
{
    private const int ErrorAccessDenied = 5;

    private static readonly Lazy<int> OwnLevel = new(() => ReadOwnIntegrityLevel() ?? 0x2000);

    private static readonly Lazy<bool> OwnUiAccess = new(() => (ReadOwnTokenValue(TokenUIAccess) ?? 0) != 0);

    /// <summary>
    /// True when this process runs with UI access. Only the signed copy under C:\Program Files, started
    /// through the shell (its shortcut, Explorer, the Run key at sign-in), does: Windows grants UI access to
    /// a program that asks for it in its manifest only when a certificate the PC trusts signed it and it lies
    /// under Program Files. The development build never has it.
    /// </summary>
    public static bool HasUiAccess => OwnUiAccess.Value;

    /// <summary>
    /// True when input injected into a window of that process will be dropped by Windows.
    /// </summary>
    public static bool IsInputBlocked(uint processId)
    {
        if (processId == 0 || HasUiAccess)
        {
            return false;
        }

        nint process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (process == 0)
        {
            // Not even limited query access: a protected or higher-privileged process.
            return Marshal.GetLastWin32Error() == ErrorAccessDenied;
        }

        try
        {
            int? level = ReadInt(process, ReadIntegrityLevel, out int error);
            return level is null ? error == ErrorAccessDenied : level.Value > OwnLevel.Value;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    /// <summary>The integrity level of this process (0x2000 medium, 0x3000 high, ...), null when it cannot be read.</summary>
    public static int? ReadOwnIntegrityLevel() => ReadInt(GetCurrentProcess(), ReadIntegrityLevel);

    /// <summary>
    /// A number from this process's token: <see cref="TokenSessionId"/>, <see cref="TokenElevationType"/>
    /// or <see cref="TokenUIAccess"/>. Null when it cannot be read.
    /// </summary>
    public static int? ReadOwnTokenValue(int infoClass) => ReadInt(GetCurrentProcess(), token => ReadDword(token, infoClass));

    /// <summary>The TokenElevationType of another process (1 default, 2 full, 3 limited), null when it cannot be read.</summary>
    public static int? ReadElevationType(uint processId)
    {
        nint process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (process == 0)
        {
            return null;
        }

        try
        {
            return ReadInt(process, token => ReadDword(token, TokenElevationType));
        }
        finally
        {
            CloseHandle(process);
        }
    }

    private static int? ReadInt(nint process, Func<nint, int?> read) => ReadInt(process, read, out _);

    private static int? ReadInt(nint process, Func<nint, int?> read, out int error)
    {
        error = 0;
        if (!OpenProcessToken(process, TOKEN_QUERY, out nint token))
        {
            error = Marshal.GetLastWin32Error();
            return null;
        }

        try
        {
            return read(token);
        }
        finally
        {
            CloseHandle(token);
        }
    }

    private static int? ReadIntegrityLevel(nint token)
    {
        GetTokenInformation(token, TokenIntegrityLevel, 0, 0, out int size);
        if (size <= 0)
        {
            return null;
        }

        nint buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (!GetTokenInformation(token, TokenIntegrityLevel, buffer, size, out _))
            {
                return null;
            }

            // TOKEN_MANDATORY_LABEL starts with a pointer to the SID; the last sub-authority is the level.
            nint sid = Marshal.ReadIntPtr(buffer);
            byte count = Marshal.ReadByte(GetSidSubAuthorityCount(sid));
            return count == 0 ? null : Marshal.ReadInt32(GetSidSubAuthority(sid, (uint)(count - 1)));
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>A token information class whose value is one DWORD.</summary>
    private static int? ReadDword(nint token, int infoClass)
    {
        nint buffer = Marshal.AllocHGlobal(sizeof(int));
        try
        {
            return GetTokenInformation(token, infoClass, buffer, sizeof(int), out _) ? Marshal.ReadInt32(buffer) : null;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }
}
