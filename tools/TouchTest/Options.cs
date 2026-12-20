using System.Globalization;

namespace TouchTest;

/// <summary>The command line.</summary>
internal sealed class Options
{
    /// <summary>The global time limit of a run when --timeout is not given.</summary>
    public const int DefaultTimeoutSeconds = 180;

    /// <summary>The app's Debug build, relative to the repository root: the default for --app.</summary>
    public const string DefaultAppRelativePath = "src/OnScreenKeyboard.App/bin/Debug/net10.0-windows/OnScreenKeyboard.exe";

    /// <summary>The usage text.</summary>
    public const string Usage = """
        TouchTest - presses the keys of the on-screen keyboard with real injected touch (or the mouse) and checks
        what arrives in a text box of its own, and that this text box's window stays the foreground window.

        Usage:
          TouchTest [--app <exe>] [--input touch|mouse] [--tests name,name|all] [--bounds X,Y,W,H] [--keep] [--timeout <s>]
                    [--pad-engine own|windows] [--device-numbers-from <n>]
          TouchTest --installed --tests admin --keys-file <full path> [--dry-run] [--word <letters>] [--timeout <s>]
          TouchTest --installed --tests uipi --keys-file <full path> [--dry-run] [--timeout <s>]
          TouchTest --installed --tests admin --dry-run --app <exe> [--bounds X,Y,W,H] [--keys-file <full path>] [--word <letters>]
          TouchTest --installed --tests uipi --dry-run --app <exe> --keys-file <full path>
          TouchTest --list
          TouchTest --self-check [same options]

        Options:
          --app <exe>          the keyboard app (default: <repo>/src/OnScreenKeyboard.App/bin/Debug/net10.0-windows/OnScreenKeyboard.exe)
          --input touch|mouse  touch: InjectTouchInput, up to 2 contacts (default); mouse: SendInput absolute move + left button
          --tests list         comma-separated test names, or all (default); they always run in the order of --list
          --bounds X,Y,W,H     the keyboard window in physical pixels (default: 70 % x 40 % of the primary monitor's
                               work area, centred in its lower half); the target window goes in the free band above or below
          --keep               leave the keyboard app running at the end
          --pad-engine <who>   who works the pointer for the mouse pad: windows (Windows' touchpad engine, as the setting
                               "Works like a Windows touchpad") or own (the keyboard's own engine); default: the app's default
          --device-numbers-from <n>
                               touch only: first use up device numbers until the injected fingers get numbers from n
                               on (128 to 2000). Windows numbers the contacts of every touch device, counting up, and
                               passes only the lower 7 bits on with the mouse copy of a tap; a device that arrives
                               late has numbers beyond 127, and this option makes that state on a freshly started
                               PC. The numbers stay used up until Windows restarts; nothing else changes
          --timeout <s>        global time limit of the run in seconds (default 180)
          --list               print the tests and exit
          --self-check         inject nothing and open no window: check that touch injection initialises, the structure
                               layouts, the refresh timer, the hooks and the state parser, print monitors and DPI; exit 0 or 1

        Checks of the installed (signed) keyboard, %ProgramFiles%\OnScreenKeyboard\OnScreenKeyboard.exe, one per run:
          --installed          check the running installed keyboard (found by its message window) instead of starting a
                               development build; --tests must be admin or uipi
          --tests admin        run ELEVATED: start an elevated classic console window (conhost.exe with Windows PowerShell),
                               tap a word and Enter on the keyboard; passes when the console reads that word. Saves the
                               keyboard window and the keys to the keys file for the uipi check
          --tests uipi         run NOT elevated, soon after the admin check and without using the keyboard in between: tap
                               the same keys over a target window of its own; passes when no text arrives within 3 s
                               (Windows keeps a normal-rights program from driving a keyboard that runs with UI access)
          --dry-run            find the keyboard and its keys and print the planned taps: nothing is injected and no target
                               window or console is opened (with --app, the development build is started)
          --keys-file <path>   the keys file: a full path that starts with the letter of a local fixed drive (C:\...; not
                               \\server\share, \\?\, \\.\ or \??\, and not a network or removable drive). The real admin
                               check and every uipi check need it; an admin dry run writes it only when it is given. An
                               existing file is replaced only when it is a keys file. The installed admin check makes the
                               file, and its folder if that is missing, owned by Administrators: only Administrators and
                               SYSTEM may change them, the desktop's user may read them. The uipi check refuses a keys
                               file that anyone else may change
          --word <letters>     the word the admin check types: 2 to 16 letters a-z (default touchtest)
          --app <exe>          with --dry-run only: a development build, started in test mode at --bounds (admin) or where
                               the keys file says (uipi), instead of the installed keyboard
        Run the elevated admin check from the self-contained publish of TouchTest, which brings its own .NET:
          dotnet publish tools\TouchTest\TouchTest.csproj -c Release -r win-x64 --self-contained -o <folder>
        (-r win-arm64 on an Arm PC), copied from the elevated console into a new folder under C:\Program Files, so that
        only administrators can change it: an elevated program loads its files from its own folder. A real admin run
        stops with any other TouchTest: a framework-dependent publish or the dotnet build output takes .NET files and
        settings from folders and variables that the user's normal programs can change. It also stops when other
        accounts can change its folder or it is on a network drive; when an environment variable is set with which .NET
        loads other code or writes a file (DOTNET_ROOT*, DOTNET_ADDITIONAL_DEPS, DOTNET_SHARED_STORE, COREHOST_TRACE*,
        DOTNET_HOST_TRACE*, DOTNET_EnableEventPipe, DOTNET_EventPipeOutputPath, DOTNET_EventPipeConfig,
        DOTNET_JitStdOutFile, these four also as COMPlus_..., or a profiler, start-up hook, GC or other runtime variable
        that the keyboard refuses); and when ProgramFiles, ProgramFiles(x86) or ProgramW6432 does not name the folder
        that Windows has for it. That stop is only a notice: .NET reads these variables before TouchTest starts.
        Try both checks with --dry-run first, giving both the same keys file in a folder both consoles can read
        (with --app <exe> added to both, they check a development build instead and need no elevation):
          TouchTest --installed --tests admin --dry-run --keys-file <full path>      (elevated)
          TouchTest --installed --tests uipi --dry-run --keys-file <same full path>  (not elevated)
        The installed keyboard must be open: TouchTest never shows it, and stops when it is hidden. The installed checks
        tap only letters and Enter.

        A run injects real input into the desktop: nobody may use the mouse, keyboard or screen while it runs.
        Ctrl+C stops it cleanly (all contacts and buttons are released, the app and the target window are closed).

        Exit code of a run: the number of failed tests; tests that could not run because the run was aborted count as
        failed, tests skipped as touch-only with --input mouse do not. --list and --help: 0. --self-check: 0 or 1.
        An installed check: 0 passed (a dry run: everything was found), 1 failed or not completed.
        An invalid command line: 100.
        """;

    private Options(string appPath, IReadOnlyList<TestCase> tests)
    {
        AppPath = appPath;
        Tests = tests;
    }

    /// <summary>The keyboard app's exe (full path).</summary>
    public string AppPath { get; }

    /// <summary>The selected tests, in run order.</summary>
    public IReadOnlyList<TestCase> Tests { get; }

    /// <summary>Touch or mouse.</summary>
    public InputMode Input { get; private init; } = InputMode.Touch;

    /// <summary>The keyboard bounds given with --bounds, or null for the default.</summary>
    public PixelRect? Bounds { get; private init; }

    /// <summary>--keep.</summary>
    public bool Keep { get; private init; }

    /// <summary>--pad-engine: "own" or "windows", or null for the app's default.</summary>
    public string? PadEngine { get; private init; }

    /// <summary>--device-numbers-from: the lowest device number the injected fingers may get, or null to take them as they come.</summary>
    public int? DeviceNumbersFrom { get; private init; }

    /// <summary>--list.</summary>
    public bool List { get; private init; }

    /// <summary>--self-check.</summary>
    public bool SelfCheck { get; private init; }

    /// <summary>--help.</summary>
    public bool Help { get; private init; }

    /// <summary>The global time limit.</summary>
    public TimeSpan Timeout { get; private init; } = TimeSpan.FromSeconds(DefaultTimeoutSeconds);

    /// <summary>--installed --tests admin|uipi: the check of the installed keyboard, or null for a run of the tests.</summary>
    public string? InstalledCheck { get; private init; }

    /// <summary>True for a check of the installed keyboard.</summary>
    public bool Installed => InstalledCheck != null;

    /// <summary>--dry-run (installed checks only).</summary>
    public bool DryRun { get; private init; }

    /// <summary>True when --app was given (with --installed: the development-build variant of a dry run).</summary>
    public bool AppGiven { get; private init; }

    /// <summary>
    /// The keys file of the installed checks (full path), or null when --keys-file was not given (only an admin dry run
    /// can do without it; it then writes no keys file).
    /// </summary>
    public string? KeysFilePath { get; private init; }

    /// <summary>The word the admin check types.</summary>
    public string Word { get; private init; } = InstalledChecks.DefaultWord;

    /// <summary>Parses the command line; returns null and an error message when it is invalid.</summary>
    public static Options? Parse(string[] args, out string? error)
    {
        string? app = null;
        string testList = "all";
        bool testsGiven = false;
        InputMode input = InputMode.Touch;
        bool inputGiven = false;
        PixelRect? bounds = null;
        int timeoutSeconds = DefaultTimeoutSeconds;
        bool keep = false;
        string? padEngine = null;
        int? deviceNumbersFrom = null;
        bool list = false;
        bool selfCheck = false;
        bool help = false;
        bool installed = false;
        bool dryRun = false;
        string? keysFile = null;
        string? word = null;
        string? failure = null;

        for (int i = 0; i < args.Length && failure == null; i++)
        {
            string name = args[i];
            string? Value()
            {
                if (i + 1 < args.Length)
                {
                    return args[++i];
                }

                failure = $"{name} needs a value";
                return null;
            }

            switch (name.ToLowerInvariant())
            {
                case "--app":
                    app = Value();
                    break;
                case "--input":
                    inputGiven = true;
                    string? mode = Value();
                    if (mode != null)
                    {
                        input = mode.ToLowerInvariant() switch
                        {
                            "touch" => InputMode.Touch,
                            "mouse" => InputMode.Mouse,
                            _ => Invalid(ref failure, $"--input must be touch or mouse, not \"{mode}\"", InputMode.Touch),
                        };
                    }

                    break;
                case "--tests":
                    testsGiven = true;
                    testList = Value() ?? testList;
                    break;
                case "--bounds":
                    string? rect = Value();
                    if (rect != null)
                    {
                        bounds = PixelRect.TryParse(rect, out PixelRect parsed)
                            ? parsed
                            : Invalid<PixelRect?>(ref failure, $"--bounds must be X,Y,W,H in physical pixels with W and H above 0, not \"{rect}\"", null);
                    }

                    break;
                case "--timeout":
                    string? seconds = Value();
                    if (seconds != null)
                    {
                        timeoutSeconds = int.TryParse(seconds, NumberStyles.None, CultureInfo.InvariantCulture, out int value) && value is >= 10 and <= 3600
                            ? value
                            : Invalid(ref failure, $"--timeout must be a number of seconds from 10 to 3600, not \"{seconds}\"", DefaultTimeoutSeconds);
                    }

                    break;
                case "--pad-engine":
                    string? who = Value();
                    if (who != null)
                    {
                        padEngine = who.ToLowerInvariant() is "own" or "windows"
                            ? who.ToLowerInvariant()
                            : Invalid<string?>(ref failure, $"--pad-engine must be own or windows, not \"{who}\"", null);
                    }

                    break;
                case "--device-numbers-from":
                    string? lowest = Value();
                    if (lowest != null)
                    {
                        deviceNumbersFrom = int.TryParse(lowest, NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number is >= 128 and <= 2000
                            ? number
                            : Invalid<int?>(ref failure, $"--device-numbers-from must be a number from 128 to 2000, not \"{lowest}\"", null);
                    }

                    break;
                case "--keep":
                    keep = true;
                    break;
                case "--list":
                    list = true;
                    break;
                case "--self-check":
                    selfCheck = true;
                    break;
                case "--help" or "-h" or "-?" or "/?":
                    help = true;
                    break;
                case "--installed":
                    installed = true;
                    break;
                case "--dry-run":
                    dryRun = true;
                    break;
                case "--keys-file":
                    string? keysPath = Value();
                    if (keysPath != null)
                    {
                        keysFile = IsUsableKeysPath(keysPath) && StaysOnDrive(keysPath)
                            ? keysPath
                            : Invalid<string?>(
                                ref failure,
                                $"--keys-file needs the full path of a file on a local fixed drive, starting with its drive letter, such as C:\\Users\\Public\\TouchTest\\keys.json, not \"{keysPath}\" (not \\\\server\\share, a \\\\?\\, \\\\.\\ or \\??\\ path, or a network or removable drive; and an elevated console starts in C:\\Windows\\System32, so a relative path would name another file in each console)",
                                null);
                    }

                    break;
                case "--word":
                    string? letters = Value();
                    if (letters != null)
                    {
                        word = letters.Length is >= 2 and <= 16 && letters.All(c => c is >= 'a' and <= 'z')
                            ? letters
                            : Invalid<string?>(ref failure, $"--word must be 2 to 16 letters a-z, not \"{letters}\"", null);
                    }

                    break;
                default:
                    failure = $"unknown argument \"{name}\"";
                    break;
            }
        }

        string? installedCheck = installed ? testList.Trim().ToLowerInvariant() : null;
        if (failure == null)
        {
            failure = installed
                ? InstalledProblem(installedCheck, testsGiven, dryRun, app != null, bounds != null, inputGiven, keep, selfCheck, word != null, keysFile != null)
                : dryRun || keysFile != null || word != null ? "--dry-run, --keys-file and --word are used only with --installed" : null;
        }

        if (failure == null && deviceNumbersFrom != null && (installed || input != InputMode.Touch))
        {
            failure = "--device-numbers-from is used only for a run of the tests with --input touch";
        }

        IReadOnlyList<TestCase>? tests = failure == null ? (installed ? Array.Empty<TestCase>() : ParseTests(testList, out failure)) : null;
        error = failure;
        if (error != null || tests == null)
        {
            return null;
        }

        return new Options(app != null ? Path.GetFullPath(app) : DefaultAppPath(), tests)
        {
            Input = input,
            Bounds = bounds,
            Keep = keep,
            PadEngine = padEngine,
            DeviceNumbersFrom = deviceNumbersFrom,
            List = list,
            SelfCheck = selfCheck,
            Help = help,
            Timeout = TimeSpan.FromSeconds(timeoutSeconds),
            InstalledCheck = installedCheck,
            DryRun = dryRun,
            AppGiven = app != null,
            KeysFilePath = keysFile != null ? Path.GetFullPath(keysFile) : null,
            Word = word ?? InstalledChecks.DefaultWord,
        };
    }

    /// <summary>
    /// True for a usable --keys-file: a full path that starts with a drive letter (C:\folder\keys.json), names a file in a
    /// folder, has no other colon and no character that Windows does not allow in a path, and whose drive is a local
    /// fixed drive. Every other spelling is refused: \\server\share, \\?\ and \\.\ paths, \??\ paths and relative paths,
    /// and so is a drive letter of a network drive (a mapped one, too), a removable drive or a drive that is not there.
    /// A subst drive passes here (Windows reports the type of the drive it points to); the keys file itself is refused
    /// then, because Windows opens it on another path (see <see cref="SafeFile"/>).
    /// </summary>
    internal static bool IsUsableKeysPath(string path) =>
        path.Length > 3
        && char.IsAsciiLetter(path[0])
        && path[1] == ':'
        && IsSeparator(path[2])
        && path.IndexOf(':', 2) < 0
        && Path.IsPathFullyQualified(path)
        && path.IndexOfAny(Path.GetInvalidPathChars()) < 0
        && !IsSeparator(path[^1])
        && IsLocalFixedDrive(path[0]);

    /// <summary>
    /// True when the full path that the options keep for a --keys-file, and the full path of every folder above it, stay
    /// usable paths on the drive that was typed. Windows turns a last part such as NUL, nul. or "NUL " into a device path
    /// (C:\folder\NUL becomes \\.\NUL), so such a file, or a folder of that name on the way, is refused here, before
    /// anything is started.
    /// </summary>
    internal static bool StaysOnDrive(string path)
    {
        try
        {
            for (string? part = Path.GetFullPath(path); part is { Length: > 3 }; part = Path.GetDirectoryName(part))
            {
                string full = Path.GetFullPath(part);
                if (!IsUsableKeysPath(full) || char.ToUpperInvariant(full[0]) != char.ToUpperInvariant(path[0]))
                {
                    return false;
                }
            }

            return true;
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>True when the drive with this letter is a local fixed drive (GetDriveTypeW), not a network, removable, CD or RAM drive.</summary>
    internal static bool IsLocalFixedDrive(char letter) => new DriveInfo(letter + @":\").DriveType == DriveType.Fixed;

    private static bool IsSeparator(char c) => c is '\\' or '/';

    /// <summary>The rules for the options of --installed; null when they hold, otherwise the problem.</summary>
    private static string? InstalledProblem(
        string? check, bool testsGiven, bool dryRun, bool appGiven, bool boundsGiven, bool inputGiven, bool keep, bool selfCheck, bool wordGiven, bool keysFileGiven)
    {
        bool admin = check == InstalledChecks.Admin;
        if (!testsGiven || !(admin || check == InstalledChecks.Uipi))
        {
            return "--installed needs --tests admin or --tests uipi (one check per run)";
        }

        if (appGiven && !dryRun)
        {
            return "--app with --installed is allowed only together with --dry-run: the installed checks never tap a development build";
        }

        if (!keysFileGiven && !(admin && dryRun))
        {
            return admin
                ? "--tests admin needs --keys-file <full path> (only a dry run can do without it): the uipi check reads that file"
                : "--tests uipi needs --keys-file <full path>: the file the admin check wrote";
        }

        if (boundsGiven && !(admin && appGiven))
        {
            return "--bounds with --installed is used only by --tests admin --dry-run --app (the installed keyboard is checked where it is)";
        }

        return inputGiven ? "--input is not used with --installed (the installed checks tap with touch)"
            : keep ? "--keep is not used with --installed"
            : selfCheck ? "--self-check cannot be combined with --installed"
            : wordGiven && !admin ? "--word is used only by --tests admin (the uipi check taps the keys of the keys file)"
            : null;
    }

    /// <summary>The default --app: the Debug build of the app in the repository that contains this harness (or the current directory).</summary>
    private static string DefaultAppPath()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
        {
            for (DirectoryInfo? directory = new(start); directory != null; directory = directory.Parent)
            {
                if (Directory.Exists(Path.Combine(directory.FullName, "src", "OnScreenKeyboard.App")))
                {
                    return Path.GetFullPath(Path.Combine(directory.FullName, DefaultAppRelativePath));
                }
            }
        }

        return Path.GetFullPath(DefaultAppRelativePath);
    }

    private static IReadOnlyList<TestCase>? ParseTests(string text, out string? error)
    {
        error = null;
        var names = text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (names.Length == 0)
        {
            error = "--tests needs at least one test name (see --list)";
            return null;
        }

        if (names.Any(n => n.Equals("all", StringComparison.OrdinalIgnoreCase)))
        {
            return TestCatalog.All;
        }

        var unknown = names.Where(n => TestCatalog.Find(n) == null).ToList();
        if (unknown.Count > 0)
        {
            error = $"unknown test name(s): {string.Join(", ", unknown)} (see --list)";
            return null;
        }

        return [.. TestCatalog.All.Where(test => names.Any(n => n.Equals(test.Name, StringComparison.OrdinalIgnoreCase)))];
    }

    private static T Invalid<T>(ref string? error, string message, T fallback)
    {
        error ??= message;
        return fallback;
    }
}
