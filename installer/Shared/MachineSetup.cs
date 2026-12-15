using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;

namespace OnScreenKeyboard.Setup;

/// <summary>
/// The machine-wide part of installing and removing: the program folder under C:\Program Files (with the .new
/// and .old folders of an update), the Start menu shortcut for everyone, the entry in Settings &gt; Apps under
/// HKEY_LOCAL_MACHINE and the trust in the release's own certificate.
/// </summary>
/// <remarks>
/// It needs administrator rights: setup runs it in its administrator part (a copy of setup started with "Run as
/// administrator", see <see cref="AdminPart"/>), in itself when it already runs as administrator, and in a test
/// run. It touches nothing of the user's own (HKEY_CURRENT_USER, the user's folders, the temp folder), because the
/// administrator part may run as another account, and it never starts the keyboard (that would run with
/// administrator rights). The program files come only from setup's own resources.
/// </remarks>
internal static class MachineSetup
{
    private const string PayloadResource = "payload.zip";
    private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The name of a program folder that a removal moved aside to delete it from there (see <see cref="MoveAside"/>):
    /// exactly the folder's name, ".removing-" and 32 lower-case hexadecimal digits.
    /// </summary>
    private static readonly Regex RemovingName = new("^" + Regex.Escape(Product.Id) + @"\.removing-[0-9a-f]{32}$", RegexOptions.CultureInvariant);

    /// <summary>True for setup (it carries the program files); false for the uninstaller.</summary>
    public static bool HasPayload => typeof(MachineSetup).Assembly.GetManifestResourceInfo(PayloadResource) is not null;

    /// <summary>Installs or updates the program for everyone. <paramref name="report"/> receives a status text and a percentage.</summary>
    public static void Install(Action<string, int> report)
    {
        string target = Product.InstallDir;
        string staging = target + ".new";
        string backup = target + ".old";
        Log.Write($"Installing the program files for everyone into {target}.");
        SettingsStore machine = SettingsStore.OpenMachine();
        TrustStore trust = TrustStore.Open(machine);

        // Before anything changes: a Start menu for everyone outside ProgramData is refused.
        string shortcut = Product.CommonStartMenuShortcut;
        if (StartMenuRefusal(shortcut) is { } refusal)
        {
            throw new SetupException($"Setup did not install the keyboard: {refusal}. Nothing was changed.");
        }

        report("Closing the keyboard if it is running\u2026", 2);
        ThrowIfStillRunning(RunningKeyboard.CloseInstalled(CloseTimeout));

        // What earlier runs left behind: certificates no entry names, and program folders a removal moved aside.
        CertificateJournal.CleanUp(machine, trust);
        DeleteRemovedFolders(target);

        // The certificate the installed release was trusted with: it goes once this release is in its place.
        string? previous = machine.GetString(Product.UninstallKey, Product.CertificateValue);

        // An earlier update whose old files could not be put back left them in the .old folder only: back they
        // go first, so that whatever happens now, a keyboard is left where its shortcuts point. Only then: such
        // an update never got as far as the entry in Settings > Apps, so that entry still names this folder. A
        // .old folder a removal could not delete (the entry is gone) is left to be deleted.
        if (!Directory.Exists(target) && IsLeftByFailedUpdate(machine, backup, target))
        {
            Log.Write("Putting back the previous version left by an earlier update.");
            Files.MoveDirectory(backup, target);
        }

        report("Copying the program files\u2026", 5);
        Files.DeleteDirectory(staging);
        Files.DeleteDirectory(backup);

        string? thumbprint = null;
        string? journaled = null;
        bool replacing = false;
        bool newInPlace = false;
        bool newShortcut = false;
        bool installed = false;
        try
        {
            Extract(staging, done => report("Copying the program files\u2026", 5 + (int)(done * 75)));
            thumbprint = TrustRelease(trust, machine, staging, report, ref journaled);

            // The new files are complete (and checked) before the old ones go: an update that fails half-way
            // leaves the old version working.
            report("Replacing the previous version\u2026", 86);
            replacing = Directory.Exists(target);
            if (replacing)
            {
                MoveOldVersionAside(target, backup);
            }

            try
            {
                Files.MoveDirectory(staging, target);
                newInPlace = true;
            }
            catch (Exception)
            {
                if (replacing)
                {
                    Files.TryMoveDirectory(backup, target);
                }

                throw;
            }

            report("Adding it to the Start menu for everyone\u2026", 90);
            newShortcut = !File.Exists(shortcut);
            ShellLink.Create(shortcut, Path.Combine(target, Product.ExeName), target, Product.Description);

            // Last: only a complete install is registered, and an update that failed before this point still has
            // the previous entry, which names the certificate of the files that are back in their place.
            report("Registering it with Windows\u2026", 94);
            WriteUninstallEntry(machine, target, thumbprint);
            machine.Save();
            installed = true;

            // From here on nothing fails the install: it is complete and registered.
            if (journaled is not null)
            {
                CertificateJournal.TryRemove(machine, journaled);
            }

            Files.TryDeleteDirectory(backup);
            if (previous is not null && !string.Equals(previous, thumbprint, StringComparison.OrdinalIgnoreCase))
            {
                Log.Write("Removing the certificate of the previous version from the trusted roots.");
                if (trust.Remove(previous))
                {
                    TrySave(machine);
                }
                else
                {
                    CertificateJournal.TryAdd(machine, previous);
                }
            }

            Log.Write("The program is installed for everyone.");
            report("Done.", 100);
        }
        catch (Exception) when (!installed)
        {
            // The new version in its place but not registered (the shortcut or the entry failed): the previous one
            // goes back, so that nothing is left that Settings > Apps does not know about.
            if (newInPlace && Files.TryMoveDirectory(target, staging))
            {
                newInPlace = false;
                if (replacing)
                {
                    Files.TryMoveDirectory(backup, target);
                }
                else if (newShortcut)
                {
                    Files.TryDeleteFile(shortcut);
                }
            }

            Files.TryDeleteDirectory(staging);
            if (newInPlace)
            {
                KeepTrustOfFilesInPlace(machine, thumbprint, previous, journaled);
            }
            else if (journaled is not null)
            {
                // The trust this run added goes again.
                if (trust.Remove(journaled))
                {
                    CertificateJournal.TryRemove(machine, journaled);
                }
                else
                {
                    Log.Write($"The certificate {journaled} stays written down: the next run of setup or of the uninstaller removes it.");
                }
            }

            throw;
        }
        finally
        {
            // An update that failed after the old files were moved aside, and could not put them back at once:
            // one more try, now that a few seconds have passed (a virus scanner that held a file may be done with it).
            if (replacing && !Directory.Exists(target) && Directory.Exists(backup))
            {
                Log.Write("Putting the previous version back once more.");
                Files.TryMoveDirectory(backup, target);
            }
        }
    }

    /// <summary>
    /// Removes the program for everyone: the Start menu shortcut, the trust in the release's certificate, the
    /// program files and the entry in Settings &gt; Apps. <paramref name="report"/> receives a status text and a percentage.
    /// </summary>
    /// <remarks>
    /// The program folder is first moved aside, under a new name of its own (<see cref="MoveAside"/>). Only when
    /// that worked does anything go: an open file in the folder stops the removal before anything is touched.
    /// Then come the two steps that can fail: the certificate the entry names goes on the list of certificates to
    /// remove (<see cref="CertificateJournal"/>), and the entry goes. When one of them fails, the folder is moved
    /// back, so a failed removal leaves the keyboard as it was. Only after them come the steps that cannot be
    /// undone, and they never stop the removal (a failure is only logged): the trust in the certificate and the
    /// Start menu shortcut go. From the new name, the files are deleted, apart from the uninstaller that runs this
    /// (in the program folder, where Settings &gt; Apps starts it), which goes once it has ended
    /// (<see cref="RemoveLater"/>); nothing that is installed again later has that name.
    /// </remarks>
    public static void Uninstall(Action<string, int> report)
    {
        string target = Product.InstallDir;
        Log.Write($"Removing {target} for everyone.");
        SettingsStore machine = SettingsStore.OpenMachine();
        TrustStore trust = TrustStore.Open(machine);
        CertificateJournal.CleanUp(machine, trust);

        report("Closing the keyboard if it is running\u2026", 5);
        ThrowIfStillRunning(RunningKeyboard.CloseInstalled(CloseTimeout));

        // Read before the folder moves: the program file of this process, as started and as the file system names it.
        HashSet<string> own = OwnFiles();
        string? removing = null;
        if (Directory.Exists(target))
        {
            report("Removing the program files\u2026", 15);
            removing = MoveAside(target, own);
        }

        string? thumbprint = null;
        try
        {
            report("Removing it from the list of installed apps\u2026", 25);

            // On the list first: once the entry is gone, nothing else names the certificate, and a removal from the
            // trusted roots that fails below is then done by the next run of setup or of the uninstaller.
            thumbprint = machine.GetString(Product.UninstallKey, Product.CertificateValue);
            if (thumbprint is not null && Trust.IsThumbprint(thumbprint))
            {
                CertificateJournal.Add(machine, thumbprint);
            }

            RemoveEntry(machine);
        }
        catch (Exception) when (removing is not null)
        {
            // Nothing is gone yet. The entry stays, and with it the uninstaller it names: that goes back to where
            // the entry says, so the removal can be started again. A certificate put on the list just now stays
            // trusted: the entry still names it, so the next run only crosses it off the list.
            if (Files.TryMoveDirectory(removing, target))
            {
                Log.Write($"Moved {removing} back to {target}.");
            }

            throw;
        }

        // From here on nothing can be undone, and nothing stops the removal: a failure is only logged.
        report("Removing the trust in the keyboard's signature\u2026", 35);
        if (thumbprint is not null)
        {
            if (trust.Remove(thumbprint))
            {
                CertificateJournal.TryRemove(machine, thumbprint);
            }
            else
            {
                Log.Write($"The certificate {thumbprint} stays on the list of certificates to remove from the trusted roots: the next run of setup or of the uninstaller removes it.");
            }
        }

        report("Removing the Start menu shortcut\u2026", 45);
        RemoveStartMenuShortcut(target);

        report("Removing the program files\u2026", 60);
        if (removing is not null)
        {
            Files.TryDeleteDirectory(removing, Moved(own, target, removing));
        }

        foreach (string folder in new[] { target + ".new", target + ".old" })
        {
            Files.TryDeleteDirectory(folder, own);
            if (Directory.Exists(folder))
            {
                Log.Write($"Could not remove {folder}: the next setup removes it.");
            }
        }

        if (removing is not null)
        {
            RemoveLater(machine, removing);
        }

        Log.Write("The program is removed for everyone.");
        report("Done.", 100);
    }

    /// <summary>
    /// Deletes the Start menu shortcut for everyone when it points into the program folder. Never throws: the
    /// removal is past the point where it could stop, so a failure is only logged.
    /// </summary>
    private static void RemoveStartMenuShortcut(string target)
    {
        string shortcut = Product.CommonStartMenuShortcut;
        if (StartMenuRefusal(shortcut) is { } refusal)
        {
            Log.Write($"Left the Start menu for everyone alone: {refusal}.");
            return;
        }

        try
        {
            if (ShellLink.PointsInto(shortcut, target))
            {
                Files.TryDeleteFile(shortcut);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException)
        {
            Log.Write($"Could not read the Start menu shortcut {shortcut}: {ex.Message}");
        }
    }

    /// <summary>
    /// Moves the program folder aside, to a new name next to it (OnScreenKeyboard.removing- and 32 hexadecimal
    /// digits); returns that name. A program that runs from the folder (the uninstaller, in its two processes)
    /// does not stop that; an open file, or a folder in it that a program or window has open, does, and so does a
    /// program that has the folder itself as its current folder (a command prompt, say): then nothing has been
    /// removed yet, and the removal stops with a message that names what is in use, where that can be told.
    /// </summary>
    private static string MoveAside(string target, ICollection<string> own)
    {
        string removing = Path.Combine(Path.GetDirectoryName(target) ?? target, Product.Id + ".removing-" + Guid.NewGuid().ToString("N"));
        try
        {
            Files.MoveDirectory(target, removing);
        }
        catch (SetupException ex)
        {
            // A window that shows the folder (Explorer) does not stop the move; a program whose current folder it
            // is does, and nothing in the folder is in use then.
            if (IsHeldAsCurrentFolder(target))
            {
                throw new SetupException(
                    $"Could not remove {Product.DisplayName}: a program has {target} as its current folder (a command prompt, say). Close that program or switch it to another folder, then try again. Nothing was removed.",
                    ExitCodes.Failure,
                    ex);
            }

            string? inUse = FindInUse(target, own);
            Log.Write(inUse is null ? "Could not tell which file or folder is in use." : $"In use: {inUse}");
            throw new SetupException(
                inUse is null
                    ? $"Could not remove {Product.DisplayName}: a program or window still uses a file or folder in {target}. Close any program or window that uses it, then try again. Nothing was removed."
                    : $"Could not remove {Product.DisplayName}: {inUse} is in use. Close the program or window that uses it, then try again. Nothing was removed.",
                ExitCodes.Failure,
                ex);
        }

        Log.Write($"Moved {target} aside to {removing}; the files are deleted from there.");
        return removing;
    }

    /// <summary>
    /// An update or a repair: moves the installed version to the .old folder, to make room for the new one. A
    /// program that has the program folder itself as its current folder (a command prompt, say) stops that, as it
    /// stops a removal (<see cref="MoveAside"/>): then nothing has been replaced yet, and the message says what to
    /// close. Nothing in the folder is in use then, so the general message would not help.
    /// </summary>
    private static void MoveOldVersionAside(string target, string backup)
    {
        try
        {
            Files.MoveDirectory(target, backup);
        }
        catch (SetupException ex)
        {
            if (IsHeldAsCurrentFolder(target))
            {
                throw new SetupException(
                    $"Setup could not replace the installed version: a program has {target} as its current folder (a command prompt, say). Close that program or switch it to another folder, then try again. The installed version stays as it is.",
                    ExitCodes.Failure,
                    ex);
            }

            throw;
        }
    }

    /// <summary>
    /// True when a program has <paramref name="folder"/> itself open so that it cannot be moved, as a command
    /// prompt has its current folder (<see cref="NativeMethods.IsHeldOpen"/>); this is logged. A window that shows
    /// the folder (Explorer) does not count.
    /// </summary>
    private static bool IsHeldAsCurrentFolder(string folder)
    {
        if (!NativeMethods.IsHeldOpen(folder))
        {
            return false;
        }

        Log.Write($"In use: {folder} itself (a program has it as its current folder).");
        return true;
    }

    /// <summary>A file or folder in <paramref name="folder"/> that another program has open; null when none can be found.</summary>
    /// <param name="folder">
    /// The folder. It is not probed itself here: a window that shows it does not stop it from being moved, and a
    /// program that has it as its current folder is found by <see cref="NativeMethods.IsHeldOpen"/>.
    /// </param>
    /// <param name="own">The program files of this process, which run from the folder and are not in the way.</param>
    private static string? FindInUse(string folder, ICollection<string> own)
    {
        try
        {
            var folders = new Stack<DirectoryInfo>();
            folders.Push(new DirectoryInfo(folder));
            while (folders.Count > 0)
            {
                foreach (FileSystemInfo entry in folders.Pop().EnumerateFileSystemInfos())
                {
                    bool isFolder = entry is DirectoryInfo;
                    if (!isFolder && own.Contains(entry.FullName))
                    {
                        continue;
                    }

                    if (NativeMethods.IsInUse(entry.FullName, isFolder))
                    {
                        return entry.FullName;
                    }

                    if (entry is DirectoryInfo child && (child.Attributes & FileAttributes.ReparsePoint) == 0)
                    {
                        folders.Push(child);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"Could not look through {folder} for what is in use: {ex.Message}");
        }

        return null;
    }

    /// <summary>The files of <paramref name="own"/> that lay in <paramref name="from"/>, as they are named now that it is <paramref name="to"/>.</summary>
    private static HashSet<string> Moved(IEnumerable<string> own, string from, string to)
    {
        string prefix = Path.GetFullPath(from).TrimEnd('\\') + "\\";
        var moved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in own)
        {
            if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                moved.Add(Path.Combine(to, path.Substring(prefix.Length)));
            }
        }

        return moved;
    }

    /// <summary>
    /// The entry in Settings &gt; Apps goes. When certificates are on the list of certificates to remove from the
    /// trusted roots (<see cref="CertificateJournal"/>), its key stays with nothing in it but that list: it is no
    /// entry any more. Throws when that fails.
    /// </summary>
    /// <remarks>
    /// The values go one by one, the certificate the entry names last: a removal that stops half-way, and then
    /// puts the program folder back, leaves an entry that still names the certificate its files are trusted with,
    /// so the next run does not take that trust away.
    /// </remarks>
    private static void RemoveEntry(SettingsStore machine)
    {
        string key = Product.UninstallKey;
        List<string> pending = CertificateJournal.Read(machine);
        if (pending.Count == 0)
        {
            machine.DeleteKey(key);
            machine.Save();
            return;
        }

        // The list first: whatever happens next, it is not lost.
        CertificateJournal.Write(machine, pending);
        foreach (string name in machine.GetValueNames(key).OrderBy(name => string.Equals(name, Product.CertificateValue, StringComparison.OrdinalIgnoreCase)))
        {
            if (!string.Equals(name, CertificateJournal.PendingValue, StringComparison.OrdinalIgnoreCase))
            {
                machine.DeleteValue(key, name);
            }
        }

        machine.Save();
        Log.Write($"Removed the entry; for now its key keeps the list of certificates to remove from the trusted roots ({string.Join(", ", pending)}).");
    }

    /// <summary>
    /// Deletes what earlier removals left of the program folders they moved aside (next to the program folder,
    /// named exactly as <see cref="RemovingName"/> says): only what can go at once; a link is deleted itself, never followed.
    /// </summary>
    private static void DeleteRemovedFolders(string target)
    {
        string? parent = Path.GetDirectoryName(target);
        if (parent is null || !Directory.Exists(parent))
        {
            return;
        }

        List<string> folders;
        try
        {
            folders = Directory.EnumerateDirectories(parent, Product.Id + ".removing-*").Where(folder => RemovingName.IsMatch(Path.GetFileName(folder))).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"Could not look for folders earlier removals left in {parent}: {ex.Message}");
            return;
        }

        foreach (string folder in folders)
        {
            Log.Write($"Deleting {folder}, left by an earlier removal.");
            Files.TryDeleteDirectory(folder, attempts: 1);
        }
    }

    /// <summary>
    /// Trusts the release's certificate and checks the new program files against it (a signed setup), or notes
    /// that a test build carries none. Returns the certificate's thumbprint; null for a test build.
    /// </summary>
    /// <param name="journaled">
    /// Set to the thumbprint once this run has written it down to add it to the trusted roots
    /// (<see cref="CertificateJournal"/>): from then on it may be trusted, so a failure must take it away again.
    /// </param>
    private static string? TrustRelease(TrustStore trust, SettingsStore machine, string staging, Action<string, int> report, ref string? journaled)
    {
        using X509Certificate2? certificate = Trust.LoadCertificate();
        if (certificate is null)
        {
            Log.Write("This setup is an unsigned test build: Windows is not asked to trust anything, the program files are not checked, "
                + "and the keyboard cannot type into windows that run as administrator.");
            return null;
        }

        report("Checking the signature\u2026", 81);
        Trust.CheckCertificate(certificate);
        string thumbprint = certificate.Thumbprint.ToUpperInvariant();
        if (trust.Contains(thumbprint))
        {
            Log.Write($"The release's certificate {thumbprint} is trusted already.");
        }
        else
        {
            // Written down before it is trusted: should this run end before the entry names it (a power cut, say),
            // the next run takes it away again.
            CertificateJournal.Add(machine, thumbprint);
            journaled = thumbprint;
            trust.Add(certificate);
            machine.Save();
            Log.Write($"Added the release's certificate {thumbprint} to the trusted roots{(Product.TestRoot is null ? "" : " (test run: only written down in machine.txt)")}.");
        }

        if (Product.TestRoot is not null)
        {
            Log.Write("Test run: the signatures of the program files are not checked.");
            return thumbprint;
        }

        // Now that the certificate is trusted, the signatures must check out completely: the files are intact
        // and signed with exactly this release's certificate.
        foreach (string name in new[] { Product.ExeName, Product.UninstallerName })
        {
            Trust.CheckSignature(Path.Combine(staging, name), thumbprint);
        }

        Log.Write("The signatures of the program files check out.");
        return thumbprint;
    }

    /// <summary>
    /// After a failed update whose new files could not be moved out of the program folder again: they stay, so
    /// the trust they are signed with stays as well, and the entry names it from now on (the keyboard in the
    /// folder must still start, and a later failed run must not take its trust away). The previous version's
    /// certificate goes on the list for the next run to remove: its files are no longer in the program folder
    /// (only in the .old folder, which the next run deletes). When the entry cannot be written, the new certificate
    /// stays on the list, and the next run removes it.
    /// </summary>
    private static void KeepTrustOfFilesInPlace(SettingsStore machine, string? thumbprint, string? previous, string? journaled)
    {
        if (thumbprint is null)
        {
            Log.Write("The new version stays in the program folder.");
            return;
        }

        Log.Write($"The new version stays in the program folder, and with it the trust in its certificate {thumbprint}.");
        try
        {
            if (!string.Equals(previous, thumbprint, StringComparison.OrdinalIgnoreCase))
            {
                if (Trust.IsThumbprint(previous))
                {
                    CertificateJournal.Add(machine, previous!);
                }

                machine.SetString(Product.UninstallKey, Product.CertificateValue, thumbprint);
                machine.Save();
            }

            if (journaled is not null)
            {
                CertificateJournal.TryRemove(machine, journaled);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            Log.Write($"Could not write down the certificate of the new version ({ex.Message}): the next run of setup or of the uninstaller removes it.");
        }
    }

    /// <summary>
    /// True when <paramref name="backup"/> holds a complete earlier version that an update moved aside and could
    /// not put back: the keyboard is in it, and the entry in Settings &gt; Apps (which a removal deletes, and only a
    /// successful install writes) still names <paramref name="target"/>.
    /// </summary>
    private static bool IsLeftByFailedUpdate(SettingsStore machine, string backup, string target)
    {
        if (!File.Exists(Path.Combine(backup, Product.ExeName)))
        {
            return false;
        }

        return Files.SamePath(machine.GetString(Product.UninstallKey, "InstallLocation"), target);
    }

    /// <summary>
    /// Null when setup may write and delete the Start menu shortcut for everyone at <paramref name="link"/>;
    /// otherwise why not. Its folder must lie in ProgramData on the Windows drive, as Windows has it: the folder
    /// comes from the environment of the administrator part (which <see cref="AdminPart"/> sets from the
    /// registry), and setup writes nowhere else with administrator rights. Not checked in a test run.
    /// </summary>
    internal static string? StartMenuRefusal(string link) =>
        Product.TestRoot is null ? StartMenuRefusal(link, Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\") : null;

    /// <param name="link">The shortcut.</param>
    /// <param name="systemRoot">The root of the Windows drive, as C:\.</param>
    internal static string? StartMenuRefusal(string link, string systemRoot)
    {
        string folder = Path.GetDirectoryName(link) ?? "";
        string programData = Path.Combine(systemRoot, "ProgramData");
        if (folder.Length == 0 || !Path.IsPathRooted(folder))
        {
            return "Windows did not say where the Start menu for everyone is";
        }

        return Files.IsInside(folder, programData)
            ? null
            : $"the Start menu for everyone is {folder}, which is not in {programData} (setup puts its shortcut only there)";
    }

    private static void WriteUninstallEntry(SettingsStore machine, string target, string? thumbprint)
    {
        string key = Product.UninstallKey;
        string uninstaller = Path.Combine(target, Product.UninstallerName);
        machine.SetString(key, "DisplayName", Product.DisplayName);
        machine.SetString(key, "DisplayVersion", Product.Version.ToString(3));
        machine.SetString(key, "DisplayIcon", Path.Combine(target, Product.ExeName) + ",0");
        machine.SetString(key, "Comments", Product.Description);
        machine.SetString(key, "InstallLocation", target);
        machine.SetString(key, "InstallDate", DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture));
        machine.SetString(key, "UninstallString", Files.Quote(uninstaller));
        machine.SetString(key, "QuietUninstallString", Files.Quote(uninstaller) + " /quiet");
        machine.SetDword(key, "NoModify", 1);
        machine.SetDword(key, "NoRepair", 1);
        machine.SetDword(key, "EstimatedSize", (int)Math.Min(int.MaxValue, Files.DirectorySize(target) / 1024));

        // Last: the certificate the files in the folder are trusted with (the next update and the removal take it away again).
        if (thumbprint is null)
        {
            machine.DeleteValue(key, Product.CertificateValue);
        }
        else
        {
            machine.SetString(key, Product.CertificateValue, thumbprint);
        }
    }

    /// <summary>Stops when the keyboard, or another program from the program folder, did not close (exit code 2).</summary>
    private static void ThrowIfStillRunning(CloseResult closed)
    {
        if (closed.StillRunning.Count > 0)
        {
            throw new SetupException(
                RunningKeyboard.DescribeStillRunning(closed.StillRunning, Product.DisplayName, Product.InstallDir, "then try again."),
                ExitCodes.StillRunning);
        }
    }

    /// <summary>Saves the values after the install is complete: a failure is only logged.</summary>
    private static void TrySave(SettingsStore machine)
    {
        try
        {
            machine.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            Log.Write($"Could not save the machine's values: {ex.Message}");
        }
    }

    /// <summary>Unpacks the program files carried in setup into <paramref name="destination"/>.</summary>
    private static void Extract(string destination, Action<double> progress)
    {
        using Stream? payload = typeof(MachineSetup).Assembly.GetManifestResourceStream(PayloadResource)
            ?? throw new SetupException("This setup file does not contain the program files. It may be damaged; build or copy it again.");
        using var zip = new ZipArchive(payload, ZipArchiveMode.Read);
        string root = Path.GetFullPath(destination).TrimEnd('\\') + "\\";
        long total = Math.Max(1, zip.Entries.Sum(entry => entry.Length));
        long done = 0;
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            string path = Path.GetFullPath(Path.Combine(root, entry.FullName));
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                throw new SetupException("This setup file is damaged: it would write outside the program folder.");
            }

            if (entry.Name.Length == 0)
            {
                Directory.CreateDirectory(path);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            entry.ExtractToFile(path, overwrite: true);
            done += entry.Length;
            progress((double)done / total);
        }
    }

    /// <summary>
    /// The program file of this process and its .config, as started and as the file system names them: started
    /// through a short (8.3) name or a link, the first spelling would not match the names the folder lists, and
    /// the removal would then fail on the one file it cannot delete.
    /// </summary>
    private static HashSet<string> OwnFiles()
    {
        string self = Assembly.GetExecutingAssembly().Location;
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string? path in new[] { self, NativeMethods.TryGetFinalPath(self) })
        {
            if (path is not null)
            {
                string plain = path.StartsWith(@"\\?\", StringComparison.Ordinal) && !path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ? path.Substring(4) : path;
                files.Add(plain);
                files.Add(plain + ".config");
            }
        }

        return files;
    }

    /// <summary>
    /// The pretend list of a test run of what Windows deletes when the PC starts next: a key of machine.txt, named
    /// after the registry value where Windows keeps that list, with one value per path, numbered in the order
    /// Windows would work through them (the path is the value). Nothing is asked of Windows in a test run.
    /// </summary>
    internal const string RestartDeletionsKey = @"SYSTEM\CurrentControlSet\Control\Session Manager\PendingFileRenameOperations";

    /// <summary>
    /// What is left of the program folder after it was moved aside (<see cref="MoveAside"/>): the running
    /// uninstaller (setup's normal part runs the same file) can only go once it has ended. Windows is asked to
    /// delete what is left when the PC starts next, and a hidden command prompt tries to delete the folder once a
    /// second for up to ten minutes, so that mostly it is gone long before that. Both are needed: the uninstaller's
    /// window may stay open for longer, the user may sign out first (that ends the command prompt), and the PC may
    /// not start again for a long time. Never throws.
    /// </summary>
    /// <remarks>
    /// Either way only the folder's new name is deleted, which nothing installed later can have: when the command
    /// prompt was first, Windows finds nothing there at the next start. Until then, Windows keeps the paths on its
    /// list (a setup of another program may take that for a restart that is still due). The uninstaller is never
    /// copied elsewhere to run from there.
    /// </remarks>
    private static void RemoveLater(SettingsStore machine, string folder)
    {
        string left = Path.GetFullPath(folder).TrimEnd('\\');
        if (!Directory.Exists(left))
        {
            return;
        }

        // Files first, then their folders (deepest first): Windows works through the list in this order.
        List<string> leftovers = Files.Leftovers(left);
        Log.Write("Left until the uninstaller has ended: " + string.Join(", ", leftovers));
        DeleteAtRestart(machine, leftovers);
        StartDeleteLoop(left);
    }

    /// <summary>
    /// Asks Windows to delete the paths, in this order, when the PC starts next; in a test run they are only
    /// written down in machine.txt (<see cref="RestartDeletionsKey"/>). Never throws: a failure is logged.
    /// </summary>
    private static void DeleteAtRestart(SettingsStore machine, List<string> paths)
    {
        if (Product.TestRoot is null)
        {
            int failed = 0;
            foreach (string path in paths)
            {
                if (!NativeMethods.DeleteAtRestart(path))
                {
                    failed++;
                    Log.Write($"Could not ask Windows to delete {path} when the PC starts next (error {Marshal.GetLastWin32Error()}).");
                }
            }

            if (failed == 0)
            {
                Log.Write("Windows deletes what is still left when the PC starts next.");
            }

            return;
        }

        int number = machine.GetValueNames(RestartDeletionsKey)
            .Select(name => int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out int value) ? value : 0)
            .DefaultIfEmpty(0)
            .Max();
        foreach (string path in paths)
        {
            number++;
            machine.SetString(RestartDeletionsKey, number.ToString("D4", CultureInfo.InvariantCulture), path);
            Log.Write($"Test run: written down in machine.txt only: Windows would delete {path} when the PC starts next.");
        }

        TrySave(machine);
    }

    /// <summary>
    /// Starts the command prompt that deletes the folder as soon as it can (see <see cref="RemoveLater"/>). When
    /// it cannot be started, that is only logged: the folder then goes when the PC starts next.
    /// </summary>
    private static void StartDeleteLoop(string folder)
    {
        // A path cannot hold a quote, but it can hold a percent sign, which the command prompt would read as the
        // start of a variable: such a folder is left to the deletion at the next start.
        if (folder.IndexOfAny(['%', '"']) >= 0)
        {
            Log.Write("The folder name holds a character the command prompt would misread: it goes when the PC starts next.");
            return;
        }

        // Every program by its full path, and a plain environment of our own: nothing from the user's variables
        // (PATH, PATHEXT, AutoRun) can change what this command prompt, which has administrator rights, runs.
        string system = Environment.SystemDirectory;
        string windows = Path.GetDirectoryName(system) ?? system;
        string cmd = Path.Combine(system, "cmd.exe");
        string steps = $"(if exist {Files.Quote(folder + "\\")} rd /s /q {Files.Quote(folder)}) 2>nul"
            + $" & (if not exist {Files.Quote(folder + "\\")} exit 0)"
            + $" & {Files.Quote(Path.Combine(system, "PING.EXE"))} -n 2 127.0.0.1 >nul";
        string command = $"/d /e:on /v:off /q /s /c \"for /l %i in (1,1,600) do @({steps})\"";

        var start = new ProcessStartInfo(cmd, command)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = system,
        };
        start.Environment.Clear();
        start.Environment["SystemRoot"] = windows;
        start.Environment["windir"] = windows;
        start.Environment["SystemDrive"] = (Path.GetPathRoot(system) ?? "C:\\").TrimEnd('\\');
        start.Environment["ComSpec"] = cmd;
        start.Environment["PATH"] = system;
        start.Environment["PATHEXT"] = ".COM;.EXE";
        try
        {
            using (Process.Start(start))
            {
            }

            Log.Write("The rest goes once the uninstaller has ended.");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            Log.Write("Could not start the command prompt that deletes the rest: " + ex.Message);
        }
    }
}
