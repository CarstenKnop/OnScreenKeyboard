using System.Text;
using System.Windows.Forms;
using static TouchTest.NativeMethods;

namespace TouchTest;

/// <summary>Entry point of the touch test harness.</summary>
internal static class Program
{
    /// <summary>Exit code for an invalid command line (a run's exit code is the number of failed tests, which stays far below).</summary>
    public const int UsageExitCode = 100;

    private static int Main(string[] args)
    {
        Encoding original = Console.OutputEncoding;
        TrySetOutputEncoding(Encoding.UTF8);
        try
        {
            return Run(args);
        }
        finally
        {
            TrySetOutputEncoding(original);
        }
    }

    private static int Run(string[] args)
    {
        if (args is ["--finger-record", string recordPath, ..])
        {
            // A person touches the screen; nothing is injected.
            _ = MakePerMonitorDpiAware();
            return FingerRecord.Run(recordPath);
        }

        Options? options = Options.Parse(args, out string? error);
        if (options == null)
        {
            Console.Error.WriteLine("TouchTest: " + error);
            Console.Error.WriteLine();
            Console.Error.WriteLine(Options.Usage);
            return UsageExitCode;
        }

        if (options.Help)
        {
            Console.WriteLine(Options.Usage);
            return 0;
        }

        if (options.List)
        {
            PrintTests();
            return 0;
        }

        // Before anything else touches a window or a coordinate: injected points and window rectangles are physical pixels.
        string? dpiProblem = MakePerMonitorDpiAware();
        if (options.Installed)
        {
            return InstalledChecks.Run(options, dpiProblem);
        }

        if (options.SelfCheck)
        {
            return SelfCheck.Run(options, dpiProblem);
        }

        if (dpiProblem != null)
        {
            Console.Error.WriteLine($"TouchTest: {dpiProblem}; nothing was injected.");
            return options.Tests.Count(test => !(test.TouchOnly && options.Input == InputMode.Mouse));
        }

        return Runner.Run(options);
    }

    /// <summary>
    /// Makes the process per-monitor DPI aware (v2), through WinForms so that its own scaling agrees, with the
    /// Win32 call as a fallback. Returns null on success, otherwise the problem.
    /// </summary>
    private static string? MakePerMonitorDpiAware()
    {
        _ = Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        if (!IsPerMonitorV2())
        {
            _ = SetProcessDpiAwarenessContext(DpiContextPerMonitorV2);
        }

        return IsPerMonitorV2()
            ? null
            : "the process could not be made per-monitor DPI aware (v2), so window rectangles and injected points would not be physical pixels";
    }

    /// <summary>True when the calling thread runs per-monitor DPI aware (v2).</summary>
    internal static bool IsPerMonitorV2() => AreDpiAwarenessContextsEqual(GetThreadDpiAwarenessContext(), DpiContextPerMonitorV2);

    private static void PrintTests()
    {
        Console.WriteLine("Tests, in the order they run:");
        int width = TestCatalog.All.Max(test => test.Name.Length);
        foreach (TestCase test in TestCatalog.All)
        {
            Console.WriteLine($"  {test.Name.PadRight(width)}  {(test.TouchOnly ? "(touch only) " : "")}{test.Description}");
        }

        Console.WriteLine();
        Console.WriteLine("Checks of the installed keyboard, one per run (--installed --tests <name>, see --help):");
        foreach ((string name, string description) in InstalledChecks.Catalog)
        {
            Console.WriteLine($"  {name.PadRight(width)}  {description}");
        }
    }

    private static void TrySetOutputEncoding(Encoding encoding)
    {
        try
        {
            Console.OutputEncoding = encoding;
        }
        catch (IOException)
        {
            // No console to configure (output redirected without one); the stream writer keeps its encoding.
        }
    }
}
