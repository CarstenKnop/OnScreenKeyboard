namespace OnScreenKeyboard.Docking;

/// <summary>
/// The geometry of a keyboard across the bottom of a monitor that may lie over the taskbar ("Cover the
/// taskbar"): the keyboard then sits lower by the taskbar's height and leaves more room above it. Pure
/// functions: the caller finds the monitor, its work area and the taskbar windows, and moves the window.
/// </summary>
/// <remarks>
/// <para>
/// Nothing here changes the taskbar. The keyboard window only reaches down over it while the keyboard is open.
/// </para>
/// <para>
/// Only a taskbar along the bottom edge of the monitor is covered, and only one that takes space from the
/// work area right below the free part of the screen. So an auto-hidden taskbar, a taskbar on another edge, a
/// monitor without a taskbar, and a taskbar with another appbar between it and the free part of the screen
/// are left alone: the keyboard then goes where it goes without the option. Other appbars at the bottom are
/// never covered.
/// </para>
/// <para>
/// A keyboard that covers the taskbar covers all of it. A bar of another program on the left or right edge
/// makes the work area narrower than the taskbar; the keyboard is then as wide as the taskbar, so it also lies
/// over the lower end of that bar. Else the end of the taskbar below that bar (the Start button, or the clock)
/// would stay in sight right next to the keyboard's bottom row.
/// </para>
/// <para>All rectangles are physical screen pixels.</para>
/// </remarks>
public static class TaskbarCover
{
    /// <summary>A taskbar must span at least this share of the monitor's width (in tenths) to count as lying along the bottom edge.</summary>
    private const int MinWidthTenths = 9;

    /// <summary>
    /// Where a keyboard of <paramref name="height"/> pixels goes at the bottom of a monitor, and how much of it
    /// "Push up" reserves.
    /// </summary>
    /// <remarks>
    /// Without a taskbar to cover (or with <paramref name="coverTaskbar"/> off) the window ends at the bottom
    /// of the free part of the screen (see <see cref="FreeBottom"/>), as wide as the work area, and "Push up"
    /// reserves the whole keyboard. With one, the window ends at the taskbar's bottom (the monitor's bottom),
    /// with the same height, as wide as the work area and the taskbar together, and "Push up" reserves only
    /// the part above the taskbar.
    /// </remarks>
    /// <param name="monitor">The monitor.</param>
    /// <param name="work">The monitor's work area.</param>
    /// <param name="taskbars">The visible taskbar windows of all monitors (the ones on other monitors are skipped).</param>
    /// <param name="height">The keyboard's height.</param>
    /// <param name="reserve"><see langword="true"/> for "Push up" (it reserves the space), <see langword="false"/> for "On top".</param>
    /// <param name="coverTaskbar">The setting: lie over the taskbar when it can.</param>
    /// <param name="keptStrip">
    /// A strip the keyboard reserved itself and the shell may still keep (see <see cref="KeptStripBottom"/>);
    /// empty when there is none.
    /// </param>
    /// <returns>The window's rectangle, the height to reserve, and the covered taskbar.</returns>
    public static BottomLayout Place(
        PixelRect monitor,
        PixelRect work,
        IEnumerable<PixelRect> taskbars,
        int height,
        bool reserve,
        bool coverTaskbar,
        PixelRect keptStrip = default)
    {
        ArgumentNullException.ThrowIfNull(taskbars);
        int freeBottom = FreeBottom(monitor, work, keptStrip);
        PixelRect taskbar = coverTaskbar ? FindCoverable(monitor, freeBottom, taskbars) : default;
        PixelRect window = taskbar.IsEmpty
            ? new PixelRect(work.X, freeBottom - height, work.Width, height)
            : OverWholeTaskbar(new PixelRect(work.X, taskbar.Bottom - height, work.Width, height), taskbar, monitor);
        int reserveHeight = reserve ? Math.Max(0, height - taskbar.Height) : 0;
        return new BottomLayout(window, reserveHeight, taskbar);
    }

    /// <summary>
    /// The bottom of the free part of the screen, where a keyboard ends that does not cover the taskbar: the
    /// bottom of the work area, or of <paramref name="keptStrip"/> when that strip is on the monitor.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="work">The monitor's work area.</param>
    /// <param name="keptStrip">A strip the keyboard reserved itself; empty when there is none.</param>
    public static int FreeBottom(PixelRect monitor, PixelRect work, PixelRect keptStrip) =>
        KeptStripBottom(monitor, work, keptStrip) ?? work.Bottom;

    /// <summary>
    /// The bottom of a strip the keyboard reserved, when that strip is on the monitor (the shell may still keep
    /// it reserved: the work area then ends above it, and a keyboard lies on top of the strip, not above it);
    /// else null. Kept between the bottom of the work area and the bottom of the monitor.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="work">The monitor's work area.</param>
    /// <param name="strip">The strip; empty when there is none.</param>
    public static int? KeptStripBottom(PixelRect monitor, PixelRect work, PixelRect strip) =>
        IsOn(strip, monitor) ? Math.Clamp(strip.Bottom, work.Bottom, Math.Max(work.Bottom, monitor.Bottom)) : null;

    /// <summary>
    /// The taskbar a keyboard on <paramref name="monitor"/> may cover: one that lies along the bottom edge of the
    /// monitor (its bottom is the monitor's bottom, and it spans about the monitor's width) and starts right at
    /// <paramref name="freeBottom"/>, so it takes space from the work area and nothing else lies between. Empty
    /// when there is none.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="freeBottom">The bottom of the free part of the screen (see <see cref="FreeBottom"/>).</param>
    /// <param name="taskbars">The visible taskbar windows of all monitors.</param>
    public static PixelRect FindCoverable(PixelRect monitor, int freeBottom, IEnumerable<PixelRect> taskbars)
    {
        ArgumentNullException.ThrowIfNull(taskbars);
        foreach (PixelRect taskbar in taskbars)
        {
            long across = (long)Math.Min(taskbar.Right, monitor.Right) - Math.Max(taskbar.X, monitor.X);
            if (!taskbar.IsEmpty
                && taskbar.Bottom == monitor.Bottom
                && taskbar.Y == freeBottom
                && taskbar.Y > monitor.Y
                && across * 10 >= (long)monitor.Width * MinWidthTenths)
            {
                return taskbar;
            }
        }

        return default;
    }

    /// <summary>
    /// The window of a docked keyboard that covers <paramref name="taskbar"/>: from the top of the strip the
    /// shell granted down to the bottom of the taskbar, as wide as the strip and the taskbar together. The strip
    /// itself when <paramref name="taskbar"/> is empty. Null when the strip does not end right at the top of the
    /// taskbar (the shell put it somewhere else: another bar came between).
    /// </summary>
    /// <param name="strip">The strip the shell granted.</param>
    /// <param name="taskbar">The taskbar the keyboard covers; empty when none.</param>
    /// <param name="monitor">The monitor.</param>
    public static PixelRect? WindowOverStrip(PixelRect strip, PixelRect taskbar, PixelRect monitor)
    {
        if (taskbar.IsEmpty)
        {
            return strip;
        }

        bool rightAbove = !strip.IsEmpty
            && strip.Bottom == taskbar.Y
            && strip.X < taskbar.Right && taskbar.X < strip.Right;
        return rightAbove
            ? OverWholeTaskbar(new PixelRect(strip.X, strip.Y, strip.Width, taskbar.Bottom - strip.Y), taskbar, monitor)
            : null;
    }

    /// <summary>
    /// Where the window of a docked keyboard ("Push up") goes over the strip the shell granted.
    /// </summary>
    /// <remarks>
    /// The dock reserves the keyboard's height less the part that lies over the taskbar right below the strip
    /// (<paramref name="reach"/>, see <see cref="AppBarDock.Reach"/>): the window then reaches from the strip's
    /// top down over that taskbar. Without such a part the window is the strip, as without the option. When the
    /// taskbar the dock went by is no longer right below the strip (the shell put the strip elsewhere), the window
    /// keeps the keyboard's height at the bottom of the strip and covers nothing, until the keyboard is placed again.
    /// </remarks>
    /// <param name="strip">The strip the shell granted.</param>
    /// <param name="reach">How far the window reaches below the strip (see <see cref="AppBarDock.Reach"/>); 0 when it does not.</param>
    /// <param name="taskbar">The taskbar the dock found right below the strip when it asked the shell; empty when none.</param>
    /// <param name="monitor">The monitor.</param>
    /// <returns>The window, the height of the strip, and the covered taskbar.</returns>
    public static BottomLayout Docked(PixelRect strip, int reach, PixelRect taskbar, PixelRect monitor)
    {
        if (reach <= 0)
        {
            return new BottomLayout(strip, strip.Height, default);
        }

        if (!taskbar.IsEmpty && taskbar.Height == reach && WindowOverStrip(strip, taskbar, monitor) is { } over)
        {
            return new BottomLayout(over, strip.Height, taskbar);
        }

        int height = strip.Height + reach;
        return new BottomLayout(new PixelRect(strip.X, strip.Bottom - height, strip.Width, height), strip.Height, default);
    }

    /// <summary>
    /// The window over the strip a docked keyboard holds now, when that strip is already the one
    /// <paramref name="layout"/> wants: on the monitor, as high as <see cref="BottomLayout.ReserveHeight"/>, and
    /// reaching over the same taskbar. Else null: the keyboard has to ask the shell again. Asking again for the
    /// same strip would change nothing, and while Explorer is busy (right after it started anew, say) it would
    /// only risk a probe that fails and drops a dock that works.
    /// </summary>
    /// <param name="layout">Where the keyboard should go (see <see cref="Place"/>, with the held strip as the kept strip).</param>
    /// <param name="strip">The strip the dock holds (see <see cref="AppBarDock.Bounds"/>); empty when not docked.</param>
    /// <param name="reach">How far the window reaches below it (see <see cref="AppBarDock.Reach"/>).</param>
    /// <param name="monitor">The monitor.</param>
    public static PixelRect? WindowOverHeldStrip(BottomLayout layout, PixelRect strip, int reach, PixelRect monitor) =>
        IsOn(strip, monitor) && layout.ReserveHeight > 0 && strip.Height == layout.ReserveHeight && reach == layout.Taskbar.Height
            ? WindowOverStrip(strip, layout.Taskbar, monitor)
            : null;

    /// <summary>True when <paramref name="strip"/> is not empty and lies (at least partly) on <paramref name="monitor"/>.</summary>
    private static bool IsOn(PixelRect strip, PixelRect monitor) =>
        !strip.IsEmpty
        && strip.X < monitor.Right && monitor.X < strip.Right
        && strip.Y < monitor.Bottom && monitor.Y < strip.Bottom;

    /// <summary>
    /// <paramref name="window"/>, widened to the whole span of <paramref name="taskbar"/> on the monitor (see the
    /// remarks of <see cref="TaskbarCover"/>).
    /// </summary>
    private static PixelRect OverWholeTaskbar(PixelRect window, PixelRect taskbar, PixelRect monitor)
    {
        int left = Math.Min(window.X, Math.Max(taskbar.X, monitor.X));
        int right = Math.Max(window.Right, Math.Min(taskbar.Right, monitor.Right));
        return new PixelRect(left, window.Y, right - left, window.Height);
    }
}
