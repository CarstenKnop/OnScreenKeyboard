using System.Globalization;
using System.Security.AccessControl;
using System.Security.Principal;

namespace TouchTest;

/// <summary>
/// Checks that only administrators can change the folder this program runs from, and that its .NET runtime comes from
/// that folder (<see cref="RuntimeProblem()"/>). An elevated .NET program loads its own dll, its dependencies and even an
/// app-local hostfxr.dll from that folder, so a folder that a normal-rights program can change (a network share, the
/// user's profile, a folder made by the user on C:\) lets that program run code as administrator when the admin check
/// starts elevated.
/// </summary>
/// <remarks>
/// Strict on purpose: it only reads permissions and refuses anything it cannot prove. The folder must be on a local NTFS
/// or ReFS drive and not be or lie below a link; it and every file and folder below it must be owned by Administrators,
/// SYSTEM or TrustedInstaller and grant write, delete, permission or ownership rights to nobody else (an inherit-only
/// CREATOR OWNER entry, as in Program Files, is allowed); every folder above it must be owned by one of them and let
/// nobody else delete, rename or re-permission what it contains. Deny entries are not credited.
/// </remarks>
internal static class ProgramFolder
{
    // FILE_WRITE_DATA/ADD_FILE, FILE_APPEND_DATA/ADD_SUBDIRECTORY, FILE_WRITE_EA, FILE_DELETE_CHILD,
    // FILE_WRITE_ATTRIBUTES, DELETE, WRITE_DAC, WRITE_OWNER, GENERIC_ALL, GENERIC_WRITE.
    internal const int ChangeRights = 0x2 | 0x4 | 0x10 | 0x40 | 0x100 | 0x10000 | 0x40000 | 0x80000 | 0x10000000 | 0x40000000;

    // On a folder above: FILE_DELETE_CHILD, DELETE, WRITE_DAC, WRITE_OWNER, GENERIC_ALL (rename or re-permission it or what it contains).
    private const int ReplaceRights = 0x40 | 0x10000 | 0x40000 | 0x80000 | 0x10000000;

    private const int MaxEntries = 5000;

    private static readonly SecurityIdentifier Administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static readonly SecurityIdentifier LocalSystem = new(WellKnownSidType.LocalSystemSid, null);
    private static readonly SecurityIdentifier TrustedInstaller = new("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464");
    private static readonly SecurityIdentifier CreatorOwner = new(WellKnownSidType.CreatorOwnerSid, null);

    /// <summary>The folder of this program (AppContext.BaseDirectory).</summary>
    public static string Current => Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory));

    /// <summary>
    /// Null when the .NET runtime of this program comes from its own folder, as in a self-contained publish: its
    /// System.Private.CoreLib.dll lies in AppContext.BaseDirectory. Otherwise why not, as the end of a sentence about this
    /// TouchTest. The folder's permissions protect the runtime only then.
    /// </summary>
    public static string? RuntimeProblem() => RuntimeProblem(typeof(object).Assembly.Location, AppContext.BaseDirectory);

    /// <summary>
    /// Null when <paramref name="coreLibrary"/> (the file of System.Private.CoreLib) lies in <paramref name="programFolder"/>:
    /// full paths, compared without regard to case or a separator at the end. Otherwise why not.
    /// </summary>
    internal static string? RuntimeProblem(string? coreLibrary, string programFolder)
    {
        string? runtimeFolder = string.IsNullOrEmpty(coreLibrary) ? null : Path.GetDirectoryName(coreLibrary);
        if (runtimeFolder == null)
        {
            return "the folder of its .NET runtime is not known (a single-file TouchTest does not say), so it is not the self-contained publish";
        }

        return SameFolder(runtimeFolder, programFolder)
            ? null
            : $"its .NET runtime comes from {runtimeFolder}, not from its own folder {Path.TrimEndingDirectorySeparator(programFolder)}";
    }

    /// <summary>True when two folders are the same full path, without regard to case or a separator at the end.</summary>
    private static bool SameFolder(string a, string b)
    {
        try
        {
            return string.Equals(
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)),
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),
                StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>Null when only administrators can change <paramref name="folder"/>; otherwise why not (no account names).</summary>
    public static string? Problem(string folder)
    {
        string full;
        try
        {
            full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return $"{folder} is not a usable folder path ({ex.Message})";
        }

        try
        {
            return DriveProblem(full) ?? AncestorProblem(full) ?? TreeProblem(full);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            return $"the permissions of {full} could not be read: {ex.Message}";
        }
    }

    private static string? DriveProblem(string folder)
    {
        if (folder.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return $"{folder} is a network or device path";
        }

        string? root = Path.GetPathRoot(folder);
        if (string.IsNullOrEmpty(root))
        {
            return $"{folder} has no drive";
        }

        var drive = new DriveInfo(root);
        if (drive.DriveType != DriveType.Fixed)
        {
            return $"{folder} is on a {drive.DriveType.ToString().ToLowerInvariant()} drive, not on a local fixed drive";
        }

        string format = drive.DriveFormat;
        return format is "NTFS" or "ReFS" ? null : $"{folder} is on a {format} drive, which has no permissions";
    }

    /// <summary>The folders above <paramref name="folder"/>: no link, owned by an administrator account, nobody else may replace what they contain.</summary>
    private static string? AncestorProblem(string folder)
    {
        for (string? current = Path.GetDirectoryName(folder); !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
        {
            var info = new DirectoryInfo(current);
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                return $"{current}, a folder above it, is a junction or symbolic link";
            }

            RawSecurityDescriptor descriptor = Read(info.GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access));
            if (OwnerProblem(descriptor) is { } owner)
            {
                return $"{current}, a folder above it, {owner}";
            }

            if (descriptor.DiscretionaryAcl == null)
            {
                return $"{current}, a folder above it, has no permissions at all (everyone may change it)";
            }

            foreach (GenericAce entry in descriptor.DiscretionaryAcl)
            {
                if ((entry.AceFlags & AceFlags.InheritOnly) == 0 && Grants(entry, ReplaceRights, out string who))
                {
                    return $"{current}, a folder above it, lets {who} delete, rename or re-permission what it contains";
                }
            }
        }

        return null;
    }

    /// <summary>The folder and everything below it: no link, owned by an administrator account, nobody else may change it.</summary>
    private static string? TreeProblem(string folder)
    {
        var pending = new Stack<string>();
        pending.Push(folder);
        int entries = 0;
        while (pending.Count > 0)
        {
            string directory = pending.Pop();
            var info = new DirectoryInfo(directory);
            if (EntryProblem(info, info.GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access)) is { } problem)
            {
                return problem;
            }

            foreach (FileSystemInfo child in info.EnumerateFileSystemInfos())
            {
                if (++entries > MaxEntries)
                {
                    return string.Create(CultureInfo.InvariantCulture, $"{folder} holds more than {MaxEntries} files and folders; use a folder with only TouchTest in it");
                }

                if ((child.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    return $"{child.FullName} is a junction, symbolic link or other reparse point";
                }

                if (child is DirectoryInfo subfolder)
                {
                    pending.Push(subfolder.FullName);
                }
                else if (child is FileInfo file && EntryProblem(file, file.GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access)) is { } fileProblem)
                {
                    return fileProblem;
                }
            }
        }

        return null;
    }

    private static string? EntryProblem(FileSystemInfo entry, FileSystemSecurity security)
    {
        if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
        {
            return $"{entry.FullName} is a junction, symbolic link or other reparse point";
        }

        RawSecurityDescriptor descriptor = Read(security);
        if (OwnerProblem(descriptor) is { } owner)
        {
            return $"{entry.FullName} {owner}";
        }

        if (descriptor.DiscretionaryAcl == null)
        {
            return $"{entry.FullName} has no permissions at all (everyone may change it)";
        }

        foreach (GenericAce ace in descriptor.DiscretionaryAcl)
        {
            bool inheritOnly = (ace.AceFlags & AceFlags.InheritOnly) != 0;
            if (inheritOnly && ace is KnownAce known && known.SecurityIdentifier == CreatorOwner)
            {
                // Program Files gives the creator of a new item full control over it; only administrators can create one.
                continue;
            }

            if (Grants(ace, ChangeRights, out string who))
            {
                return inheritOnly
                    ? $"{entry.FullName} gives {who} write or delete rights on new files and folders created in it"
                    : $"{entry.FullName} lets {who} change or delete it";
            }
        }

        return null;
    }

    private static RawSecurityDescriptor Read(FileSystemSecurity security) => new(security.GetSecurityDescriptorBinaryForm(), 0);

    private static string? OwnerProblem(RawSecurityDescriptor descriptor) =>
        descriptor.Owner is { } owner && IsAdministrative(owner)
            ? null
            : "is not owned by Administrators, SYSTEM or TrustedInstaller (an owner can always change the permissions)";

    /// <summary>
    /// True when the entry allows any of <paramref name="rights"/> to an account other than Administrators, SYSTEM or
    /// TrustedInstaller, or is of a kind this check does not know. Deny, audit and alarm entries are not credited,
    /// which can only make the check stricter.
    /// </summary>
    internal static bool Grants(GenericAce ace, int rights, out string who)
    {
        who = "";
        switch (ace)
        {
            case QualifiedAce qualified when qualified.AceQualifier != AceQualifier.AccessAllowed:
                return false;
            case QualifiedAce allowed:
                if ((allowed.AccessMask & rights) == 0 || IsAdministrative(allowed.SecurityIdentifier))
                {
                    return false;
                }

                who = Describe(allowed.SecurityIdentifier);
                return true;
            default:
                who = "an access entry of an unknown kind";
                return true;
        }
    }

    private static bool IsAdministrative(SecurityIdentifier sid) => sid == Administrators || sid == LocalSystem || sid == TrustedInstaller;

    /// <summary>A readable name for well-known groups; other accounts are not named (no personal data in the report).</summary>
    private static string Describe(SecurityIdentifier sid) => sid.Value switch
    {
        "S-1-1-0" => "Everyone",
        "S-1-5-11" => "Authenticated Users",
        "S-1-5-32-545" => "Users",
        "S-1-5-4" => "INTERACTIVE",
        "S-1-3-0" => "CREATOR OWNER",
        "S-1-3-4" => "OWNER RIGHTS",
        "S-1-5-32-547" => "Power Users",
        _ => "an account that is not Administrators, SYSTEM or TrustedInstaller",
    };
}
