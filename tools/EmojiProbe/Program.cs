using System.IO;

namespace EmojiProbe;

/// <summary>
/// Console test tool for colour emoji rendering. Runs entirely off-screen: it shows no window and sends
/// no input. PNG files go to the <c>out</c> folder next to the project file.
/// </summary>
/// <remarks>
/// Usage: <c>EmojiProbe [wpf] [sheet] [bench] [threads] [soak]</c>; without arguments every step runs.
/// The exit code is 0 when all requested steps passed, 1 when a check failed or a step threw an
/// exception (the other steps still run) and 2 for a bad argument.
/// </remarks>
internal static class Program
{
    private const string ProjectFileName = "EmojiProbe.csproj";

    private static readonly string[] AllSteps = ["wpf", "sheet", "bench", "threads", "soak"];

    [STAThread]
    private static int Main(string[] args)
    {
        string[] steps = args.Length == 0 ? AllSteps : args;
        if (steps.FirstOrDefault(step => !AllSteps.Contains(step)) is { } unknown)
        {
            Console.Error.WriteLine($"Unknown step \"{unknown}\". Usage: EmojiProbe [{string.Join("] [", AllSteps)}]");
            return 2;
        }

        string outputDirectory = FindOutputDirectory();
        Directory.CreateDirectory(outputDirectory);
        Console.WriteLine($"EmojiProbe on {Environment.OSVersion.VersionString}, .NET {Environment.Version}, {(Environment.Is64BitProcess ? "64-bit" : "32-bit")}");
        Console.WriteLine($"Output folder: {outputDirectory}");
        Console.WriteLine();

        bool passed = true;
        foreach (string step in steps)
        {
            passed &= RunStep(step, outputDirectory);
        }

        Console.WriteLine(passed ? "ALL REQUESTED STEPS PASSED" : "AT LEAST ONE STEP FAILED");
        return passed ? 0 : 1;
    }

    /// <summary>Runs one step; an exception fails the step but lets the remaining steps run.</summary>
    private static bool RunStep(string step, string outputDirectory)
    {
        try
        {
            return step switch
            {
                "wpf" => WpfPlainStep.Run(outputDirectory),
                "sheet" => ContactSheetStep.Run(outputDirectory),
                "bench" => BenchmarkStep.Run(),
                "threads" => ThreadStep.Run(),
                _ => SoakStep.Run(),
            };
        }
        catch (Exception exception)
        {
            Console.WriteLine($"  RESULT: FAIL, step \"{step}\" threw {exception}");
            Console.WriteLine();
            return false;
        }
    }

    /// <summary>
    /// Finds the <c>out</c> folder beside the project file by walking up from the program's own folder
    /// (<c>bin/Debug/...</c>); a copy of the program that runs elsewhere writes to <c>out</c> in the
    /// current folder.
    /// </summary>
    private static string FindOutputDirectory()
    {
        for (DirectoryInfo? folder = new(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, ProjectFileName)))
            {
                return Path.Combine(folder.FullName, "out");
            }
        }

        return Path.Combine(Environment.CurrentDirectory, "out");
    }
}
