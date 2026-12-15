using System.Diagnostics;
using static TouchTest.NativeMethods;

namespace TouchTest;

/// <summary>
/// Short waits with about one millisecond of precision, independent of the system timer resolution:
/// a high-resolution waitable timer (Windows 10 1803 and later), or a normal waitable timer when that is
/// not available. Used by the thread that keeps held touch contacts alive. Owned by one thread.
/// </summary>
internal sealed class PreciseTimer : IDisposable
{
    private nint handle;

    private PreciseTimer(nint handle, bool highResolution)
    {
        this.handle = handle;
        IsHighResolution = highResolution;
    }

    /// <summary>True when the timer is a high-resolution waitable timer.</summary>
    public bool IsHighResolution { get; }

    /// <summary>Creates the timer, or returns null when no waitable timer can be created.</summary>
    public static PreciseTimer? TryCreate()
    {
        nint timer = CreateWaitableTimerEx(0, 0, CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, TIMER_ALL_ACCESS);
        if (timer != 0)
        {
            return new PreciseTimer(timer, highResolution: true);
        }

        timer = CreateWaitableTimerEx(0, 0, 0, TIMER_ALL_ACCESS);
        return timer != 0 ? new PreciseTimer(timer, highResolution: false) : null;
    }

    /// <summary>Waits <paramref name="milliseconds"/>. Returns false when the timer could not be armed (nothing was waited).</summary>
    public bool Wait(double milliseconds)
    {
        ObjectDisposedException.ThrowIf(handle == 0, this);
        long dueTime = -(long)(milliseconds * 10_000); // negative: relative, in 100 ns units
        if (!SetWaitableTimer(handle, in dueTime, 0, 0, 0, resume: false))
        {
            return false;
        }

        _ = WaitForSingleObject(handle, INFINITE);
        return true;
    }

    /// <summary>
    /// Measures how regularly waits of <paramref name="intervalMs"/> come back: <paramref name="count"/> waits,
    /// returning the average and the longest interval in milliseconds. Injects nothing.
    /// </summary>
    public (double AverageMs, double LongestMs) Measure(double intervalMs, int count)
    {
        double total = 0;
        double longest = 0;
        for (int i = 0; i < count; i++)
        {
            long before = Stopwatch.GetTimestamp();
            if (!Wait(intervalMs))
            {
                Thread.Sleep(1);
            }

            double elapsed = Stopwatch.GetElapsedTime(before).TotalMilliseconds;
            total += elapsed;
            longest = Math.Max(longest, elapsed);
        }

        return (total / count, longest);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (handle != 0)
        {
            _ = CloseHandle(handle);
            handle = 0;
        }
    }
}
