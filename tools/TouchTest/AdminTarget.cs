using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;
using static TouchTest.NativeMethods;

namespace TouchTest;

/// <summary>
/// The target of the admin check: a classic console window that runs Windows PowerShell elevated, reads one line and
/// sends it back through a named pipe. conhost.exe is started directly so that the window is always a classic console
/// window ("ConsoleWindowClass"), never a tab of Windows Terminal, and is easy to tell apart from every other window.
/// It inherits this program's elevation (the admin check runs elevated).
/// </summary>
/// <remarks>
/// <para>
/// Nothing the harness relies on passes through a place that normal-rights programs can change. The PowerShell script
/// is a constant (<see cref="Script"/>): no path and no other data of the run is ever put into PowerShell source. The
/// line comes back through a named pipe with a random name and one instance, which only Administrators and SYSTEM may
/// open; the name reaches PowerShell in an environment variable, and the process at the other end of the pipe must be
/// the PowerShell identified below. That PowerShell is found in the process tree, never from anything it reports about
/// itself: the one child of the conhost.exe started here whose exe is System32's powershell.exe and which started after
/// that conhost.exe. Only that process (or conhost.exe) may own the console window, and the window must carry the
/// title the script sets.
/// </para>
/// <para>
/// conhost.exe and PowerShell get a minimal environment of their own (<see cref="TargetEnvironment"/>) instead of this
/// program's, which comes partly from the user's own registry settings: no TEMP or module folder of the user, no
/// profiler or other variable that loads code (Windows itself adds only the ProgramFiles variables, with the machine's
/// values). The script switches module autoloading off and calls only .NET, so it loads no module, and it ends itself
/// <see cref="DeadlineSeconds"/> s after it started, whatever happens to this program. The waits of the admin check
/// before the first tap can take longer than that, so it checks before the first tap that enough of that time is left
/// (<see cref="RequireTimeLeft"/>). After the line the script keeps the window open, so that the release of Enter still
/// goes to this window and the foreground checks after the last tap still see it; it is killed at the end.
/// </para>
/// </remarks>
internal sealed class AdminTarget : IDisposable
{
    /// <summary>The window class of a classic console window.</summary>
    public const string ConsoleClassName = "ConsoleWindowClass";

    /// <summary>The window title the script sets (Windows may put "Administrator: " in front of it).</summary>
    public const string Title = "TouchTest admin target - do not touch";

    /// <summary>The environment variable that gives PowerShell the name of the pipe.</summary>
    public const string PipeVariable = "TOUCHTEST_PIPE";

    /// <summary>The script ends its own process this many seconds after it started (the watchdog in <see cref="Script"/>).</summary>
    public const int DeadlineSeconds = 120;

    /// <summary>
    /// The PowerShell script. It is a constant, so nothing of the run (no path, no name) is ever put into PowerShell
    /// source. It starts a watchdog in a second runspace that ends the process after <see cref="DeadlineSeconds"/> s, sets
    /// the window title, connects to the pipe named by the environment variable <see cref="PipeVariable"/> (any error
    /// ends the script), reads one line, writes it to the pipe and then waits for its end.
    /// </summary>
    public const string Script =
        "$PSModuleAutoLoadingPreference = 'None'; " +
        "$ErrorActionPreference = 'Stop'; " +
        "$null = [PowerShell]::Create().AddScript('[Threading.Thread]::Sleep(" + DeadlineMilliseconds + "); [Diagnostics.Process]::GetCurrentProcess().Kill()').BeginInvoke(); " +
        "$Host.UI.RawUI.WindowTitle = '" + Title + "'; " +
        "$pipe = [IO.Pipes.NamedPipeClientStream]::new('.', $env:" + PipeVariable + ", [IO.Pipes.PipeDirection]::Out); " +
        "$pipe.Connect(10000); " +
        "$writer = [IO.StreamWriter]::new($pipe, [Text.UTF8Encoding]::new($false)); " +
        "[Console]::Write('TouchTest admin check: the on-screen keyboard types a word here. '); " +
        "$line = [Console]::ReadLine(); " +
        "if ($null -ne $line) { $writer.WriteLine($line); $writer.Flush() }; " +
        "[Threading.Thread]::Sleep(-1)";

    // DeadlineSeconds in milliseconds, as text for the constant script; keep the two in step.
    private const string DeadlineMilliseconds = "120000";

    private const int ReadyTimeoutMs = 20_000;
    private const int ExitWaitMs = 5000;

    private readonly Process process;
    private readonly NamedPipeServerStream pipe;
    private readonly Task connection;
    private readonly long launched;
    private volatile SafeProcessHandle? shell;
    private long hostStarted;
    private StreamReader? reader;
    private Task<string?>? pendingLine;
    private int disposed;

    private AdminTarget(Process process, NamedPipeServerStream pipe, Task connection, long launched)
    {
        this.process = process;
        this.pipe = pipe;
        this.connection = connection;
        this.launched = launched;
    }

    /// <summary>conhost.exe in System32.</summary>
    public static string ConhostPath => Path.Combine(Environment.SystemDirectory, "conhost.exe");

    /// <summary>Windows PowerShell 5.1 in System32.</summary>
    public static string PowerShellPath => Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");

    /// <summary>The command line of the target console, for the report. It is the same for every run.</summary>
    public static string CommandLine => $"\"{ConhostPath}\" \"{PowerShellPath}\" -NoProfile -NoLogo -Command \"{Script}\"";

    /// <summary>The console window (found by <see cref="WaitUntilRunning"/>).</summary>
    public nint Window { get; private set; }

    /// <summary>The conhost.exe process.</summary>
    public int HostProcessId => process.Id;

    /// <summary>The PowerShell process (found by <see cref="WaitUntilRunning"/> in the process tree), or 0.</summary>
    public uint ShellProcessId { get; private set; }

    /// <summary>
    /// The security of the pipe in a real run: only BUILTIN\Administrators and NT AUTHORITY\SYSTEM may open it, nothing
    /// is inherited, and its owner is Administrators. The user's normal-rights programs have the user's SID but not the
    /// administrator group, so they can neither open the pipe nor change its permissions as its owner.
    /// </summary>
    public static PipeSecurity AdministratorsOnly()
    {
        var administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var security = new PipeSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.SetOwner(administrators);
        security.AddAccessRule(new PipeAccessRule(administrators, PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(system, PipeAccessRights.FullControl, AccessControlType.Allow));
        return security;
    }

    /// <summary>
    /// The whole environment of conhost.exe and PowerShell: what Windows PowerShell needs to start, built from the
    /// Windows folder that the system reports (not from environment variables), and the pipe name. TEMP and TMP name
    /// the system's temp folder: Windows PowerShell writes two small test files there at every start (its AppLocker
    /// check), and without them it would write them into the Windows folder itself.
    /// </summary>
    public static IReadOnlyList<KeyValuePair<string, string>> TargetEnvironment(string pipeName)
    {
        string system = Environment.SystemDirectory;
        string windows = Path.GetDirectoryName(system) ?? throw new RunAbortedException($"the system folder {system} has no parent folder (nothing was started)");
        string temp = Path.Combine(windows, "Temp");
        return
        [
            new("SystemRoot", windows),
            new("windir", windows),
            new("SystemDrive", Path.GetPathRoot(windows)?.TrimEnd('\\') ?? ""),
            new("ComSpec", Path.Combine(system, "cmd.exe")),
            new("PATH", system + ";" + Path.Combine(system, "WindowsPowerShell", "v1.0")),
            new("PSModulePath", Path.Combine(system, "WindowsPowerShell", "v1.0", "Modules")),
            new("TEMP", temp),
            new("TMP", temp),
            new(PipeVariable, pipeName),
        ];
    }

    /// <summary>
    /// Creates the pipe (random 32-hex name, one instance, <paramref name="pipeSecurity"/>) and starts conhost.exe with
    /// PowerShell and the constant script in it. Returns right after the start, so that the caller can register the
    /// target for the cleanup before <see cref="WaitUntilRunning"/> waits for it. Throws
    /// <see cref="RunAbortedException"/> when the pipe or the process cannot be created (nothing is left running then).
    /// </summary>
    public static AdminTarget Launch(PipeSecurity pipeSecurity)
    {
        string pipeName = RandomNumberGenerator.GetHexString(32, lowercase: true);
        NamedPipeServerStream pipe;
        try
        {
            pipe = NamedPipeServerStreamAcl.Create(
                pipeName,
                PipeDirection.In,
                maxNumberOfServerInstances: 1,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance,
                inBufferSize: 0,
                outBufferSize: 0,
                pipeSecurity,
                HandleInheritability.None,
                additionalAccessRights: 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new RunAbortedException($"the pipe for the target console could not be created: {ex.Message} (nothing was started or injected)");
        }

        try
        {
            Task connection = pipe.WaitForConnectionAsync();
            var info = new ProcessStartInfo(ConhostPath)
            {
                UseShellExecute = false,
                WorkingDirectory = Environment.SystemDirectory,
            };
            info.ArgumentList.Add(PowerShellPath);
            info.ArgumentList.Add("-NoProfile");
            info.ArgumentList.Add("-NoLogo");
            info.ArgumentList.Add("-Command");
            info.ArgumentList.Add(Script);
            info.Environment.Clear();
            foreach (KeyValuePair<string, string> variable in TargetEnvironment(pipeName))
            {
                info.Environment[variable.Key] = variable.Value;
            }

            // Taken before the start: the script's deadline cannot begin earlier than this.
            long launched = Stopwatch.GetTimestamp();
            Process process = Process.Start(info) ?? throw new RunAbortedException($"{ConhostPath} could not be started (nothing was injected)");
            return new AdminTarget(process, pipe, connection, launched);
        }
        catch (Win32Exception ex)
        {
            pipe.Dispose();
            throw new RunAbortedException($"{ConhostPath} could not be started: {ex.Message} (nothing was injected)");
        }
        catch
        {
            pipe.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Waits until PowerShell runs in the console: it is identified in the process tree, it has connected to the pipe
    /// (and is the process at the other end), and its console window with the script's title is found. Throws
    /// <see cref="RunAbortedException"/> when any of that fails or takes longer than 20 s.
    /// </summary>
    public void WaitUntilRunning(RunClock clock)
    {
        hostStarted = CreationTimeOf(process.SafeHandle)
            ?? throw new RunAbortedException(string.Create(CultureInfo.InvariantCulture, $"the start time of conhost.exe pid {process.Id} could not be read (nothing was injected)"));
        string missing = "PowerShell has not started in it yet";
        bool ready = clock.WaitUntil(
            () =>
            {
                missing = NextStartStep();
                return missing.Length == 0;
            },
            ReadyTimeoutMs,
            100);
        if (!ready)
        {
            throw new RunAbortedException(string.Create(
                CultureInfo.InvariantCulture,
                $"the target console was not ready within {ReadyTimeoutMs / 1000} s: {missing} (nothing was injected)"));
        }
    }

    /// <summary>Aborts unless conhost.exe and PowerShell both run elevated.</summary>
    public void RequireElevated()
    {
        TokenInfo host = TokenInfo.OfProcess((uint)process.Id);
        TokenInfo powerShell = TokenInfo.OfProcess(ShellProcessId);
        if (host.Elevated != true || powerShell.Elevated != true)
        {
            throw new RunAbortedException($"the target console must run elevated, but conhost.exe has {host.Describe()} and PowerShell has {powerShell.Describe()} (nothing was injected)");
        }
    }

    /// <summary>
    /// Aborts when the script ends itself (after <see cref="DeadlineSeconds"/> s) in less than <paramref name="needed"/>.
    /// The time is counted from just before conhost.exe was started, so it is never more than the script really has: its
    /// deadline starts after PowerShell has started. A console that ended during the taps would let the next tap reach
    /// whatever window comes to the foreground.
    /// </summary>
    public void RequireTimeLeft(TimeSpan needed)
    {
        TimeSpan left = TimeSpan.FromSeconds(DeadlineSeconds) - Stopwatch.GetElapsedTime(launched);
        if (left < needed)
        {
            throw new RunAbortedException(string.Create(
                CultureInfo.InvariantCulture,
                $"the target console ends itself {DeadlineSeconds} s after it started, and only {Math.Max(0, left.TotalSeconds):0} s of that are left, less than the {needed.TotalSeconds:0} s the taps and the answer need (the run waited long for nobody to use the PC). Start again and do not touch anything meanwhile (nothing was injected)"));
        }
    }

    /// <summary>
    /// Aborts when PowerShell has already ended its line (someone typed into the console and pressed Enter) or has ended:
    /// the taps would then not be what it reads.
    /// </summary>
    public void RequireNoLineYet()
    {
        if (pendingLine is { IsCompleted: true })
        {
            throw new RunAbortedException(
                "the target console already ended its line before the first tap (someone typed into it and pressed Enter, or PowerShell ended); nothing was injected");
        }
    }

    /// <summary>
    /// Makes the console window the foreground window: SetForegroundWindow, and when Windows refuses, the same call while
    /// attached to the input of the current foreground thread. Returns true when it is in the foreground afterwards.
    /// </summary>
    public bool BringToForeground()
    {
        if (GetForegroundWindow() == Window)
        {
            return true;
        }

        // AttachThreadInput needs a message queue on this thread; PeekMessage creates one.
        _ = PeekMessage(out _, 0, 0, 0, PM_NOREMOVE);
        nint foreground = GetForegroundWindow();
        uint foregroundThread = foreground == 0 ? 0 : GetWindowThreadProcessId(foreground, out _);
        uint self = GetCurrentThreadId();
        bool attached = foregroundThread != 0 && foregroundThread != self && AttachThreadInput(self, foregroundThread, true);
        try
        {
            _ = BringWindowToTop(Window);
            _ = SetForegroundWindow(Window);
        }
        finally
        {
            if (attached)
            {
                _ = AttachThreadInput(self, foregroundThread, false);
            }
        }

        return GetForegroundWindow() == Window;
    }

    /// <summary>
    /// The line PowerShell read and sent through the pipe, waiting at most <paramref name="timeoutMs"/>; null when none
    /// came (or PowerShell ended without one).
    /// </summary>
    public string? WaitForLine(RunClock clock, int timeoutMs)
    {
        Task<string?> pending = pendingLine ?? throw new InvalidOperationException("the target console is not running yet");
        if (!clock.WaitUntil(() => pending.IsCompleted, timeoutMs, 50))
        {
            return null;
        }

        try
        {
            return pending.GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException)
        {
            throw new RunAbortedException("the line could not be read from the pipe of the target console: " + ex.Message);
        }
    }

    /// <summary>Ends the console (conhost.exe and PowerShell) and closes the pipe (once; later calls do nothing). Never throws.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) == 1)
        {
            return;
        }

        KillQuietly();
        try
        {
            _ = process.WaitForExit(ExitWaitMs);
        }
        catch (SystemException)
        {
            // It is gone or cannot be waited for; the rest is released anyway.
        }

        if (shell is { } identified)
        {
            try
            {
                _ = WaitForProcess(identified, ExitWaitMs);
            }
            catch (ObjectDisposedException)
            {
                // Released already.
            }

            identified.Dispose();
        }

        reader?.Dispose();
        pipe.Dispose();
        process.Dispose();
    }

    /// <summary>
    /// Kills conhost.exe with its process tree and the identified PowerShell (also when conhost.exe is gone already)
    /// without waiting; the emergency path. Never throws.
    /// </summary>
    public void KillQuietly()
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException or AggregateException)
        {
            // Already gone; PowerShell is ended below.
        }

        if (shell is { } identified)
        {
            try
            {
                _ = TerminateProcess(identified, 1);
            }
            catch (ObjectDisposedException)
            {
                // Released by Dispose already, after it ended.
            }
        }
    }

    /// <summary>One look at the start: "" when everything is ready, otherwise what is still missing. Throws when the start failed.</summary>
    private string NextStartStep()
    {
        if (process.HasExited)
        {
            throw new RunAbortedException(string.Create(
                CultureInfo.InvariantCulture,
                $"the target console (conhost.exe pid {process.Id}) exited with code {process.ExitCode} before it was ready (nothing was injected)"));
        }

        if (shell is not { } identified)
        {
            if (IdentifyShell() is not { } found)
            {
                return "PowerShell has not started in it yet";
            }

            identified = found;
        }

        if (WaitForProcess(identified, 0) == WAIT_OBJECT_0)
        {
            throw new RunAbortedException(string.Create(
                CultureInfo.InvariantCulture,
                $"PowerShell (pid {ShellProcessId}) in the target console exited before it was ready (nothing was injected)"));
        }

        if (!connection.IsCompleted)
        {
            return string.Create(CultureInfo.InvariantCulture, $"PowerShell (pid {ShellProcessId}) has not connected to the pipe yet");
        }

        if (pendingLine == null)
        {
            StartReading();
        }

        List<nint> windows = ConsoleWindows();
        if (windows.Count == 1)
        {
            Window = windows[0];
            return "";
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"expected exactly one visible classic console window (class \"{ConsoleClassName}\") of PowerShell pid {ShellProcessId} or conhost.exe pid {process.Id} with the title \"{Title}\", found {windows.Count} (did Windows Terminal take the console over?)");
    }

    /// <summary>
    /// Finds the PowerShell of this console in the process tree: the children of conhost.exe whose exe is
    /// <see cref="PowerShellPath"/> and which started after conhost.exe (a process with a reused parent id started
    /// before it). Returns null while there is none; aborts when there is more than one.
    /// </summary>
    private SafeProcessHandle? IdentifyShell()
    {
        string expected = Path.GetFullPath(PowerShellPath);
        var found = new List<(uint Id, SafeProcessHandle Handle)>();
        foreach (uint id in ChildProcessIds((uint)process.Id))
        {
            SafeProcessHandle handle = OpenProcessHandle(PROCESS_QUERY_LIMITED_INFORMATION | SYNCHRONIZE | PROCESS_TERMINATE, false, id);
            if (!handle.IsInvalid
                && ImagePathOf(handle) is { } image
                && string.Equals(Path.GetFullPath(image), expected, StringComparison.OrdinalIgnoreCase)
                && CreationTimeOf(handle) is { } started
                && started >= hostStarted)
            {
                found.Add((id, handle));
            }
            else
            {
                handle.Dispose();
            }
        }

        if (found.Count > 1)
        {
            foreach ((_, SafeProcessHandle handle) in found)
            {
                handle.Dispose();
            }

            throw new RunAbortedException(string.Create(
                CultureInfo.InvariantCulture,
                $"conhost.exe pid {process.Id} has {found.Count} children that run {expected} (pids {string.Join(", ", found.Select(f => f.Id))}); expected exactly one (nothing was injected)"));
        }

        if (found.Count == 0)
        {
            return null;
        }

        ShellProcessId = found[0].Id;
        shell = found[0].Handle;
        return found[0].Handle;
    }

    /// <summary>Checks that the identified PowerShell is the process at the other end of the pipe, then starts reading its line.</summary>
    private void StartReading()
    {
        if (connection.IsFaulted || connection.IsCanceled)
        {
            throw new RunAbortedException(
                "waiting for PowerShell on the pipe of the target console failed: " + (connection.Exception?.GetBaseException().Message ?? "cancelled") + " (nothing was injected)");
        }

        if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out uint client))
        {
            throw new RunAbortedException(string.Create(
                CultureInfo.InvariantCulture,
                $"the process at the other end of the pipe of the target console could not be read (GetNamedPipeClientProcessId failed with Win32 error {Marshal.GetLastPInvokeError()}); nothing was injected"));
        }

        if (client != ShellProcessId)
        {
            throw new RunAbortedException(string.Create(
                CultureInfo.InvariantCulture,
                $"the pipe of the target console was opened by pid {client}, not by its PowerShell pid {ShellProcessId} (nothing was injected)"));
        }

        reader = new StreamReader(pipe, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true);
        pendingLine = reader.ReadLineAsync();
    }

    /// <summary>The visible classic console windows of the identified PowerShell or of conhost.exe that carry the script's title.</summary>
    private List<nint> ConsoleWindows()
    {
        uint host = (uint)process.Id;
        uint powerShell = ShellProcessId;
        return
        [
            .. TopLevelWindows().Where(hwnd =>
            {
                uint owner = ProcessOf(hwnd);
                return (owner == powerShell || owner == host)
                    && ClassNameOf(hwnd) == ConsoleClassName
                    && IsWindowVisible(hwnd)
                    && WindowTextOf(hwnd).EndsWith(Title, StringComparison.Ordinal);
            }),
        ];
    }
}
