using System.Text;

namespace OnScreenKeyboard.LayoutGen;

/// <summary>
/// Entry point of the layout generator. Exit codes: 0 success, 1 a file failed verification or
/// could not be produced (an unexpected error included), 2 the command line was wrong.
/// </summary>
internal static class Program
{
    private const int ExitSuccess = 0;
    private const int ExitFailure = 1;
    private const int ExitUsage = 2;

    private const string Usage = """
        LayoutGen builds the on-screen keyboard's layout files from Windows keyboard layouts.

        Usage:
          LayoutGen generate-all --out-dir <dir>
              Writes da-DK.json, en-US.json and en-GB.json into <dir>.

          LayoutGen generate --klid <8 hex digits> --id <tag> --name <name> --short <XX>
                             --geometry iso|ansi --out <file>
              Writes the layout file for one Windows keyboard layout. <file> must be <tag>.json.

          LayoutGen verify --dir <dir>
              Checks every *.json in <dir>: schema, keys, scan codes and geometry, and every
              character label against what Windows produces. Exit code 1 when anything differs.

        The tool loads the keyboard layouts it needs without activating them and unloads them again.
        """;

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static int Main(string[] args)
    {
        // Legends such as the euro sign need UTF-8 on the console; the previous code page is put back.
        Encoding? previousEncoding = TrySetConsoleEncoding(Utf8NoBom);
        try
        {
            return Run(args);
        }
        catch (UsageException ex)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            Console.Error.WriteLine("Run \"LayoutGen help\" for the commands.");
            return ExitUsage;
        }
        catch (LayoutGenException ex)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            return ExitFailure;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            return ExitFailure;
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("cancelled.");
            return ExitFailure;
        }
        catch (Exception ex)
        {
            // Caught on purpose: an unhandled exception ends the process without unwinding, and the
            // keyboard layouts a session loaded would stay in the user's list of input languages.
            Console.Error.WriteLine($"internal error: {ex}");
            return ExitFailure;
        }
        finally
        {
            if (previousEncoding is not null)
            {
                TrySetConsoleEncoding(previousEncoding);
            }
        }
    }

    private static int Run(string[] args)
    {
        if (args.Length == 0)
        {
            Console.Error.WriteLine(Usage);
            return ExitUsage;
        }

        ReadOnlySpan<string> rest = args.AsSpan(1);
        switch (args[0])
        {
            case "generate-all":
                return GenerateAll(CommandOptions.Parse(rest, "--out-dir"));
            case "generate":
                return GenerateOne(CommandOptions.Parse(rest, "--klid", "--id", "--name", "--short", "--geometry", "--out"));
            case "verify":
                return VerifyDirectory(CommandOptions.Parse(rest, "--dir"));
            case "help" or "--help" or "-h" or "/?":
                Console.Out.WriteLine(Usage);
                return ExitSuccess;
            default:
                throw new UsageException($"unknown command \"{args[0]}\".");
        }
    }

    private static int GenerateAll(CommandOptions options)
    {
        string directory = Path.GetFullPath(options.Require("--out-dir"));

        using KeyboardLayoutSession session = new(Console.Error);
        bool allWritten = true;
        foreach (LayoutSpec spec in LayoutSpec.BuiltIn)
        {
            allWritten &= Generate(session, spec, Path.Combine(directory, $"{spec.Id}.json"));
        }

        return allWritten ? ExitSuccess : ExitFailure;
    }

    private static int GenerateOne(CommandOptions options)
    {
        string klid = options.Require("--klid").ToUpperInvariant();
        string id = options.Require("--id");
        string name = options.Require("--name");
        string shortName = options.Require("--short");
        string geometryName = options.Require("--geometry");
        string path = Path.GetFullPath(options.Require("--out"));

        if (!JsonNames.IsKlid(klid))
        {
            throw new UsageException($"--klid \"{klid}\" is not eight hex digits such as 00000406.");
        }

        if (!JsonNames.IsLayoutId(id))
        {
            throw new UsageException($"--id \"{id}\" is not a language tag such as da-DK.");
        }

        if (!JsonNames.Geometry.TryParse(geometryName, out KeyboardGeometry geometry))
        {
            throw new UsageException($"--geometry \"{geometryName}\" is not one of {JsonNames.Geometry.Choices}.");
        }

        if (!string.Equals(Path.GetFileName(path), $"{id}.json", StringComparison.Ordinal))
        {
            throw new UsageException($"--out must name the file {id}.json, because the layout id is also the file name.");
        }

        using KeyboardLayoutSession session = new(Console.Error);
        return Generate(session, new LayoutSpec(klid, id, name, shortName, geometry), path) ? ExitSuccess : ExitFailure;
    }

    /// <summary>
    /// Builds one layout, checks the text that is about to be written exactly as "verify" would,
    /// and writes the file only when that check passes.
    /// </summary>
    /// <param name="session">Keeps the Windows layout loaded while it is queried.</param>
    /// <param name="spec">The layout to build.</param>
    /// <param name="path">Full path of the file to write; its directory is created when missing.</param>
    private static bool Generate(KeyboardLayoutSession session, LayoutSpec spec, string path)
    {
        List<string> warnings = [];
        LayoutDocument document = LayoutBuilder.Build(spec, session.Open(spec.Klid), warnings);
        byte[] content = Utf8NoBom.GetBytes(LayoutJsonWriter.Write(document));

        VerificationReport report = new LayoutVerifier(session).Verify(Path.GetFileName(path), content);
        if (!report.Passed)
        {
            Console.Error.WriteLine($"{path}: not written, the generated layout fails verification:");
            PrintProblems(report, Console.Error);
            return false;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
        Console.Out.WriteLine($"{path}: written, {Summary(report)}, hasAltGr {(document.HasAltGr ? "true" : "false")}");
        foreach (string warning in warnings)
        {
            Console.Error.WriteLine($"  warning: {warning}");
        }

        return true;
    }

    private static int VerifyDirectory(CommandOptions options)
    {
        string directory = Path.GetFullPath(options.Require("--dir"));
        if (!Directory.Exists(directory))
        {
            throw new LayoutGenException($"directory not found: {directory}");
        }

        string[] files = Directory.GetFiles(directory, "*.json");
        if (files.Length == 0)
        {
            throw new LayoutGenException($"no *.json files in {directory}");
        }

        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        using KeyboardLayoutSession session = new(Console.Error);
        LayoutVerifier verifier = new(session);
        int failedFiles = 0;
        int problemCount = 0;
        foreach (string file in files)
        {
            VerificationReport report = verifier.Verify(Path.GetFileName(file), File.ReadAllBytes(file));
            if (report.Passed)
            {
                Console.Out.WriteLine($"{report.FileName}: OK, {Summary(report)}");
                continue;
            }

            failedFiles++;
            problemCount += report.Problems.Count;
            Console.Out.WriteLine($"{report.FileName}: FAILED");
            PrintProblems(report, Console.Out);
        }

        if (failedFiles == 0)
        {
            Console.Out.WriteLine($"verify: {files.Length} file(s) passed.");
            return ExitSuccess;
        }

        Console.Out.WriteLine($"verify: {problemCount} problem(s) in {failedFiles} of {files.Length} file(s).");
        return ExitFailure;
    }

    private static string Summary(VerificationReport report) =>
        $"{report.KeyCount} keys, {report.CharKeyCount} character keys match Windows layout {report.Klid}";

    private static void PrintProblems(VerificationReport report, TextWriter output)
    {
        foreach (string problem in report.Problems)
        {
            output.WriteLine($"  {problem}");
        }
    }

    /// <summary>
    /// Switches the console output encoding and returns the one that was in use, or null when the
    /// process has no console to switch.
    /// </summary>
    private static Encoding? TrySetConsoleEncoding(Encoding encoding)
    {
        try
        {
            Encoding previous = Console.OutputEncoding;
            Console.OutputEncoding = encoding;
            return previous;
        }
        catch (IOException)
        {
            return null;
        }
    }
}
