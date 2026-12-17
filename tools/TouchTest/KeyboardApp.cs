using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using static TouchTest.NativeMethods;

namespace TouchTest;

/// <summary>
/// The keyboard app under test, started as
/// <c>&lt;exe&gt; --test-mode --bounds X,Y,W,H --dump-state &lt;file&gt;</c> (plus any extra arguments), and its state file.
/// </summary>
internal sealed class KeyboardApp : IDisposable
{
    /// <summary>How long the app may take to write its first state (a cold WPF start from a network drive is slow).</summary>
    public const int StartTimeoutMs = 30_000;

    private const int CloseTimeoutMs = 3000;

    private readonly string exePath;
    private readonly PixelRect bounds;
    private readonly StateFile stateFile;
    private readonly IReadOnlyList<string> extraArguments;
    private readonly DateTime startedUtc;
    private Process process;

    private KeyboardApp(string exePath, PixelRect bounds, StateFile stateFile, IReadOnlyList<string> extraArguments, DateTime startedUtc, Process process)
    {
        this.exePath = exePath;
        this.bounds = bounds;
        this.stateFile = stateFile;
        this.extraArguments = extraArguments;
        this.startedUtc = startedUtc;
        this.process = process;
    }

    /// <summary>Process id of the running instance.</summary>
    public int ProcessId => process.Id;

    /// <summary>The command line the app is started with (for the report).</summary>
    public string CommandLine => string.Create(
        CultureInfo.InvariantCulture,
        $"\"{exePath}\" --test-mode --bounds {bounds} --dump-state \"{stateFile.Path}\"{string.Concat(extraArguments.Select(argument => " " + argument))}");

    /// <summary>
    /// Starts the app. Does not wait for it; see <see cref="WaitForFirstState"/>. <paramref name="extraArguments"/> follow
    /// the standard ones (the installed checks pass --layout).
    /// </summary>
    public static KeyboardApp Start(string exePath, PixelRect bounds, string statePath, IReadOnlyList<string>? extraArguments = null)
    {
        DateTime started = DateTime.UtcNow;
        IReadOnlyList<string> extra = extraArguments ?? [];
        return new(exePath, bounds, new StateFile(statePath), extra, started, Launch(exePath, bounds, statePath, extra));
    }

    /// <summary>
    /// The app's error log when the app wrote to it after this harness started it, otherwise null. In test mode the app
    /// appends unhandled exceptions to errors.log next to the state file (not part of the contract; used for reports only).
    /// </summary>
    public string? ErrorLogWrittenSinceStart()
    {
        string log = Path.Combine(Path.GetDirectoryName(stateFile.Path) ?? ".", "errors.log");
        try
        {
            return File.Exists(log) && File.GetLastWriteTimeUtc(log) >= startedUtc ? log : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Waits until the running instance has written a state with its own process id and returns it.
    /// Throws <see cref="RunAbortedException"/> when the app exits first or takes longer than <see cref="StartTimeoutMs"/>.
    /// </summary>
    public KeyboardState WaitForFirstState(RunClock clock)
    {
        KeyboardState? state = null;
        string? problem = "the file does not exist yet";
        bool written = clock.WaitUntil(
            () =>
            {
                if (process.HasExited)
                {
                    throw new RunAbortedException(string.Create(
                        CultureInfo.InvariantCulture,
                        $"the keyboard app exited with code {process.ExitCode} before it wrote the state file {stateFile.Path}{ErrorLogHint()}"));
                }

                state = stateFile.TryRead(out problem);
                return state != null && state.Pid == process.Id;
            },
            StartTimeoutMs,
            100);
        if (!written)
        {
            throw new RunAbortedException(string.Create(
                CultureInfo.InvariantCulture,
                $"the keyboard app (pid {process.Id}) did not write a state with its pid to {stateFile.Path} within {StartTimeoutMs / 1000} s (last problem: {problem ?? $"the file names pid {state?.Pid}"})"));
        }

        return state!;
    }

    /// <summary>Reads the current state of the running instance. Throws <see cref="RunAbortedException"/> when the app is gone or the file belongs to another process.</summary>
    public KeyboardState Read()
    {
        if (process.HasExited)
        {
            throw new RunAbortedException(string.Create(CultureInfo.InvariantCulture, $"the keyboard app exited (code {process.ExitCode}){ErrorLogHint()}"));
        }

        KeyboardState state = stateFile.Read();
        if (state.Pid != process.Id)
        {
            throw new RunAbortedException(string.Create(
                CultureInfo.InvariantCulture,
                $"the state file {stateFile.Path} names pid {state.Pid}, but the keyboard app is pid {process.Id}"));
        }

        return state;
    }

    /// <summary>Kills the running instance (TerminateProcess) and waits until it is gone.</summary>
    public void Kill()
    {
        try
        {
            process.Kill();
        }
        catch (InvalidOperationException)
        {
            // It has already exited.
        }
        catch (Win32Exception ex)
        {
            throw new RunAbortedException("the keyboard app could not be killed: " + ex.Message);
        }

        if (!process.WaitForExit(5000))
        {
            throw new RunAbortedException("the keyboard app did not end within 5 s after it was killed");
        }
    }

    /// <summary>Asks the running instance to close (WM_CLOSE), as Exit does, and waits until it is gone.</summary>
    public void CloseForRestart()
    {
        _ = PostMessage(Read().Hwnd, WM_CLOSE, 0, 0);
        if (!process.WaitForExit(5000))
        {
            throw new TestFailedException("the keyboard app did not close within 5 s after WM_CLOSE");
        }
    }

    /// <summary>The folder where the app under test keeps learned words and its heatmap.</summary>
    private static string DataFolder(string statePath) => statePath + ".data";

    /// <summary>Starts a new instance with the same command line (after <see cref="Kill"/>). Does not wait for its state.</summary>
    public void Restart()
    {
        process.Dispose();
        process = Launch(exePath, bounds, stateFile.Path, extraArguments);
    }

    /// <summary>
    /// Ends the app at the end of the run: with <paramref name="keep"/> it keeps running; otherwise its window gets
    /// WM_CLOSE and the process is killed if it has not exited 3 s later. Returns what happened, for the report. Never throws.
    /// </summary>
    public string Close(bool keep)
    {
        try
        {
            if (process.HasExited)
            {
                return string.Create(CultureInfo.InvariantCulture, $"the keyboard app had already exited (code {process.ExitCode})");
            }

            if (keep)
            {
                return string.Create(CultureInfo.InvariantCulture, $"the keyboard app keeps running (pid {process.Id}, --keep); state file {stateFile.Path}");
            }

            if (stateFile.TryRead(out _) is { } state && state.Pid == process.Id && ProcessOf(state.Hwnd) == (uint)process.Id)
            {
                _ = PostMessage(state.Hwnd, WM_CLOSE, 0, 0);
                if (process.WaitForExit(CloseTimeoutMs))
                {
                    return "closed the keyboard app (WM_CLOSE)";
                }
            }

            process.Kill();
            process.WaitForExit(CloseTimeoutMs);
            return "killed the keyboard app (it did not close on WM_CLOSE within 3 s)";
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            return "the keyboard app could not be closed: " + ex.Message;
        }
    }

    /// <summary>Kills the app without waiting and without throwing (emergency path).</summary>
    public void KillQuietly()
    {
        try
        {
            process.Kill();
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            // Already gone or not ours to kill; nothing more can be done in an emergency.
        }
    }

    /// <summary>Deletes the state file (when the app no longer runs).</summary>
    public void DeleteStateFile()
    {
        TryDelete(stateFile.Path);
        string data = DataFolder(stateFile.Path);
        if (Directory.Exists(data))
        {
            foreach (string file in Directory.GetFiles(data))
            {
                TryDelete(file);
            }

            try
            {
                Directory.Delete(data);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Left behind in the temporary folder.
            }
        }
    }

    /// <inheritdoc />
    public void Dispose() => process.Dispose();

    private string ErrorLogHint() => ErrorLogWrittenSinceStart() is { } log ? $"; it logged errors to {log}" : "";

    private static Process Launch(string exePath, PixelRect bounds, string statePath, IReadOnlyList<string> extraArguments)
    {
        TryDelete(statePath);
        var info = new ProcessStartInfo(exePath)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(exePath) ?? Environment.CurrentDirectory,
        };
        info.ArgumentList.Add("--test-mode");
        info.ArgumentList.Add("--bounds");
        info.ArgumentList.Add(bounds.ToString());
        info.ArgumentList.Add("--dump-state");
        info.ArgumentList.Add(statePath);

        info.ArgumentList.Add("--data");
        info.ArgumentList.Add(DataFolder(statePath));
        foreach (string argument in extraArguments)
        {
            info.ArgumentList.Add(argument);
        }
        try
        {
            return Process.Start(info) ?? throw new RunAbortedException($"the keyboard app {exePath} could not be started");
        }
        catch (Win32Exception ex)
        {
            throw new RunAbortedException($"the keyboard app {exePath} could not be started: {ex.Message}");
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A stale file that cannot be deleted is detected later by its pid.
        }
    }
}
