using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Principal;
using static TouchTest.NativeMethods;

namespace TouchTest;

/// <summary>
/// The checks of the installed (signed) keyboard, one per run (--installed --tests admin|uipi):
/// <list type="bullet">
/// <item>admin, elevated: the keyboard types a word and Enter into an elevated console window (it can, because it runs
/// with UI access). Saves the keyboard window and the keys to the keys file for the uipi check.</item>
/// <item>uipi, not elevated: taps the same keys from a normal-rights program; nothing may arrive, because Windows does not
/// let a program drive a keyboard that runs at a higher integrity level.</item>
/// </list>
/// A dry run finds everything and prints the planned taps without injecting anything or opening a window. No run shows
/// the installed keyboard: it must be open, and a run stops when it is hidden. With --app the dry runs work on a
/// development build started in test mode instead (it has no message window and no UI access, so they show that the
/// discovery works, not what Windows allows).
/// </summary>
/// <remarks>
/// Every tap passes the same kind of guard as the tests of a development build: the PC is not locked and no secure
/// desktop shows, the keyboard window still exists where it was found, the point lies in it and is not covered, and the
/// target window is the foreground window before, during and after the tap, and no modifier key is down. The run opens
/// its target and starts tapping only after nobody has used the PC for 2 s, keeps the display on while it runs, always
/// lifts the contact, and after the taps sends key-ups for modifier keys that are still down.
/// </remarks>
internal static class InstalledChecks
{
    /// <summary>The name of the elevated check.</summary>
    public const string Admin = "admin";

    /// <summary>The name of the check without elevation.</summary>
    public const string Uipi = "uipi";

    /// <summary>The word the admin check types when --word is not given: not in the dictionary, so a single run does not teach it to the keyboard.</summary>
    public const string DefaultWord = "touchtest";

    private const string EnterKey = "Enter";
    private const int ResultTimeoutMs = 5000;
    private const int QuietAfterTapsMs = 3000;
    private const int SettleTimeoutMs = 5000;
    private const int SettleMs = 300;

    // The time the target console must still have before the first tap: this much per tap (a tap takes about 0.2 s),
    // the wait for its line, and a margin.
    private const int TapBudgetMs = 1000;
    private const int DeadlineMarginMs = 10_000;

    private const string KeyboardHidden =
        "the keyboard is hidden: open the keyboard first, then start again. TouchTest never shows it (nothing was posted or injected)";

    /// <summary>The checks for --list and --help.</summary>
    public static IReadOnlyList<(string Name, string Description)> Catalog { get; } =
    [
        (Admin, "run elevated: tap a word and Enter on the installed keyboard; the word must arrive in an elevated console window"),
        (Uipi, "run NOT elevated, after admin: tap the same keys from a normal-rights program; no text may arrive within 3 s"),
    ];

    /// <summary>Runs the check that the options select and returns the exit code: 0 passed, 1 failed or not completed.</summary>
    public static int Run(Options options, string? dpiProblem)
    {
        var clock = new RunClock(options.Timeout);
        var resources = new Resources();
        var t = new TestContext();
        string variant = options.AppGiven ? $", development build {options.AppPath}" : "";
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"TouchTest: --installed --tests {options.InstalledCheck}{(options.DryRun ? " --dry-run" : "")}{variant}, timeout {options.Timeout.TotalSeconds:0} s"));
        Console.WriteLine(options.DryRun
            ? "Dry run: nothing is injected and no target window or console is opened."
            : "Real touch input is injected once the check is ready: do not use the mouse, keyboard or screen until it ends (Ctrl+C stops it).");
        if (!options.AppGiven)
        {
            Console.WriteLine("The installed keyboard must be open: TouchTest never shows it, and stops when it is hidden.");
        }

        bool completed = false;
        using (new Interruptions(clock, resources))
        {
            try
            {
                if (dpiProblem != null)
                {
                    throw new RunAbortedException(dpiProblem + "; nothing was injected");
                }

                Console.WriteLine();
                Console.WriteLine($"== {options.InstalledCheck}: {Catalog.First(c => c.Name == options.InstalledCheck).Description}");
                if (options.InstalledCheck == Admin)
                {
                    RunAdmin(options, clock, resources, t);
                }
                else
                {
                    RunUipi(options, clock, resources, t);
                }

                completed = true;
            }
            catch (RunAbortedException ex)
            {
                resources.Input?.ReleaseAll();
                Console.WriteLine();
                Console.WriteLine("ABORTED: " + ex.Message);
            }
            catch (Exception ex)
            {
                resources.Input?.ReleaseAll();
                Console.WriteLine();
                Console.WriteLine("ABORTED: internal error: " + ex);
            }
            finally
            {
                Console.WriteLine();
                resources.Cleanup();
            }
        }

        bool passed = completed && t.Failures == 0;
        string outcome = passed ? "PASS" : completed ? "FAIL" : "NOT COMPLETED";
        Console.WriteLine();
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{outcome} {options.InstalledCheck}{(options.DryRun ? " (dry run)" : "")} ({clock.Elapsed.TotalSeconds:0.0} s){(completed && !passed ? $", {t.Failures} check(s) failed" : "")}"));
        Console.WriteLine($"Exit code {(passed ? 0 : 1)}.");
        return passed ? 0 : 1;
    }

    private static void RunAdmin(Options options, RunClock clock, Resources resources, TestContext t)
    {
        bool development = options.AppGiven;
        TokenInfo own = TokenInfo.OfCurrentProcess();
        TestContext.Info("this program: " + own.Describe());
        if (!development && own.Elevated != true)
        {
            throw new RunAbortedException(
                "the admin check must run elevated: start it from a console opened with \"Run as administrator\", from the self-contained publish " +
                "of TouchTest in a folder that only administrators can change (for example a copy made from that console into a new folder under " +
                "C:\\Program Files); nothing was started or injected");
        }

        Check64Bit(options.DryRun);
        CheckSelfContained(options.DryRun);
        CheckEnvironment(options.DryRun);
        if (!development)
        {
            CheckProgramFolder(options.DryRun);
        }

        if (!options.DryRun && IsToggledOn(VK_CAPITAL))
        {
            throw new RunAbortedException("CapsLock is on: the word would arrive in capitals. Switch CapsLock off and start again (nothing was started or injected).");
        }

        CheckDesktop(options.DryRun);
        CheckedKeyboard keyboard;
        if (development)
        {
            IReadOnlyList<MonitorInfo> monitors = Monitors.Enumerate();
            keyboard = StartDevelopment(options, clock, resources, options.Bounds ?? ScreenLayout.DefaultKeyboardBounds(Monitors.Primary(monitors)));
        }
        else
        {
            keyboard = FindInstalled(t, requireUiAccess: true);

            // Before anything is opened: a hidden keyboard is never shown.
            RequireShown(keyboard);
        }

        SecurityIdentifier? desktopUser = DesktopUser();
        AdminTarget? console = null;
        if (!options.DryRun)
        {
            // Nobody may be typing when the console opens: what they type would go into it. Every process started from
            // here on is in a job that ends with this program, however it ends.
            PrepareDesktop(resources);
            Guards.WaitForIdle(clock);
            KillOnExitJob.Join();
            console = AdminTarget.Launch(AdminTarget.AdministratorsOnly());
            resources.AdminConsole = console;
            console.WaitUntilRunning(clock);
            console.RequireElevated();
            TestContext.Info(string.Create(
                CultureInfo.InvariantCulture,
                $"started the target console: conhost.exe pid {console.HostProcessId}, PowerShell pid {console.ShellProcessId} (its one child that runs {AdminTarget.PowerShellPath}, connected to the pipe), window 0x{console.Window:X}; both run elevated"));
            Guards.WaitForIdle(clock);
            RequireForeground(clock, console.Window, console.BringToForeground, "the target console");
        }

        FoundWindow found = FindWindowSettled(keyboard, clock);
        TestContext.Info(string.Create(CultureInfo.InvariantCulture, $"keyboard window 0x{found.Handle:X} at {found.Rect}, {found.Keys.Count} keys (UI Automation)"));
        if (development)
        {
            CompareWithStateDump(resources.App!.Read(), found, t);
        }

        IReadOnlyList<KeyTap> taps = PlanTaps(options.Word, found);
        PrintPlan(taps, found);
        CheckPointsUncovered(taps, keyboard.ProcessId, t);

        var file = new KeysFile(keyboard.Source, keyboard.ExePath, keyboard.ProcessId, found.Handle, found.Rect, options.Word, taps, found.Keys, DateTime.UtcNow);
        if (options.KeysFilePath is { } keysPath)
        {
            if (development)
            {
                // A development build's dry run may run without elevation, so it cannot make Administrators the owner.
                file.Save(keysPath, protection: null);
                TestContext.Info($"saved the keyboard window and the keys to {keysPath} (development build: with the permissions of its folder)");
            }
            else
            {
                file.Save(keysPath, KeysFileAccess.Protection(KeysFileReader(desktopUser)));
                TestContext.Info($"saved the keyboard window and the keys to {keysPath}: owned by Administrators, only Administrators and SYSTEM may change it");
            }
        }
        else
        {
            TestContext.Info("the keys file is written by the real run (or by a dry run with --keys-file)");
        }

        if (console == null)
        {
            TestContext.Info("a real run starts this elevated console and types into it: " + AdminTarget.CommandLine);
            TestContext.Info(
                "its whole environment: " +
                string.Join("; ", AdminTarget.TargetEnvironment("<random pipe name>").Select(variable => variable.Key + "=" + variable.Value)) +
                $"; the line comes back through that pipe (only Administrators and SYSTEM may open it); the script ends itself after {AdminTarget.DeadlineSeconds} s");
            Console.WriteLine("   DRY RUN: no console was started and nothing was injected.");
            return;
        }

        // Finding the keys and saving the file took a moment: the console must still be the foreground window.
        Guards.WaitForIdle(clock);
        RequireForeground(clock, console.Window, console.BringToForeground, "the target console");
        PrepareToTap(clock, resources);
        RequireCapsLockOff();
        console.RequireNoLineYet();

        // The waits above can take long when someone uses the PC; the console ends itself after a fixed time.
        console.RequireTimeLeft(TimeSpan.FromMilliseconds((taps.Count * TapBudgetMs) + ResultTimeoutMs + DeadlineMarginMs));
        TouchInjector input = TouchInjector.Create(maxContacts: 1, holdJitter: 1);
        resources.Input = input;
        var watcher = new ForegroundWatcher(console.Window);
        resources.Foreground = watcher;
        var tapper = new Tapper(clock, resources, input, found.Handle, keyboard.ProcessId, found.Rect, console.Window, "the target console");
        long started = Stopwatch.GetTimestamp();
        foreach (KeyTap tap in taps)
        {
            tapper.Tap(tap);
        }

        Guards.RequireNoModifierDown(afterTaps: true);
        TestContext.Passed(
            "foreground window before, during and after every tap",
            string.Create(CultureInfo.InvariantCulture, $"the target console, {tapper.ForegroundChecks} checks"));
        string? line = console.WaitForLine(clock, ResultTimeoutMs);
        t.Check("the line the elevated console read", line == options.Word, Display.Quote(options.Word), DescribeLine(line, options.Word));
        ReportForegroundChanges(watcher, started, "the target console", t);
    }

    /// <summary>
    /// The line of the target console for the report. Only the expected word is shown: any other line may hold what
    /// someone typed, so only its length is reported.
    /// </summary>
    private static string DescribeLine(string? line, string word) => line switch
    {
        null => string.Create(CultureInfo.InvariantCulture, $"nothing within {ResultTimeoutMs / 1000} s (the keys did not reach the elevated window)"),
        "" => "an empty line",
        _ when line == word => Display.Quote(line),
        _ => string.Create(CultureInfo.InvariantCulture, $"another line of {line.Length} characters (not shown: it may hold what someone typed)"),
    };

    /// <summary>
    /// The elevated admin check must run from a folder that only administrators can change (see
    /// <see cref="ProgramFolder"/>): a real run stops otherwise; a dry run only reports.
    /// </summary>
    private static void CheckProgramFolder(bool dryRun)
    {
        string folder = ProgramFolder.Current;
        string? problem = ProgramFolder.Problem(folder);
        if (problem == null)
        {
            TestContext.Passed("only administrators can change the folder of this program", folder);
            return;
        }

        string message =
            $"the elevated admin check must run from a folder that only administrators can change, but {problem}: copy the self-contained publish " +
            $"of TouchTest from this elevated console into a new folder under {Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)} and run it from there";
        if (dryRun)
        {
            TestContext.Info("a real run would stop: " + message);
            return;
        }

        throw new RunAbortedException(message + " (nothing was started or injected)");
    }

    /// <summary>
    /// A 32-bit TouchTest on 64-bit Windows cannot name the 64-bit Program Files folder (Windows gives a 32-bit process no
    /// FOLDERID_ProgramFilesX64), so the checks of the environment and the program folder would give wrong reasons. It is
    /// the first check: a real run stops; a dry run only reports it.
    /// </summary>
    private static void Check64Bit(bool dryRun)
    {
        if (!Environment.Is64BitOperatingSystem || Environment.Is64BitProcess)
        {
            return;
        }

        const string Message = "this TouchTest runs as a 32-bit process, which cannot name the 64-bit Program Files folder: run the 64-bit build";
        if (dryRun)
        {
            TestContext.Info("a real run would stop: " + Message);
            return;
        }

        throw new RunAbortedException(Message + " (nothing was started or injected)");
    }

    /// <summary>
    /// The elevated admin check must be the self-contained publish of TouchTest, whose .NET runtime comes from its own
    /// folder, which only administrators can change (<see cref="CheckProgramFolder"/>). A framework-dependent TouchTest
    /// and the output of dotnet build use the installed .NET, and take .NET files and settings from folders and
    /// variables that the user's normal programs can change (<see cref="CodeLoadingVariables"/>). A real run stops
    /// otherwise; a dry run only reports it.
    /// </summary>
    private static void CheckSelfContained(bool dryRun)
    {
        string? problem = ProgramFolder.RuntimeProblem();
        if (problem == null)
        {
            TestContext.Passed("this TouchTest is self-contained: its .NET runtime comes from its own folder", ProgramFolder.Current);
            return;
        }

        string message =
            $"the elevated admin check must run from the self-contained publish of TouchTest, but {problem}. A framework-dependent TouchTest " +
            "or the output of dotnet build takes .NET files and settings from folders and variables that the user's normal programs can change. " +
            "Publish it with: dotnet publish tools\\TouchTest\\TouchTest.csproj -c Release -r win-x64 --self-contained -o <folder> " +
            "(-r win-arm64 on an Arm PC), copy that folder from this elevated console into a new folder under " +
            $"{Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)} and run it from there";
        if (dryRun)
        {
            TestContext.Info("a real run would stop: " + message);
            return;
        }

        throw new RunAbortedException(message + " (nothing was started or injected)");
    }

    /// <summary>
    /// The admin check runs elevated, but with the environment of its account, which the user's normal programs can
    /// change (HKCU\Environment). A real run stops when a variable is set with which .NET loads other code or writes a
    /// file, or a Program Files variable does not name the folder that Windows has for it (<see cref="CodeLoadingVariables"/>);
    /// a dry run only reports it. This is a notice, not a protection: the .NET host and runtime read these variables
    /// before TouchTest starts.
    /// </summary>
    private static void CheckEnvironment(bool dryRun)
    {
        IReadOnlyList<string> found = CodeLoadingVariables.FindInProcess();
        IReadOnlyList<string> changed = CodeLoadingVariables.FindChangedFoldersInProcess();
        if (found.Count == 0 && changed.Count == 0)
        {
            TestContext.Passed(
                "no environment variable is set with which .NET loads other code or writes a file, and the Program Files variables name the folders of Windows",
                CodeLoadingVariables.Checked);
            return;
        }

        string message = CodeLoadingVariables.Problem(found, changed);
        if (dryRun)
        {
            TestContext.Info("a real run would stop: " + message);
            return;
        }

        throw new RunAbortedException(message + " (nothing was started or injected)");
    }

    /// <summary>
    /// The account of the desktop (of its shell process), which runs the uipi check in a normal console, or null when it
    /// cannot be read. When this elevated run is another account (an administrator's name and password were given for a
    /// standard user), the keys file must lie in a folder that the desktop's account can open: say so. Names no account.
    /// </summary>
    private static SecurityIdentifier? DesktopUser()
    {
        SecurityIdentifier? own;
        using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
        {
            own = identity.User;
        }

        nint shellWindow = GetShellWindow();
        uint shellProcess = shellWindow == 0 ? 0 : ProcessOf(shellWindow);
        SecurityIdentifier? desktop = shellProcess == 0 ? null : TokenInfo.UserOf(shellProcess);
        if (own != null && desktop != null && own == desktop)
        {
            return desktop;
        }

        TestContext.Info(desktop == null
            ? "the account of the desktop (its shell process) could not be read: if this console runs as another account, give the admin and the uipi check the same --keys-file in a folder that both accounts can open, for example C:\\Users\\Public\\TouchTest\\keys.json"
            : "this program runs as another account than the desktop (its shell process): give the admin and the uipi check the same --keys-file in a folder that both accounts can open, for example C:\\Users\\Public\\TouchTest\\keys.json");
        return desktop;
    }

    /// <summary>The account that may read the installed keys file: the desktop's, or every user when that cannot be read.</summary>
    private static SecurityIdentifier KeysFileReader(SecurityIdentifier? desktopUser)
    {
        if (desktopUser != null)
        {
            return desktopUser;
        }

        TestContext.Info("every user (BUILTIN\\Users) may read the keys file, because the desktop's account could not be read; only Administrators and SYSTEM may change it");
        return KeysFileAccess.Users;
    }

    /// <summary>Stops when the installed keyboard shows no window: TouchTest never shows it.</summary>
    private static void RequireShown(CheckedKeyboard keyboard)
    {
        if (InstalledKeyboard.CandidateWindows(keyboard.ProcessId).Count == 0)
        {
            throw new RunAbortedException(KeyboardHidden);
        }
    }

    private static void RunUipi(Options options, RunClock clock, Resources resources, TestContext t)
    {
        bool development = options.AppGiven;
        TokenInfo own = TokenInfo.OfCurrentProcess();
        TestContext.Info("this program: " + own.Describe());
        if (!development && own.Elevated != false)
        {
            throw new RunAbortedException(
                "the uipi check must run WITHOUT elevation, from a normal console: it checks what a normal-rights program can do; nothing was started or injected");
        }

        // Options makes sure that the uipi check has a keys file.
        string keysPath = options.KeysFilePath ?? throw new RunAbortedException("--tests uipi needs --keys-file (nothing was injected)");
        KeysFile file = KeysFile.Load(keysPath, out string? accessProblem);
        TestContext.Info(string.Create(
            CultureInfo.InvariantCulture,
            $"keys file {keysPath}: written {file.WrittenUtc:yyyy-MM-dd HH:mm:ss} UTC for the {file.Source} {file.ExePath}, pid {file.ProcessId}, window 0x{file.Window:X} at {file.WindowRect}, word \"{file.Word}\", {file.Taps.Count} taps"));
        CheckKeysFileAccess(keysPath, accessProblem, options);
        RequireUsableFile(file, options);
        CheckDesktop(options.DryRun);

        CheckedKeyboard keyboard;
        nint window;
        PixelRect rect;
        if (development)
        {
            keyboard = StartDevelopment(options, clock, resources, file.WindowRect);
            FoundWindow found = FindWindowSettled(keyboard, clock);
            CompareWithStateDump(resources.App!.Read(), found, t);
            window = found.Handle;
            rect = found.Rect;
            TestContext.Info("development build: a new instance, so its pid and window differ from the keys file; its window and keys are compared with the file instead");
            t.Check("the keyboard window where the keys file says", rect == file.WindowRect, file.WindowRect.ToString(), rect.ToString());
            foreach (KeyTap tap in file.Taps)
            {
                PixelRect saved = file.RectOf(tap.Id)!.Value;
                PixelRect? now = found.Keys.FirstOrDefault(key => key.Id == tap.Id)?.Rect;
                t.Check($"{tap.Id} where the keys file says (within 1 px)", now is { } r && r.IsCloseTo(saved, 1), saved.ToString(), now?.ToString() ?? "(not found)");
            }
        }
        else
        {
            keyboard = FindInstalled(t, requireUiAccess: false);
            (window, rect) = FindSavedWindow(file, keyboard);
        }

        IReadOnlyList<MonitorInfo> monitors = Monitors.Enumerate();
        MonitorInfo monitor = Monitors.Containing(monitors, rect) ?? throw new RunAbortedException($"the keyboard window {rect} is not on any monitor");
        PixelRect targetRect = ScreenLayout.TargetRect(rect, monitor, out string? problem)
            ?? throw new RunAbortedException((problem ?? "there is no room for the target window") + "; nothing was injected");
        TestContext.Info($"monitor {monitor}; the target window goes at {targetRect}");
        PrintPlan(file.Taps, new FoundWindow(window, rect, file.Keys));
        CheckPointsUncovered(file.Taps, keyboard.ProcessId, t);
        if (options.DryRun)
        {
            Console.WriteLine("   DRY RUN: no target window was opened and nothing was injected.");
            return;
        }

        // Nobody may be typing when the target window opens and takes the focus: what they type would go into it.
        PrepareDesktop(resources);
        Guards.WaitForIdle(clock);
        TargetWindow target = TargetWindow.Open(targetRect);
        resources.Target = target;
        RequireForeground(clock, target.Handle, target.BringToForeground, "the target window");
        var watcher = new ForegroundWatcher(target.Handle);
        resources.Foreground = watcher;
        PrepareToTap(clock, resources);
        target.ClearText();
        if (!target.TextBoxHasFocus())
        {
            throw new RunAbortedException("the text box of the target window does not have the keyboard focus, so it could not show what gets through (nothing was injected)");
        }

        TouchInjector input = TouchInjector.Create(maxContacts: 1, holdJitter: 1);
        resources.Input = input;
        var tapper = new Tapper(clock, resources, input, window, keyboard.ProcessId, rect, target.Handle, "the target window");
        long started = Stopwatch.GetTimestamp();
        string? blocked = null;
        int tapped = 0;
        foreach (KeyTap tap in file.Taps)
        {
            try
            {
                tapper.Tap(tap);
                tapped++;
            }
            catch (RunAbortedException ex) when (input.FaultError == ERROR_ACCESS_DENIED)
            {
                blocked = ex.Message;
                break;
            }

            if (target.ReadText().Length > 0)
            {
                // Something got through: stop at once, so that later taps cannot form a combination with it.
                break;
            }
        }

        // A modifier that is down now may have been latched by a tap that got through: then no text proves nothing.
        string? modifierDown = null;
        try
        {
            Guards.RequireNoModifierDown(afterTaps: true);
        }
        catch (RunAbortedException ex)
        {
            modifierDown = ex.Message;
        }

        _ = clock.WaitUntil(() => target.ReadText().Length > 0, QuietAfterTapsMs, 50);
        clock.Sleep(200);
        string text = target.ReadText();
        TestContext.Info(blocked != null
            ? string.Create(CultureInfo.InvariantCulture, $"Windows refused the injected touch after {tapped} complete tap(s): {blocked}")
            : string.Create(CultureInfo.InvariantCulture, $"{tapped} of {file.Taps.Count} taps were injected (Windows accepted the touch input itself)"));
        t.Check(
            "text that reached this normal-rights program's target window within 3 s",
            text.Length == 0,
            "none (Windows keeps a normal-rights program from driving a keyboard that runs with UI access)",
            text.Length == 0 ? "none" : DescribeArrivedText(text, file.Word) + ": SECURITY PROBLEM, a normal-rights program could type through the keyboard");
        if (modifierDown != null)
        {
            t.Fail("no modifier key down after the last tap", modifierDown);
        }

        ReportForegroundChanges(watcher, started, "the target window", t);
    }

    /// <summary>
    /// Text that arrived in the uipi target window, for the report: shown only when the taps could have typed all of it
    /// (letters of the word and line breaks); otherwise only its length, because it may hold what someone typed.
    /// </summary>
    private static string DescribeArrivedText(string text, string word) =>
        text.All(c => c is '\r' or '\n' || word.Contains(char.ToLowerInvariant(c), StringComparison.Ordinal))
            ? Display.Quote(text)
            : string.Create(CultureInfo.InvariantCulture, $"{text.Length} characters (not shown: not all of them can come from the taps, so they may hold what someone typed)");

    /// <summary>
    /// The uipi check taps where the keys file says, so nobody but administrators may have been able to change it: a
    /// real run stops otherwise; a dry run only reports. The file of a development build is written without elevation,
    /// so its owner and permissions are not checked.
    /// </summary>
    private static void CheckKeysFileAccess(string keysPath, string? problem, Options options)
    {
        if (options.AppGiven)
        {
            TestContext.Info("development build: the owner and the permissions of the keys file are not checked (a dry run with --app writes it without elevation)");
            return;
        }

        if (problem == null)
        {
            TestContext.Passed("the keys file is owned by Administrators, and only Administrators and SYSTEM may change it", keysPath);
            return;
        }

        string message =
            $"the keys file {keysPath} {problem}, so another program could have chosen where the taps go: run the admin check again (elevated) " +
            "with a --keys-file in a new folder; it makes the folder and the file so that only Administrators and SYSTEM can change them";
        if (options.DryRun)
        {
            TestContext.Info("a real run would stop: " + message);
            return;
        }

        throw new RunAbortedException(message + " (nothing was injected)");
    }

    /// <summary>Fails closed unless the keys file is for this keyboard, recent, and taps only letters and Enter at points on those keys.</summary>
    private static void RequireUsableFile(KeysFile file, Options options)
    {
        (string source, string exe) = options.AppGiven
            ? (KeysFile.DevelopmentSource, options.AppPath)
            : (KeysFile.InstalledSource, InstalledKeyboard.ExpectedExePath());
        if (file.Source != source || !InstalledKeyboard.SamePath(file.ExePath, exe))
        {
            throw new RunAbortedException($"the keys file was written for the {file.Source} {file.ExePath}, not for the {source} {exe}: run the admin check for it first (nothing was injected)");
        }

        TimeSpan age = DateTime.UtcNow - file.WrittenUtc;
        if (!options.AppGiven && (age > KeysFile.MaxAge || age < TimeSpan.FromMinutes(-1)))
        {
            throw new RunAbortedException(string.Create(
                CultureInfo.InvariantCulture,
                $"the keys file was written {age.TotalMinutes:0} minutes ago; the keyboard may show other keys by now (limit {KeysFile.MaxAge.TotalMinutes:0} minutes): run the admin check again (nothing was injected)"));
        }

        foreach (KeyTap tap in file.Taps)
        {
            if (!IsLetterKey(tap.Id) && tap.Id != EnterKey)
            {
                throw new RunAbortedException($"the keys file asks for a tap on {tap.Id}; the installed checks tap only letters and Enter (nothing was injected)");
            }

            if (file.RectOf(tap.Id) is not { } key || !key.Contains(tap.X, tap.Y) || !file.WindowRect.Contains(tap.X, tap.Y))
            {
                throw new RunAbortedException($"the keys file puts the tap on {tap.Id} at {Display.Point(tap.X, tap.Y)}, outside that key or the keyboard window (nothing was injected)");
            }
        }
    }

    /// <summary>
    /// The keyboard window that the keys file names, checked for the uipi check: same process, still there, shown (it is
    /// never shown by TouchTest), and exactly where it was. Fails closed otherwise.
    /// </summary>
    private static (nint Window, PixelRect Rect) FindSavedWindow(KeysFile file, CheckedKeyboard keyboard)
    {
        if (keyboard.ProcessId != file.ProcessId)
        {
            throw new RunAbortedException(string.Create(
                CultureInfo.InvariantCulture,
                $"the keyboard was restarted since the admin check (pid {file.ProcessId} then, {keyboard.ProcessId} now): run the admin check again (nothing was injected)"));
        }

        nint window = file.Window;
        if (!IsWindow(window) || ProcessOf(window) != keyboard.ProcessId)
        {
            throw new RunAbortedException(string.Create(
                CultureInfo.InvariantCulture,
                $"the keyboard window 0x{window:X} of the keys file no longer belongs to the keyboard ({Display.Window(window)}): run the admin check again (nothing was injected)"));
        }

        if (!IsWindowVisible(window))
        {
            throw new RunAbortedException(KeyboardHidden);
        }

        PixelRect rect = WindowRectOf(window) ?? throw new RunAbortedException("the keyboard window has no rectangle (nothing was injected)");
        if (rect != file.WindowRect)
        {
            throw new RunAbortedException($"the keyboard window moved since the admin check ({file.WindowRect} then, {rect} now): run the admin check again (nothing was injected)");
        }

        TestContext.Passed("the keyboard window has not moved since the admin check", string.Create(CultureInfo.InvariantCulture, $"0x{window:X} at {rect}"));
        return (window, rect);
    }

    /// <summary>The installed keyboard (found by its message window and exe), with its access token in the report.</summary>
    private static CheckedKeyboard FindInstalled(TestContext t, bool requireUiAccess)
    {
        KeyboardProcess found = InstalledKeyboard.FindRunning(InstalledKeyboard.ExpectedExePath());
        TestContext.Info(string.Create(
            CultureInfo.InvariantCulture,
            $"installed keyboard: pid {found.ProcessId}, {found.ExePath}, message window 0x{found.MessageWindow:X}"));
        TokenInfo token = TokenInfo.OfProcess(found.ProcessId);
        TestContext.Info("installed keyboard: " + token.Describe());
        if (requireUiAccess)
        {
            t.Check(
                "the installed keyboard runs with UI access (TokenUIAccess)",
                token.UiAccess == true,
                "yes",
                token.UiAccess switch
                {
                    true => "yes",
                    false => "no",
                    null => "unknown: " + token.Problem,
                });
        }

        return new CheckedKeyboard(found.ProcessId, found.ExePath, found.MessageWindow, KeysFile.InstalledSource);
    }

    /// <summary>
    /// Starts the development build in test mode at <paramref name="bounds"/>, with the keyboard layout of the foreground
    /// window: with another layout it would ask that window (someone else's) to switch its layout.
    /// </summary>
    private static CheckedKeyboard StartDevelopment(Options options, RunClock clock, Resources resources, PixelRect bounds)
    {
        if (!File.Exists(options.AppPath))
        {
            throw new RunAbortedException($"the development build was not found: {options.AppPath} (nothing was started)");
        }

        string layout = LayoutOfForegroundWindow();
        string statePath = Path.Combine(Path.GetTempPath(), "TouchTest", string.Create(CultureInfo.InvariantCulture, $"state-{Environment.ProcessId}.json"));
        Directory.CreateDirectory(Path.GetDirectoryName(statePath)!);
        KeyboardApp app = KeyboardApp.Start(options.AppPath, bounds, statePath, ["--layout", layout]);
        resources.App = app;
        TestContext.Info("started " + app.CommandLine);
        KeyboardState state = app.WaitForFirstState(clock);
        TestContext.Info(string.Create(
            CultureInfo.InvariantCulture,
            $"development build: pid {state.Pid}, window 0x{state.Hwnd:X} at {state.Window}, layout {state.Layout}, {state.Keys.Count} keys in the state dump; test mode has no message window, so it is found by its process"));
        TestContext.Info("development build: " + TokenInfo.OfProcess(state.Pid).Describe());
        return new CheckedKeyboard(state.Pid, options.AppPath, 0, KeysFile.DevelopmentSource);
    }

    /// <summary>The keyboard's layout id for the foreground window's keyboard layout; aborts when the keyboard has none for it.</summary>
    private static string LayoutOfForegroundWindow()
    {
        nint foreground = GetForegroundWindow();
        uint thread = foreground == 0 ? 0 : GetWindowThreadProcessId(foreground, out _);
        nint hkl = thread == 0 ? 0 : GetKeyboardLayout(thread);
        ushort device = (ushort)((hkl >> 16) & 0xFFFF);
        return device switch
        {
            0x0406 => "da-DK",
            0x0409 => "en-US",
            0x0809 => "en-GB",
            _ => throw new RunAbortedException(string.Create(
                CultureInfo.InvariantCulture,
                $"the foreground window ({Display.Window(foreground)}) uses keyboard layout 0x{device:X4}, which the keyboard has no layout for; the development build would ask that window to switch, so nothing was started")),
        };
    }

    /// <summary>
    /// Finds the keyboard window and its keys, waiting until two looks 300 ms apart agree; aborts when that does not
    /// happen within 5 s. Nothing is posted to the keyboard: when the installed keyboard is hidden the run stops, because
    /// TouchTest never shows it (and the keys of a hidden keyboard cannot be read).
    /// </summary>
    private static FoundWindow FindWindowSettled(CheckedKeyboard keyboard, RunClock clock)
    {
        if (keyboard.MessageWindow != 0)
        {
            RequireShown(keyboard);
        }

        FoundWindow? previous = null;
        string problem = "";
        bool settled = clock.WaitUntil(
            () =>
            {
                FoundWindow? current = null;
                if (InstalledKeyboard.FindKeyboardWindow(keyboard.ProcessId, out problem) is { } window && WindowRectOf(window.Window) is { } rect)
                {
                    current = new FoundWindow(window.Window, rect, window.Keys);
                }

                bool same = current != null && previous != null && current.SameAs(previous);
                previous = current;
                return same;
            },
            SettleTimeoutMs,
            SettleMs);
        if (!settled || previous == null)
        {
            throw new RunAbortedException(string.Create(
                CultureInfo.InvariantCulture,
                $"the keyboard window was not found, or it kept changing, within {SettleTimeoutMs / 1000} s{(problem.Length > 0 ? ": " + problem : "")} (nothing was injected)"));
        }

        return previous;
    }

    /// <summary>Development build only: UI Automation must find the window and the keys that the state dump reports.</summary>
    private static void CompareWithStateDump(KeyboardState state, FoundWindow found, TestContext t)
    {
        t.Check("the window found by UI Automation is the window of the state dump", found.Handle == state.Hwnd, $"0x{state.Hwnd:X}", $"0x{found.Handle:X}");
        t.Check("the window rectangle (GetWindowRect) is the one of the state dump", found.Rect == state.Window, state.Window.ToString(), found.Rect.ToString());
        var automation = found.Keys.GroupBy(key => key.Id, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal);
        var duplicates = automation.Where(entry => entry.Value.Count > 1).Select(entry => entry.Key).ToList();
        var missing = state.Keys.Keys.Where(id => !automation.ContainsKey(id)).ToList();
        var extra = automation.Keys.Where(id => !state.Keys.ContainsKey(id)).ToList();
        var moved = state.Keys.Where(entry => automation.TryGetValue(entry.Key, out List<FoundKey>? keys) && !keys[0].Rect.IsCloseTo(entry.Value, 1))
            .Select(entry => $"{entry.Key} {automation[entry.Key][0].Rect} instead of {entry.Value}")
            .ToList();
        t.Check(
            "the key ids by UI Automation are those of the state dump",
            duplicates.Count == 0 && missing.Count == 0 && extra.Count == 0,
            string.Create(CultureInfo.InvariantCulture, $"the {state.Keys.Count} ids of the dump, each once"),
            string.Create(
                CultureInfo.InvariantCulture,
                $"{found.Keys.Count} keys; missing {List(missing)}; not in the dump {List(extra)}; more than once {List(duplicates)}"));
        t.Check(
            "the key rectangles by UI Automation are those of the state dump (within 1 px)",
            moved.Count == 0,
            "no difference",
            moved.Count == 0 ? "no difference" : List(moved));
    }

    /// <summary>
    /// The taps for <paramref name="word"/> and Enter: for each letter the one letter key named by it, at the first of
    /// its centre, the centre of its upper half and the centre of its lower half that UI Automation finds on that key.
    /// Aborts (nothing injected) when a key is missing, not unique, named in capitals (Shift or CapsLock on in the
    /// keyboard) or has no such point.
    /// </summary>
    private static IReadOnlyList<KeyTap> PlanTaps(string word, FoundWindow found)
    {
        var duplicates = found.Keys.GroupBy(key => key.Id, StringComparer.Ordinal).Where(group => group.Count() > 1).Select(group => group.Key).ToList();
        if (duplicates.Count > 0)
        {
            throw new RunAbortedException($"UI Automation reports these key ids more than once: {List(duplicates)} (nothing was injected)");
        }

        var chosen = new List<FoundKey>();
        foreach (char letter in word)
        {
            string name = letter.ToString();
            var named = found.Keys.Where(key => IsLetterKey(key.Id) && key.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (named.Count != 1)
            {
                throw new RunAbortedException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"expected one letter key named \"{name}\", found {named.Count} (is the emoji page or another page of the keyboard open?); nothing was injected"));
            }

            if (named[0].Name != name)
            {
                throw new RunAbortedException(
                    $"the key {named[0].Id} is named \"{named[0].Name}\" instead of \"{name}\": Shift or CapsLock is on in the keyboard; switch it off (nothing was injected)");
            }

            chosen.Add(named[0]);
        }

        chosen.Add(found.Keys.FirstOrDefault(key => key.Id == EnterKey)
            ?? throw new RunAbortedException("the keyboard shows no Enter key (is another page open?); nothing was injected"));

        var taps = new List<KeyTap>();
        foreach (FoundKey key in chosen)
        {
            var refused = new List<string>();
            KeyTap? tap = null;
            foreach ((int x, int y) in CandidatePoints(key.Rect))
            {
                if (!found.Rect.Contains(x, y))
                {
                    refused.Add($"{Display.Point(x, y)} is outside the keyboard window");
                    continue;
                }

                (string? id, string what) = InstalledKeyboard.KeyAt(x, y);
                if (id == key.Id)
                {
                    tap = new KeyTap(key.Id, x, y);
                    break;
                }

                refused.Add($"{Display.Point(x, y)} is on {what}");
            }

            taps.Add(tap ?? throw new RunAbortedException($"no point of {key.Id} ({key.Rect}) is on that key for UI Automation: {string.Join("; ", refused)} (nothing was injected)"));
        }

        TestContext.Passed("every planned point is on its key (UI Automation FromPoint)", string.Create(CultureInfo.InvariantCulture, $"{taps.Count} taps"));
        return taps;
    }

    private static IEnumerable<(int X, int Y)> CandidatePoints(PixelRect rect)
    {
        yield return (rect.CenterX, rect.CenterY);
        yield return (rect.CenterX, rect.Y + rect.H / 4);
        yield return (rect.CenterX, rect.Y + rect.H * 3 / 4);
    }

    private static bool IsLetterKey(string id) => id.Length == 4 && id.StartsWith("Key", StringComparison.Ordinal) && id[3] is >= 'A' and <= 'Z';

    private static void PrintPlan(IReadOnlyList<KeyTap> taps, FoundWindow found)
    {
        for (int i = 0; i < taps.Count; i++)
        {
            KeyTap tap = taps[i];
            FoundKey? key = found.Keys.FirstOrDefault(k => k.Id == tap.Id);
            TestContext.Info(string.Create(
                CultureInfo.InvariantCulture,
                $"tap {i + 1}/{taps.Count}: {tap.Id} \"{key?.Name}\" at {Display.Point(tap.X, tap.Y)} (key {key?.Rect.ToString() ?? "?"})"));
        }
    }

    /// <summary>Every planned point must lie in the keyboard window and not be covered by another window (WindowFromPoint).</summary>
    private static void CheckPointsUncovered(IReadOnlyList<KeyTap> taps, uint keyboardProcess, TestContext t)
    {
        var covered = taps
            .Select(tap => (Tap: tap, Window: WindowAt(tap.X, tap.Y)))
            .Where(hit => ProcessOf(hit.Window) != keyboardProcess)
            .Select(hit => $"{hit.Tap.Id} at {Display.Point(hit.Tap.X, hit.Tap.Y)} is covered by {Display.Window(hit.Window)}")
            .ToList();
        t.Check("no planned point is covered by another window (WindowFromPoint)", covered.Count == 0, "none covered", covered.Count == 0 ? "none covered" : List(covered));
    }

    /// <summary>The display and the input desktop: a real run stops when one is wrong; a dry run only reports.</summary>
    private static void CheckDesktop(bool dryRun)
    {
        string? display = Guards.DisplayProblem();
        string? desktop = Guards.InputDesktopProblem();
        if (!dryRun)
        {
            string? problem = display ?? desktop;
            if (problem != null)
            {
                throw new RunAbortedException(problem + "; nothing was started or injected");
            }

            return;
        }

        TestContext.Info(display == null ? "the display is on" : "a real run would stop: " + display);
        TestContext.Info(desktop == null ? "input goes to the normal desktop of this session" : "a real run would stop: " + desktop);
        TestContext.Info(string.Create(
            CultureInfo.InvariantCulture,
            $"the last input of this session was {Guards.IdleMilliseconds()?.ToString(CultureInfo.InvariantCulture) ?? "?"} ms ago (a real run waits for {Guards.IdleMs / 1000} s of quiet)"));
    }

    /// <summary>Keeps the display on for the rest of the run, after checking again that it is on and that input goes to the normal desktop.</summary>
    private static void PrepareDesktop(Resources resources)
    {
        resources.KeepDisplayOn();
        string? problem = Guards.DisplayProblem() ?? Guards.InputDesktopProblem();
        if (problem != null)
        {
            throw new RunAbortedException(problem + "; nothing was injected");
        }
    }

    /// <summary>The last checks before the first tap: display, desktop, nobody using the PC, no modifier key down.</summary>
    private static void PrepareToTap(RunClock clock, Resources resources)
    {
        PrepareDesktop(resources);
        Guards.WaitForIdle(clock);
        Guards.RequireNoModifierDown();
        resources.SaveCursor();
        resources.BeginTimerPeriod();
    }

    private static void RequireCapsLockOff()
    {
        if (IsToggledOn(VK_CAPITAL))
        {
            throw new RunAbortedException("CapsLock was switched on: the word would arrive in capitals (nothing was injected)");
        }
    }

    /// <summary>Makes <paramref name="window"/> the foreground window or aborts the run (nothing injected).</summary>
    private static void RequireForeground(RunClock clock, nint window, Func<bool> bringToForeground, string what)
    {
        if (GetForegroundWindow() == window || bringToForeground() || clock.WaitUntil(() => GetForegroundWindow() == window, 2000))
        {
            TestContext.Passed($"{what} is the foreground window", string.Create(CultureInfo.InvariantCulture, $"0x{window:X}"));
            return;
        }

        throw new RunAbortedException(
            $"{what} could not be made the foreground window: the foreground window is {Display.Window(GetForegroundWindow())}. Start TouchTest from a " +
            "console window that is in the foreground and do not touch anything meanwhile (nothing was injected).");
    }

    private static void ReportForegroundChanges(ForegroundWatcher watcher, long since, string what, TestContext t)
    {
        IReadOnlyList<ForegroundChange> lost = watcher.LostSince(since);
        foreach (ForegroundChange change in lost.Take(3))
        {
            t.Fail(
                "foreground window (EVENT_SYSTEM_FOREGROUND)",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"expected {what} throughout, actual {change.Description} {Stopwatch.GetElapsedTime(since, change.Timestamp).TotalMilliseconds:0} ms after the first tap"));
        }

        if (lost.Count > 3)
        {
            t.Fail("foreground window (EVENT_SYSTEM_FOREGROUND)", string.Create(CultureInfo.InvariantCulture, $"{lost.Count - 3} more changes"));
        }
    }

    private static string List(IReadOnlyCollection<string> items) => items.Count == 0 ? "none" : string.Join(", ", items.Take(10)) + (items.Count > 10 ? ", ..." : "");

    /// <summary>The keyboard being checked.</summary>
    /// <param name="ProcessId">Its process.</param>
    /// <param name="ExePath">Its exe.</param>
    /// <param name="MessageWindow">Its message window, or 0 for a development build.</param>
    /// <param name="Source"><see cref="KeysFile.InstalledSource"/> or <see cref="KeysFile.DevelopmentSource"/>.</param>
    private sealed record CheckedKeyboard(uint ProcessId, string ExePath, nint MessageWindow, string Source);

    /// <summary>The keyboard window with its rectangle and its keys.</summary>
    private sealed record FoundWindow(nint Handle, PixelRect Rect, IReadOnlyList<FoundKey> Keys)
    {
        /// <summary>True when both show the same window at the same place with the same keys.</summary>
        public bool SameAs(FoundWindow other) => Handle == other.Handle && Rect == other.Rect && Keys.SequenceEqual(other.Keys);
    }

    /// <summary>
    /// Taps keys with one touch contact, each behind the safety guard (which also stops when a modifier key is down);
    /// the foreground window is checked before, during and after every tap. Any problem releases the contact and aborts
    /// the run. <see cref="Resources.InjectionStarted"/> is set only after the guard of the first tap has passed, right
    /// before its contact goes down.
    /// </summary>
    private sealed class Tapper(RunClock clock, Resources resources, TouchInjector input, nint keyboardWindow, uint keyboardProcess, PixelRect windowRect, nint target, string targetName)
    {
        /// <summary>How often the foreground window was checked during or after a tap.</summary>
        public int ForegroundChecks { get; private set; }

        /// <summary>Down, <see cref="Session.TapHoldMs"/>, up, <see cref="Session.TapGapMs"/>.</summary>
        public void Tap(KeyTap tap)
        {
            Guard(tap);
            resources.InjectionStarted = true;
            input.Down(0, tap.X, tap.Y);
            try
            {
                clock.Sleep(Session.TapHoldMs);
                RequireForeground($"while {tap.Id} is pressed");
            }
            finally
            {
                input.Up(0);
            }

            clock.Sleep(Session.TapGapMs);
            RequireForeground($"after tapping {tap.Id}");
        }

        private void RequireForeground(string moment)
        {
            ForegroundChecks++;
            nint current = GetForegroundWindow();
            if (current == target)
            {
                return;
            }

            input.ReleaseAll();
            throw new RunAbortedException(string.Create(
                CultureInfo.InvariantCulture,
                $"foreground window {moment}: expected {targetName} 0x{target:X}, actual {Display.Window(current)}"));
        }

        private void Guard(KeyTap tap)
        {
            clock.ThrowIfStopped();
            if (FindProblem(tap.X, tap.Y) is { } problem)
            {
                input.ReleaseAll();
                throw new RunAbortedException($"safety stop before tapping {tap.Id}: {problem}");
            }

            try
            {
                Guards.RequireNoModifierDown();
            }
            catch (RunAbortedException ex)
            {
                input.ReleaseAll();
                throw new RunAbortedException($"safety stop before tapping {tap.Id}: {ex.Message}");
            }
        }

        private string? FindProblem(int x, int y)
        {
            if (Guards.InputDesktopProblem() is { } desktop)
            {
                return desktop;
            }

            if (!IsWindow(keyboardWindow) || ProcessOf(keyboardWindow) != keyboardProcess || !IsWindowVisible(keyboardWindow))
            {
                return string.Create(
                    CultureInfo.InvariantCulture,
                    $"the keyboard window 0x{keyboardWindow:X} is gone, hidden or no longer the keyboard's ({Display.Window(keyboardWindow)})");
            }

            if (WindowRectOf(keyboardWindow) is not { } real || real != windowRect)
            {
                return $"the keyboard window moved: it was at {windowRect}, now {WindowRectOf(keyboardWindow)?.ToString() ?? "(none)"}";
            }

            if (!windowRect.Contains(x, y))
            {
                return $"the point {Display.Point(x, y)} is outside the keyboard window {windowRect}";
            }

            nint hit = WindowAt(x, y);
            if (ProcessOf(hit) != keyboardProcess)
            {
                return $"the point {Display.Point(x, y)} is covered by {Display.Window(hit)}";
            }

            nint current = GetForegroundWindow();
            return current == target
                ? null
                : string.Create(CultureInfo.InvariantCulture, $"the foreground window is {Display.Window(current)} instead of {targetName} 0x{target:X}");
        }
    }

    /// <summary>Everything that has to be undone at the end of the run, also from other threads in an emergency.</summary>
    private sealed class Resources
    {
        private volatile TouchInjector? input;
        private volatile AdminTarget? adminConsole;
        private volatile TargetWindow? target;
        private volatile KeyboardApp? app;
        private volatile ForegroundWatcher? foreground;
        private (int X, int Y)? cursor;
        private bool timerPeriod;
        private bool displayKept;
        private volatile bool injectionStarted;
        private int finished;

        public TouchInjector? Input { get => input; set => input = value; }

        /// <summary>
        /// True once the first tap may have been injected: <see cref="Tapper"/> sets it after the guard of the first tap
        /// passed, right before the contact goes down. Only then does the end of the run send key-ups for modifier keys
        /// that are down (a tap may have latched one in the keyboard); before that, a key that is down is someone's own
        /// and is only reported.
        /// </summary>
        public bool InjectionStarted { get => injectionStarted; set => injectionStarted = value; }

        public AdminTarget? AdminConsole { get => adminConsole; set => adminConsole = value; }

        public TargetWindow? Target { get => target; set => target = value; }

        public KeyboardApp? App { get => app; set => app = value; }

        public ForegroundWatcher? Foreground { get => foreground; set => foreground = value; }

        public void SaveCursor()
        {
            if (cursor == null && GetCursorPos(out POINT point))
            {
                cursor = (point.x, point.y);
            }
        }

        public void BeginTimerPeriod() => timerPeriod = timerPeriod || timeBeginPeriod(1) == 0;

        /// <summary>Keeps the display on until <see cref="Cleanup"/>; both run on the main thread (the request belongs to the thread).</summary>
        public void KeepDisplayOn() => displayKept = displayKept || Guards.KeepDisplayOn();

        /// <summary>The orderly end of the run, on the main thread. Every step runs even when an earlier one fails.</summary>
        public void Cleanup()
        {
            if (Interlocked.Exchange(ref finished, 1) == 1)
            {
                return;
            }

            Step("releasing the touch contact", () => Input?.ReleaseAll());
            Step("stopping the foreground watcher", () => Foreground?.Dispose());
            Step("closing the target console", () =>
            {
                if (AdminConsole != null)
                {
                    AdminConsole.Dispose();
                    Console.WriteLine("cleanup: closed the target console (conhost.exe and PowerShell) and its pipe");
                }
            });
            Step("closing the target window", () => Target?.Dispose());
            Step("ending the development build", () =>
            {
                if (App != null)
                {
                    Console.WriteLine("cleanup: " + App.Close(keep: false));
                    if (App.ErrorLogWrittenSinceStart() is { } log)
                    {
                        Console.WriteLine($"cleanup: the development build logged errors to {log}");
                    }

                    App.DeleteStateFile();
                    App.Dispose();
                }
            });
            Step("checking modifier keys", ReportStuckModifiers);
            Step("ending touch injection", () => Input?.Dispose());
            Step("restoring the cursor position", RestoreCursor);
            Step("restoring the timer resolution", EndTimerPeriod);
            Step("letting the display turn off again", () =>
            {
                if (displayKept)
                {
                    displayKept = false;
                    Guards.AllowDisplayOff();
                }
            });
        }

        /// <summary>The fast end of the run from another thread (second Ctrl+C, console closing, watchdog). Never throws.</summary>
        public void Emergency()
        {
            if (Interlocked.Exchange(ref finished, 1) == 1)
            {
                return;
            }

            Quietly(() => Input?.ReleaseAll());
            Quietly(() => AdminConsole?.KillQuietly());
            Quietly(() => App?.KillQuietly());
            Quietly(() =>
            {
                if (!InjectionStarted)
                {
                    return;
                }

                IReadOnlyList<string> released = StuckModifiers.ReleaseAll();
                if (released.Count > 0)
                {
                    Console.Error.WriteLine("released stuck modifier keys: " + string.Join(", ", released));
                }
            });
            Quietly(RestoreCursor);
            Quietly(EndTimerPeriod);
        }

        /// <summary>
        /// Reports the modifier keys that are down at the end of the run and, once taps were injected, sends key-ups for
        /// them by scan code (as the tests of a development build do).
        /// </summary>
        private void ReportStuckModifiers()
        {
            IReadOnlyList<string> down = StuckModifiers.Down();
            if (down.Count == 0)
            {
                Console.WriteLine("cleanup: no modifier key is down");
                return;
            }

            if (!InjectionStarted)
            {
                Console.WriteLine($"cleanup: modifier keys are down: {string.Join(", ", down)}; nothing was injected, so they are someone's own and are left alone");
                return;
            }

            IReadOnlyList<string> released = StuckModifiers.ReleaseAll();
            Thread.Sleep(50);
            IReadOnlyList<string> still = StuckModifiers.Down();
            Console.WriteLine(
                $"cleanup: WARNING modifier keys were down after the run: {string.Join(", ", down)}; key-up sent by scan code for {string.Join(", ", released)}" +
                (still.Count > 0 ? "; still down: " + string.Join(", ", still) : "; all are up now"));
        }

        private static void Step(string what, Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"cleanup: {what} failed: {ex.Message}");
            }
        }

        private static void Quietly(Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("emergency cleanup step failed: " + ex.Message);
            }
        }

        private void RestoreCursor()
        {
            if (cursor is { } point)
            {
                _ = SetCursorPos(point.X, point.Y);
            }
        }

        private void EndTimerPeriod()
        {
            if (timerPeriod)
            {
                timerPeriod = false;
                _ = timeEndPeriod(1);
            }
        }
    }

    /// <summary>
    /// Ctrl+C (first: lift the contact and stop at the next step; second: emergency exit), the console being closed or
    /// the session ending (emergency cleanup), and a watchdog that forces an exit 20 s after the global timeout.
    /// </summary>
    private sealed class Interruptions : IDisposable
    {
        private const int ForcedExitCode = 1;

        private readonly RunClock clock;
        private readonly Resources resources;
        private readonly PosixSignalRegistration hangup;
        private readonly PosixSignalRegistration terminate;
        private readonly System.Threading.Timer watchdog;
        private int interrupts;

        public Interruptions(RunClock clock, Resources resources)
        {
            this.clock = clock;
            this.resources = resources;
            Console.CancelKeyPress += OnCancelKeyPress;
            hangup = PosixSignalRegistration.Create(PosixSignal.SIGHUP, OnTerminating);
            terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, OnTerminating);
            watchdog = new System.Threading.Timer(OnWatchdog, null, clock.Limit + TimeSpan.FromSeconds(20), Timeout.InfiniteTimeSpan);
        }

        public void Dispose()
        {
            Console.CancelKeyPress -= OnCancelKeyPress;
            hangup.Dispose();
            terminate.Dispose();
            watchdog.Dispose();
        }

        private void OnCancelKeyPress(object? sender, ConsoleCancelEventArgs e)
        {
            e.Cancel = true;
            if (Interlocked.Increment(ref interrupts) == 1)
            {
                clock.Stop("aborted by Ctrl+C");
                resources.Input?.ReleaseAll();
                Console.Error.WriteLine("Ctrl+C: the touch contact is released; the check stops at the next step (Ctrl+C again exits at once).");
                return;
            }

            Console.Error.WriteLine("Ctrl+C again: emergency exit.");
            resources.Emergency();
            Environment.Exit(ForcedExitCode);
        }

        private void OnTerminating(PosixSignalContext context)
        {
            clock.Stop("the console is closing or the session is ending");
            resources.Emergency();
        }

        private void OnWatchdog(object? state)
        {
            Console.Error.WriteLine("The check did not end within 20 s after the global timeout: emergency exit.");
            resources.Emergency();
            Environment.Exit(ForcedExitCode);
        }
    }
}
