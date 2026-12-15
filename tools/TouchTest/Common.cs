using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace TouchTest;

/// <summary>How the keys of the keyboard are pressed.</summary>
internal enum InputMode
{
    /// <summary>Real touch contacts injected with InjectTouchInput.</summary>
    Touch,

    /// <summary>The mouse, moved and clicked with SendInput.</summary>
    Mouse,
}

/// <summary>
/// The whole run must stop: a safety rule was violated, the global timeout expired, input injection failed
/// or the harness could not be set up. No further input is injected after this exception.
/// </summary>
internal sealed class RunAbortedException(string message) : Exception(message);

/// <summary>The current test cannot continue and counts as failed; the run goes on with the next test.</summary>
internal sealed class TestFailedException(string message) : Exception(message);

/// <summary>A rectangle in physical screen pixels.</summary>
internal readonly record struct PixelRect(int X, int Y, int W, int H)
{
    /// <summary>The first column right of the rectangle.</summary>
    public int Right => X + W;

    /// <summary>The first row below the rectangle.</summary>
    public int Bottom => Y + H;

    /// <summary>The horizontal centre.</summary>
    public int CenterX => X + W / 2;

    /// <summary>The vertical centre.</summary>
    public int CenterY => Y + H / 2;

    /// <summary>The area in square pixels (0 for an empty rectangle).</summary>
    public long Area => W > 0 && H > 0 ? (long)W * H : 0;

    /// <summary>True when the point lies inside the rectangle.</summary>
    public bool Contains(int x, int y) => x >= X && x < Right && y >= Y && y < Bottom;

    /// <summary>True when <paramref name="other"/> lies inside this rectangle, allowing <paramref name="slack"/> pixels on every side.</summary>
    public bool Contains(PixelRect other, int slack) =>
        other.X >= X - slack && other.Y >= Y - slack && other.Right <= Right + slack && other.Bottom <= Bottom + slack;

    /// <summary>True when every edge of <paramref name="other"/> is at most <paramref name="tolerance"/> pixels away from the same edge of this rectangle.</summary>
    public bool IsCloseTo(PixelRect other, int tolerance) =>
        Math.Abs(X - other.X) <= tolerance && Math.Abs(Y - other.Y) <= tolerance &&
        Math.Abs(Right - other.Right) <= tolerance && Math.Abs(Bottom - other.Bottom) <= tolerance;

    /// <summary>The rectangle made smaller by <paramref name="margin"/> pixels on every side.</summary>
    public PixelRect Inset(int margin) => new(X + margin, Y + margin, W - 2 * margin, H - 2 * margin);

    /// <summary>Parses "X,Y,W,H" (integers; W and H positive).</summary>
    public static bool TryParse(string text, out PixelRect rect)
    {
        rect = default;
        string[] parts = text.Split(',');
        if (parts.Length != 4)
        {
            return false;
        }

        int[] values = new int[4];
        for (int i = 0; i < 4; i++)
        {
            if (!int.TryParse(parts[i].Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out values[i]))
            {
                return false;
            }
        }

        if (values[2] <= 0 || values[3] <= 0)
        {
            return false;
        }

        rect = new PixelRect(values[0], values[1], values[2], values[3]);
        return true;
    }

    /// <summary>"X,Y,W,H", the format of the --bounds option.</summary>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{X},{Y},{W},{H}");
}

/// <summary>
/// The time budget of the run. Every wait of the harness goes through this class, so that the global
/// timeout or Ctrl+C ends the run at the next wait instead of at the end of a test.
/// </summary>
internal sealed class RunClock(TimeSpan limit)
{
    private readonly long start = Stopwatch.GetTimestamp();
    private string? stopReason;

    /// <summary>Time since the run started.</summary>
    public TimeSpan Elapsed => Stopwatch.GetElapsedTime(start);

    /// <summary>The global timeout.</summary>
    public TimeSpan Limit => limit;

    /// <summary>Why the run has to stop (Ctrl+C or the global timeout), or null while it may go on.</summary>
    public string? StopReason =>
        Volatile.Read(ref stopReason)
        ?? (Elapsed > limit ? string.Create(CultureInfo.InvariantCulture, $"the global timeout of {limit.TotalSeconds:0} s expired") : null);

    /// <summary>Asks the run to stop: the next wait throws <see cref="RunAbortedException"/>. The first reason given wins. Thread-safe.</summary>
    public void Stop(string reason) => Interlocked.CompareExchange(ref stopReason, reason, null);

    /// <summary>Throws <see cref="RunAbortedException"/> when the run has to stop.</summary>
    public void ThrowIfStopped()
    {
        if (StopReason is { } reason)
        {
            throw new RunAbortedException(reason);
        }
    }

    /// <summary>Waits <paramref name="milliseconds"/>; throws <see cref="RunAbortedException"/> as soon as the run has to stop.</summary>
    public void Sleep(int milliseconds)
    {
        long begin = Stopwatch.GetTimestamp();
        while (true)
        {
            ThrowIfStopped();
            double remaining = milliseconds - Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
            if (remaining <= 0)
            {
                return;
            }

            Thread.Sleep((int)Math.Ceiling(Math.Min(remaining, 50)));
        }
    }

    /// <summary>
    /// Polls <paramref name="condition"/> until it is true or <paramref name="timeoutMs"/> has passed.
    /// Returns the last result of the condition.
    /// </summary>
    public bool WaitUntil(Func<bool> condition, int timeoutMs, int pollMs = 20)
    {
        long begin = Stopwatch.GetTimestamp();
        while (true)
        {
            if (condition())
            {
                return true;
            }

            if (Stopwatch.GetElapsedTime(begin).TotalMilliseconds >= timeoutMs)
            {
                return false;
            }

            Sleep(pollMs);
        }
    }

    /// <summary>Milliseconds since a <see cref="Stopwatch.GetTimestamp"/> value.</summary>
    public static double MillisecondsSince(long timestamp) => Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds;

    /// <summary>A <see cref="Stopwatch"/> timestamp <paramref name="milliseconds"/> after <paramref name="timestamp"/>.</summary>
    public static long After(long timestamp, int milliseconds) => timestamp + Stopwatch.Frequency * milliseconds / 1000;
}

/// <summary>Formatting of values for the test report.</summary>
internal static class Display
{
    private const int MaxCharacters = 80;
    private const int MaxCodePoints = 40;

    /// <summary>
    /// Quotes a text for the report: control characters are escaped, long texts are cut, and the code points
    /// are listed when the text contains anything outside printable ASCII (the console code page may not show it).
    /// </summary>
    public static string Quote(string text)
    {
        var result = new StringBuilder("\"");
        bool plainAscii = true;
        int shown = 0;
        foreach (Rune rune in text.EnumerateRunes())
        {
            if (shown == MaxCharacters)
            {
                result.Append("...");
                break;
            }

            shown++;
            switch (rune.Value)
            {
                case '\r':
                    result.Append("\\r");
                    break;
                case '\n':
                    result.Append("\\n");
                    break;
                case '\t':
                    result.Append("\\t");
                    break;
                case < 0x20 or 0x7F:
                    result.Append(CultureInfo.InvariantCulture, $"\\u{rune.Value:X4}");
                    break;
                default:
                    plainAscii &= rune.IsAscii;
                    result.Append(rune.ToString());
                    break;
            }
        }

        result.Append('"');
        int length = text.Length;
        if (length > MaxCharacters)
        {
            result.Append(CultureInfo.InvariantCulture, $" ({length} UTF-16 units)");
        }

        if (!plainAscii)
        {
            result.Append(" [");
            int listed = 0;
            foreach (Rune rune in text.EnumerateRunes())
            {
                if (listed == MaxCodePoints)
                {
                    result.Append(" ...");
                    break;
                }

                result.Append(listed == 0 ? "" : " ").Append(CultureInfo.InvariantCulture, $"U+{rune.Value:X4}");
                listed++;
            }

            result.Append(']');
        }

        return result.ToString();
    }

    /// <summary>Describes a window for a diagnostic message: handle, window class and owning process. No window titles (they may be private).</summary>
    public static string Window(nint hwnd)
    {
        if (hwnd == 0)
        {
            return "no window";
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"window 0x{hwnd:X} (class \"{NativeMethods.ClassNameOf(hwnd)}\", {Process(NativeMethods.ProcessOf(hwnd))})");
    }

    /// <summary>"x,y" of a point.</summary>
    public static string Point(int x, int y) => string.Create(CultureInfo.InvariantCulture, $"{x},{y}");

    /// <summary>Describes a process for a diagnostic message.</summary>
    public static string Process(uint processId)
    {
        if (processId == 0)
        {
            return "unknown process";
        }

        try
        {
            using var process = System.Diagnostics.Process.GetProcessById((int)processId);
            return string.Create(CultureInfo.InvariantCulture, $"process \"{process.ProcessName}\" pid {processId}");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return string.Create(CultureInfo.InvariantCulture, $"pid {processId}");
        }
    }

    /// <summary>The flags of GetCursorInfo as text.</summary>
    public static string CursorFlags(uint flags)
    {
        string name = flags switch
        {
            0 => "hidden",
            NativeMethods.CURSOR_SHOWING => "CURSOR_SHOWING",
            NativeMethods.CURSOR_SUPPRESSED => "CURSOR_SUPPRESSED",
            _ => "other",
        };
        return string.Create(CultureInfo.InvariantCulture, $"{flags} ({name})");
    }
}
