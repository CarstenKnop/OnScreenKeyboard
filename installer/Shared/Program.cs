using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

// Every DLL our own code loads by name comes from System32 (see also the first statement of Main).
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace OnScreenKeyboard.Setup;

/// <summary>
/// Entry point of setup (OnScreenKeyboard-Setup-...exe) and of the uninstaller (Uninstall.exe, the same code
/// built without the program files).
/// </summary>
/// <remarks>
/// Options: /quiet (no window: install with the current or default choices, or remove keeping the user's
/// settings) and, for tests, /test-root &lt;folder&gt; (see <see cref="Product.TestRoot"/>). Any other option is
/// refused (exit code 1603). /elevated starts the administrator part instead (<see cref="AdminPart"/>), which
/// setup passes to the copy of itself it starts with "Run as administrator".
/// </remarks>
internal static class Program
{
    private const string MutexName = @"Local\OnScreenKeyboard.Setup";

    [STAThread]
    private static int Main(string[] args)
    {
        // First of all: the DLLs that this program loads by name from here on (its own P/Invoke calls, and the
        // Windows code they start) come only from System32, not from the folder setup was run from (often the
        // Downloads folder, where a file with the name of a system DLL could lie). This does not cover what the
        // .NET Framework does before Main: it reads <program>.config from the program's folder, which can make
        // it load code from there (an AppDomainManager, a codeBase). That is why setup starts its administrator
        // part from a copy of itself in a new folder of its own (AdminPart), never from where it was run.
        NativeMethods.SetDefaultDllDirectories(NativeMethods.LoadLibrarySearchSystem32);

        // No folder is held open by being this program's current directory: a folder that is any program's
        // current directory cannot be renamed, and the uninstaller moves the program folder (where both of its
        // processes run) aside before it deletes it. Both parts, at once.
        string startedIn = Environment.CurrentDirectory;
        Environment.CurrentDirectory = Environment.SystemDirectory;

        if (AdminPart.IsRequested(args))
        {
            return AdminPart.RunFromCommandLine(args);
        }

        bool uninstall = !Installer.HasPayload;
        string name = uninstall ? "The uninstaller" : "Setup";
        var options = new List<string>(args);
        bool quiet = Take(options, "/quiet") | Take(options, "/q") | Take(options, "/s");
        string? error = TakeTestRoot(options, startedIn);
        if (error is null && options.Count > 0)
        {
            error = $"Unknown option: {string.Join(" ", options)}";
        }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Log.ToFile();
        if (error is not null)
        {
            Log.Write($"Refused the command line: {error}");
            Tell(quiet, $"{error}\n\nOptions: /quiet (no window).", MessageBoxIcon.Error);
            return ExitCodes.Failure;
        }

        // Setup and the uninstaller run only from this PC: their part with administrator rights comes from their
        // own program file, so that file must lie where nobody else can change it, and a file on a network drive
        // or in a network folder can be changed by others (on the server, say). Also in a test run: tests run
        // setup from a copy on this PC anyway, and so the refusal can be tested without anything that would ask
        // for administrator rights.
        string self = Assembly.GetExecutingAssembly().Location;
        if (RunsFromNetwork(self))
        {
            Log.Write($"Refused to run from a network drive or folder: {self}");
            Tell(quiet, NetworkRefusal(name, self), MessageBoxIcon.Information);
            return ExitCodes.Failure;
        }

        using var instance = new Mutex(true, MutexName, out bool first);
        if (!first)
        {
            Log.Write("Setup or the uninstaller is already running.");
            Tell(quiet, "Setup or the uninstaller of the On-Screen Keyboard is already running.", MessageBoxIcon.Information);
            return ExitCodes.AlreadyRunning;
        }

        return quiet ? RunQuiet(uninstall) : RunWindow(uninstall);
    }

    /// <summary>The message when setup or the uninstaller was started from a network drive or network folder.</summary>
    /// <param name="name">"Setup" or "The uninstaller".</param>
    /// <param name="program">The full path of the program file.</param>
    internal static string NetworkRefusal(string name, string program) =>
        $"{name} cannot run from a network drive or network folder ({Path.GetDirectoryName(program)}).\n\n"
        + $"Copy {Path.GetFileName(program)} to a folder on this PC that only you can change (your Downloads folder, say), and run it from there.";

    /// <summary>True when <paramref name="path"/> is on the network: a \\server\share path or a network drive.</summary>
    internal static bool IsNetworkPath(string path)
    {
        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) || path.StartsWith(@"\\.\UNC\", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // \\?\C:\... is the long form of a local path.
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal))
        {
            path = path.Substring(4);
        }

        if (path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return true;
        }

        try
        {
            string? root = Path.GetPathRoot(path);
            return root is { Length: >= 2 } && root[1] == ':' && new DriveInfo(root.Substring(0, 1)).DriveType == DriveType.Network;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>True when the program file lies on the network, also behind a local folder that leads there.</summary>
    private static bool RunsFromNetwork(string program) =>
        IsNetworkPath(program) || (NativeMethods.TryGetFinalPath(program) is { } final && IsNetworkPath(final));

    private static int RunWindow(bool uninstall)
    {
        using var form = new SetupForm(uninstall);
        Application.Run(form);
        return form.ExitCode;
    }

    private static int RunQuiet(bool uninstall)
    {
        try
        {
            if (uninstall)
            {
                Installer.Uninstall(removeUserData: false, (_, _) => { }, IntPtr.Zero, quiet: true);
            }
            else
            {
                InstalledState? installed = Installer.GetInstalled();
                Installer.Install(
                    new InstallOptions
                    {
                        StartWithWindows = installed?.StartsWithWindows ?? true,
                        DesktopShortcut = installed?.HasDesktopShortcut ?? false,
                        OpenWhenDone = false,
                    },
                    (_, _) => { },
                    IntPtr.Zero,
                    quiet: true);
            }

            return ExitCodes.Success;
        }
        catch (SetupException ex)
        {
            Log.Write($"Failed (exit code {ex.ExitCode}): {ex}");
            return ex.ExitCode;
        }
        catch (Exception ex)
        {
            Log.Write("Failed: " + ex);
            return ExitCodes.Failure;
        }
    }

    /// <summary>A message box, unless quiet.</summary>
    private static void Tell(bool quiet, string text, MessageBoxIcon icon)
    {
        if (!quiet)
        {
            MessageBox.Show(text, Product.DisplayName, MessageBoxButtons.OK, icon);
        }
    }

    private static bool Take(List<string> options, string name)
    {
        int index = options.FindIndex(o => string.Equals(o, name, StringComparison.OrdinalIgnoreCase) || string.Equals(o, "-" + name.TrimStart('/'), StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            return false;
        }

        options.RemoveAt(index);
        return true;
    }

    /// <summary>Reads /test-root &lt;folder&gt; into <see cref="Product.TestRoot"/> (as a full path); returns an error text when it is given wrong.</summary>
    /// <param name="options">The command line, without the options read so far.</param>
    /// <param name="startedIn">The current directory setup was started in: a relative folder is taken from there.</param>
    private static string? TakeTestRoot(List<string> options, string startedIn)
    {
        int index = options.FindIndex(o => string.Equals(o, "/test-root", StringComparison.OrdinalIgnoreCase) || string.Equals(o, "-test-root", StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            return null;
        }

        if (index + 1 >= options.Count || options[index + 1].Length == 0)
        {
            return "The option /test-root needs a folder.";
        }

        try
        {
            Product.TestRoot = Path.GetFullPath(Path.Combine(startedIn, options[index + 1]));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return $"The folder of /test-root is not valid: {ex.Message}";
        }

        options.RemoveRange(index, 2);
        return null;
    }
}
