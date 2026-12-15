using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace OnScreenKeyboard.Setup;

/// <summary>A keyboard that runs (or not) before setup changes anything.</summary>
internal sealed class RunningState
{
    public bool IsRunning { get; set; }

    /// <summary>Its program file; null when not running or when that could not be read.</summary>
    public string? ProgramPath { get; set; }
}

/// <summary>A program that runs from one of the folders setup looks at.</summary>
internal sealed class RunningProgram(string path, int? session, bool inThisSession)
{
    /// <summary>Its program file.</summary>
    public string Path { get; } = path;

    /// <summary>The name of its program file.</summary>
    public string FileName => System.IO.Path.GetFileName(Path);

    /// <summary>The session it runs in; null when that cannot be told.</summary>
    public int? Session { get; } = session;

    /// <summary>True when it runs in this session (or when that cannot be told).</summary>
    public bool InThisSession { get; } = inThisSession;

    /// <summary>The program's file name, with the session when it runs in another one.</summary>
    public string Name => InThisSession ? FileName : $"{FileName} in session {Session}";
}

/// <summary>What <see cref="RunningKeyboard.CloseInstalled"/> and <see cref="RunningKeyboard.CloseLegacy"/> found.</summary>
internal sealed class CloseResult
{
    /// <summary>The programs from the folders that still run; empty when none does any more.</summary>
    public List<RunningProgram> StillRunning { get; } = [];

    /// <summary>True when a keyboard was asked to close (its message reached the keyboard's window).</summary>
    public bool Posted { get; set; }
}

/// <summary>Finds and closes running keyboards before their files are replaced or removed.</summary>
/// <remarks>
/// Closing works as the Exit command of the tray icon does (the keyboard lets go of every key and gives back
/// the screen space it reserved): the keyboard's hidden window gets the message
/// <see cref="Product.ExitMessageName"/>. The keyboard lets that message through only from programs with at
/// least its own rights, and the signed keyboard runs with more rights than normal programs: only setup's
/// administrator part can close it. A test run never asks any keyboard (the user's own may be running) and only
/// waits for programs in its own folders.
/// </remarks>
internal static class RunningKeyboard
{
    /// <summary>
    /// This process's program file as the kernel names it, read once: other processes of the same program file
    /// are never waited for (see <see cref="ProcessesIn"/>).
    /// </summary>
    private static readonly Lazy<string?> OwnImage = new(() => NativeMethods.TryGetNativeProcessPath(NativeMethods.GetCurrentProcess()));

    /// <summary>
    /// Setup's normal part, before it changes anything: does a keyboard run on this screen? A keyboard window of
    /// this user counts (wherever it was started from), and one whose program is the installed or the 0.1 copy,
    /// whoever runs it (the signed keyboard's process may not let its owner be read).
    /// </summary>
    public static RunningState Find()
    {
        if (Product.TestRoot is null)
        {
            foreach (IntPtr window in KeyboardWindows())
            {
                string? path = NativeMethods.TryGetProcessPath(NativeMethods.ProcessOfWindow(window));
                if (NativeMethods.IsOwnUsersWindow(window) || Files.SamePath(path, Product.Exe) || Files.SamePath(path, Product.LegacyExe))
                {
                    return new RunningState { IsRunning = true, ProgramPath = path };
                }
            }
        }

        // Also one that is still starting (it makes its window a moment later), and in a test run the pretend
        // keyboards in the test folders.
        foreach (RunningProgram process in ProcessesIn([.. FoldersOf(Product.InstallDir), .. FoldersOf(Product.LegacyInstallDir)]))
        {
            if (process.InThisSession && string.Equals(process.FileName, Product.ExeName, StringComparison.OrdinalIgnoreCase))
            {
                return new RunningState { IsRunning = true, ProgramPath = process.Path };
            }
        }

        return new RunningState();
    }

    /// <summary>
    /// The administrator part: asks every keyboard on this screen that runs from the program folder (or its
    /// .old and .new folders) to close, whoever runs it, and waits until no program from those folders runs in
    /// any session.
    /// </summary>
    public static CloseResult CloseInstalled(TimeSpan timeout) => Close(FoldersOf(Product.InstallDir), anyOwner: true, timeout);

    /// <summary>
    /// The normal part: asks this user's keyboard from the folder of version 0.1 to close (it would hold the
    /// one-keyboard-per-user lock, so the new one could not start), and waits until no program from that folder runs.
    /// </summary>
    public static CloseResult CloseLegacy(TimeSpan timeout) => Close(FoldersOf(Product.LegacyInstallDir), anyOwner: false, timeout);

    /// <summary>
    /// The normal part, after the administrator part ended with "still running" (exit code 2) but sent no message:
    /// the message, from what this part can see running from the program folder now.
    /// </summary>
    public static string DescribeInstalledStillRunning() =>
        DescribeStillRunning(ProcessesIn(FoldersOf(Product.InstallDir)), Product.DisplayName, Product.InstallDir, "then try again.");

    /// <summary>
    /// The message for the user when programs from a folder did not close: what each one is and how to close it
    /// (the keyboard with its tray icon, the uninstaller by closing its window, any other program by name).
    /// </summary>
    /// <param name="running">What still runs; empty when that is not known.</param>
    /// <param name="keyboard">What the keyboard is called in the message (for example "On-Screen Keyboard").</param>
    /// <param name="folder">The program folder.</param>
    /// <param name="whatThen">The end of the message, after the comma (for example "then try again.").</param>
    public static string DescribeStillRunning(IReadOnlyCollection<RunningProgram> running, string keyboard, string folder, string whatThen)
    {
        if (running.Count == 0)
        {
            return $"{keyboard} or another program from {folder} is still running. Close the keyboard with its icon in the notification area "
                + $"(right-click the icon and choose Exit) and any other program from that folder, {whatThen}";
        }

        // One sentence per kind of program, those in this session first; the end of the message comes once.
        var parts = new List<string>();
        void Add(IEnumerable<RunningProgram> programs, Func<string, bool, string> here, Func<string, bool, string> elsewhere)
        {
            foreach (IGrouping<bool, RunningProgram> group in programs.GroupBy(program => program.InThisSession).OrderByDescending(group => group.Key))
            {
                List<string> names = group.Select(program => program.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                parts.Add((group.Key ? here : elsewhere)(string.Join(", ", names), names.Count > 1));
            }
        }

        bool Is(RunningProgram program, string name) => string.Equals(program.FileName, name, StringComparison.OrdinalIgnoreCase);
        const string ElsewhereAction = "That user needs to close it or sign out first";

        Add(
            running.Where(program => Is(program, Product.ExeName)),
            (names, _) => $"{keyboard} is still running ({names}). Close it with its icon in the notification area (right-click the icon and choose Exit)",
            (names, _) => $"{keyboard} is still running for another user of this PC ({names}). {ElsewhereAction}");
        Add(
            running.Where(program => Is(program, Product.UninstallerName)),
            (names, _) => $"The uninstaller window is open ({names}). Close it",
            (names, _) => $"The uninstaller window is open for another user of this PC ({names}). {ElsewhereAction}");
        Add(
            running.Where(program => !Is(program, Product.ExeName) && !Is(program, Product.UninstallerName)),
            (names, several) => $"{names} from {folder} {(several ? "are" : "is")} still running. Close {(several ? "them" : "it")}",
            (names, several) => $"{names} from {folder} {(several ? "are" : "is")} still running for another user of this PC. That user needs to close {(several ? "them" : "it")} or sign out first");
        return string.Join(". ", parts) + ", " + whatThen;
    }

    /// <summary>The folder and its .old and .new siblings, each with a trailing backslash.</summary>
    public static string[] FoldersOf(string folder)
    {
        string dir = Path.GetFullPath(folder).TrimEnd('\\');
        return [dir + "\\", dir + ".old\\", dir + ".new\\"];
    }

    /// <param name="folders">The folders whose programs must end (from <see cref="FoldersOf"/>).</param>
    /// <param name="anyOwner">Also ask keyboards of other accounts (the administrator part may run as another account than the user's).</param>
    /// <param name="timeout">
    /// How long to wait. A keyboard asked late (one that was still starting) gets this long from the moment it
    /// is asked, within twice this time in all.
    /// </param>
    private static CloseResult Close(string[] folders, bool anyOwner, TimeSpan timeout)
    {
        var result = new CloseResult();
        uint message = Product.TestRoot is null ? NativeMethods.RegisterWindowMessageW(Product.ExitMessageName) : 0;
        var asked = new HashSet<IntPtr>();
        TimeSpan limit = timeout;
        Stopwatch watch = Stopwatch.StartNew();
        while (true)
        {
            // Looked for on every pass: a keyboard that is still starting makes its window a moment later.
            if (message != 0)
            {
                foreach (IntPtr window in KeyboardWindows())
                {
                    if (asked.Contains(window))
                    {
                        continue;
                    }

                    string? path = NativeMethods.TryGetProcessPath(NativeMethods.ProcessOfWindow(window));
                    if (path is null || !IsInAny(path, folders) || (!anyOwner && !NativeMethods.IsOwnUsersWindow(window)))
                    {
                        continue;
                    }

                    Log.Write($"Asking the running keyboard to close ({path}).");
                    asked.Add(window);
                    if (NativeMethods.PostMessageW(window, message, IntPtr.Zero, IntPtr.Zero))
                    {
                        result.Posted = true;
                    }

                    limit = TimeSpan.FromTicks(Math.Min(watch.Elapsed.Ticks + timeout.Ticks, 2 * timeout.Ticks));
                }
            }

            List<RunningProgram> running = ProcessesIn(folders);
            if (running.Count == 0)
            {
                return result;
            }

            if (watch.Elapsed >= limit)
            {
                result.StillRunning.AddRange(running);
                Log.Write("Still running: " + string.Join(", ", running.Select(program => program.Name).Distinct(StringComparer.OrdinalIgnoreCase)));
                return result;
            }

            Thread.Sleep(200);
        }
    }

    /// <summary>The keyboards' hidden windows on this screen (top-level windows with the keyboard's title).</summary>
    private static List<IntPtr> KeyboardWindows()
    {
        var windows = new List<IntPtr>();
        IntPtr window = IntPtr.Zero;
        while (windows.Count < 64)
        {
            window = NativeMethods.FindWindowExW(IntPtr.Zero, window, null, Product.MessageWindowTitle);
            if (window == IntPtr.Zero)
            {
                break;
            }

            windows.Add(window);
        }

        return windows;
    }

    /// <summary>
    /// The processes whose program lies in one of the folders, in every session this process can see: not this
    /// process, and not another process of this very program file. The uninstaller runs from the program folder
    /// as two processes, its window and its administrator part, which waits here while the window waits for it:
    /// neither may wait for the other. (Setup's program file lies elsewhere, so for setup this changes nothing.)
    /// </summary>
    /// <remarks>
    /// Also not an uninstaller (Uninstall.exe) whose program file is gone from the path Windows names for it.
    /// Windows keeps the path a process was started with, also when its folder is renamed: the window of an
    /// uninstaller that has finished still seems to run from the program folder, though its file now lies in the
    /// folder the removal moved aside. Only a path that Windows reports as not found counts as gone. (Once the
    /// program folder is installed again, the path is there again, and such a window counts once more.) Any other
    /// program counts also then: a keyboard that still runs from a folder that was moved aside holds its files
    /// there and the one-keyboard-per-user lock, so it must close first.
    /// </remarks>
    private static List<RunningProgram> ProcessesIn(string[] folders)
    {
        var running = new List<RunningProgram>();
        int self;
        int? session;
        using (Process current = Process.GetCurrentProcess())
        {
            self = current.Id;
            session = SessionOf(current);
        }

        string? ownImage = OwnImage.Value;
        foreach (Process process in Process.GetProcesses())
        {
            using (process)
            {
                if (process.Id == self || !NativeMethods.TryGetProcessPaths(process.Id, out string? path, out string? image)
                    || path is null || !IsInAny(path, folders))
                {
                    continue;
                }

                if (ownImage is not null && string.Equals(image, ownImage, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // The window of an uninstaller that has finished, after the removal moved its folder aside (see the
                // remarks). Only the uninstaller: a keyboard from a moved folder still counts.
                if (string.Equals(Path.GetFileName(path), Product.UninstallerName, StringComparison.OrdinalIgnoreCase) && NativeMethods.IsMissing(path))
                {
                    continue;
                }

                // One in another session (a task that runs whether the user is signed in or not, say, or another
                // user's keyboard) holds the files as well, but it is not the keyboard on this screen: it is named
                // apart.
                int? other = SessionOf(process);
                running.Add(new RunningProgram(path, other, other is null || session is null || other == session));
            }
        }

        return running;
    }

    /// <summary>True when <paramref name="path"/> lies in one of the folders (each given with a trailing backslash).</summary>
    private static bool IsInAny(string path, string[] folders)
    {
        foreach (string folder in folders)
        {
            if (path.StartsWith(folder, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The session the process runs in; null when that cannot be told.</summary>
    private static int? SessionOf(Process process)
    {
        try
        {
            return process.SessionId;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return null;
        }
    }
}
