using System.Globalization;

namespace FocusProbe;

/// <summary>Entry point: parses the command line and runs the self-test or a live run.</summary>
internal static class Program
{
    private const int MaxSeconds = 170;

    private const string Usage =
        """
        FocusProbe - observes OnScreenKeyboard.FocusTracking. Injects no input, opens no window.

          FocusProbe [--seconds N] [--cycles N] [--names] [--no-stop] [--tap-on-field]
              Lists the touch screens and pens, starts a TextFocusWatcher and prints one line per
              event for N seconds (default 30, at most 170), then stops it and reports how long
              stopping took. --cycles N adds N quick start/stop cycles. --names prints accessible
              names of editable elements. --no-stop leaves Main with the watcher running, to check
              that the process still exits at once. --tap-on-field sets TapMustHitField: only a tap
              on the field itself counts as touching it, and each editable element shows the
              rectangle such a tap must land in.

          FocusProbe --self-test
              Runs the state machine, contact tracker, HID mapping, classifier and window filter
              against synthetic input. Exit code 0 when all tests pass, 1 otherwise.

          FocusProbe --uia-check
              Creates standard Win32 controls (edits, buttons, combo boxes, a list box) in a tool
              window far off screen that is never activated, fetches their UI Automation elements by
              window handle (no focus change) and checks what the evaluator makes of them, also
              the field rectangles used while taps must hit the field (a 1 x 1 edit inside a
              container, and a second off-screen window with a title bar), the window a tap goes
              to, and the window that holds an edit without a window of its own in an off-screen
              pop-up. Exit code 0 when everything matches, 1 otherwise.

          FocusProbe --help
              Prints this text.
        """;

    private static int Main(string[] args)
    {
        // Bounding rectangles and cursor positions in physical pixels, as in the keyboard application.
        NativeMethods.SetProcessDpiAwarenessContext(NativeMethods.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);

        // The same number and time format on every machine; also for the watcher's background threads.
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        int seconds = 30;
        int cycles = 0;
        bool selfTest = false;
        bool uiaCheck = false;
        bool skipStop = false;
        bool names = false;
        bool tapOnField = false;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--self-test":
                    selfTest = true;
                    break;
                case "--uia-check":
                    uiaCheck = true;
                    break;
                case "--seconds" when i + 1 < args.Length && TryCount(args[i + 1], MaxSeconds, out seconds):
                case "--cycles" when i + 1 < args.Length && TryCount(args[i + 1], 20, out cycles):
                    i++;
                    break;
                case "--no-stop":
                    skipStop = true;
                    break;
                case "--names":
                    names = true;
                    break;
                case "--tap-on-field":
                    tapOnField = true;
                    break;
                case "--help" or "-h" or "/?":
                    Console.WriteLine(Usage);
                    return 0;
                default:
                    Console.Error.WriteLine($"unknown or invalid argument: {args[i]}");
                    Console.Error.WriteLine(Usage);
                    return 2;
            }
        }

        return selfTest ? SelfTest.Run()
            : uiaCheck ? ProviderCheck.Run()
            : new LiveRun(new LiveOptions(seconds, cycles, skipStop, names, tapOnField)).Run();
    }

    private static bool TryCount(string text, int max, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value <= max;
}
