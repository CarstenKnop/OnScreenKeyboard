using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;
using System.Text;
using OnScreenKeyboard.App.Native;
using OnScreenKeyboard.Core.Startup;
using static OnScreenKeyboard.App.Native.NativeMethods;
#if UIACCESS
using System.Diagnostics;
using System.Windows;
#endif

namespace OnScreenKeyboard.App;

/// <summary>
/// The start-up check: before anything else the program finds out how it runs (account, desktop, elevation, UI
/// access, runtime variables) and writes one line about each start to the start-up log, startup.log next to the
/// settings. The signed copy also acts on what it found (see <see cref="StartupPolicy"/>): it ends, or starts
/// itself again unelevated, rather than run as something it is not meant to be.
/// </summary>
/// <remarks>
/// The log keeps the last <see cref="StartupLog.KeptLines"/> starts. It holds nothing the user typed and no value
/// from the command line or the environment, only names (see <see cref="StartupLog.Line"/>). A test run
/// (--test-mode, --screenshot) writes nothing: a test must not touch the user's files.
/// </remarks>
internal static class StartupCheck
{
    /// <summary>The most of an existing log that is read, from its end: the lines kept take far less.</summary>
    private const int MaxReadBytes = 256 * 1024;

    /// <summary>The HRESULT of ERROR_SHARING_VIOLATION: another process has the file open.</summary>
    private const int SharingViolation = unchecked((int)0x80070020);

#if UIACCESS
    /// <summary>The exit code of a start the signed copy refused.</summary>
    private const int ExitRefused = 1;
#endif

    /// <summary>The start-up log.</summary>
    public static string LogPath => Path.Combine(Path.GetDirectoryName(AppSettings.DefaultPath) ?? ".", "startup.log");

    /// <summary>True in the signed copy, built with UI access (UIACCESS).</summary>
    private static bool SignedBuild
    {
        get
        {
#if UIACCESS
            return true;
#else
            return false;
#endif
        }
    }

    /// <summary>Finds out how the program runs.</summary>
    /// <param name="ignoredArguments">The command-line arguments the program does not act on.</param>
    public static StartupFacts Read(IReadOnlyList<string> ignoredArguments)
    {
        ElevationType elevation = AsElevation(ProcessIntegrity.ReadOwnTokenValue(TokenElevationType));
        return new StartupFacts
        {
            Version = typeof(StartupCheck).Assembly.GetName().Version?.ToString(3) ?? "",
            SignedBuild = SignedBuild,
            ProcessId = Environment.ProcessId,
            ExePath = Environment.ProcessPath,
            UserSid = ReadUserSid(),
            SessionId = ProcessIntegrity.ReadOwnTokenValue(TokenSessionId),
            Desktop = ReadDesktop(),
            UiAccess = ProcessIntegrity.ReadOwnTokenValue(TokenUIAccess) is int uiAccess ? uiAccess != 0 : null,
            IntegrityLevel = ProcessIntegrity.ReadOwnIntegrityLevel(),
            Elevation = elevation,

            // Asked only when it matters: Explorer is what would start the keyboard again, unelevated.
            ShellElevation = elevation == ElevationType.Full ? ReadShellElevation() : ElevationType.Unknown,
            Variables = RuntimeVariables.Find(Environment.GetEnvironmentVariable),
            IgnoredArguments = ignoredArguments,
        };
    }

    /// <summary>
    /// Adds the line of this start to the log (see <see cref="StartupLog.Line"/>). Never fails: the keyboard starts
    /// whether or not the log could be written.
    /// </summary>
    public static void Log(StartupFacts facts, StartupVerdict verdict, string outcome)
    {
        string line = StartupLog.Line(DateTime.Now, facts, verdict, outcome);
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                Append(LogPath, line);
                return;
            }
            catch (IOException ex) when (ex.HResult == SharingViolation && attempt < 5)
            {
                // Another copy that starts at the same moment is writing its line: that takes a moment only.
                Thread.Sleep(40);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or ArgumentException or NotSupportedException)
            {
                return;
            }
        }
    }

#if UIACCESS
    /// <summary>
    /// Carries out a verdict other than <see cref="StartupVerdict.Start"/> and returns the exit code. Every case
    /// but a service account (whose profile is no place for the user's log) leaves a line in the log.
    /// </summary>
    public static int Refuse(StartupFacts facts, StartupVerdict verdict)
    {
        switch (verdict)
        {
            case StartupVerdict.EndAccount:
                return ExitRefused;

            case StartupVerdict.EndRuntimeVariable:
                Log(facts, verdict, "ended: a runtime variable would load other code");
                ShowRuntimeVariableMessage(facts.Variables);
                return ExitRefused;

            case StartupVerdict.RestartUnelevated:
                if (TryStartThroughExplorer())
                {
                    Log(facts, verdict, "started elevated: asked Explorer to start it again, unelevated");
                    return 0;
                }

                Log(facts, verdict, "ended: started elevated, and Explorer could not be asked to start it again");
                return ExitRefused;

            case StartupVerdict.EndElevated:
                Log(facts, verdict, "ended: started elevated, and Explorer runs elevated too, or not at all");
                ShowMessage(
                    "The on-screen keyboard did not start, because it was started as administrator and Windows offers no way "
                    + "to start it normally from there. It never runs as administrator."
                    + Environment.NewLine + Environment.NewLine
                    + "Sign out and in again, then start the keyboard from the Start menu.");
                return ExitRefused;

            default:
                Log(facts, verdict, "ended: not on the signed-in user's own desktop");
                return ExitRefused;
        }
    }

    /// <summary>
    /// Asks Explorer, which runs unelevated, to start the keyboard: Explorer starts it through the shell as the
    /// signed-in user's normal program, so it gets UI access again (installer/Shared/Installer.cs does the same
    /// when setup runs elevated). Explorer passes no options on, so the keyboard shows.
    /// </summary>
    private static bool TryStartThroughExplorer()
    {
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string? exe = Environment.ProcessPath;
        if (windows.Length == 0 || string.IsNullOrEmpty(exe))
        {
            return false;
        }

        try
        {
            // By its full path: never an explorer.exe that the PATH or the current directory offers.
            var start = new ProcessStartInfo(Path.Combine(windows, "explorer.exe"), $"\"{exe}\"")
            {
                UseShellExecute = false,
                WorkingDirectory = Environment.SystemDirectory,
            };
            using (Process.Start(start))
            {
            }

            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    private static void ShowRuntimeVariableMessage(IReadOnlyList<RuntimeVariable> variables)
    {
        string[] names = [.. variables.Where(v => v.LoadsCode).Select(v => v.Name)];
        string text = names.Length == 1
            ? $"the environment variable {names[0]} is set. It would make the keyboard run"
            : $"the environment variables {string.Join(", ", names)} are set. They would make the keyboard run";
        ShowMessage(
            $"The on-screen keyboard did not start, because {text} code that is not its own, and this keyboard can type "
            + "into windows that run as administrator."
            + Environment.NewLine + Environment.NewLine
            + (names.Length == 1 ? "Remove the variable" : "Remove the variables") + " and start the keyboard again.");
    }

    private static void ShowMessage(string text)
    {
        try
        {
            MessageBox.Show(text, "On-Screen Keyboard", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception)
        {
            // Nothing more can be done; the reason is in the start-up log.
        }
    }
#endif

    /// <summary>Adds <paramref name="line"/> to the log at <paramref name="path"/> and cuts it to its latest lines, in one go.</summary>
    private static void Append(string path, string line)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");

        // Open, and locked, from reading to writing: two copies that start at once must not lose each other's line.
        using var file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        IReadOnlyList<string> lines = StartupLog.Append(ReadTail(file), line);

        file.Position = 0;
        file.SetLength(0);
        using var writer = new StreamWriter(file, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        foreach (string kept in lines)
        {
            writer.WriteLine(kept);
        }
    }

    /// <summary>The lines at the end of the log: those in its last <see cref="MaxReadBytes"/> bytes, but the first, which is cut.</summary>
    private static List<string> ReadTail(FileStream file)
    {
        long start = Math.Max(0, file.Length - MaxReadBytes);
        file.Position = start;
        using var reader = new StreamReader(file, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 4096, leaveOpen: true);
        if (start > 0)
        {
            reader.ReadLine();
        }

        var lines = new List<string>();
        while (reader.ReadLine() is { } line)
        {
            lines.Add(line);
        }

        return lines;
    }

    private static string? ReadUserSid()
    {
        try
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            return identity.User?.Value;
        }
        catch (SecurityException)
        {
            return null;
        }
    }

    /// <summary>The window station of the process and the desktop of this, the main, thread: "WinSta0\Default" normally.</summary>
    private static string? ReadDesktop()
    {
        string? station = ObjectName(GetProcessWindowStation());
        string? desktop = ObjectName(GetThreadDesktop(GetCurrentThreadId()));
        return station is null || desktop is null ? null : station + "\\" + desktop;
    }

    /// <summary>The name of a window station or desktop, null when it cannot be read.</summary>
    private static string? ObjectName(nint handle)
    {
        if (handle == 0)
        {
            return null;
        }

        // The first call only asks for the size (in bytes, with the closing null); names are short.
        GetUserObjectInformationW(handle, UOI_NAME, 0, 0, out int size);
        if (size is <= 0 or > 4096)
        {
            return null;
        }

        nint buffer = Marshal.AllocHGlobal(size);
        try
        {
            return GetUserObjectInformationW(handle, UOI_NAME, buffer, size, out _) ? Marshal.PtrToStringUni(buffer) : null;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>How Explorer, the shell, runs; <see cref="ElevationType.Unknown"/> when no shell runs or it cannot be read.</summary>
    private static ElevationType ReadShellElevation()
    {
        nint shell = GetShellWindow();
        if (shell == 0)
        {
            return ElevationType.Unknown;
        }

        GetWindowThreadProcessId(shell, out uint processId);
        return processId == 0 ? ElevationType.Unknown : AsElevation(ProcessIntegrity.ReadElevationType(processId));
    }

    private static ElevationType AsElevation(int? value) =>
        value is >= (int)ElevationType.Default and <= (int)ElevationType.Limited ? (ElevationType)value.Value : ElevationType.Unknown;
}
