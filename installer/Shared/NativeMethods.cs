using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace OnScreenKeyboard.Setup;

internal static class NativeMethods
{
    /// <summary>The message the administrator part reports to setup's window with (High to Medium integrity is allowed).</summary>
    public const int WmCopyData = 0x004A;

    /// <summary>SetDefaultDllDirectories: DLLs only from System32.</summary>
    public const uint LoadLibrarySearchSystem32 = 0x00000800;

    /// <summary>ERROR_CANCELLED: the user said no to the administrator prompt.</summary>
    public const int ErrorCancelled = 1223;

    /// <summary>WinVerifyTrust: the file has no signature (TRUST_E_NOSIGNATURE).</summary>
    public const int TrustNoSignature = unchecked((int)0x800B0100);

    /// <summary>CreateDirectory: a file or folder of that name is there already.</summary>
    public const int ErrorAlreadyExists = 183;

    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint Synchronize = 0x00100000;
    private const uint TokenQuery = 0x0008;
    private const uint TokenAdjustPrivileges = 0x0020;
    private const uint SePrivilegeEnabled = 0x00000002;
    private const int ErrorNotAllAssigned = 1300;
    private const uint FileReadData = 0x0001;
    private const uint FileAppendData = 0x0004;
    private const uint FileReadAttributes = 0x0080;
    private const uint DeleteAccess = 0x00010000;
    private const uint FileShareRead = 0x1;
    private const uint FileShareAll = 0x7;
    private const uint OpenExisting = 3;
    private const uint OpenAlways = 4;
    private const uint FileAttributeNormal = 0x80;
    private const uint FileAttributeReparsePoint = 0x400;
    private const uint FileFlagBackupSemantics = 0x02000000;
    private const uint FileFlagOpenReparsePoint = 0x00200000;
    private const int ErrorSharingViolation = 32;
    private const int ErrorFileNotFound = 2;
    private const int ErrorPathNotFound = 3;
    private const uint InvalidFileAttributes = 0xFFFFFFFF;
    private const uint WaitObject0 = 0;
    private const int TokenElevationClass = 20;
    private const uint ProcessNameNative = 1;
    private const uint SmtoAbortIfHung = 0x0002;
    private const uint MoveFileDelayUntilReboot = 0x4;
    private const int BcmSetShield = 0x160C;
    private const uint X509AsnEncoding = 0x1;
    private const uint Pkcs7AsnEncoding = 0x10000;
    private const uint CryptVerifyCertSignSubjectCert = 2;
    private const uint CryptVerifyCertSignIssuerCert = 2;
    private const uint WtdUiNone = 2;
    private const uint WtdRevokeNone = 0;
    private const uint WtdChoiceFile = 1;
    private const uint WtdStateActionVerify = 1;
    private const uint WtdStateActionClose = 2;
    private const uint WtdRevocationCheckNone = 0x10;
    private const uint WtdCacheOnlyUrlRetrieval = 0x1000;

    /// <summary>WINTRUST_ACTION_GENERIC_VERIFY_V2: the Authenticode policy.</summary>
    private static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetDefaultDllDirectories(uint directoryFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr FindWindowExW(IntPtr parent, IntPtr childAfter, string? className, string? windowName);

    /// <summary>
    /// True when the window belongs to a process of the user setup runs as. False for another account's
    /// (setup started with "Run as a different user") and when that cannot be told.
    /// </summary>
    public static bool IsOwnUsersWindow(IntPtr hwnd)
    {
        if (TryGetProcessUser(ProcessOfWindow(hwnd)) is not { } owner)
        {
            return false;
        }

        using WindowsIdentity self = WindowsIdentity.GetCurrent();
        return owner.Equals(self.User);
    }

    /// <summary>The account a process runs as, or null when that cannot be read (the process is gone, or may not be opened).</summary>
    public static SecurityIdentifier? TryGetProcessUser(int processId)
    {
        if (processId == 0)
        {
            return null;
        }

        IntPtr process = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (process == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            if (!OpenProcessToken(process, TokenQuery, out IntPtr token))
            {
                return null;
            }

            try
            {
                using var owner = new WindowsIdentity(token);
                return owner.User;
            }
            catch (Exception ex) when (ex is ArgumentException or SecurityException or UnauthorizedAccessException)
            {
                return null;
            }
            finally
            {
                CloseHandle(token);
            }
        }
        finally
        {
            CloseHandle(process);
        }
    }

    /// <summary>
    /// The account of the Windows desktop on this screen (the process of the shell's desktop window, explorer.exe):
    /// the user who is signed in here. Null when there is no shell or its account cannot be read.
    /// </summary>
    /// <param name="found">
    /// False when this session has no shell window at all: while Explorer restarts, with a shell of another kind
    /// that has none, and in session 0, where services and the system account run.
    /// </param>
    public static SecurityIdentifier? TryGetShellUser(out bool found)
    {
        IntPtr shell = GetShellWindow();
        found = shell != IntPtr.Zero;
        return found ? TryGetProcessUser(ProcessOfWindow(shell)) : null;
    }

    /// <summary>
    /// Switches on the right to open the processes of other accounts (SeDebugPrivilege). An administrator's
    /// elevated token holds that right but keeps it switched off; without it, the administrator part could not see
    /// which program another user runs from the program folder. Returns 0, or the Windows error code when it could
    /// not be switched on (1300: this token does not hold the right, as a token without administrator rights).
    /// </summary>
    public static int EnableDebugPrivilege()
    {
        if (!OpenProcessToken(GetCurrentProcess(), TokenAdjustPrivileges | TokenQuery, out IntPtr token))
        {
            return Marshal.GetLastWin32Error();
        }

        try
        {
            if (!LookupPrivilegeValueW(null, "SeDebugPrivilege", out Luid luid))
            {
                return Marshal.GetLastWin32Error();
            }

            var privileges = new TokenPrivileges { Count = 1, Luid = luid, Attributes = SePrivilegeEnabled };
            if (!AdjustTokenPrivileges(token, false, ref privileges, 0, IntPtr.Zero, IntPtr.Zero))
            {
                return Marshal.GetLastWin32Error();
            }

            // It "succeeds" also when the token does not hold the right; only the last error tells.
            int error = Marshal.GetLastWin32Error();
            return error == ErrorNotAllAssigned ? error : 0;
        }
        finally
        {
            CloseHandle(token);
        }
    }

    /// <summary>
    /// True when this process runs with administrator rights: elevated through the administrator prompt, or an
    /// administrator's full rights with the prompt switched off.
    /// </summary>
    public static bool IsElevated()
    {
        if (!OpenProcessToken(GetCurrentProcess(), TokenQuery, out IntPtr token))
        {
            return false;
        }

        try
        {
            return GetTokenInformation(token, TokenElevationClass, out int elevated, sizeof(int), out _) && elevated != 0;
        }
        finally
        {
            CloseHandle(token);
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern uint RegisterWindowMessageW(string name);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool PostMessageW(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    /// <summary>The full path of a process's program file, or null when it cannot be read (another user's process, or gone).</summary>
    public static string? TryGetProcessPath(int processId)
    {
        IntPtr process = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (process == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return TryGetProcessPath(process);
        }
        finally
        {
            CloseHandle(process);
        }
    }

    /// <summary>The full path of the program file of an open process, or null when it cannot be read.</summary>
    public static string? TryGetProcessPath(IntPtr process) => QueryImageName(process, 0);

    /// <summary>
    /// The program file of a process, both as a full path and as the kernel names it (see
    /// <see cref="TryGetNativeProcessPath"/>), read from one open handle; false when the process cannot be opened.
    /// Either name may still be null when it cannot be read.
    /// </summary>
    public static bool TryGetProcessPaths(int processId, out string? path, out string? nativePath)
    {
        path = null;
        nativePath = null;
        IntPtr process = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (process == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            path = QueryImageName(process, 0);
            nativePath = QueryImageName(process, ProcessNameNative);
            return true;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    /// <summary>
    /// The program file of an open process as the kernel names it (\Device\HarddiskVolume3\...), or null. The
    /// same file has the same such name for every process and account, whatever drive letters they see.
    /// </summary>
    public static string? TryGetNativeProcessPath(IntPtr process) => QueryImageName(process, ProcessNameNative);

    /// <summary>The process that owns a window, or 0.</summary>
    public static int ProcessOfWindow(IntPtr hwnd) => GetWindowThreadProcessId(hwnd, out uint processId) == 0 ? 0 : (int)processId;

    /// <summary>Opens a process to wait for its end (zero when it is gone or may not be opened); close it with <see cref="CloseProcess"/>.</summary>
    public static IntPtr OpenProcessToWait(int processId) => OpenProcess(Synchronize | ProcessQueryLimitedInformation, false, processId);

    /// <summary>True when the process has ended, waiting up to <paramref name="milliseconds"/> for it.</summary>
    public static bool WaitForProcessEnd(IntPtr process, uint milliseconds) => WaitForSingleObject(process, milliseconds) == WaitObject0;

    public static void CloseProcess(IntPtr process) => CloseHandle(process);

    [DllImport("kernel32.dll")]
    public static extern IntPtr GetCurrentProcess();

    /// <summary>
    /// Sends a text to a window with WM_COPYDATA, giving up after <paramref name="milliseconds"/> or when the
    /// window's program hangs. False when it did not arrive.
    /// </summary>
    public static bool SendCopyData(IntPtr hwnd, IntPtr kind, string text, uint milliseconds)
    {
        IntPtr data = Marshal.StringToHGlobalUni(text);
        try
        {
            var copy = new CopyDataStruct { Data = kind, Size = (text.Length + 1) * 2, Pointer = data };
            return SendMessageTimeoutW(hwnd, WmCopyData, IntPtr.Zero, ref copy, SmtoAbortIfHung, milliseconds, out _) != IntPtr.Zero;
        }
        finally
        {
            Marshal.FreeHGlobal(data);
        }
    }

    /// <summary>
    /// Reads the text of a WM_COPYDATA message (<paramref name="lParam"/>) whose kind passes <paramref name="accept"/>;
    /// false for any other, and for one larger than <paramref name="maxChars"/> characters.
    /// </summary>
    public static bool TryReadCopyData(IntPtr lParam, Func<long, bool> accept, int maxChars, out long kind, out string text)
    {
        kind = 0;
        text = "";
        if (lParam == IntPtr.Zero)
        {
            return false;
        }

        var copy = Marshal.PtrToStructure<CopyDataStruct>(lParam);
        kind = copy.Data.ToInt64();
        if (!accept(kind) || copy.Pointer == IntPtr.Zero || copy.Size <= 0 || copy.Size % 2 != 0 || copy.Size > (maxChars + 1) * 2)
        {
            return false;
        }

        text = Marshal.PtrToStringUni(copy.Pointer, copy.Size / 2).TrimEnd('\0');
        return true;
    }

    /// <summary>Shows or hides the administrator shield on a button (it must have the system look, FlatStyle.System).</summary>
    public static void SetButtonShield(IntPtr button, bool shield) => SendMessageW(button, BcmSetShield, IntPtr.Zero, shield ? new IntPtr(1) : IntPtr.Zero);

    /// <summary>
    /// The final path of a file, after drive letters, links and mount points are resolved (\\?\UNC\server\share\...
    /// for a file on the network); null when it cannot be read.
    /// </summary>
    public static string? TryGetFinalPath(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var buffer = new StringBuilder(1024);
            uint length = GetFinalPathNameByHandleW(file.SafeFileHandle, buffer, (uint)buffer.Capacity, 0);
            return length > 0 && length < buffer.Capacity ? buffer.ToString(0, (int)length) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or SecurityException)
        {
            return null;
        }
    }

    /// <summary>Asks Windows to delete a file or an (empty) folder when the PC starts next. Needs administrator rights.</summary>
    public static bool DeleteAtRestart(string path) => MoveFileExW(path, null, MoveFileDelayUntilReboot);

    /// <summary>
    /// Creates a folder that must not be there yet; returns 0, or the Windows error code (183 when a file or
    /// folder of that name exists already: unlike <see cref="Directory.CreateDirectory(string)"/>, an existing
    /// folder, which someone else may have made and filled, is never taken for a new one).
    /// </summary>
    public static int CreateNewDirectory(string path) => CreateDirectoryW(path, IntPtr.Zero) ? 0 : Marshal.GetLastWin32Error();

    /// <summary>
    /// True when another program has the file or folder open (a try to open it for reading without sharing fails
    /// with a sharing violation). A link is looked at itself, never followed. A handle that only reads the
    /// attributes does not show up this way.
    /// </summary>
    public static bool IsInUse(string path, bool folder)
    {
        using SafeFileHandle handle = CreateFileW(path, FileReadData, 0, IntPtr.Zero, OpenExisting, FileFlagOpenReparsePoint | (folder ? FileFlagBackupSemantics : 0), IntPtr.Zero);
        return handle.IsInvalid && Marshal.GetLastWin32Error() == ErrorSharingViolation;
    }

    /// <summary>
    /// True when a program has the folder itself open in a way that keeps it from being renamed, as a command
    /// prompt has its current folder: a try to open the folder for deleting, sharing everything, fails with a
    /// sharing violation. A window that shows the folder (Explorer) shares it and does not count. A link is
    /// looked at itself, never followed.
    /// </summary>
    public static bool IsHeldOpen(string folder)
    {
        using SafeFileHandle handle = CreateFileW(folder, DeleteAccess, FileShareAll, IntPtr.Zero, OpenExisting, FileFlagBackupSemantics | FileFlagOpenReparsePoint, IntPtr.Zero);
        return handle.IsInvalid && Marshal.GetLastWin32Error() == ErrorSharingViolation;
    }

    /// <summary>
    /// True only when there is no file or folder of that name (Windows answers "not found"). False when there is
    /// one, and also when that cannot be told (no access, say).
    /// </summary>
    public static bool IsMissing(string path) =>
        GetFileAttributesW(path) == InvalidFileAttributes && Marshal.GetLastWin32Error() is ErrorFileNotFound or ErrorPathNotFound;

    /// <summary>
    /// Appends bytes to a file (creating it if needed), but only to a plain file: false, and nothing written, when
    /// the name is a link (a symbolic link or another reparse point, which is opened as itself and never followed)
    /// or a file with more than one name (a hard link). Throws an <see cref="IOException"/> when it cannot be opened.
    /// </summary>
    public static bool AppendToPlainFile(string path, byte[] bytes)
    {
        using SafeFileHandle file = CreateFileW(path, FileAppendData | FileReadAttributes | Synchronize, FileShareRead, IntPtr.Zero, OpenAlways, FileAttributeNormal | FileFlagOpenReparsePoint, IntPtr.Zero);
        if (file.IsInvalid)
        {
            throw new IOException($"Could not open {path} (error {Marshal.GetLastWin32Error()}).");
        }

        if (!GetFileInformationByHandle(file, out ByHandleFileInformation info)
            || (info.FileAttributes & FileAttributeReparsePoint) != 0 || info.NumberOfLinks != 1)
        {
            return false;
        }

        if (!WriteFile(file, bytes, bytes.Length, out int written, IntPtr.Zero) || written != bytes.Length)
        {
            throw new IOException($"Could not write to {path} (error {Marshal.GetLastWin32Error()}).");
        }

        return true;
    }

    /// <summary>True when the certificate's signature checks out with its own public key: it is self-signed, not issued by another one.</summary>
    public static bool IsSignedByItself(X509Certificate2 certificate)
    {
        bool valid = CryptVerifyCertificateSignatureEx(
            IntPtr.Zero, X509AsnEncoding | Pkcs7AsnEncoding, CryptVerifyCertSignSubjectCert, certificate.Handle, CryptVerifyCertSignIssuerCert, certificate.Handle, 0, IntPtr.Zero);
        GC.KeepAlive(certificate);
        return valid;
    }

    /// <summary>
    /// WinVerifyTrust for a file's Authenticode signature: 0 when file and signature are intact and the certificate
    /// chains to a root this PC trusts, otherwise an error code (TRUST_E_NOSIGNATURE, CERT_E_UNTRUSTEDROOT, ...).
    /// No window, no revocation check, nothing fetched from the network.
    /// </summary>
    public static int VerifyFileSignature(string path)
    {
        IntPtr pathText = Marshal.StringToHGlobalUni(path);
        IntPtr fileInfo = Marshal.AllocHGlobal(Marshal.SizeOf<WintrustFileInfo>());
        try
        {
            Marshal.StructureToPtr(new WintrustFileInfo { Size = (uint)Marshal.SizeOf<WintrustFileInfo>(), FilePath = pathText }, fileInfo, false);
            var data = new WintrustData
            {
                Size = (uint)Marshal.SizeOf<WintrustData>(),
                UiChoice = WtdUiNone,
                RevocationChecks = WtdRevokeNone,
                UnionChoice = WtdChoiceFile,
                File = fileInfo,
                StateAction = WtdStateActionVerify,
                ProviderFlags = WtdRevocationCheckNone | WtdCacheOnlyUrlRetrieval,
            };
            Guid action = GenericVerifyV2;
            int result = WinVerifyTrust(new IntPtr(-1), ref action, ref data);

            // The verify step keeps state that only the close step frees.
            data.StateAction = WtdStateActionClose;
            WinVerifyTrust(new IntPtr(-1), ref action, ref data);
            return result;
        }
        finally
        {
            Marshal.FreeHGlobal(fileInfo);
            Marshal.FreeHGlobal(pathText);
        }
    }

    private static string? QueryImageName(IntPtr process, uint flags)
    {
        var buffer = new StringBuilder(1024);
        int length = buffer.Capacity;
        return QueryFullProcessImageNameW(process, flags, buffer, ref length) ? buffer.ToString(0, length) : null;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SendMessageTimeoutW(IntPtr hwnd, int message, IntPtr wParam, ref CopyDataStruct lParam, uint flags, uint timeout, out IntPtr result);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageW(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(IntPtr token, int informationClass, out int information, int length, out int returnLength);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LookupPrivilegeValueW(string? systemName, string name, out Luid luid);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AdjustTokenPrivileges(IntPtr token, [MarshalAs(UnmanagedType.Bool)] bool disableAll, ref TokenPrivileges newState, int bufferLength, IntPtr previousState, IntPtr returnLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, int processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, StringBuilder name, ref int size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, StringBuilder path, uint length, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MoveFileExW(string existing, string? replacement, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateDirectoryW(string path, IntPtr securityAttributes);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr template);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFileAttributesW(string name);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out ByHandleFileInformation information);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WriteFile(SafeFileHandle file, byte[] buffer, int count, out int written, IntPtr overlapped);

    [DllImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptVerifyCertificateSignatureEx(IntPtr cryptProvider, uint encoding, uint subjectType, IntPtr subject, uint issuerType, IntPtr issuer, uint flags, IntPtr extra);

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, ref WintrustData data);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    [StructLayout(LayoutKind.Sequential)]
    private struct CopyDataStruct
    {
        public IntPtr Data;
        public int Size;
        public IntPtr Pointer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Luid
    {
        public uint LowPart;
        public int HighPart;
    }

    /// <summary>TOKEN_PRIVILEGES with room for one privilege.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct TokenPrivileges
    {
        public int Count;
        public Luid Luid;
        public uint Attributes;
    }

    /// <summary>BY_HANDLE_FILE_INFORMATION; its FILETIME members (here as 64-bit numbers) are 4-byte aligned.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public long CreationTime;
        public long LastAccessTime;
        public long LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WintrustFileInfo
    {
        public uint Size;
        public IntPtr FilePath;
        public IntPtr File;
        public IntPtr KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WintrustData
    {
        public uint Size;
        public IntPtr PolicyCallbackData;
        public IntPtr SipClientData;
        public uint UiChoice;
        public uint RevocationChecks;
        public uint UnionChoice;
        public IntPtr File;
        public uint StateAction;
        public IntPtr StateData;
        public IntPtr UrlReference;
        public uint ProviderFlags;
        public uint UiContext;
        public IntPtr SignatureSettings;
    }
}
