using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static TouchTest.NativeMethods;

namespace TouchTest;

/// <summary>One display monitor in physical pixels.</summary>
/// <param name="Device">The device name, for example \\.\DISPLAY1.</param>
/// <param name="Bounds">The whole monitor.</param>
/// <param name="WorkArea">The monitor without the taskbar and docked app bars.</param>
/// <param name="IsPrimary">True for the primary monitor.</param>
/// <param name="Dpi">The effective DPI (96 = 100 %).</param>
internal sealed record MonitorInfo(string Device, PixelRect Bounds, PixelRect WorkArea, bool IsPrimary, uint Dpi)
{
    /// <summary>The display scale in percent.</summary>
    public int ScalePercent => (int)Math.Round(Dpi * 100.0 / 96.0);

    /// <inheritdoc />
    public override string ToString() => string.Create(
        CultureInfo.InvariantCulture,
        $"{Device}{(IsPrimary ? " (primary)" : "")}: {Bounds}, work area {WorkArea}, {Dpi} dpi ({ScalePercent} %)");
}

/// <summary>The monitors of the desktop. The process must be per-monitor DPI aware for the values to be physical pixels.</summary>
internal static unsafe class Monitors
{
    /// <summary>All monitors, in the order Windows enumerates them.</summary>
    public static IReadOnlyList<MonitorInfo> Enumerate()
    {
        var handles = new List<nint>();
        GCHandle list = GCHandle.Alloc(handles);
        try
        {
            var callback = (delegate* unmanaged[Stdcall]<nint, nint, RECT*, nint, int>)&OnMonitor;
            if (!EnumDisplayMonitors(0, 0, (nint)callback, GCHandle.ToIntPtr(list)))
            {
                throw new RunAbortedException("EnumDisplayMonitors failed");
            }
        }
        finally
        {
            list.Free();
        }

        var monitors = new List<MonitorInfo>();
        foreach (nint monitor in handles)
        {
            var info = new MONITORINFOEXW { cbSize = (uint)sizeof(MONITORINFOEXW) };
            if (!GetMonitorInfo(monitor, ref info))
            {
                continue;
            }

            uint dpi = GetDpiForMonitor(monitor, MDT_EFFECTIVE_DPI, out uint dpiX, out _) == 0 ? dpiX : 96;
            monitors.Add(new MonitorInfo(
                new string(info.szDevice),
                ToPixelRect(info.rcMonitor),
                ToPixelRect(info.rcWork),
                (info.dwFlags & MONITORINFOF_PRIMARY) != 0,
                dpi));
        }

        return monitors.Count > 0 ? monitors : throw new RunAbortedException("no monitor was found");
    }

    /// <summary>The primary monitor.</summary>
    public static MonitorInfo Primary(IReadOnlyList<MonitorInfo> monitors) => monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];

    /// <summary>The monitor that shows the largest part of <paramref name="rect"/>, or null when no monitor shows any of it.</summary>
    public static MonitorInfo? Containing(IReadOnlyList<MonitorInfo> monitors, PixelRect rect)
    {
        MonitorInfo? best = null;
        long bestArea = 0;
        foreach (MonitorInfo monitor in monitors)
        {
            long area = Intersection(monitor.Bounds, rect).Area;
            if (area > bestArea)
            {
                best = monitor;
                bestArea = area;
            }
        }

        return best;
    }

    /// <summary>The overlap of two rectangles (empty when they do not overlap).</summary>
    public static PixelRect Intersection(PixelRect a, PixelRect b)
    {
        int left = Math.Max(a.X, b.X);
        int top = Math.Max(a.Y, b.Y);
        int right = Math.Min(a.Right, b.Right);
        int bottom = Math.Min(a.Bottom, b.Bottom);
        return right > left && bottom > top ? new PixelRect(left, top, right - left, bottom - top) : default;
    }

    private static PixelRect ToPixelRect(RECT r) => new(r.left, r.top, r.right - r.left, r.bottom - r.top);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int OnMonitor(nint monitor, nint hdc, RECT* clip, nint data)
    {
        if (GCHandle.FromIntPtr(data).Target is List<nint> handles)
        {
            handles.Add(monitor);
        }

        return 1;
    }
}

/// <summary>Where the keyboard and the target window go on the screen.</summary>
internal static class ScreenLayout
{
    /// <summary>Share of the work area width used by the default keyboard bounds.</summary>
    public const double KeyboardWidthShare = 0.70;

    /// <summary>Share of the work area height used by the default keyboard bounds and by the target window.</summary>
    public const double HeightShare = 0.40;

    private const int Gap = 16;
    private const int MinTargetHeight = 150;

    /// <summary>
    /// The default --bounds: about 70 % of the primary work area's width and 40 % of its height,
    /// centred horizontally and centred in the lower half of the work area.
    /// </summary>
    public static PixelRect DefaultKeyboardBounds(MonitorInfo primary)
    {
        PixelRect work = primary.WorkArea;
        int width = (int)Math.Round(work.W * KeyboardWidthShare);
        int height = (int)Math.Round(work.H * HeightShare);
        int lowerTop = work.Y + work.H / 2;
        return new PixelRect(work.X + (work.W - width) / 2, lowerTop + (work.Bottom - lowerTop - height) / 2, width, height);
    }

    /// <summary>
    /// The target window: as wide as the keyboard (at most the work area), at most 40 % of the work area high,
    /// in the larger free band of the work area above or below the keyboard, so that the two never overlap.
    /// With the default bounds that is the upper half. Returns null with a reason when there is no room.
    /// </summary>
    public static PixelRect? TargetRect(PixelRect keyboard, MonitorInfo monitor, out string? problem)
    {
        PixelRect work = monitor.WorkArea;
        int aboveTop = work.Y;
        int aboveHeight = keyboard.Y - Gap - aboveTop;
        int belowTop = keyboard.Bottom + Gap;
        int belowHeight = work.Bottom - belowTop;
        bool above = aboveHeight >= belowHeight;
        int bandTop = above ? aboveTop : belowTop;
        int bandHeight = above ? aboveHeight : belowHeight;
        if (bandHeight < MinTargetHeight)
        {
            problem = string.Create(
                CultureInfo.InvariantCulture,
                $"the keyboard bounds {keyboard} leave no band of at least {MinTargetHeight} px above or below them in the work area {work} for the target window");
            return null;
        }

        int height = Math.Min(bandHeight, (int)Math.Round(work.H * HeightShare));
        int width = Math.Min(keyboard.W, work.W);
        int x = Math.Clamp(keyboard.CenterX - width / 2, work.X, work.Right - width);
        problem = null;
        return new PixelRect(x, bandTop + (bandHeight - height) / 2, width, height);
    }
}
