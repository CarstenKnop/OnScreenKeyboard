using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using static TouchTest.NativeMethods;

namespace TouchTest;

/// <summary>A key of the keyboard as UI Automation reports it.</summary>
/// <param name="Id">The AutomationId: the key's id in the layout ("KeyQ", "Enter"), the same id the state dump uses.</param>
/// <param name="Name">The readable name, as the key looks now ("q", or "Q" while Shift or CapsLock is on).</param>
/// <param name="Rect">The BoundingRectangle in physical pixels.</param>
internal sealed record FoundKey(string Id, string Name, PixelRect Rect);

/// <summary>A running keyboard process: the installed one (found by its message window) or a development build.</summary>
/// <param name="ProcessId">The process.</param>
/// <param name="ExePath">The exe it runs.</param>
/// <param name="MessageWindow">Its message window (0 for a development build in test mode, which has none).</param>
internal sealed record KeyboardProcess(uint ProcessId, string ExePath, nint MessageWindow);

/// <summary>
/// Finds the keyboard: its process (by the message window <c>OnScreenKeyboard.Messages</c> and the exe behind it), its
/// window (a visible top-level WPF window of that process with keys in it) and its keys (UI Automation elements of class
/// "KeyCap", whose AutomationId is the key id). Reads only; nothing here injects input.
/// </summary>
internal static class InstalledKeyboard
{
    /// <summary>The title of the keyboard's message window (the contract between the app and the installer).</summary>
    public const string MessageWindowTitle = "OnScreenKeyboard.Messages";

    /// <summary>The UI Automation class name of every key.</summary>
    public const string KeyClassName = "KeyCap";

    /// <summary>The start of the Win32 class name of the app's WPF windows ("HwndWrapper[OnScreenKeyboard;;&lt;guid&gt;]").</summary>
    public const string WindowClassPrefix = "HwndWrapper[OnScreenKeyboard;";

    /// <summary>
    /// The installed keyboard: OnScreenKeyboard\OnScreenKeyboard.exe in the Program Files folder that Windows reports
    /// (the known folder, not an environment variable such as ProgramW6432, which any program of the user can set). For a
    /// 64-bit process on 64-bit Windows that is the 64-bit Program Files, where setup installs the keyboard.
    /// </summary>
    public static string ExpectedExePath()
    {
        if (Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess)
        {
            throw new RunAbortedException("this TouchTest runs as a 32-bit process, which cannot name the 64-bit Program Files folder: run the 64-bit build (nothing was started or injected)");
        }

        // Not Environment.GetFolderPath: when Windows names no folder, it takes the ProgramFiles variable instead.
        string? programFiles = KnownFolderPath(FolderIdProgramFiles);
        if (string.IsNullOrEmpty(programFiles))
        {
            throw new RunAbortedException("Windows reports no Program Files folder, so the installed keyboard cannot be located (nothing was started or injected)");
        }

        return Path.Combine(programFiles, "OnScreenKeyboard", "OnScreenKeyboard.exe");
    }

    /// <summary>True when two exe paths name the same file (full paths, compared without regard to case).</summary>
    public static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Every top-level window titled <see cref="MessageWindowTitle"/>, with its process and that process's exe (null when
    /// it cannot be read). Any program can create a window with this title, so callers check the exe.
    /// </summary>
    public static IReadOnlyList<KeyboardProcess> MessageWindows()
    {
        var found = new List<KeyboardProcess>();
        nint window = 0;
        while ((window = FindWindowEx(0, window, null, MessageWindowTitle)) != 0)
        {
            uint processId = ProcessOf(window);
            found.Add(new KeyboardProcess(processId, ImagePathOf(processId) ?? "", window));
        }

        return found;
    }

    /// <summary>
    /// The one running keyboard whose message window belongs to <paramref name="expectedExe"/>. Throws
    /// <see cref="RunAbortedException"/> when there is none or more than one, listing what was found.
    /// </summary>
    public static KeyboardProcess FindRunning(string expectedExe)
    {
        IReadOnlyList<KeyboardProcess> all = MessageWindows();
        var matching = all.Where(p => p.ExePath.Length > 0 && SamePath(p.ExePath, expectedExe)).ToList();
        var others = all.Except(matching).Select(p => string.Create(
            CultureInfo.InvariantCulture,
            $"pid {p.ProcessId} runs {(p.ExePath.Length > 0 ? p.ExePath : "(an exe that cannot be read)")}"));
        string otherText = all.Count > matching.Count ? "; other windows with that title: " + string.Join("; ", others) : "";
        return matching.Count switch
        {
            1 => matching[0],
            0 => throw new RunAbortedException(
                $"the installed keyboard is not running: no message window \"{MessageWindowTitle}\" belongs to {expectedExe}{otherText}. Install it and start it (nothing was injected)."),
            _ => throw new RunAbortedException(string.Create(
                CultureInfo.InvariantCulture,
                $"{matching.Count} processes of {expectedExe} have a message window (pids {string.Join(", ", matching.Select(p => p.ProcessId))}); expected exactly one (nothing was injected)")),
        };
    }

    /// <summary>
    /// The visible top-level windows of the process whose class is one of the app's WPF windows (the keyboard and, when
    /// open, its settings or emoji windows; never the message window, which is not visible).
    /// </summary>
    public static IReadOnlyList<nint> CandidateWindows(uint processId) =>
        [.. TopLevelWindows().Where(hwnd =>
            ProcessOf(hwnd) == processId
            && IsWindowVisible(hwnd)
            && ClassNameOf(hwnd).StartsWith(WindowClassPrefix, StringComparison.Ordinal)
            && WindowRectOf(hwnd) is { Area: > 0 })];

    /// <summary>
    /// The keys in a window by UI Automation, with their cached AutomationId, Name and BoundingRectangle. Keys that are
    /// off screen or have no rectangle are left out. Throws <see cref="RunAbortedException"/> when UI Automation fails
    /// (for example because the window runs at a higher integrity level than this program).
    /// </summary>
    public static IReadOnlyList<FoundKey> ReadKeys(nint hwnd)
    {
        var request = new CacheRequest { AutomationElementMode = AutomationElementMode.None };
        request.Add(AutomationElement.AutomationIdProperty);
        request.Add(AutomationElement.NameProperty);
        request.Add(AutomationElement.BoundingRectangleProperty);
        request.Add(AutomationElement.IsOffscreenProperty);
        var condition = new AndCondition(
            new PropertyCondition(AutomationElement.ClassNameProperty, KeyClassName),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
        try
        {
            AutomationElement window = AutomationElement.FromHandle(hwnd);
            AutomationElementCollection elements;
            using (request.Activate())
            {
                elements = window.FindAll(TreeScope.Descendants, condition);
            }

            var keys = new List<FoundKey>();
            foreach (AutomationElement element in elements)
            {
                AutomationElement.AutomationElementInformation cached = element.Cached;
                System.Windows.Rect r = cached.BoundingRectangle;
                if (cached.IsOffscreen || r.IsEmpty || r.Width <= 0 || r.Height <= 0)
                {
                    continue;
                }

                int left = (int)Math.Round(r.Left);
                int top = (int)Math.Round(r.Top);
                keys.Add(new FoundKey(cached.AutomationId, cached.Name, new PixelRect(left, top, (int)Math.Round(r.Right) - left, (int)Math.Round(r.Bottom) - top)));
            }

            return keys;
        }
        catch (Exception ex) when (IsAutomationFailure(ex))
        {
            throw new RunAbortedException(string.Create(
                CultureInfo.InvariantCulture,
                $"UI Automation could not read the keys of window 0x{hwnd:X}: {ex.GetType().Name}: {ex.Message} (a normal-rights program cannot read a keyboard that runs with UI access; nothing was injected)"));
        }
    }

    /// <summary>
    /// The key at a screen point by UI Automation (AutomationElement.FromPoint): its AutomationId when the element there
    /// is a key, otherwise a description of what is there.
    /// </summary>
    public static (string? KeyId, string Description) KeyAt(int x, int y)
    {
        try
        {
            AutomationElement element = AutomationElement.FromPoint(new System.Windows.Point(x, y));
            AutomationElement.AutomationElementInformation current = element.Current;
            return current.ClassName == KeyClassName
                ? (current.AutomationId, $"key {current.AutomationId}")
                : (null, $"an element of class \"{current.ClassName}\" (control type {current.ControlType.ProgrammaticName})");
        }
        catch (Exception ex) when (IsAutomationFailure(ex))
        {
            return (null, $"nothing UI Automation can read ({ex.GetType().Name}: {ex.Message})");
        }
    }

    /// <summary>
    /// The keyboard window of the process: the one candidate window (see <see cref="CandidateWindows"/>) that has keys.
    /// Returns null with the reason when there is none or more than one.
    /// </summary>
    public static (nint Window, IReadOnlyList<FoundKey> Keys)? FindKeyboardWindow(uint processId, out string problem)
    {
        var withKeys = new List<(nint Window, IReadOnlyList<FoundKey> Keys)>();
        IReadOnlyList<nint> candidates = CandidateWindows(processId);
        foreach (nint hwnd in candidates)
        {
            IReadOnlyList<FoundKey> keys = ReadKeys(hwnd);
            if (keys.Count > 0)
            {
                withKeys.Add((hwnd, keys));
            }
        }

        problem = withKeys.Count switch
        {
            1 => "",
            0 => string.Create(
                CultureInfo.InvariantCulture,
                $"no visible window of pid {processId} has keys ({candidates.Count} visible window(s) of the app; is the keyboard hidden?)"),
            _ => string.Create(
                CultureInfo.InvariantCulture,
                $"{withKeys.Count} visible windows of pid {processId} have keys: {string.Join(", ", withKeys.Select(w => $"0x{w.Window:X}"))}"),
        };
        return withKeys.Count == 1 ? withKeys[0] : null;
    }

    private static bool IsAutomationFailure(Exception ex) =>
        ex is ElementNotAvailableException or InvalidOperationException or COMException or UnauthorizedAccessException or TimeoutException or ArgumentException;
}
