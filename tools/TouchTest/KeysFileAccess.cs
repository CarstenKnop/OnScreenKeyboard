using System.Security.AccessControl;
using System.Security.Principal;

namespace TouchTest;

/// <summary>The security of a protected keys file and of the folders made for it.</summary>
/// <param name="Folder">For each folder that is made for the keys file.</param>
/// <param name="File">For the keys file.</param>
internal sealed record KeysFileProtection(DirectorySecurity Folder, FileSecurity File);

/// <summary>
/// Who may change the keys file. The uipi check taps where the keys file says, so a program that could change the file
/// could choose those points. The installed admin check therefore makes the file, and each folder it makes for it, with
/// permissions of its own: owner Administrators, full control for Administrators and SYSTEM, read for the desktop's
/// user, nothing inherited. A folder that already exists keeps its permissions. The uipi check refuses a keys file that
/// is not owned by Administrators or that anyone else may change.
/// </summary>
internal static class KeysFileAccess
{
    // New files and folders in a folder made for the keys file get the folder's entries.
    private const InheritanceFlags Inherited = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;

    /// <summary>BUILTIN\Administrators.</summary>
    public static readonly SecurityIdentifier Administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null);

    /// <summary>NT AUTHORITY\SYSTEM.</summary>
    public static readonly SecurityIdentifier LocalSystem = new(WellKnownSidType.LocalSystemSid, null);

    /// <summary>BUILTIN\Users, the reader when the desktop's account cannot be read.</summary>
    public static readonly SecurityIdentifier Users = new(WellKnownSidType.BuiltinUsersSid, null);

    /// <summary>The protection of the installed admin check: owner Administrators, <paramref name="reader"/> may read.</summary>
    public static KeysFileProtection Protection(SecurityIdentifier reader) => Protection(Administrators, reader);

    /// <summary>
    /// Owner <paramref name="owner"/>, full control for Administrators and SYSTEM, read for <paramref name="reader"/>,
    /// nothing inherited from the folder above. Only an elevated program can make Administrators the owner; the tests
    /// use their own account instead.
    /// </summary>
    internal static KeysFileProtection Protection(SecurityIdentifier owner, SecurityIdentifier reader)
    {
        var folder = new DirectorySecurity();
        folder.SetOwner(owner);
        folder.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        folder.AddAccessRule(new FileSystemAccessRule(Administrators, FileSystemRights.FullControl, Inherited, PropagationFlags.None, AccessControlType.Allow));
        folder.AddAccessRule(new FileSystemAccessRule(LocalSystem, FileSystemRights.FullControl, Inherited, PropagationFlags.None, AccessControlType.Allow));
        folder.AddAccessRule(new FileSystemAccessRule(reader, FileSystemRights.ReadAndExecute, Inherited, PropagationFlags.None, AccessControlType.Allow));

        var file = new FileSecurity();
        file.SetOwner(owner);
        file.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        file.AddAccessRule(new FileSystemAccessRule(Administrators, FileSystemRights.FullControl, AccessControlType.Allow));
        file.AddAccessRule(new FileSystemAccessRule(LocalSystem, FileSystemRights.FullControl, AccessControlType.Allow));
        file.AddAccessRule(new FileSystemAccessRule(reader, FileSystemRights.Read, AccessControlType.Allow));
        return new KeysFileProtection(folder, file);
    }

    /// <summary>
    /// Null when the keys file is owned by Administrators and nobody but Administrators, SYSTEM and TrustedInstaller may
    /// change it; otherwise what is wrong, as the end of a sentence that starts with the file. An entry of a kind this
    /// check does not know counts as a problem; deny entries are not credited (see <see cref="ProgramFolder.Grants"/>).
    /// </summary>
    public static string? Problem(RawSecurityDescriptor descriptor)
    {
        if (descriptor.Owner != Administrators)
        {
            return "is not owned by Administrators (an owner can always change the permissions)";
        }

        if (descriptor.DiscretionaryAcl == null)
        {
            return "has no permissions at all (everyone may change it)";
        }

        foreach (GenericAce ace in descriptor.DiscretionaryAcl)
        {
            if (ProgramFolder.Grants(ace, ProgramFolder.ChangeRights, out string who))
            {
                return $"lets {who} change or delete it";
            }
        }

        return null;
    }
}
