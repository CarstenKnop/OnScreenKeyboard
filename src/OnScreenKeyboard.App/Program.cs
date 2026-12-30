using System.Diagnostics.CodeAnalysis;
using System.Threading;
using OnScreenKeyboard.App.Native;
using OnScreenKeyboard.Core.Startup;

namespace OnScreenKeyboard.App;

/// <summary>Entry point: one keyboard per user session.</summary>
internal static class Program
{
    /// <summary>Per session ("Local\"), so every signed-in user can have their own keyboard.</summary>
    private const string InstanceMutexName = @"Local\OnScreenKeyboard.Instance";

    [STAThread]
    private static int Main(string[] args)
    {
        HardenDllSearch();

        // Also set in the runtime configuration; must be set before WPF creates its input stack.
        AppContext.SetSwitch("Switch.System.Windows.Input.Stylus.EnablePointerSupport", true);

        // Before the first touch: WPF fails on the pen of some laptops, and the touch screen with it.
        WpfPointerDevices.AvoidNegativeResolutions();

#if UIACCESS
        // The signed copy acts on --hidden only; the start-up log names what it ignored.
        FilteredArguments arguments = SignedBuildCommandLine.Filter(args);
        AppOptions options = AppOptions.Parse([.. arguments.Honoured]);
        IReadOnlyList<string> ignored = arguments.Ignored;
#else
        AppOptions options = AppOptions.Parse(args);
        IReadOnlyList<string> ignored = [];
#endif

        // The files named on the command line are absolute paths by now (see AppOptions). From here on the program
        // works in its own folder, never in one that whoever started it chose.
        Environment.CurrentDirectory = AppContext.BaseDirectory;

        StartupFacts facts = StartupCheck.Read(ignored);
        StartupVerdict verdict = StartupPolicy.Decide(facts);
#if UIACCESS
        if (verdict != StartupVerdict.Start)
        {
            return StartupCheck.Refuse(facts, verdict);
        }
#endif

        if (options.TestMode)
        {
            // A test: no single-instance check, and nothing written to the user's files, the start-up log included.
            return new App(options).Run();
        }

        if (!TryTakeInstance(out Mutex? instance))
        {
            // Started again (for example from the Start menu): the running keyboard shows itself.
            StartupCheck.Log(facts, verdict, options.StartHidden ? "already running, left as it is (--hidden)" : "already running, asked it to show itself");
            if (!options.StartHidden)
            {
                App.SignalRunningInstance();
            }

            return 0;
        }

        try
        {
            StartupCheck.Log(facts, verdict, "started");
            var app = new App(options);
            return app.Run();
        }
        finally
        {
            instance.ReleaseMutex();
            instance.Dispose();
        }
    }

    /// <summary>
    /// Makes Windows look for DLLs that are loaded by name in the program's folder and System32 only, never in the
    /// current directory or the folders on the PATH: the signed copy can type into windows that run as administrator,
    /// so a DLL someone put in one of those folders must never get into it. Done first, before anything loads a DLL by
    /// name. The .NET runtime and WPF load their own DLLs by full path.
    /// </summary>
    private static void HardenDllSearch()
    {
        // Both work on every Windows version the program runs on; should either fail, the program starts all the same.
        NativeMethods.SetDefaultDllDirectories(NativeMethods.LOAD_LIBRARY_SEARCH_DEFAULT_DIRS);

        // An empty string takes the current directory out of the search, for code that still searches the old way.
        NativeMethods.SetDllDirectoryW("");
    }

    /// <summary>
    /// Takes the instance mutex; false when another keyboard of this session holds it. A keyboard that runs at a
    /// higher integrity level (the signed copy with UI access, or one started as administrator) creates the mutex
    /// with rights this process does not have: Windows then answers "access denied" rather than "exists", which means
    /// the same, a keyboard is running.
    /// </summary>
    private static bool TryTakeInstance([NotNullWhen(true)] out Mutex? instance)
    {
        try
        {
            instance = new Mutex(initiallyOwned: true, InstanceMutexName, out bool first);
            if (first)
            {
                return true;
            }

            instance.Dispose();
        }
        catch (UnauthorizedAccessException)
        {
        }

        instance = null;
        return false;
    }
}
