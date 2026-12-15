namespace OnScreenKeyboard.Docking.Tests;

/// <summary>
/// "Push up" over the taskbar. The dock reserves only the part of the keyboard above the taskbar, which it works out
/// while it asks the shell (<see cref="AppBarDock.ReachBeyondStrip"/>, <see cref="AppBarDock.StripThickness"/>), and
/// the window goes over the strip it got (<see cref="TaskbarCover.Docked"/>). A placement that follows asks the shell
/// again only when the strip should change (<see cref="TaskbarCover.WindowOverHeldStrip"/>).
/// </summary>
public class CoverWhileDockedTests
{
    // A 3840 x 2160 screen at 200 %: a 96-pixel taskbar, and a keyboard of 700 pixels.
    private const int Keyboard = 700;
    private static readonly PixelRect Monitor = new(0, 0, 3840, 2160);
    private static readonly PixelRect Taskbar = new(0, 2064, 3840, 96);

    // The taskbar hides by itself: moved down until 2 pixels show.
    private static readonly PixelRect HiddenTaskbar = new(0, 2158, 3840, 96);

    [Theory]
    [InlineData(700, 96, 604)]
    [InlineData(700, 0, 700)]
    [InlineData(700, -5, 700)]
    [InlineData(97, 96, 1)]
    [InlineData(96, 96, 96)]
    [InlineData(80, 96, 80)]
    public void The_strip_is_the_part_of_the_window_that_does_not_reach_beyond_it(int height, int reach, int thickness) =>
        Assert.Equal(thickness, AppBarDock.StripThickness(height, reach));

    [Fact]
    public void Over_the_taskbar_the_dock_reserves_only_the_part_above_it()
    {
        Negotiation docked = Negotiate(offeredBottom: 2064, [Taskbar]);

        Assert.Equal(new PixelRect(0, 1460, 3840, 604), docked.Strip);
        Assert.Equal(96, docked.Reach);

        BottomLayout window = TaskbarCover.Docked(docked.Strip, docked.Reach, docked.TaskbarBelow, Monitor);
        Assert.Equal(new PixelRect(0, 2160 - 700, 3840, 700), window.Window);
        Assert.Equal(Taskbar, window.Taskbar);
        Assert.Equal(604, window.ReserveHeight);
    }

    [Theory]
    [InlineData(2064)] // the taskbar has not moved yet
    [InlineData(2158)] // the taskbar has slid down
    public void When_the_taskbar_starts_to_hide_by_itself_one_negotiation_keeps_the_work_area_and_the_window(int taskbarTop)
    {
        Negotiation before = Negotiate(offeredBottom: 2064, [Taskbar]);
        PixelRect windowBefore = TaskbarCover.Docked(before.Strip, before.Reach, before.TaskbarBelow, Monitor).Window;

        // Auto-hide on: the taskbar takes no space any more, so the shell offers the bottom of the monitor.
        var taskbar = Taskbar with { Y = taskbarTop };
        Negotiation after = Negotiate(offeredBottom: 2160, [taskbar]);
        BottomLayout docked = TaskbarCover.Docked(after.Strip, after.Reach, after.TaskbarBelow, Monitor);

        // The whole keyboard is reserved now, and the work area still ends at the keyboard's top: it changes once.
        Assert.Equal(new PixelRect(0, 1460, 3840, 700), after.Strip);
        Assert.Equal(before.Strip.Y, after.Strip.Y);
        Assert.Equal(windowBefore, docked.Window);
        Assert.False(docked.CoversTaskbar);

        // The placement that follows keeps that strip: it does not ask the shell a second time.
        Assert.Equal(docked.Window, Again(after, [taskbar]));
    }

    [Fact]
    public void When_the_taskbar_stops_hiding_by_itself_one_negotiation_keeps_the_work_area_and_the_window()
    {
        Negotiation before = Negotiate(offeredBottom: 2160, [HiddenTaskbar]);
        PixelRect windowBefore = TaskbarCover.Docked(before.Strip, before.Reach, before.TaskbarBelow, Monitor).Window;
        Assert.Equal(new PixelRect(0, 1460, 3840, 700), before.Strip);

        // Auto-hide off: the taskbar is back at the bottom and takes its space again.
        Negotiation after = Negotiate(offeredBottom: 2064, [Taskbar]);
        BottomLayout docked = TaskbarCover.Docked(after.Strip, after.Reach, after.TaskbarBelow, Monitor);

        Assert.Equal(new PixelRect(0, 1460, 3840, 604), after.Strip);
        Assert.Equal(before.Strip.Y, after.Strip.Y);
        Assert.Equal(windowBefore, docked.Window);
        Assert.Equal(Taskbar, docked.Taskbar);
        Assert.Equal(docked.Window, Again(after, [Taskbar]));
    }

    [Fact]
    public void A_taskbar_still_sliding_in_while_the_shell_is_asked_is_covered_by_the_placement_that_follows()
    {
        // Auto-hide off, but the taskbar window is still on its way up: the whole keyboard is reserved for now.
        Negotiation first = Negotiate(offeredBottom: 2064, [HiddenTaskbar]);
        Assert.Equal(new PixelRect(0, 1364, 3840, 700), first.Strip);
        Assert.Equal(first.Strip, TaskbarCover.Docked(first.Strip, first.Reach, first.TaskbarBelow, Monitor).Window);

        // A moment later the taskbar is there: the placement asks the shell again, for the part above it.
        Assert.Null(Again(first, [Taskbar]));
        Negotiation second = Negotiate(offeredBottom: 2064, [Taskbar]);
        Assert.Equal(new PixelRect(0, 1460, 3840, 604), second.Strip);
        Assert.Equal(second.Strip with { Height = 700 }, Again(second, [Taskbar]));
    }

    [Fact]
    public void Another_bar_between_reserves_the_whole_keyboard_in_one_negotiation()
    {
        // A bar of another program lies right above the taskbar: the shell offers a strip that ends on top of it.
        Negotiation docked = Negotiate(offeredBottom: 1964, [Taskbar]);
        BottomLayout window = TaskbarCover.Docked(docked.Strip, docked.Reach, docked.TaskbarBelow, Monitor);

        Assert.Equal(new PixelRect(0, 1264, 3840, 700), docked.Strip);
        Assert.Equal(0, docked.Reach);
        Assert.Equal(docked.Strip, window.Window);
        Assert.False(window.CoversTaskbar);
    }

    [Fact]
    public void With_the_option_off_the_window_is_the_strip_as_before()
    {
        Negotiation docked = Negotiate(offeredBottom: 2064, [Taskbar], cover: false);
        BottomLayout window = TaskbarCover.Docked(docked.Strip, docked.Reach, docked.TaskbarBelow, Monitor);

        Assert.Equal(new PixelRect(0, 1364, 3840, 700), docked.Strip);
        Assert.Equal(docked.Strip, window.Window);
        Assert.False(window.CoversTaskbar);

        BottomLayout layout = TaskbarCover.Place(Monitor, new PixelRect(0, 0, 3840, 1364), [Taskbar], Keyboard, reserve: true, coverTaskbar: false, docked.Strip);
        Assert.Equal(docked.Strip, TaskbarCover.WindowOverHeldStrip(layout, docked.Strip, docked.Reach, Monitor));
    }

    [Fact]
    public void Without_a_reach_the_window_is_the_strip()
    {
        var strip = new PixelRect(0, 1364, 3840, 700);

        BottomLayout docked = TaskbarCover.Docked(strip, 0, Taskbar, Monitor);

        Assert.Equal(strip, docked.Window);
        Assert.False(docked.CoversTaskbar);
    }

    [Fact]
    public void Docked_next_to_a_bar_on_the_left_edge_the_window_covers_the_whole_taskbar()
    {
        var strip = new PixelRect(200, 1460, 3640, 604);

        BottomLayout docked = TaskbarCover.Docked(strip, 96, Taskbar, Monitor);

        Assert.Equal(new PixelRect(0, 1460, 3840, 700), docked.Window);
        Assert.Equal(Taskbar, docked.Taskbar);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_strip_no_longer_right_above_the_taskbar_keeps_the_keyboard_height_and_covers_nothing(bool taskbarGone)
    {
        // The shell put the strip elsewhere than it offered, or the taskbar the dock went by has another height now.
        var strip = new PixelRect(0, 1460, 3840, 604);
        PixelRect taskbar = taskbarGone ? Taskbar with { Y = 2000 } : Taskbar with { Y = 2084, Height = 76 };

        BottomLayout docked = TaskbarCover.Docked(strip, 96, taskbar, Monitor);

        Assert.Equal(new PixelRect(0, 2064 - 700, 3840, 700), docked.Window);
        Assert.False(docked.CoversTaskbar);
    }

    [Fact]
    public void A_docked_keyboard_whose_strip_is_still_right_is_not_docked_again()
    {
        // Explorer started anew, and its new taskbar is where the old one was.
        Negotiation docked = Negotiate(offeredBottom: 2064, [Taskbar]);
        PixelRect window = TaskbarCover.Docked(docked.Strip, docked.Reach, docked.TaskbarBelow, Monitor).Window;

        Assert.Equal(window, Again(docked, [Taskbar]));
    }

    [Fact]
    public void A_docked_keyboard_is_docked_again_when_its_strip_should_change()
    {
        Negotiation docked = Negotiate(offeredBottom: 2064, [Taskbar]);
        var work = new PixelRect(0, 0, 3840, docked.Strip.Y);

        // The keyboard grew (a row was added).
        BottomLayout taller = TaskbarCover.Place(Monitor, work, [Taskbar], 760, reserve: true, coverTaskbar: true, docked.Strip);
        Assert.Null(TaskbarCover.WindowOverHeldStrip(taller, docked.Strip, docked.Reach, Monitor));

        // The option was switched off.
        BottomLayout off = TaskbarCover.Place(Monitor, work, [Taskbar], Keyboard, reserve: true, coverTaskbar: false, docked.Strip);
        Assert.Null(TaskbarCover.WindowOverHeldStrip(off, docked.Strip, docked.Reach, Monitor));

        // The taskbar got taller, and the shell moved the strip up on top of it.
        var tall = new PixelRect(0, 2016, 3840, 144);
        var moved = new PixelRect(0, 1412, 3840, 604);
        BottomLayout layout = TaskbarCover.Place(Monitor, new PixelRect(0, 0, 3840, 1412), [tall], Keyboard, reserve: true, coverTaskbar: true, moved);
        Assert.Null(TaskbarCover.WindowOverHeldStrip(layout, moved, 96, Monitor));

        // The same strip, but the dock holds it for a window that does not reach over the taskbar (a keyboard of
        // 604 pixels docked above the taskbar): the dock has to learn the keyboard's new height.
        BottomLayout same = TaskbarCover.Place(Monitor, work, [Taskbar], Keyboard, reserve: true, coverTaskbar: true, docked.Strip);
        Assert.Null(TaskbarCover.WindowOverHeldStrip(same, docked.Strip, 0, Monitor));

        // Not docked, or docked on another monitor.
        Assert.Null(TaskbarCover.WindowOverHeldStrip(same, default, 0, Monitor));
        Assert.Null(TaskbarCover.WindowOverHeldStrip(same, docked.Strip with { X = 3840, Width = 1920 }, docked.Reach, Monitor));

        // On top reserves nothing: there is no strip to keep.
        BottomLayout onTop = TaskbarCover.Place(Monitor, work, [Taskbar], Keyboard, reserve: false, coverTaskbar: true, docked.Strip);
        Assert.Null(TaskbarCover.WindowOverHeldStrip(onTop, docked.Strip, docked.Reach, Monitor));
    }

    /// <summary>
    /// One negotiation of the dock at the bottom edge: the shell offered a strip that ends at
    /// <paramref name="offeredBottom"/>, and the keyboard reaches over the taskbar right below it when it may cover
    /// that (as AppBarDock.NegotiateOnce does with MainWindow.ReachBelowStrip).
    /// </summary>
    private static Negotiation Negotiate(int offeredBottom, PixelRect[] taskbars, bool cover = true)
    {
        PixelRect below = cover ? TaskbarCover.FindCoverable(Monitor, offeredBottom, taskbars) : default;
        int thickness = AppBarDock.StripThickness(Keyboard, below.Height);
        return new Negotiation(new PixelRect(Monitor.X, offeredBottom - thickness, Monitor.Width, thickness), Keyboard - thickness, below);
    }

    /// <summary>
    /// The placement that follows a negotiation (as MainWindow.TryDock does it): the window over the strip the dock
    /// holds when that strip is still right, else null (the keyboard asks the shell again). The work area ends at
    /// the strip's top.
    /// </summary>
    private static PixelRect? Again(Negotiation docked, PixelRect[] taskbars)
    {
        var work = new PixelRect(Monitor.X, Monitor.Y, Monitor.Width, docked.Strip.Y - Monitor.Y);
        BottomLayout layout = TaskbarCover.Place(Monitor, work, taskbars, Keyboard, reserve: true, coverTaskbar: true, docked.Strip);
        return TaskbarCover.WindowOverHeldStrip(layout, docked.Strip, docked.Reach, Monitor);
    }

    /// <summary>What one negotiation of the dock gave: the strip, how far the window reaches below it, and the taskbar there.</summary>
    private readonly record struct Negotiation(PixelRect Strip, int Reach, PixelRect TaskbarBelow);
}
