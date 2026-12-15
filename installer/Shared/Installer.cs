using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace OnScreenKeyboard.Setup;

/// <summary>What the user chose in setup.</summary>
internal sealed class InstallOptions
{
    public bool StartWithWindows { get; set; } = true;

    public bool DesktopShortcut { get; set; }

    public bool OpenWhenDone { get; set; } = true;
}

/// <summary>What is installed already.</summary>
internal sealed class InstalledState
{
    /// <summary>The installed version, from the entry in Settings &gt; Apps; null when unknown.</summary>
    public Version? Version { get; set; }

    /// <summary>True when only the copy version 0.1 installed for this user is there (setup replaces it with the install for everyone).</summary>
    public bool ForThisUserOnly { get; set; }

    public bool StartsWithWindows { get; set; }

    public bool HasDesktopShortcut { get; set; }
}

/// <summary>
/// Installs and removes the keyboard as the user who runs setup sees it. The machine-wide steps (program folder
/// under C:\Program Files, Start menu for everyone, Settings &gt; Apps, the trust in the release's signature) run
/// with administrator rights in setup's administrator part (<see cref="AdminPart"/>; Windows asks once). The steps
/// for this user run here, with the user's own rights, afterwards: "Start with Windows", the desktop shortcut, the
/// removal of the copy version 0.1 installed for this user only, the user's settings, and starting the keyboard.
/// </summary>
internal static class Installer
{
    private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(10);

    /// <summary>True for setup (it carries the program files); false for the uninstaller.</summary>
    public static bool HasPayload => MachineSetup.HasPayload;

    /// <summary>True for a signed setup (the keyboard can type into windows that run as administrator); false for an unsigned test build.</summary>
    public static bool IsSigned => Trust.HasCertificate;

    /// <summary>True when the installed release added its certificate to the PC's trusted roots (its entry names it).</summary>
    public static bool IsTrustedRelease => Trust.IsThumbprint(SettingsStore.OpenMachine().GetString(Product.UninstallKey, Product.CertificateValue));

    /// <summary>What is installed now (for everyone, or else the copy for this user only), or null when the keyboard is not installed.</summary>
    public static InstalledState? GetInstalled()
    {
        SettingsStore machine = SettingsStore.OpenMachine();
        SettingsStore user = SettingsStore.OpenUser();
        string? version = machine.GetString(Product.UninstallKey, "DisplayVersion");
        bool forEveryone = version is not null || File.Exists(Product.Exe);
        if (!forEveryone)
        {
            if (!File.Exists(Product.LegacyExe) && !IsLegacyEntry(user))
            {
                return null;
            }

            version = user.GetString(Product.UninstallKey, "DisplayVersion");
        }

        return new InstalledState
        {
            Version = Version.TryParse(version, out Version? parsed) ? parsed : null,
            ForThisUserOnly = !forEveryone,
            StartsWithWindows = StartsWithWindows(user),
            HasDesktopShortcut = ShellLink.PointsInto(Product.DesktopShortcut, Product.InstallDir) || ShellLink.PointsInto(Product.DesktopShortcut, Product.LegacyInstallDir),
        };
    }

    /// <summary>Installs or updates the keyboard for everyone, then sets it up for this user.</summary>
    /// <param name="options">The user's choices.</param>
    /// <param name="report">Receives a status text and a percentage (-1: none known).</param>
    /// <param name="window">Setup's window (owner of the administrator prompt); zero when quiet.</param>
    /// <param name="quiet">No window.</param>
    public static void Install(InstallOptions options, Action<string, int> report, IntPtr window, bool quiet)
    {
        Log.Write($"Setup of version {Product.Version.ToString(3)} ({(IsSigned ? "signed" : "unsigned test build")}): installing for everyone on this PC.");
        report("Getting ready\u2026", 1);
        RunningState before = RunningKeyboard.Find();
        if (before.IsRunning)
        {
            Log.Write($"The keyboard is running ({before.ProgramPath ?? "its program file cannot be read"}).");
        }

        bool installed = false;
        try
        {
            AdminPart.Run(install: true, window, quiet, report);

            // The copy for this user only goes after the install for everyone has succeeded: until then it is the
            // keyboard the user has. Its keyboard is closed first: it would hold the one-keyboard-per-user lock.
            SettingsStore user = SettingsStore.OpenUser();
            RemoveLegacy(user, report, "then run setup again (the new version is installed already).");

            report("Setting up the keyboard for you\u2026", 94);
            SetStartWithWindows(user, options.StartWithWindows);
            user.Save();
            SetDesktopShortcut(options.DesktopShortcut);

            installed = true;
            Log.Write("Installed, and set up for this user.");
            report("Done.", 100);
        }
        finally
        {
            // The keyboard that ran before comes back (in the notification area, as at sign-in), unless setup opens
            // it anyway: the new one after an update, and after a failure whatever was closed (the version that is
            // still there). Someone who types with it alone would otherwise be left without a keyboard.
            if (before.IsRunning && (!installed || !options.OpenWhenDone))
            {
                StartAgain(before, installed);
            }
        }
    }

    /// <summary>Removes the keyboard for everyone, then this user's start-up entry and desktop shortcut.</summary>
    /// <param name="removeUserData">Also delete this user's settings and learned words.</param>
    /// <param name="report">Receives a status text and a percentage (-1: none known).</param>
    /// <param name="window">The uninstaller's window (owner of the administrator prompt); zero when quiet.</param>
    /// <param name="quiet">No window.</param>
    public static void Uninstall(bool removeUserData, Action<string, int> report, IntPtr window, bool quiet)
    {
        Log.Write($"Removing the keyboard for everyone on this PC{(removeUserData ? ", and this user's settings" : "")}.");
        RunningState before = RunningKeyboard.Find();
        if (before.IsRunning)
        {
            Log.Write($"The keyboard is running ({before.ProgramPath ?? "its program file cannot be read"}).");
        }

        bool removed = false;
        try
        {
            AdminPart.Run(install: false, window, quiet, report);
            removed = true;
        }
        finally
        {
            // A removal that failed leaves the keyboard installed as it was (MachineSetup.Uninstall changes nothing
            // before the program folder is out of the way), but it may have closed it: it comes back, as after a
            // failed install. Someone who types with it alone would otherwise be left without a keyboard.
            if (!removed && before.IsRunning)
            {
                StartAgain(before, installed: false);
            }
        }

        report("Removing the start-up entry and the desktop shortcut\u2026", 87);
        SettingsStore user = SettingsStore.OpenUser();
        SetStartWithWindows(user, enabled: false);
        user.Save();
        SetDesktopShortcut(enabled: false);
        RemoveLegacy(user, report, "then remove it in Settings > Apps > Installed apps.");

        if (removeUserData)
        {
            report("Removing your settings\u2026", 95);
            Files.DeleteDirectory(Product.DataDir);
        }

        Log.Write("Removed, also for this user.");
        report("Done.", 100);
    }

    /// <summary>Starts the keyboard, as the signed-in user (never with administrator rights, even when setup has them).</summary>
    /// <param name="hidden">
    /// Start it in the notification area only, as at sign-in. A setup that runs as administrator starts it
    /// through Explorer, which passes no options: the keyboard then shows.
    /// </param>
    /// <param name="exe">The program file; the installed one when null.</param>
    /// <remarks>
    /// Always through the shell: Windows gives the signed keyboard the right to type into windows that run as
    /// administrator only when the shell starts it (a plain CreateProcess fails with error 740), and only from
    /// its long path under C:\Program Files.
    /// </remarks>
    public static void Launch(bool hidden = false, string? exe = null)
    {
        exe ??= Product.Exe;
        if (Product.TestRoot is not null)
        {
            Log.Write($"Test run: the keyboard is not started (it would start {(hidden ? "hidden" : "shown")}: {exe}).");
            return;
        }

        if (!File.Exists(exe))
        {
            throw new FileNotFoundException("The keyboard's program file is missing.", exe);
        }

        ProcessStartInfo start = NativeMethods.IsElevated()
            ? new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), Files.Quote(exe)) { UseShellExecute = false }
            : new ProcessStartInfo(Files.Quote(exe), hidden ? "--hidden" : "") { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) ?? Product.InstallDir };
        using (Process.Start(start))
        {
        }
    }

    /// <summary>Starts the keyboard again after setup (hidden), unless one runs; a failure is only logged.</summary>
    /// <param name="before">What ran before setup.</param>
    /// <param name="installed">True after a successful install: the new keyboard is the one to start.</param>
    private static void StartAgain(RunningState before, bool installed)
    {
        try
        {
            // Setup closes only the installed keyboard and the copy for this user only, and a failed step may not
            // have closed anything: one that still runs (from wherever) needs nothing.
            if (RunningKeyboard.Find().IsRunning)
            {
                Log.Write("A keyboard runs: none is started again.");
                return;
            }

            string exe = installed ? Product.Exe : ProgramToStartAgain(before.ProgramPath);
            Log.Write($"Starting the keyboard again ({exe}): it was running before setup.");
            Launch(hidden: true, exe);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            Log.Write("Could not start the keyboard again: " + ex.Message);
        }
    }

    /// <summary>
    /// The keyboard to start again after a failure: the installed one. With none installed, the one that ran
    /// before, wherever it ran from (the copy for this user only, say); and after an update whose old files could
    /// not be put back, the previous version where they are now, in the .old folder.
    /// </summary>
    /// <param name="ran">The program file of the keyboard that ran before setup; null when unknown.</param>
    private static string ProgramToStartAgain(string? ran)
    {
        if (File.Exists(Product.Exe))
        {
            return Product.Exe;
        }

        if (ran is not null && File.Exists(ran))
        {
            return ran;
        }

        string previous = Path.Combine(Product.InstallDir.TrimEnd('\\') + ".old", Product.ExeName);
        return File.Exists(previous) ? previous : Product.Exe;
    }

    /// <summary>The start-up entry points at the installed keyboard (or at the copy for this user only) and Task Manager has not switched it off.</summary>
    private static bool StartsWithWindows(SettingsStore user)
    {
        string? program = Files.ProgramOf(user.GetString(Product.RunKey, Product.Id));
        if (!Files.IsInside(program, Product.InstallDir) && !Files.IsInside(program, Product.LegacyInstallDir))
        {
            return false;
        }

        // Task Manager and Settings switch an entry off with an odd first byte under StartupApproved.
        return user.GetBytes(Product.StartupApprovedKey, Product.Id) is not { Length: > 0 } state || (state[0] & 1) == 0;
    }

    private static void SetStartWithWindows(SettingsStore user, bool enabled)
    {
        if (enabled)
        {
            // The same entry the keyboard writes when "Start with Windows" is switched on in its settings. Explorer
            // starts it through the shell at sign-in, so the signed keyboard gets its rights then too.
            user.SetString(Product.RunKey, Product.Id, Files.Quote(Product.Exe) + " --hidden");
            user.DeleteValue(Product.StartupApprovedKey, Product.Id);
            return;
        }

        string? program = Files.ProgramOf(user.GetString(Product.RunKey, Product.Id));
        if (Files.IsInside(program, Product.InstallDir) || Files.IsInside(program, Product.LegacyInstallDir))
        {
            user.DeleteValue(Product.RunKey, Product.Id);
            user.DeleteValue(Product.StartupApprovedKey, Product.Id);
        }
    }

    private static void SetDesktopShortcut(bool enabled)
    {
        string link = Product.DesktopShortcut;
        bool ours = ShellLink.PointsInto(link, Product.InstallDir) || ShellLink.PointsInto(link, Product.LegacyInstallDir);
        if (enabled)
        {
            // Only a shortcut of the keyboard's own is replaced: a file of that name that is something else (the
            // user's own shortcut to another program, say) stays as it is.
            if (!ours && (File.Exists(link) || Directory.Exists(link)))
            {
                Log.Write($"Left {link} alone: it is not a shortcut to the keyboard, so no desktop shortcut was made.");
                return;
            }

            ShellLink.Create(link, Product.Exe, Product.InstallDir, Product.Description);
        }
        else if (ours)
        {
            Files.TryDeleteFile(link);
        }
    }

    /// <summary>The entry in Settings &gt; Apps under HKEY_CURRENT_USER belongs to the copy of version 0.1 for this user only.</summary>
    private static bool IsLegacyEntry(SettingsStore user) =>
        Files.SamePath(user.GetString(Product.UninstallKey, "InstallLocation"), Product.LegacyInstallDir)
        || Files.IsInside(Files.ProgramOf(user.GetString(Product.UninstallKey, "UninstallString")), Product.LegacyInstallDir);

    /// <summary>
    /// Removes the copy version 0.1 installed for this user only (%LOCALAPPDATA%\Programs\OnScreenKeyboard): its
    /// keyboard if it runs, its folder, its Start menu shortcut and its entry in Settings &gt; Apps. Its start-up
    /// entry and desktop shortcut are rewritten or removed with the user's choices. The user's settings stay.
    /// </summary>
    /// <param name="user">The user's registry values.</param>
    /// <param name="report">Receives a status text and a percentage.</param>
    /// <param name="whatThen">The end of the message when its keyboard does not close.</param>
    private static void RemoveLegacy(SettingsStore user, Action<string, int> report, string whatThen)
    {
        string legacy = Product.LegacyInstallDir;
        bool folders = Directory.Exists(legacy) || Directory.Exists(legacy + ".new") || Directory.Exists(legacy + ".old");
        bool entry = IsLegacyEntry(user);
        bool shortcut = ShellLink.PointsInto(Product.LegacyStartMenuShortcut, legacy);
        if (!folders && !entry && !shortcut)
        {
            return;
        }

        Log.Write($"Removing the copy installed for this user only ({legacy}).");
        report("Removing the copy that was installed for you only\u2026", 88);
        CloseResult closed = RunningKeyboard.CloseLegacy(CloseTimeout);
        if (closed.StillRunning.Count > 0)
        {
            throw new SetupException(RunningKeyboard.DescribeStillRunning(
                closed.StillRunning, $"The copy of {Product.DisplayName} that was installed for you only", legacy, whatThen));
        }

        Files.DeleteDirectory(legacy);
        Files.TryDeleteDirectory(legacy + ".new");
        Files.TryDeleteDirectory(legacy + ".old");
        if (shortcut)
        {
            Files.TryDeleteFile(Product.LegacyStartMenuShortcut);
        }

        // Last, so that a removal that failed above leaves the entry to remove the rest with.
        if (entry)
        {
            user.DeleteKey(Product.UninstallKey);
            user.Save();
        }
    }
}
