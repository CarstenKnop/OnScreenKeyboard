using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

// The admin check runs this program elevated. The system DLLs it calls are then taken from System32 only, never from
// the folder it was started from or from the current directory.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace TouchTest;

/// <summary>
/// Win32 declarations for the checks of the installed keyboard (--installed): processes, their access tokens, the
/// process tree and a job object, top-level windows, the desktop that receives input, the user's last input, the power
/// state of the display, named pipes, and files opened without following a link.
/// </summary>
internal static unsafe partial class NativeMethods
{
    internal const uint PROCESS_TERMINATE = 0x0001;
    internal const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    internal const uint SYNCHRONIZE = 0x00100000;
    internal const uint TOKEN_QUERY = 0x0008;

    internal const uint WAIT_OBJECT_0 = 0;

    internal const uint TH32CS_SNAPPROCESS = 0x00000002;
    internal static readonly nint InvalidHandleValue = -1;

    /// <summary>JOBOBJECTINFOCLASS JobObjectExtendedLimitInformation.</summary>
    internal const int JobObjectExtendedLimitInformation = 9;

    /// <summary>Every process in the job is ended when the last handle to the job closes.</summary>
    internal const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x00002000;

    internal const uint GENERIC_READ = 0x80000000;
    internal const uint GENERIC_WRITE = 0x40000000;
    internal const uint DELETE = 0x00010000;
    internal const uint READ_CONTROL = 0x00020000;
    internal const uint FILE_READ_ATTRIBUTES = 0x0080;
    internal const uint FILE_SHARE_NONE = 0;
    internal const uint FILE_SHARE_READ = 0x1;
    internal const uint CREATE_NEW = 1;
    internal const uint OPEN_EXISTING = 3;
    internal const uint FILE_ATTRIBUTE_DIRECTORY = 0x10;
    internal const uint FILE_ATTRIBUTE_NORMAL = 0x80;
    internal const uint FILE_ATTRIBUTE_REPARSE_POINT = 0x400;

    /// <summary>Opens a junction or symbolic link itself instead of what it points to (for the last part of the path).</summary>
    internal const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;

    /// <summary>GetFinalPathNameByHandle: the normalized name with a drive letter (FILE_NAME_NORMALIZED | VOLUME_NAME_DOS).</summary>
    internal const uint FinalPathNormalizedDos = 0;

    /// <summary>FILE_INFO_BY_HANDLE_CLASS FileDispositionInfo: deletes the file of the handle when the handle closes.</summary>
    internal const int FileDispositionInfo = 4;

    internal const int ERROR_FILE_NOT_FOUND = 2;
    internal const int ERROR_PATH_NOT_FOUND = 3;
    internal const int ERROR_FILE_EXISTS = 80;

    /// <summary>The owner in a new security descriptor is not one the caller may set (Administrators needs elevation).</summary>
    internal const int ERROR_INVALID_OWNER = 1307;

    /// <summary>SE_OBJECT_TYPE SE_FILE_OBJECT.</summary>
    internal const int SE_FILE_OBJECT = 1;

    internal const uint OWNER_SECURITY_INFORMATION = 0x1;
    internal const uint DACL_SECURITY_INFORMATION = 0x4;

    /// <summary>TOKEN_INFORMATION_CLASS TokenUser: TOKEN_USER (the account of the token).</summary>
    internal const int TokenUserClass = 1;

    /// <summary>TOKEN_INFORMATION_CLASS TokenElevationType: TOKEN_ELEVATION_TYPE (1 default, 2 full, 3 limited).</summary>
    internal const int TokenElevationTypeClass = 18;

    /// <summary>TOKEN_INFORMATION_CLASS TokenElevation: TOKEN_ELEVATION (a DWORD, non-zero when elevated).</summary>
    internal const int TokenElevationClass = 20;

    /// <summary>TOKEN_INFORMATION_CLASS TokenIntegrityLevel: TOKEN_MANDATORY_LABEL.</summary>
    internal const int TokenIntegrityLevelClass = 25;

    /// <summary>TOKEN_INFORMATION_CLASS TokenUIAccess: a DWORD, non-zero when the process has UI access.</summary>
    internal const int TokenUIAccessClass = 26;

    internal const int ERROR_ACCESS_DENIED = 5;

    internal const uint DESKTOP_READOBJECTS = 0x0001;
    internal const int UOI_NAME = 2;

    internal const uint ES_SYSTEM_REQUIRED = 0x00000001;
    internal const uint ES_DISPLAY_REQUIRED = 0x00000002;
    internal const uint ES_CONTINUOUS = 0x80000000;

    internal const uint DEVICE_NOTIFY_CALLBACK = 2;
    internal const uint PBT_POWERSETTINGCHANGE = 0x8013;

    /// <summary>GUID_CONSOLE_DISPLAY_STATE: the display of the console session is off (0), on (1) or dimmed (2).</summary>
    internal static readonly Guid ConsoleDisplayState = new("6fe69556-704a-47a0-8f24-c28d936fda47");

    /// <summary>FOLDERID_ProgramFiles: the Program Files folder of this process (the 32-bit one in a 32-bit process).</summary>
    internal static readonly Guid FolderIdProgramFiles = new("905e63b6-c1bf-494e-b29c-65b732d3d21a");

    /// <summary>FOLDERID_ProgramFilesX86: the 32-bit Program Files folder.</summary>
    internal static readonly Guid FolderIdProgramFilesX86 = new("7c5a40ef-a0fb-4bfc-874a-c0f2e0b9fa8e");

    /// <summary>FOLDERID_ProgramFilesX64: the 64-bit Program Files folder (Windows names it only for a 64-bit process).</summary>
    internal static readonly Guid FolderIdProgramFilesX64 = new("6d809377-6af0-444b-8957-a3773f02200e");

    private const int ImagePathCapacity = 1024;
    private const int UserObjectNameCapacity = 256;

    [StructLayout(LayoutKind.Sequential)]
    internal struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS
    {
        public nint Callback;
        public nint Context;
    }

    /// <summary>POWERBROADCAST_SETTING; <see cref="Data"/> is the first byte of <see cref="DataLength"/> bytes.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct POWERBROADCAST_SETTING
    {
        public Guid PowerSetting;
        public uint DataLength;
        public byte Data;
    }

    /// <summary>PROCESSENTRY32W (TlHelp32.h): 568 bytes on x64, 556 on x86.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct PROCESSENTRY32W
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public nuint th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        public fixed char szExeFile[260];
    }

    /// <summary>JOBOBJECT_BASIC_LIMIT_INFORMATION (WinNT.h).</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize;
        public nuint MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    /// <summary>IO_COUNTERS (WinNT.h).</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct IO_COUNTERS
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    /// <summary>JOBOBJECT_EXTENDED_LIMIT_INFORMATION (WinNT.h): 144 bytes on x64, 112 on x86.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
        public IO_COUNTERS IoInfo;
        public nuint ProcessMemoryLimit;
        public nuint JobMemoryLimit;
        public nuint PeakProcessMemoryUsed;
        public nuint PeakJobMemoryUsed;
    }

    /// <summary>BY_HANDLE_FILE_INFORMATION (fileapi.h), 52 bytes; each FILETIME as its two DWORDs.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct BY_HANDLE_FILE_INFORMATION
    {
        public uint dwFileAttributes;
        public uint ftCreationTimeLow;
        public uint ftCreationTimeHigh;
        public uint ftLastAccessTimeLow;
        public uint ftLastAccessTimeHigh;
        public uint ftLastWriteTimeLow;
        public uint ftLastWriteTimeHigh;
        public uint dwVolumeSerialNumber;
        public uint nFileSizeHigh;
        public uint nFileSizeLow;
        public uint nNumberOfLinks;
        public uint nFileIndexHigh;
        public uint nFileIndexLow;
    }

    /// <summary>SECURITY_ATTRIBUTES (minwinbase.h): the security descriptor of a new file or folder.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct SECURITY_ATTRIBUTES
    {
        public int nLength;
        public void* lpSecurityDescriptor;
        public int bInheritHandle;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial nint OpenProcess(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, uint processId);

    /// <summary>OpenProcess with the handle in a <see cref="SafeProcessHandle"/> (invalid when the call failed).</summary>
    [LibraryImport("kernel32.dll", EntryPoint = "OpenProcess", SetLastError = true)]
    internal static partial SafeProcessHandle OpenProcessHandle(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, uint processId);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool QueryFullProcessImageName(nint process, uint flags, char* exeName, ref uint size);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool QueryImageName(SafeProcessHandle process, uint flags, char* exeName, ref uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetProcessTimes(SafeProcessHandle process, out long creationTime, out long exitTime, out long kernelTime, out long userTime);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool TerminateProcess(SafeProcessHandle process, uint exitCode);

    /// <summary>WaitForSingleObject on a process handle: <see cref="WAIT_OBJECT_0"/> once the process has ended.</summary>
    [LibraryImport("kernel32.dll", EntryPoint = "WaitForSingleObject", SetLastError = true)]
    internal static partial uint WaitForProcess(SafeProcessHandle process, uint milliseconds);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial nint CreateToolhelp32Snapshot(uint flags, uint processId);

    [LibraryImport("kernel32.dll", EntryPoint = "Process32FirstW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool Process32First(nint snapshot, PROCESSENTRY32W* entry);

    [LibraryImport("kernel32.dll", EntryPoint = "Process32NextW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool Process32Next(nint snapshot, PROCESSENTRY32W* entry);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateJobObjectW", SetLastError = true)]
    internal static partial nint CreateJobObject(nint attributes, nint name);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetInformationJobObject(nint job, int informationClass, void* information, uint length);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool AssignProcessToJobObject(nint job, nint process);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint clientProcessId);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    internal static partial SafeFileHandle CreateFile(string fileName, uint desiredAccess, uint shareMode, nint securityAttributes, uint creationDisposition, uint flagsAndAttributes, nint templateFile);

    [LibraryImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", SetLastError = true)]
    internal static partial uint GetFinalPathNameByHandle(SafeFileHandle file, char* path, uint length, uint flags);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetFileInformationByHandle(SafeFileHandle file, out BY_HANDLE_FILE_INFORMATION information);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetFileInformationByHandle(SafeFileHandle file, int informationClass, void* information, uint size);

    [LibraryImport("kernel32.dll", EntryPoint = "GetLongPathNameW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    internal static partial uint GetLongPathName(string shortPath, char* longPath, uint length);

    /// <summary>Returns 0 or the Win32 error (not through GetLastError); free the security descriptor with LocalFree.</summary>
    [LibraryImport("advapi32.dll")]
    internal static partial uint GetSecurityInfo(SafeFileHandle handle, int objectType, uint securityInfo, nint* owner, nint* group, nint* dacl, nint* sacl, nint* securityDescriptor);

    [LibraryImport("advapi32.dll")]
    internal static partial uint GetSecurityDescriptorLength(nint securityDescriptor);

    [LibraryImport("kernel32.dll")]
    internal static partial nint LocalFree(nint memory);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextW")]
    internal static partial int GetWindowText(nint hWnd, char* text, int maxCount);

    [LibraryImport("user32.dll")]
    internal static partial nint GetShellWindow();

    [LibraryImport("kernel32.dll")]
    internal static partial nint GetCurrentProcess();

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool OpenProcessToken(nint process, uint desiredAccess, out nint token);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetTokenInformation(nint token, int informationClass, void* information, uint length, out uint returnLength);

    [LibraryImport("advapi32.dll")]
    internal static partial byte* GetSidSubAuthorityCount(nint sid);

    [LibraryImport("advapi32.dll")]
    internal static partial uint* GetSidSubAuthority(nint sid, uint index);

    [LibraryImport("user32.dll", EntryPoint = "FindWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint FindWindowEx(nint parent, nint childAfter, string? className, string? windowName);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool EnumWindows(nint callback, nint data);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsWindowVisible(nint hWnd);

    [LibraryImport("user32.dll")]
    internal static partial nint GetKeyboardLayout(uint threadId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetLastInputInfo(ref LASTINPUTINFO info);

    /// <summary>The tick count that <see cref="GetLastInputInfo"/> uses (Environment.TickCount can differ from it).</summary>
    [LibraryImport("kernel32.dll")]
    internal static partial uint GetTickCount();

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial nint OpenInputDesktop(uint flags, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint desiredAccess);

    [LibraryImport("user32.dll")]
    internal static partial nint GetThreadDesktop(uint threadId);

    [LibraryImport("user32.dll", EntryPoint = "GetUserObjectInformationW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetUserObjectInformation(nint obj, int index, void* information, uint length, out uint lengthNeeded);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CloseDesktop(nint desktop);

    [LibraryImport("kernel32.dll")]
    internal static partial uint SetThreadExecutionState(uint flags);

    [LibraryImport("powrprof.dll")]
    internal static partial uint PowerSettingRegisterNotification(in Guid settingGuid, uint flags, nint recipient, out nint registrationHandle);

    [LibraryImport("powrprof.dll")]
    internal static partial uint PowerSettingUnregisterNotification(nint registrationHandle);

    /// <summary>Returns an HRESULT; free the path with CoTaskMemFree, also when the call failed.</summary>
    [LibraryImport("shell32.dll")]
    internal static partial int SHGetKnownFolderPath(in Guid folderId, uint flags, nint token, out nint path);

    /// <summary>
    /// The path of a known folder as Windows has it (SHGetKnownFolderPath, which does not read environment variables such
    /// as ProgramFiles), or null when Windows names none. Unlike Environment.GetFolderPath, it never falls back to an
    /// environment variable.
    /// </summary>
    internal static string? KnownFolderPath(Guid folderId)
    {
        int result = SHGetKnownFolderPath(folderId, 0, 0, out nint path);
        try
        {
            return result == 0 && path != 0 ? Marshal.PtrToStringUni(path) : null;
        }
        finally
        {
            Marshal.FreeCoTaskMem(path);
        }
    }

    /// <summary>
    /// The full path of the exe a process runs, or null when it cannot be read. PROCESS_QUERY_LIMITED_INFORMATION is
    /// enough, which Windows grants for processes of the same user at a higher integrity level too.
    /// </summary>
    internal static string? ImagePathOf(uint processId)
    {
        nint process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (process == 0)
        {
            return null;
        }

        try
        {
            char* buffer = stackalloc char[ImagePathCapacity];
            uint size = ImagePathCapacity;
            return QueryFullProcessImageName(process, 0, buffer, ref size) ? new string(buffer, 0, (int)size) : null;
        }
        finally
        {
            _ = CloseHandle(process);
        }
    }

    /// <summary>The full path of the exe of an open process, or null when it cannot be read.</summary>
    internal static string? ImagePathOf(SafeProcessHandle process)
    {
        char* buffer = stackalloc char[ImagePathCapacity];
        uint size = ImagePathCapacity;
        return QueryImageName(process, 0, buffer, ref size) ? new string(buffer, 0, (int)size) : null;
    }

    /// <summary>When an open process started (a FILETIME in UTC), or null when it cannot be read.</summary>
    internal static long? CreationTimeOf(SafeProcessHandle process) =>
        GetProcessTimes(process, out long creation, out _, out _, out _) ? creation : null;

    /// <summary>
    /// The processes whose parent process id is <paramref name="parentId"/>, from one snapshot of all processes. The
    /// caller must rule out a reused id (for example by the start time). Throws <see cref="RunAbortedException"/> when no
    /// snapshot can be taken.
    /// </summary>
    internal static IReadOnlyList<uint> ChildProcessIds(uint parentId)
    {
        nint snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (snapshot == InvalidHandleValue)
        {
            throw new RunAbortedException(string.Create(
                CultureInfo.InvariantCulture,
                $"the list of processes could not be read (CreateToolhelp32Snapshot failed with Win32 error {Marshal.GetLastPInvokeError()})"));
        }

        try
        {
            var children = new List<uint>();
            var entry = new PROCESSENTRY32W { dwSize = (uint)sizeof(PROCESSENTRY32W) };
            for (bool more = Process32First(snapshot, &entry); more; more = Process32Next(snapshot, &entry))
            {
                if (entry.th32ParentProcessID == parentId && entry.th32ProcessID != parentId)
                {
                    children.Add(entry.th32ProcessID);
                }
            }

            return children;
        }
        finally
        {
            _ = CloseHandle(snapshot);
        }
    }

    /// <summary>The title of a window (GetWindowText; for a window of another process, its caption text), or an empty string.</summary>
    internal static string WindowTextOf(nint hWnd)
    {
        const int Capacity = 512;
        char* buffer = stackalloc char[Capacity];
        int length = GetWindowText(hWnd, buffer, Capacity);
        return length > 0 ? new string(buffer, 0, length) : "";
    }

    /// <summary>A DWORD-sized value of an access token, or null when it cannot be read.</summary>
    internal static uint? TokenDword(nint token, int informationClass)
    {
        uint value = 0;
        return GetTokenInformation(token, informationClass, &value, sizeof(uint), out _) ? value : null;
    }

    /// <summary>The account (user SID) of an access token, or null when it cannot be read.</summary>
    internal static SecurityIdentifier? TokenUser(nint token)
    {
        // TOKEN_USER (a SID_AND_ATTRIBUTES whose first member points to the SID) and the SID, which follows it.
        const int Size = 256;
        byte* buffer = stackalloc byte[Size];
        if (!GetTokenInformation(token, TokenUserClass, buffer, Size, out _))
        {
            return null;
        }

        return new SecurityIdentifier(*(nint*)buffer);
    }

    /// <summary>The integrity level of an access token as the last sub-authority of its label SID (0x3000 for high), or null.</summary>
    internal static uint? TokenIntegrityLevel(nint token)
    {
        // TOKEN_MANDATORY_LABEL and the SID it points to, which follows it in the same buffer (28 bytes on x64).
        const int Size = 64;
        byte* buffer = stackalloc byte[Size];
        if (!GetTokenInformation(token, TokenIntegrityLevelClass, buffer, Size, out _))
        {
            return null;
        }

        nint sid = *(nint*)buffer;
        byte count = *GetSidSubAuthorityCount(sid);
        return count == 0 ? null : *GetSidSubAuthority(sid, (uint)count - 1);
    }

    /// <summary>The name of a window station or desktop (UOI_NAME), or an empty string.</summary>
    internal static string UserObjectName(nint obj)
    {
        char* buffer = stackalloc char[UserObjectNameCapacity];
        return GetUserObjectInformation(obj, UOI_NAME, buffer, UserObjectNameCapacity * sizeof(char), out _) ? new string(buffer) : "";
    }

    /// <summary>All top-level windows of this desktop, in z-order (EnumWindows).</summary>
    internal static IReadOnlyList<nint> TopLevelWindows()
    {
        var handles = new List<nint>();
        GCHandle list = GCHandle.Alloc(handles);
        try
        {
            var callback = (delegate* unmanaged[Stdcall]<nint, nint, int>)&OnTopLevelWindow;
            _ = EnumWindows((nint)callback, GCHandle.ToIntPtr(list));
        }
        finally
        {
            list.Free();
        }

        return handles;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int OnTopLevelWindow(nint hwnd, nint data)
    {
        if (GCHandle.FromIntPtr(data).Target is List<nint> handles)
        {
            handles.Add(hwnd);
        }

        return 1;
    }
}
