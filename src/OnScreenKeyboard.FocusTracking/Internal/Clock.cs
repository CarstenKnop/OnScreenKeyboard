using System.Diagnostics;

namespace OnScreenKeyboard.FocusTracking.Internal;

/// <summary>The monotonic time base shared by the touch thread and the focus thread.</summary>
internal static class Clock
{
    private static readonly long s_origin = Stopwatch.GetTimestamp();

    /// <summary>Time elapsed since the library was first used; never goes backwards.</summary>
    public static TimeSpan Now => Stopwatch.GetElapsedTime(s_origin);

    /// <summary>The <see cref="Stopwatch.GetTimestamp"/> value of a time on this clock, for callers outside the library.</summary>
    public static long ToTimestamp(TimeSpan time) =>
        s_origin + (long)(time.Ticks * ((double)Stopwatch.Frequency / TimeSpan.TicksPerSecond));
}
