using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using Microsoft.Win32.SafeHandles;
using static TouchTest.NativeMethods;

namespace TouchTest;

/// <summary>
/// Replaces a file in a folder that normal-rights programs may change, from a process that may run as administrator,
/// without following a link: such a program could otherwise swap the file or a folder above it for a junction, a
/// symbolic link or a hard link between a check and the write, and the administrator write would land elsewhere. Every
/// check is made on an open handle, and the file opened is never the target of a link. The file must be on a local
/// drive: one that Windows opens on a network path (\\server\share, also through a mapped drive) is refused.
/// </summary>
internal static unsafe class SafeFile
{
    // Far more than any keys file; a larger file is not read.
    private const int MaxFileBytes = 4 * 1024 * 1024;

    /// <summary>
    /// The long form of an existing folder's full path (GetLongPathNameW: no 8.3 short names), as Windows reports it
    /// for an open file. Throws <see cref="RunAbortedException"/> when the folder cannot be read.
    /// </summary>
    public static string LongPath(string directory)
    {
        string full = Path.GetFullPath(directory);
        uint needed = GetLongPathName(full, null, 0);
        if (needed == 0)
        {
            throw Failed($"the folder {full} could not be read", "GetLongPathNameW");
        }

        char[] buffer = new char[needed];
        uint length;
        fixed (char* chars = buffer)
        {
            length = GetLongPathName(full, chars, needed);
        }

        if (length == 0 || length >= needed)
        {
            throw Failed($"the folder {full} could not be read", "GetLongPathNameW");
        }

        return Path.TrimEndingDirectorySeparator(new string(buffer, 0, (int)length));
    }

    /// <summary>
    /// Deletes the file at <paramref name="path"/> when it is the regular file <paramref name="intended"/> (one name, not
    /// reached through a link) and <paramref name="isExpected"/> accepts its content; does nothing when there is no
    /// file. Throws <see cref="RunAbortedException"/> otherwise, and the file is left as it was.
    /// </summary>
    public static void DeleteIfKeysFile(string path, string intended, Func<byte[], bool> isExpected)
    {
        using SafeFileHandle old = CreateFile(path, GENERIC_READ | DELETE, FILE_SHARE_READ, 0, OPEN_EXISTING, FILE_FLAG_OPEN_REPARSE_POINT, 0);
        if (old.IsInvalid)
        {
            int error = Marshal.GetLastPInvokeError();
            if (error == ERROR_FILE_NOT_FOUND)
            {
                return;
            }

            throw new RunAbortedException(string.Create(
                CultureInfo.InvariantCulture,
                $"the existing file {path} could not be opened to check that it is a keys file (Win32 error {error}); it was not changed and nothing was injected"));
        }

        if (ProblemOf(old, intended) is { } problem)
        {
            throw new RunAbortedException($"the existing file {path} {problem}; it was not changed: pass another --keys-file or delete it (nothing was injected)");
        }

        byte[] content;
        try
        {
            content = ReadAll(old) ?? throw new RunAbortedException(
                $"the existing file {path} is larger than any keys file, so it is not one; it was not changed: pass another --keys-file or delete it (nothing was injected)");
        }
        catch (IOException ex)
        {
            throw new RunAbortedException($"the existing file {path} could not be read to check that it is a keys file: {ex.Message}; it was not changed and nothing was injected");
        }

        if (!isExpected(content))
        {
            throw new RunAbortedException($"the existing file {path} is not a keys file of this program (its \"format\" is not \"{KeysFile.Format}\"); it was not changed: pass another --keys-file or delete it (nothing was injected)");
        }

        int deleteError = MarkForDeletion(old);
        if (deleteError != 0)
        {
            throw new RunAbortedException(string.Create(
                CultureInfo.InvariantCulture,
                $"the old keys file {path} could not be deleted (Win32 error {deleteError}); nothing was written or injected"));
        }
    }

    /// <summary>
    /// Creates <paramref name="path"/> as a new file (never an existing one, never through a link at the last part of
    /// the path) and writes <paramref name="content"/> once its handle shows that it is the regular file
    /// <paramref name="intended"/> with one name. With <paramref name="security"/> the file is created with that security
    /// descriptor, and it is written only once its handle shows that <see cref="KeysFileAccess.Problem"/> finds nothing
    /// wrong with it (a drive without permissions, such as FAT, drops them). Throws <see cref="RunAbortedException"/>
    /// otherwise; the new file is deleted again then.
    /// </summary>
    public static void CreateNew(string path, string intended, byte[] content, FileSecurity? security)
    {
        byte[]? descriptor = security?.GetSecurityDescriptorBinaryForm();
        SafeFileHandle file;
        fixed (byte* descriptorBytes = descriptor)
        {
            var attributes = new SECURITY_ATTRIBUTES { nLength = sizeof(SECURITY_ATTRIBUTES), lpSecurityDescriptor = descriptorBytes };
            file = CreateFile(
                path,
                GENERIC_WRITE | DELETE | FILE_READ_ATTRIBUTES | READ_CONTROL,
                FILE_SHARE_NONE,
                descriptor == null ? 0 : (nint)(&attributes),
                CREATE_NEW,
                FILE_ATTRIBUTE_NORMAL | FILE_FLAG_OPEN_REPARSE_POINT,
                0);
        }

        using (file)
        {
            if (file.IsInvalid)
            {
                int error = Marshal.GetLastPInvokeError();
                throw new RunAbortedException(error switch
                {
                    ERROR_FILE_EXISTS => $"another program created {path} again right after the old keys file was deleted; nothing was written or injected",
                    ERROR_INVALID_OWNER => $"the keys file {path} could not be created with Administrators as its owner (Win32 error {ERROR_INVALID_OWNER}): only an elevated program can do that; nothing was injected",
                    _ => string.Create(CultureInfo.InvariantCulture, $"the keys file {path} could not be created (Win32 error {error}); nothing was injected"),
                });
            }

            WriteNew(file, path, intended, content, checkSecurity: descriptor != null);
        }
    }

    /// <summary>
    /// Opens the existing file <paramref name="path"/> for reading without following a link, checks on its handle that it
    /// is the regular file <paramref name="intended"/> with one name, and returns its content and its owner and
    /// permissions, read from that same handle. Throws <see cref="RunAbortedException"/> with
    /// <paramref name="missing"/> when there is no such file, and with the reason when it is refused.
    /// </summary>
    public static (byte[] Content, RawSecurityDescriptor Security) ReadChecked(string path, string intended, string missing)
    {
        using SafeFileHandle file = CreateFile(path, GENERIC_READ, FILE_SHARE_READ, 0, OPEN_EXISTING, FILE_FLAG_OPEN_REPARSE_POINT, 0);
        if (file.IsInvalid)
        {
            int error = Marshal.GetLastPInvokeError();
            throw new RunAbortedException(error is ERROR_FILE_NOT_FOUND or ERROR_PATH_NOT_FOUND
                ? missing
                : string.Create(CultureInfo.InvariantCulture, $"the keys file {path} could not be opened (Win32 error {error}); nothing was injected"));
        }

        if (ProblemOf(file, intended) is { } problem)
        {
            throw new RunAbortedException($"the keys file {path} {problem}: it is not used (nothing was injected)");
        }

        RawSecurityDescriptor security = SecurityOf(file, out uint securityError)
            ?? throw new RunAbortedException(string.Create(
                CultureInfo.InvariantCulture,
                $"the owner and the permissions of the keys file {path} could not be read (GetSecurityInfo failed with Win32 error {securityError}); nothing was injected"));
        byte[] content;
        try
        {
            content = ReadAll(file) ?? throw new RunAbortedException($"the keys file {path} is larger than any keys file: it is not used (nothing was injected)");
        }
        catch (IOException ex)
        {
            throw new RunAbortedException($"the keys file {path} could not be read: {ex.Message} (nothing was injected)");
        }

        return (content, security);
    }

    /// <summary>The owner and the permissions of an open file (it needs READ_CONTROL), or null and the Win32 error on failure.</summary>
    private static RawSecurityDescriptor? SecurityOf(SafeFileHandle file, out uint error)
    {
        nint descriptor = 0;
        error = GetSecurityInfo(file, SE_FILE_OBJECT, OWNER_SECURITY_INFORMATION | DACL_SECURITY_INFORMATION, null, null, null, null, &descriptor);
        if (error != 0)
        {
            return null;
        }

        try
        {
            byte[] binary = new byte[GetSecurityDescriptorLength(descriptor)];
            Marshal.Copy(descriptor, binary, 0, binary.Length);
            return new RawSecurityDescriptor(binary, 0);
        }
        finally
        {
            _ = LocalFree(descriptor);
        }
    }

    /// <summary>The whole content of an open file, or null when it is larger than any keys file.</summary>
    private static byte[]? ReadAll(SafeFileHandle file)
    {
        long length = RandomAccess.GetLength(file);
        if (length > MaxFileBytes)
        {
            return null;
        }

        byte[] content = new byte[length];
        int total = 0;
        while (total < content.Length)
        {
            int read = RandomAccess.Read(file, content.AsSpan(total), total);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        Array.Resize(ref content, total);
        return content;
    }

    /// <summary>The checks and the write of <see cref="CreateNew"/> on the new file's handle; deletes the file unless it was written.</summary>
    private static void WriteNew(SafeFileHandle file, string path, string intended, byte[] content, bool checkSecurity)
    {
        bool written = false;
        try
        {
            if (ProblemOf(file, intended) is { } problem)
            {
                throw new RunAbortedException(
                    $"the new keys file {path} {problem}; it was deleted again and nothing was injected (the keys file must be on a local drive, not on a network or subst drive, and not be reached through a link)");
            }

            if (checkSecurity)
            {
                RawSecurityDescriptor security = SecurityOf(file, out uint securityError)
                    ?? throw new RunAbortedException(string.Create(
                        CultureInfo.InvariantCulture,
                        $"the owner and the permissions of the new keys file {path} could not be read (GetSecurityInfo failed with Win32 error {securityError}); it was deleted again and nothing was injected"));
                if (KeysFileAccess.Problem(security) is { } access)
                {
                    throw new RunAbortedException(
                        $"the new keys file {path} {access}, although it was made with an owner and permissions of its own (a drive without permissions, such as FAT, drops them); it was deleted again and nothing was injected");
                }
            }

            RandomAccess.Write(file, content, 0);
            written = true;
        }
        catch (IOException ex)
        {
            throw new RunAbortedException($"the keys file {path} could not be written: {ex.Message}; it was deleted again and nothing was injected");
        }
        finally
        {
            if (!written)
            {
                _ = MarkForDeletion(file);
            }
        }
    }

    /// <summary>
    /// Null when the open file is the regular file <paramref name="intended"/> with exactly one name on a local drive;
    /// otherwise what is wrong, as the end of a sentence that starts with the file.
    /// </summary>
    private static string? ProblemOf(SafeFileHandle file, string intended)
    {
        if (!GetFileInformationByHandle(file, out BY_HANDLE_FILE_INFORMATION information))
        {
            return string.Create(CultureInfo.InvariantCulture, $"could not be checked (GetFileInformationByHandle failed with Win32 error {Marshal.GetLastPInvokeError()})");
        }

        if ((information.dwFileAttributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0)
        {
            return "is a junction, symbolic link or other reparse point";
        }

        if ((information.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0)
        {
            return "is a folder";
        }

        if (information.nNumberOfLinks != 1)
        {
            return string.Create(CultureInfo.InvariantCulture, $"has {information.nNumberOfLinks} names (hard links)");
        }

        string? final = FinalPath(file);
        if (final == null)
        {
            return string.Create(CultureInfo.InvariantCulture, $"could not be checked (GetFinalPathNameByHandleW failed with Win32 error {Marshal.GetLastPInvokeError()})");
        }

        if (final.StartsWith(@"\\", StringComparison.Ordinal))
        {
            // A \\server\share path, or a drive mapped to one: GetFinalPathNameByHandle names the share.
            return $"is on a network share, not on a local drive: Windows opened {final}";
        }

        return string.Equals(final, intended, StringComparison.OrdinalIgnoreCase)
            ? null
            : $"is not where its path says: Windows opened {final}";
    }

    /// <summary>The path of an open file as Windows resolved it (links followed), with a drive letter or as \\server\share; null on failure.</summary>
    private static string? FinalPath(SafeFileHandle file)
    {
        uint capacity = 512;
        while (true)
        {
            char[] buffer = new char[capacity];
            uint length;
            fixed (char* chars = buffer)
            {
                length = GetFinalPathNameByHandle(file, chars, capacity, FinalPathNormalizedDos);
            }

            if (length == 0)
            {
                return null;
            }

            if (length >= capacity)
            {
                // Too small: the length needed, including the terminating null.
                capacity = length + 1;
                continue;
            }

            string path = new(buffer, 0, (int)length);
            return path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ? @"\\" + path[8..]
                : path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..]
                : path;
        }
    }

    /// <summary>Marks an open file for deletion when its handle closes (FileDispositionInfo); returns 0 or the Win32 error.</summary>
    private static int MarkForDeletion(SafeFileHandle file)
    {
        byte delete = 1;
        return SetFileInformationByHandle(file, FileDispositionInfo, &delete, sizeof(byte)) ? 0 : Marshal.GetLastPInvokeError();
    }

    private static RunAbortedException Failed(string what, string call) => new(string.Create(
        CultureInfo.InvariantCulture,
        $"{what} ({call} failed with Win32 error {Marshal.GetLastPInvokeError()}); nothing was written or injected"));
}
