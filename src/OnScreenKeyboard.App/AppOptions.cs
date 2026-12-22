#if !UIACCESS
using System.Globalization;
using System.IO;
#endif
using System.Windows;
#if UIACCESS
using OnScreenKeyboard.Core.Startup;
#endif

namespace OnScreenKeyboard.App;

/// <summary>Command-line options. Mostly for testing and for starting hidden with Windows.</summary>
/// <remarks>
/// The signed copy, the one with UI access, knows --hidden only: any program can start it, with any arguments,
/// and the test options would let that program choose files it writes and how it runs. They are not compiled into
/// it (UIACCESS), and <see cref="Program"/> hands <see cref="Parse"/> nothing else besides (see
/// <see cref="Core.Startup.SignedBuildCommandLine"/>).
/// </remarks>
internal sealed class AppOptions
{
    /// <summary>
    /// Test mode: no tray icon, no single-instance check, settings are neither read nor saved,
    /// and the window floats at <see cref="Bounds"/>.
    /// </summary>
    public bool TestMode { get; private set; }

    /// <summary>Start without showing the keyboard (it waits in the tray).</summary>
    public bool StartHidden { get; private set; }

    /// <summary>Initial floating rectangle in physical pixels.</summary>
    public Int32Rect? Bounds { get; private set; }

    /// <summary>File that receives the keyboard's state as JSON after every change (for the test harness).</summary>
    public string? DumpStatePath { get; private set; }

    /// <summary>Layout id to start with, overriding the saved setting.</summary>
    public string? Layout { get; private set; }

    /// <summary>Render the keyboard to this PNG file and exit.</summary>
    public string? ScreenshotPath { get; private set; }

    /// <summary>Text to put in the text editor (shown with --show editor), for a picture of it.</summary>
    public string? EditorText { get; private set; }

    /// <summary>
    /// In test mode: texts for the clipboard panel's list, as if copied in this order (--clip, once per text). A test
    /// never reads the real clipboard: what the user copied is none of its business.
    /// </summary>
    public List<string> Clips { get; } = [];

    /// <summary>In test mode: show the heatmap in this file (it is never written).</summary>
    public string? HeatmapPath { get; private set; }

    /// <summary>In test mode: keep learned words and the touch heatmap in this folder, and record touches.</summary>
    public string? DataFolder { get; private set; }

    /// <summary>Whether learned words and the heatmap are read and saved: always, except in a test without a folder of its own for them.</summary>
    public bool KeepsRecords => !TestMode || DataFolder is not null;

    /// <summary>Sections to show at start: any of function, nav, numpad, emoji, clipboard, touchpad, settings, editor, heatmap (or heatmap-aim, heatmap-back).</summary>
    public HashSet<string> Show { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Sections to hide at start.</summary>
    public HashSet<string> Hide { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Force the light or dark theme.</summary>
    public bool? Dark { get; private set; }

    /// <summary>Keep the text-field watcher on in test mode.</summary>
    public bool AutoShow { get; private set; }

    /// <summary>Placement to start with, overriding the saved setting.</summary>
    public Placement? Placement { get; private set; }

    /// <summary>Who moves the pointer for the mouse pad, overriding the saved setting: true for Windows' touchpad engine, false for the keyboard's own.</summary>
    public bool? TouchpadByWindows { get; private set; }

#if UIACCESS
    public static AppOptions Parse(string[] args)
    {
        var options = new AppOptions();
        foreach (string arg in args)
        {
            if (string.Equals(arg, SignedBuildCommandLine.Hidden, StringComparison.OrdinalIgnoreCase))
            {
                options.StartHidden = true;
            }
        }

        return options;
    }
#else
    public static AppOptions Parse(string[] args)
    {
        var options = new AppOptions();
        for (int i = 0; i < args.Length; i++)
        {
            string? Next() => i + 1 < args.Length ? args[++i] : null;

            switch (args[i].ToLowerInvariant())
            {
                case "--test-mode":
                    options.TestMode = true;
                    break;
                case "--hidden":
                    options.StartHidden = true;
                    break;
                case "--auto-show":
                    options.AutoShow = true;
                    break;
                case "--bounds":
                    options.Bounds = ParseRect(Next());
                    break;
                case "--dump-state":
                    options.DumpStatePath = FullPath(Next());
                    break;
                case "--layout":
                    options.Layout = Next();
                    break;
                case "--screenshot":
                    // A picture of the default keyboard: runs like a test (no tray, settings untouched).
                    options.ScreenshotPath = FullPath(Next());
                    options.TestMode = true;
                    break;
                case "--editor-text":
                    options.EditorText = Next();
                    break;
                case "--clip":
                    options.Clips.Add(Next());
                    break;
                case "--heatmap":
                    options.HeatmapPath = FullPath(Next());
                    break;
                case "--data":
                    options.DataFolder = FullPath(Next());
                    break;
                case "--show":
                    AddAll(options.Show, Next());
                    break;
                case "--hide":
                    AddAll(options.Hide, Next());
                    break;
                case "--theme":
                    options.Dark = !string.Equals(Next(), "light", StringComparison.OrdinalIgnoreCase);
                    break;
                case "--pad-engine":
                    options.TouchpadByWindows = !string.Equals(Next(), "own", StringComparison.OrdinalIgnoreCase);
                    break;
                case "--placement":
                    if (Enum.TryParse(Next(), ignoreCase: true, out Placement placement) && Enum.IsDefined(placement))
                    {
                        options.Placement = placement;
                    }

                    break;
            }
        }

        return options;
    }

    /// <summary>
    /// A file named on the command line, made absolute against the current directory: right after parsing, the
    /// program makes its own folder the current directory (see <see cref="Program"/>). A name that is no valid path
    /// stays as it is; writing to it fails later, where the test that asked for it sees that.
    /// </summary>
    private static string? FullPath(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return path;
        }

        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }

    private static void AddAll(HashSet<string> set, string? list)
    {
        foreach (string item in (list ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            set.Add(item);
        }
    }

    private static Int32Rect? ParseRect(string? text)
    {
        string[] parts = (text ?? "").Split(',');
        if (parts.Length == 4
            && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int x)
            && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int y)
            && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int w)
            && int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int h)
            && w > 0
            && h > 0)
        {
            return new Int32Rect(x, y, w, h);
        }

        return null;
    }
#endif
}
