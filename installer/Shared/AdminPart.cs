using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Threading;
using Microsoft.Win32;

namespace OnScreenKeyboard.Setup;

/// <summary>
/// Setup's administrator part: the machine-wide steps (<see cref="MachineSetup"/>) run in a copy of setup (or of
/// the uninstaller) that setup starts with "Run as administrator", so Windows asks once, and everything else stays
/// with the user's own rights.
/// </summary>
/// <remarks>
/// <para>
/// The administrator part's command line is exactly
/// <c>/elevated /install</c> (setup) or <c>/elevated /uninstall</c> (the uninstaller), then nothing, <c>/quiet</c>,
/// or <c>/parent &lt;process id&gt; /report-to &lt;window&gt;</c> (decimal numbers, no leading zeros). Anything else
/// ends it at once with exit code 1603, as does a start without administrator rights: any program can start it
/// (with the user's approval), so it takes nothing it does not need, and in particular no folder (there is no
/// <c>/test-root</c> here).
/// </para>
/// <para>
/// Setup starts it from a copy of its program file in a new folder of its own under the user's temp folder, never
/// from the folder setup was run from (often Downloads): the .NET Framework reads &lt;program&gt;.config from the
/// program's folder before setup's own code runs, and a file of that name there could make it load code with
/// administrator rights. The uninstaller starts it from the program folder, which only administrators can change.
/// </para>
/// <para>
/// Its exit code says how it went (<see cref="ExitCodes"/>: 0, 2, 3, 1603, or 1618 while another user's setup runs
/// its machine-wide steps). Status texts, log lines and the message for the user go back to setup's window as
/// WM_COPYDATA (a program with administrator rights may send to one with the user's rights; the other way round
/// Windows blocks most messages), and only to a window of the process <c>/parent</c> whose program file has the
/// same content as this one: never to another program, some of which take commands through WM_COPYDATA. It writes
/// no log file of its own. With <c>/quiet</c> (or without a window to report to) only the exit code tells.
/// </para>
/// </remarks>
internal static class AdminPart
{
    private const string ElevatedOption = "/elevated";
    private const string InstallOption = "/install";
    private const string UninstallOption = "/uninstall";
    private const string QuietOption = "/quiet";
    private const string ParentOption = "/parent";
    private const string ReportToOption = "/report-to";

    /// <summary>
    /// Held while the machine-wide steps run, by setup and the uninstaller of every user and session of this PC
    /// (the lock in <see cref="Program"/> covers one session only). A test run uses its own name.
    /// </summary>
    private const string MachineLockName = @"Global\OnScreenKeyboard.Setup.Machine";
    private const string MachineLockBusyMessage = "Setup is already running for another user of this PC (or the uninstaller is). Wait until it has finished, then try again.";
    private static readonly TimeSpan MachineLockWait = TimeSpan.FromSeconds(5);

    // The kinds of message (WM_COPYDATA's dwData): "OSK" and a number, so that a stray WM_COPYDATA of some other
    // program is not taken for one.
    private const long StatusKind = 0x4F534B01;
    private const long LogKind = 0x4F534B02;
    private const long ErrorKind = 0x4F534B03;
    private const int MaxReportChars = 4000;

    private static readonly object Gate = new();
    private static Action<string, int>? s_report;
    private static string? s_error;

    /// <summary>The program file of this process (setup or the uninstaller).</summary>
    private static string OwnProgram => Assembly.GetExecutingAssembly().Location;

    /// <summary>True when the command line asks for the administrator part (anywhere in it: it is then checked as a whole).</summary>
    public static bool IsRequested(string[] args) =>
        args.Any(arg => string.Equals(arg, ElevatedOption, StringComparison.OrdinalIgnoreCase) || string.Equals(arg, "-elevated", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Runs the machine-wide steps with administrator rights and returns when they are done; throws a
    /// <see cref="SetupException"/> with setup's exit code (1602 when the user said no, 1618 while another user's
    /// setup runs them, 1603 otherwise) when not.
    /// </summary>
    /// <param name="install">Install (setup) or remove (the uninstaller).</param>
    /// <param name="window">Setup's window: it owns the administrator prompt and receives the reports. Zero when quiet.</param>
    /// <param name="quiet">No window: nothing but the exit code comes back.</param>
    /// <param name="report">Receives status texts and percentages (-1: no percentage known, as while Windows asks).</param>
    /// <remarks>
    /// In a test run, and when setup itself runs as administrator already, the steps run in this process: there is
    /// nothing to ask for (and a test run must never ask).
    /// </remarks>
    public static void Run(bool install, IntPtr window, bool quiet, Action<string, int> report)
    {
        // The administrator part's own progress (0 to 100) is the middle part of setup's.
        void Scaled(string status, int percent) => report(status, 5 + (Math.Max(0, Math.Min(100, percent)) * 80 / 100));

        if (Product.TestRoot is not null || NativeMethods.IsElevated())
        {
            if (Product.TestRoot is not null)
            {
                Log.Write("Test run: the administrator part runs in this process, without administrator rights.");
            }
            else
            {
                Log.Write("Setup runs as administrator already: the administrator part runs in this process.");
                PrepareInProcess();
            }

            try
            {
                RunMachineSteps(install, Scaled);
            }
            catch (SetupException ex) when (ex.ExitCode is ExitCodes.StillRunning or ExitCodes.SignatureCheckFailed)
            {
                throw new SetupException(ex.Message, ExitCodes.Failure, ex);
            }

            return;
        }

        report("Waiting for administrator approval\u2026", -1);
        int code = RunElevated(install, window, quiet, Scaled, out string? error);
        if (code == ExitCodes.Success)
        {
            return;
        }

        Log.Write($"The administrator part ended with exit code {code}.");
        throw new SetupException(
            error ?? code switch
            {
                ExitCodes.StillRunning => RunningKeyboard.DescribeInstalledStillRunning(),
                ExitCodes.SignatureCheckFailed => "Setup did not install the keyboard: the check of its signature failed. The setup file may be damaged; build or download it again.",
                ExitCodes.AlreadyRunning => MachineLockBusyMessage,
                _ => $"The part of setup that runs as administrator failed (exit code {code}).",
            },
            code == ExitCodes.AlreadyRunning ? ExitCodes.AlreadyRunning : ExitCodes.Failure);
    }

    /// <summary>
    /// The part of setup's window procedure for WM_COPYDATA: true when <paramref name="copyData"/> (the
    /// message's lParam) was a report of an administrator part; it then went to the report callback and the log.
    /// </summary>
    public static bool Receive(IntPtr copyData)
    {
        if (!NativeMethods.TryReadCopyData(copyData, kind => kind is StatusKind or LogKind or ErrorKind, MaxReportChars, out long kind, out string text))
        {
            return false;
        }

        Action<string, int>? report;
        lock (Gate)
        {
            report = s_report;
            if (report is not null && kind == ErrorKind)
            {
                s_error = text;
            }
        }

        if (report is null)
        {
            Log.Write("Ignored a message from an administrator part that this setup is not waiting for: " + text);
            return true;
        }

        switch (kind)
        {
            case StatusKind:
                int newline = text.IndexOf('\n');
                if (newline > 0 && int.TryParse(text.Substring(0, newline), NumberStyles.None, CultureInfo.InvariantCulture, out int percent))
                {
                    report(text.Substring(newline + 1), percent);
                }

                break;
            case LogKind:
                Log.Write("Administrator part: " + text);
                break;
            default:
                Log.Write("Administrator part failed: " + text);
                break;
        }

        return true;
    }

    /// <summary>The entry point of the administrator part (<c>/elevated ...</c>); returns its exit code.</summary>
    public static int RunFromCommandLine(string[] args)
    {
        // Before anything else: nothing of the user's own from here on, and no log file.
        Product.AdministratorPart = true;
        Log.To(null);
        if (!TryParse(args, out bool install, out int parentId, out IntPtr reportTo) || install != MachineSetup.HasPayload)
        {
            return ExitCodes.Failure;
        }

        // Before any process is opened: setup's window may belong to another account (a standard user typed an
        // administrator's password), whose processes an administrator opens only with this right switched on.
        int debugError = NativeMethods.EnableDebugPrivilege();
        using Sender? sender = parentId == 0 ? null : Sender.Connect(parentId, reportTo);
        Log.To(sender is null ? null : sender.LogLine);
        if (!NativeMethods.IsElevated())
        {
            sender?.Error("The part of setup that has to run as administrator runs without administrator rights. Nothing was changed.");
            return ExitCodes.Failure;
        }

        LogDebugPrivilege(debugError);
        UseMachineProgramData();
        try
        {
            RunMachineSteps(install, sender is null ? (_, _) => { } : sender.Status);
            return ExitCodes.Success;
        }
        catch (SetupException ex)
        {
            Log.Write($"Failed: {ex}");
            sender?.Error(ex.Message);
            return ex.ExitCode is ExitCodes.StillRunning or ExitCodes.SignatureCheckFailed or ExitCodes.AlreadyRunning ? ex.ExitCode : ExitCodes.Failure;
        }
        catch (Exception ex)
        {
            Log.Write($"Failed: {ex}");
            sender?.Error($"Something went wrong: {ex.Message}");
            return ExitCodes.Failure;
        }
    }

    /// <summary>
    /// Reads the administrator part's command line (see the remarks of this class); false for anything else.
    /// </summary>
    /// <param name="parentId">The process to report to; 0 when there is none (nothing given, or /quiet).</param>
    /// <param name="reportTo">Its window.</param>
    internal static bool TryParse(string[] args, out bool install, out int parentId, out IntPtr reportTo)
    {
        install = false;
        parentId = 0;
        reportTo = IntPtr.Zero;
        if (args.Length < 2 || args[0] != ElevatedOption || (args[1] != InstallOption && args[1] != UninstallOption))
        {
            return false;
        }

        install = args[1] == InstallOption;
        switch (args.Length)
        {
            case 2:
                return true;
            case 3:
                return args[2] == QuietOption;
            case 6:
                if (args[2] != ParentOption || args[4] != ReportToOption
                    || !TryParseNumber(args[3], int.MaxValue, out ulong parent) || !TryParseNumber(args[5], uint.MaxValue, out ulong window))
                {
                    return false;
                }

                parentId = (int)parent;

                // A window handle has 32 significant bits; widened to 64 bits it is sign-extended.
                reportTo = new IntPtr(unchecked((int)(uint)window));
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// Null when the administrator part may run in setup's own process (setup was started as administrator);
    /// otherwise the message for the user. It may only when setup runs as the user who is signed in to Windows on
    /// this screen (the account of the shell, Explorer): the steps for the user that follow (the start-up entry,
    /// the desktop shortcut, the log in the temp folder) would otherwise go to the wrong account, and an
    /// administrator part started that way (with another account's password, or as the system by some tool) has
    /// nobody's approval that setup could check. Started normally, setup asks Windows for the rights itself.
    /// </summary>
    /// <remarks>
    /// The message names the case: the system account (deployment tools often start programs so, in session 0,
    /// where no Windows desktop runs); no Windows desktop in this session (while Explorer restarts, with another
    /// kind of shell, or in session 0); an account that cannot be read; another account than the shell's.
    /// </remarks>
    /// <param name="self">The account setup runs as; null when it cannot be read.</param>
    /// <param name="shellFound">True when this session has a shell window (Explorer's desktop).</param>
    /// <param name="shell">The account of the shell; null when there is none, or it cannot be read.</param>
    /// <param name="uninstall">The uninstaller (for the wording).</param>
    internal static string? RefuseOtherAccount(SecurityIdentifier? self, bool shellFound, SecurityIdentifier? shell, bool uninstall)
    {
        if (self is not null && shell is not null && self.Equals(shell))
        {
            return null;
        }

        string program = uninstall ? "The uninstaller" : "Setup";
        string startNormally = uninstall ? "Start it normally (in Settings > Apps, or double-click it)" : "Start setup normally (double-click it)";
        string startOnDesktop = uninstall
            ? "Start it on the desktop of a user who is signed in to Windows (in Settings > Apps, or double-click it there)"
            : "Start setup on the desktop of the user who will use the keyboard (double-click it there)";
        const string Then = ": Windows then asks for an administrator's approval or password itself. Nothing was changed.";
        if (self is not null && self.IsWellKnown(WellKnownSidType.LocalSystemSid))
        {
            string why = uninstall
                ? "It cannot run that way: it also removes the start-up entry and the desktop shortcut of the user who runs it."
                : "It cannot run that way: it sets the keyboard up for the user who runs it (the start-up entry and the desktop shortcut).";
            return $"{program} was started as the system account (SYSTEM), by a deployment tool, say. {why} {startOnDesktop}{Then}";
        }

        if (!shellFound)
        {
            return $"{program} runs as administrator, but found no Windows desktop (Explorer) in this session. {startOnDesktop}{Then}";
        }

        if (self is null || shell is null)
        {
            return $"{program} runs as administrator, but could not tell which user is signed in to Windows on this screen. {startNormally}{Then}";
        }

        return $"{program} runs as administrator, but not as the user who is signed in to Windows on this screen. {startNormally}{Then}";
    }

    /// <summary>
    /// The folder ProgramData is in, from the registry value (ProfileList\ProgramData, normally
    /// "%SystemDrive%\ProgramData"): %SystemDrive% is the drive of <paramref name="systemRoot"/>, never the
    /// environment's. Null when the value is missing or holds anything else to expand, or no full local path.
    /// </summary>
    /// <param name="value">The registry value, not expanded.</param>
    /// <param name="systemRoot">The root of the Windows drive, as C:\ (from the System32 folder).</param>
    internal static string? ProgramDataFolder(string? value, string systemRoot)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        const string Variable = "%SystemDrive%";
        string drive = systemRoot.TrimEnd('\\');
        string path = value!.Trim();
        for (int at = path.IndexOf(Variable, StringComparison.OrdinalIgnoreCase); at >= 0; at = path.IndexOf(Variable, StringComparison.OrdinalIgnoreCase))
        {
            path = path.Substring(0, at) + drive + path.Substring(at + Variable.Length);
        }

        if (path.IndexOf('%') >= 0 || path.Length < 3 || !char.IsLetter(path[0]) || path[1] != ':' || path[2] != '\\')
        {
            return null;
        }

        try
        {
            return Path.GetFullPath(path).TrimEnd('\\');
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>
    /// True when both files have the same content (SHA-256); false when they differ or either cannot be read.
    /// </summary>
    internal static bool SameContent(string first, string second)
    {
        try
        {
            using var a = new FileStream(first, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var b = new FileStream(second, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (a.Length != b.Length)
            {
                return false;
            }

            using var sha = new SHA256Cng();
            byte[] hashA = sha.ComputeHash(a);
            byte[] hashB = sha.ComputeHash(b);
            return hashA.SequenceEqual(hashB);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or SecurityException or CryptographicException)
        {
            return false;
        }
    }

    /// <summary>A decimal number from 1 to <paramref name="max"/>: digits only, no sign, no leading zero.</summary>
    private static bool TryParseNumber(string text, ulong max, out ulong value)
    {
        value = 0;
        if (text.Length is < 1 or > 10 || text[0] == '0' || !text.All(c => c is >= '0' and <= '9'))
        {
            return false;
        }

        value = ulong.Parse(text, NumberStyles.None, CultureInfo.InvariantCulture);
        return value <= max;
    }

    /// <summary>
    /// Setup runs as administrator already and runs the administrator part in this process: it goes on only as the
    /// signed-in user (<see cref="RefuseOtherAccount"/>), and prepares as the administrator part does.
    /// </summary>
    private static void PrepareInProcess()
    {
        SecurityIdentifier? shell = NativeMethods.TryGetShellUser(out bool shellFound);
        using (WindowsIdentity self = WindowsIdentity.GetCurrent())
        {
            if (RefuseOtherAccount(self.User, shellFound, shell, uninstall: !MachineSetup.HasPayload) is { } refusal)
            {
                string shellAccount = !shellFound ? "nobody (no shell window in this session)" : shell?.Value ?? "an account that cannot be read";
                Log.Write($"Refused: setup runs as {self.Name}, the shell as {shellAccount}.");
                throw new SetupException(refusal);
            }
        }

        LogDebugPrivilege(NativeMethods.EnableDebugPrivilege());
        UseMachineProgramData();
    }

    private static void LogDebugPrivilege(int error)
    {
        if (error != 0)
        {
            Log.Write($"Could not switch on the right to open the processes of other accounts (error {error}): a program another user runs from the program folder may not be seen.");
        }
    }

    /// <summary>
    /// The administrator part, before it uses any folder for everyone: sets ProgramData (and ALLUSERSPROFILE, the
    /// same folder) in this process's environment from the registry. Windows finds the Start menu for everyone
    /// through %ProgramData%, and the administrator part gets its environment from the user's own settings, which
    /// any program of the user can change: the shortcut setup writes and deletes with administrator rights would
    /// otherwise go where they point.
    /// </summary>
    private static void UseMachineProgramData()
    {
        string? value = null;
        try
        {
            using RegistryKey machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using RegistryKey? profiles = machine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList");
            value = profiles?.GetValue("ProgramData", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            Log.Write($"Could not read where ProgramData is: {ex.Message}");
        }

        string? folder = ProgramDataFolder(value, Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\");
        if (folder is null)
        {
            Log.Write($"The registry does not say plainly where ProgramData is ({value ?? "no value"}): the Start menu for everyone is taken as Windows gives it.");
            return;
        }

        Environment.SetEnvironmentVariable("ProgramData", folder);
        Environment.SetEnvironmentVariable("ALLUSERSPROFILE", folder);
    }

    private static void RunMachineSteps(bool install, Action<string, int> report)
    {
        using Mutex machineLock = TakeMachineLock();
        try
        {
            if (install)
            {
                MachineSetup.Install(report);
            }
            else
            {
                MachineSetup.Uninstall(report);
            }
        }
        finally
        {
            machineLock.ReleaseMutex();
        }
    }

    /// <summary>
    /// Takes the machine-wide lock (<see cref="MachineLockName"/>), waiting a few seconds; throws (exit code 1618)
    /// while another setup or uninstaller holds it. Only administrators and the system may open it, so a program
    /// without those rights cannot take it away: one that holds it anyway (it made it first) counts as busy too.
    /// </summary>
    private static Mutex TakeMachineLock()
    {
        string name = Product.TestRoot is null ? MachineLockName : MachineLockName + ".Test";
        var security = new MutexSecurity();
        security.AddAccessRule(new MutexAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), MutexRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new MutexAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), MutexRights.FullControl, AccessControlType.Allow));

        Mutex mutex;
        try
        {
            mutex = new Mutex(false, name, out _, security);
        }
        catch (UnauthorizedAccessException ex)
        {
            Log.Write($"The machine-wide lock {name} may not be opened: {ex.Message}");
            throw new SetupException(MachineLockBusyMessage, ExitCodes.AlreadyRunning, ex);
        }

        try
        {
            if (!mutex.WaitOne(MachineLockWait))
            {
                Log.Write($"The machine-wide lock {name} is held by another setup or uninstaller.");
                mutex.Dispose();
                throw new SetupException(MachineLockBusyMessage, ExitCodes.AlreadyRunning);
            }
        }
        catch (AbandonedMutexException)
        {
            // Ours now: the setup that held it ended without letting go (it was stopped, say).
            Log.Write("An earlier setup or uninstaller ended without finishing its machine-wide steps.");
        }

        return mutex;
    }

    /// <summary>Starts the administrator part with "Run as administrator" and waits for its end; returns its exit code.</summary>
    /// <param name="error">The message for the user it sent, if any.</param>
    private static int RunElevated(bool install, IntPtr window, bool quiet, Action<string, int> report, out string? error)
    {
        var arguments = new List<string> { ElevatedOption, install ? InstallOption : UninstallOption };
        if (quiet || window == IntPtr.Zero)
        {
            arguments.Add(QuietOption);
        }
        else
        {
            using Process self = Process.GetCurrentProcess();
            arguments.Add(ParentOption);
            arguments.Add(self.Id.ToString(CultureInfo.InvariantCulture));
            arguments.Add(ReportToOption);
            arguments.Add(unchecked((uint)window.ToInt64()).ToString(CultureInfo.InvariantCulture));
        }

        // Setup: from a copy in a new folder of its own (see the remarks of this class). The uninstaller: from the
        // program folder, where it is.
        string program = OwnProgram;
        string? copyFolder = null;
        if (MachineSetup.HasPayload)
        {
            copyFolder = CopyOwnProgram(out program);
        }

        try
        {
            var start = new ProcessStartInfo(program, string.Join(" ", arguments))
            {
                UseShellExecute = true,
                Verb = "runas",

                // The administrator prompt, and an error message of Windows if any, belong to setup's window.
                ErrorDialog = window != IntPtr.Zero,
                ErrorDialogParentHandle = window,

                // A folder that is always there and that nobody but administrators can change.
                WorkingDirectory = Environment.SystemDirectory,
            };

            Log.Write($"Starting the administrator part: {start.FileName} {start.Arguments}");
            lock (Gate)
            {
                s_report = report;
                s_error = null;
            }

            int code;
            try
            {
                code = StartAndWait(start, install);
            }
            finally
            {
                lock (Gate)
                {
                    s_report = null;
                    error = s_error;
                }
            }

            return code;
        }
        finally
        {
            if (copyFolder is not null)
            {
                Files.TryDeleteDirectory(copyFolder);
                if (Directory.Exists(copyFolder))
                {
                    Log.Write($"Could not delete {copyFolder}.");
                }
            }
        }
    }

    /// <summary>
    /// Copies setup's program file into a new folder of its own in the user's temp folder (OnScreenKeyboard-Setup-
    /// and 32 hexadecimal digits; a folder that is there already is never used); returns the folder.
    /// </summary>
    /// <param name="program">The copy (with the same file name).</param>
    private static string CopyOwnProgram(out string program)
    {
        string folder = Path.Combine(Path.GetTempPath(), "OnScreenKeyboard-Setup-" + Guid.NewGuid().ToString("N"));
        int error = NativeMethods.CreateNewDirectory(folder);
        if (error != 0)
        {
            throw new SetupException($"Could not make the folder {folder} for the part of setup that runs as administrator (error {error}).");
        }

        program = Path.Combine(folder, Path.GetFileName(OwnProgram));
        try
        {
            File.Copy(OwnProgram, program);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Files.TryDeleteDirectory(folder);
            throw new SetupException($"Could not copy setup into {folder} for the part that runs as administrator ({ex.Message}).", ExitCodes.Failure, ex);
        }

        return folder;
    }

    private static int StartAndWait(ProcessStartInfo start, bool install)
    {
        Process? process;
        try
        {
            process = Process.Start(start);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == NativeMethods.ErrorCancelled)
        {
            Log.Write("The administrator prompt was answered with No.");
            throw new SetupException(
                (install
                    ? "Setup needs administrator approval to install the keyboard for everyone on this PC."
                    : "The uninstaller needs administrator approval to remove the keyboard from this PC.")
                + " Nothing was changed. To try again, choose Try again and then Yes when Windows asks.",
                ExitCodes.Cancelled,
                ex);
        }
        catch (Win32Exception ex)
        {
            Log.Write("Could not start the administrator part: " + ex);
            throw new SetupException($"Could not start the part of setup that runs as administrator ({ex.Message}).", ExitCodes.Failure, ex);
        }

        if (process is null)
        {
            throw new SetupException("Could not start the part of setup that runs as administrator.");
        }

        using (process)
        {
            process.WaitForExit();
            return process.ExitCode;
        }
    }

    /// <summary>The administrator part's way back to setup's window.</summary>
    private sealed class Sender : IDisposable
    {
        private readonly IntPtr _window;
        private readonly int _parentId;
        private IntPtr _parent;

        private Sender(IntPtr window, int parentId, IntPtr parent)
        {
            _window = window;
            _parentId = parentId;
            _parent = parent;
        }

        /// <summary>
        /// The way back, or null: only when <paramref name="window"/> belongs to the process <paramref name="parentId"/>
        /// and that process runs a program file with the same content as this one's (it is setup itself, started from
        /// where the user ran it, not some other program that started the administrator part).
        /// </summary>
        public static Sender? Connect(int parentId, IntPtr window)
        {
            if (NativeMethods.ProcessOfWindow(window) != parentId)
            {
                return null;
            }

            // Held open from here on, the process number cannot go to another process. Setup runs this part from a
            // copy of its program file (see the remarks of the class), so the files are compared by content.
            IntPtr parent = NativeMethods.OpenProcessToWait(parentId);
            if (parent == IntPtr.Zero)
            {
                return null;
            }

            string? theirs = NativeMethods.TryGetProcessPath(parent);
            string? ours = NativeMethods.TryGetProcessPath(NativeMethods.GetCurrentProcess());
            if (theirs is null || ours is null || !SameContent(theirs, ours) || NativeMethods.ProcessOfWindow(window) != parentId)
            {
                NativeMethods.CloseProcess(parent);
                return null;
            }

            return new Sender(window, parentId, parent);
        }

        public void Status(string status, int percent) => Send(StatusKind, percent.ToString(CultureInfo.InvariantCulture) + "\n" + status);

        public void LogLine(string line) => Send(LogKind, line);

        public void Error(string message) => Send(ErrorKind, message);

        public void Dispose()
        {
            if (_parent != IntPtr.Zero)
            {
                NativeMethods.CloseProcess(_parent);
                _parent = IntPtr.Zero;
            }
        }

        private void Send(long kind, string text)
        {
            // Setup may have ended, and its window's number may have gone to another window since.
            if (_parent == IntPtr.Zero || NativeMethods.WaitForProcessEnd(_parent, 0) || NativeMethods.ProcessOfWindow(_window) != _parentId)
            {
                return;
            }

            NativeMethods.SendCopyData(_window, new IntPtr(kind), text.Length > MaxReportChars ? text.Substring(0, MaxReportChars) : text, 2000);
        }
    }
}
