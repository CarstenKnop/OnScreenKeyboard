namespace OnScreenKeyboard.Docking.Tests;

/// <summary>
/// <see cref="TaskbarCover"/>: where a keyboard across the bottom of a monitor goes when it may lie over the
/// taskbar, and how much of it "Push up" reserves. The floating keyboard never asks.
/// </summary>
public class TaskbarCoverTests
{
    // A 3840 x 2160 screen at 200 %, as on the touch convertible this was made on: a 96-pixel (48 DIP) taskbar.
    private const int Keyboard200 = 700;
    private static readonly PixelRect Monitor200 = new(0, 0, 3840, 2160);
    private static readonly PixelRect Work200 = new(0, 0, 3840, 2064);
    private static readonly PixelRect Taskbar200 = new(0, 2064, 3840, 96);

    // A 1920 x 1080 screen at 100 %: a 48-pixel taskbar.
    private const int Keyboard100 = 350;
    private static readonly PixelRect Monitor100 = new(0, 0, 1920, 1080);
    private static readonly PixelRect Work100 = new(0, 0, 1920, 1032);
    private static readonly PixelRect Taskbar100 = new(0, 1032, 1920, 48);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_taskbar_at_the_bottom_is_covered_at_200_percent(bool push)
    {
        BottomLayout layout = TaskbarCover.Place(Monitor200, Work200, [Taskbar200], Keyboard200, push, coverTaskbar: true);

        // As high as without the option, only lower by the taskbar's height: it ends at the bottom of the monitor.
        Assert.Equal(new PixelRect(0, 2160 - 700, 3840, 700), layout.Window);
        Assert.Equal(Taskbar200, layout.Taskbar);
        Assert.True(layout.CoversTaskbar);

        // Push up reserves only the part above the taskbar; On top reserves nothing.
        Assert.Equal(push ? 700 - 96 : 0, layout.ReserveHeight);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_taskbar_at_the_bottom_is_covered_at_100_percent(bool push)
    {
        BottomLayout layout = TaskbarCover.Place(Monitor100, Work100, [Taskbar100], Keyboard100, push, coverTaskbar: true);

        Assert.Equal(new PixelRect(0, 1080 - 350, 1920, 350), layout.Window);
        Assert.Equal(Taskbar100, layout.Taskbar);
        Assert.Equal(push ? 350 - 48 : 0, layout.ReserveHeight);
    }

    [Fact]
    public void Docked_over_the_taskbar_the_window_reaches_from_the_strip_down_over_the_taskbar()
    {
        BottomLayout layout = TaskbarCover.Place(Monitor200, Work200, [Taskbar200], Keyboard200, reserve: true, coverTaskbar: true);

        // The shell grants the strip right above the taskbar.
        var granted = new PixelRect(0, 2064 - layout.ReserveHeight, 3840, layout.ReserveHeight);
        PixelRect? window = TaskbarCover.WindowOverStrip(granted, layout.Taskbar, Monitor200);

        Assert.Equal(new PixelRect(0, 2160 - 700, 3840, 700), window);
        Assert.Equal(layout.Window, window);
    }

    [Fact]
    public void Docked_again_in_place_it_still_covers_the_taskbar()
    {
        // Docked over the taskbar: the work area ends at the strip's top, and the strip ends at the taskbar's top.
        var strip = new PixelRect(0, 2064 - 604, 3840, 604);
        var work = new PixelRect(0, 0, 3840, 2064 - 604);

        BottomLayout layout = TaskbarCover.Place(Monitor200, work, [Taskbar200], Keyboard200, reserve: true, coverTaskbar: true, strip);

        Assert.Equal(new PixelRect(0, 1460, 3840, 700), layout.Window);
        Assert.Equal(604, layout.ReserveHeight);
        Assert.Equal(Taskbar200, layout.Taskbar);
    }

    [Fact]
    public void Docked_with_the_whole_keyboard_it_covers_the_taskbar_once_the_option_is_on()
    {
        // Docked without the option: the whole keyboard is reserved right above the taskbar.
        var strip = new PixelRect(0, 2064 - 700, 3840, 700);
        var work = new PixelRect(0, 0, 3840, 2064 - 700);

        BottomLayout layout = TaskbarCover.Place(Monitor200, work, [Taskbar200], Keyboard200, reserve: true, coverTaskbar: true, strip);

        Assert.Equal(new PixelRect(0, 1460, 3840, 700), layout.Window);
        Assert.Equal(604, layout.ReserveHeight);
    }

    [Fact]
    public void On_top_over_a_strip_the_shell_still_keeps_it_covers_the_taskbar_below_that_strip()
    {
        // Switched from Push up to On top: the shell has not yet given the strip back.
        var strip = new PixelRect(0, 1460, 3840, 604);
        var work = new PixelRect(0, 0, 3840, 1460);

        BottomLayout layout = TaskbarCover.Place(Monitor200, work, [Taskbar200], Keyboard200, reserve: false, coverTaskbar: true, strip);

        Assert.Equal(new PixelRect(0, 1460, 3840, 700), layout.Window);
        Assert.Equal(0, layout.ReserveHeight);
    }

    [Theory]
    [InlineData(2158, 2)] // hidden: a 2-pixel strip at the bottom of the monitor
    [InlineData(2158, 96)] // hidden: moved down until 2 pixels show
    [InlineData(2064, 96)] // shown for a moment over the work area
    public void An_auto_hidden_taskbar_is_not_covered(int top, int height)
    {
        // An auto-hidden taskbar takes no space: the work area is the whole monitor.
        var taskbar = new PixelRect(0, top, 3840, height);
        foreach (bool push in new[] { false, true })
        {
            BottomLayout layout = TaskbarCover.Place(Monitor200, Monitor200, [taskbar], Keyboard200, push, coverTaskbar: true);

            Assert.Equal(new PixelRect(0, 2160 - 700, 3840, 700), layout.Window);
            Assert.False(layout.CoversTaskbar);
            Assert.Equal(push ? 700 : 0, layout.ReserveHeight);
        }
    }

    [Fact]
    public void A_taskbar_on_the_top_edge_is_not_covered()
    {
        var work = new PixelRect(0, 96, 3840, 2064);
        BottomLayout layout = TaskbarCover.Place(Monitor200, work, [new PixelRect(0, 0, 3840, 96)], Keyboard200, reserve: true, coverTaskbar: true);

        Assert.Equal(new PixelRect(0, 2160 - 700, 3840, 700), layout.Window);
        Assert.False(layout.CoversTaskbar);
        Assert.Equal(700, layout.ReserveHeight);
    }

    [Fact]
    public void A_taskbar_on_the_left_edge_is_not_covered()
    {
        var work = new PixelRect(96, 0, 3744, 2160);
        BottomLayout layout = TaskbarCover.Place(Monitor200, work, [new PixelRect(0, 0, 96, 2160)], Keyboard200, reserve: true, coverTaskbar: true);

        Assert.Equal(new PixelRect(96, 2160 - 700, 3744, 700), layout.Window);
        Assert.False(layout.CoversTaskbar);
        Assert.Equal(700, layout.ReserveHeight);
    }

    [Fact]
    public void A_taskbar_on_the_right_edge_is_not_covered()
    {
        var work = new PixelRect(0, 0, 3744, 2160);
        BottomLayout layout = TaskbarCover.Place(Monitor200, work, [new PixelRect(3744, 0, 96, 2160)], Keyboard200, reserve: true, coverTaskbar: true);

        Assert.Equal(new PixelRect(0, 2160 - 700, 3744, 700), layout.Window);
        Assert.False(layout.CoversTaskbar);
    }

    [Fact]
    public void Without_a_taskbar_nothing_is_covered()
    {
        BottomLayout layout = TaskbarCover.Place(Monitor200, Monitor200, [], Keyboard200, reserve: true, coverTaskbar: true);

        Assert.Equal(new PixelRect(0, 2160 - 700, 3840, 700), layout.Window);
        Assert.False(layout.CoversTaskbar);
        Assert.Equal(700, layout.ReserveHeight);
    }

    [Fact]
    public void A_monitor_without_a_taskbar_of_its_own_covers_nothing()
    {
        // A second monitor to the right that shows no taskbar; the main monitor's taskbar is elsewhere.
        var monitor = new PixelRect(3840, 0, 1920, 1080);
        BottomLayout layout = TaskbarCover.Place(monitor, monitor, [Taskbar200], Keyboard100, reserve: true, coverTaskbar: true);

        Assert.Equal(new PixelRect(3840, 1080 - 350, 1920, 350), layout.Window);
        Assert.False(layout.CoversTaskbar);
        Assert.Equal(350, layout.ReserveHeight);
    }

    [Fact]
    public void A_second_monitor_with_its_own_taskbar_covers_that_one()
    {
        // The main monitor at 200 %, a second one at 100 % to its right with its own taskbar.
        var monitor = new PixelRect(3840, 0, 1920, 1080);
        var work = new PixelRect(3840, 0, 1920, 1032);
        var secondary = new PixelRect(3840, 1032, 1920, 48);
        PixelRect[] taskbars = [Taskbar200, secondary];

        BottomLayout second = TaskbarCover.Place(monitor, work, taskbars, Keyboard100, reserve: true, coverTaskbar: true);
        Assert.Equal(new PixelRect(3840, 1080 - 350, 1920, 350), second.Window);
        Assert.Equal(secondary, second.Taskbar);
        Assert.Equal(350 - 48, second.ReserveHeight);

        BottomLayout main = TaskbarCover.Place(Monitor200, Work200, taskbars, Keyboard200, reserve: true, coverTaskbar: true);
        Assert.Equal(Taskbar200, main.Taskbar);
        Assert.Equal(new PixelRect(0, 2160 - 700, 3840, 700), main.Window);
    }

    [Fact]
    public void A_monitor_to_the_left_with_its_own_taskbar_covers_that_one()
    {
        // Left of the main monitor: negative coordinates.
        var monitor = new PixelRect(-1920, 0, 1920, 1080);
        var work = new PixelRect(-1920, 0, 1920, 1032);
        var secondary = new PixelRect(-1920, 1032, 1920, 48);

        BottomLayout layout = TaskbarCover.Place(monitor, work, [Taskbar200, secondary], Keyboard100, reserve: false, coverTaskbar: true);

        Assert.Equal(new PixelRect(-1920, 1080 - 350, 1920, 350), layout.Window);
        Assert.Equal(secondary, layout.Taskbar);
    }

    [Fact]
    public void Another_appbar_between_the_free_screen_and_the_taskbar_is_not_covered_and_neither_is_the_taskbar()
    {
        // A bar of another program docked at the bottom, above the taskbar: the keyboard stays above both.
        var work = new PixelRect(0, 0, 3840, 1964);
        foreach (bool push in new[] { false, true })
        {
            BottomLayout layout = TaskbarCover.Place(Monitor200, work, [Taskbar200], Keyboard200, push, coverTaskbar: true);

            Assert.Equal(new PixelRect(0, 1964 - 700, 3840, 700), layout.Window);
            Assert.False(layout.CoversTaskbar);
            Assert.Equal(push ? 700 : 0, layout.ReserveHeight);
        }
    }

    [Fact]
    public void Another_appbar_below_the_taskbar_is_not_covered_and_neither_is_the_taskbar()
    {
        // The other bar holds the very bottom edge; the taskbar lies above it.
        var work = new PixelRect(0, 0, 3840, 1964);
        var taskbar = new PixelRect(0, 1964, 3840, 96);

        BottomLayout layout = TaskbarCover.Place(Monitor200, work, [taskbar], Keyboard200, reserve: true, coverTaskbar: true);

        Assert.Equal(new PixelRect(0, 1964 - 700, 3840, 700), layout.Window);
        Assert.False(layout.CoversTaskbar);
    }

    [Fact]
    public void Another_appbar_on_the_top_edge_does_not_stop_the_taskbar_at_the_bottom_from_being_covered()
    {
        var work = new PixelRect(0, 100, 3840, 1964);

        BottomLayout layout = TaskbarCover.Place(Monitor200, work, [Taskbar200], Keyboard200, reserve: true, coverTaskbar: true);

        Assert.Equal(new PixelRect(0, 2160 - 700, 3840, 700), layout.Window);
        Assert.Equal(Taskbar200, layout.Taskbar);
        Assert.Equal(604, layout.ReserveHeight);
    }

    [Theory]
    [InlineData(96, 2064, 0)]
    [InlineData(60, 2100, 0)]
    [InlineData(97, 2063, 1)]
    public void A_keyboard_not_taller_than_the_taskbar_reserves_nothing(int height, int top, int reserve)
    {
        BottomLayout layout = TaskbarCover.Place(Monitor200, Work200, [Taskbar200], height, reserve: true, coverTaskbar: true);

        // It lies on top, over the taskbar, ending at the bottom of the monitor.
        Assert.Equal(new PixelRect(0, top, 3840, height), layout.Window);
        Assert.Equal(reserve, layout.ReserveHeight);
        Assert.True(layout.CoversTaskbar);
    }

    [Fact]
    public void A_taskbar_about_as_wide_as_the_monitor_counts_and_a_short_one_does_not()
    {
        PixelRect almost = new(20, 2064, 3800, 96);
        PixelRect half = new(0, 2064, 1920, 96);

        Assert.Equal(almost, TaskbarCover.Place(Monitor200, Work200, [almost], Keyboard200, reserve: true, coverTaskbar: true).Taskbar);
        Assert.False(TaskbarCover.Place(Monitor200, Work200, [half], Keyboard200, reserve: true, coverTaskbar: true).CoversTaskbar);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void With_a_bar_on_the_left_edge_the_keyboard_covers_the_whole_taskbar(bool push)
    {
        // A bar of another program, 200 pixels wide, on the left edge: the work area starts right of it, but the
        // taskbar (with the Start button at its left end) spans the whole monitor.
        var work = new PixelRect(200, 0, 3640, 2064);

        BottomLayout layout = TaskbarCover.Place(Monitor200, work, [Taskbar200], Keyboard200, push, coverTaskbar: true);

        Assert.Equal(new PixelRect(0, 2160 - 700, 3840, 700), layout.Window);
        Assert.Equal(Taskbar200, layout.Taskbar);
        Assert.Equal(push ? 604 : 0, layout.ReserveHeight);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void With_a_bar_on_the_right_edge_the_keyboard_covers_the_whole_taskbar(bool push)
    {
        // The clock and the end of the taskbar lie below the bar.
        var work = new PixelRect(0, 0, 3640, 2064);

        BottomLayout layout = TaskbarCover.Place(Monitor200, work, [Taskbar200], Keyboard200, push, coverTaskbar: true);

        Assert.Equal(new PixelRect(0, 2160 - 700, 3840, 700), layout.Window);
        Assert.Equal(push ? 604 : 0, layout.ReserveHeight);
    }

    [Fact]
    public void Docked_next_to_a_bar_on_a_side_the_window_covers_the_whole_taskbar()
    {
        // The shell may leave the part next to the bar out of the strip; the window still covers all of the taskbar.
        var left = new PixelRect(200, 1460, 3640, 604);
        var right = new PixelRect(0, 1460, 3640, 604);

        Assert.Equal(new PixelRect(0, 1460, 3840, 700), TaskbarCover.WindowOverStrip(left, Taskbar200, Monitor200));
        Assert.Equal(new PixelRect(0, 1460, 3840, 700), TaskbarCover.WindowOverStrip(right, Taskbar200, Monitor200));
    }

    [Fact]
    public void With_a_bar_on_a_side_and_the_option_off_the_keyboard_is_as_wide_as_the_work_area()
    {
        var work = new PixelRect(200, 0, 3640, 2064);

        BottomLayout layout = TaskbarCover.Place(Monitor200, work, [Taskbar200], Keyboard200, reserve: true, coverTaskbar: false);

        Assert.Equal(new PixelRect(200, 2064 - 700, 3640, 700), layout.Window);
        Assert.False(layout.CoversTaskbar);
    }

    [Fact]
    public void Over_a_taskbar_that_sticks_out_past_the_monitor_the_window_stays_on_the_monitor()
    {
        var taskbar = new PixelRect(-8, 2064, 3856, 96);

        BottomLayout layout = TaskbarCover.Place(Monitor200, Work200, [taskbar], Keyboard200, reserve: false, coverTaskbar: true);

        Assert.Equal(new PixelRect(0, 2160 - 700, 3840, 700), layout.Window);
        Assert.Equal(taskbar, layout.Taskbar);
    }

    [Fact]
    public void A_strip_the_shell_put_elsewhere_than_right_above_the_taskbar_gives_no_window_over_it()
    {
        // Another bar came between: the strip ends above it, 100 pixels above the taskbar.
        var strip = new PixelRect(0, 1964 - 604, 3840, 604);

        Assert.Null(TaskbarCover.WindowOverStrip(strip, Taskbar200, Monitor200));
        Assert.Null(TaskbarCover.WindowOverStrip(default, Taskbar200, Monitor200));
        Assert.Null(TaskbarCover.WindowOverStrip(new PixelRect(3840, 1460, 1920, 604), Taskbar200, Monitor200));
    }

    [Fact]
    public void Without_a_taskbar_to_cover_the_window_is_the_strip()
    {
        var strip = new PixelRect(0, 1364, 3840, 700);

        Assert.Equal(strip, TaskbarCover.WindowOverStrip(strip, default, Monitor200));
    }

    [Fact]
    public void A_kept_strip_on_another_monitor_does_not_count()
    {
        var strip = new PixelRect(3840, 380, 1920, 700);

        Assert.Null(TaskbarCover.KeptStripBottom(Monitor200, Work200, strip));
        Assert.Equal(2064, TaskbarCover.FreeBottom(Monitor200, Work200, strip));
        Assert.Equal(2064, TaskbarCover.FreeBottom(Monitor200, Work200, default));
    }

    /// <summary>The screens of the other tests, each with a kept strip or none.</summary>
    public static TheoryData<string> Screens => [.. AllScreens().Select(s => s.Name)];

    [Theory]
    [MemberData(nameof(Screens))]
    public void With_the_option_off_the_keyboard_goes_where_it_went_before(string name)
    {
        (_, PixelRect monitor, PixelRect work, PixelRect[] taskbars, PixelRect strip, int height) = AllScreens().Single(s => s.Name == name);
        foreach (bool push in new[] { false, true })
        {
            BottomLayout layout = TaskbarCover.Place(monitor, work, taskbars, height, push, coverTaskbar: false, strip);

            Assert.Equal(Before(monitor, work, strip, height), layout.Window);
            Assert.Equal(push ? height : 0, layout.ReserveHeight);
            Assert.False(layout.CoversTaskbar);
        }
    }

    [Theory]
    [MemberData(nameof(Screens))]
    public void A_keyboard_that_covers_no_taskbar_goes_where_it_went_before(string name)
    {
        (_, PixelRect monitor, PixelRect work, PixelRect[] taskbars, PixelRect strip, int height) = AllScreens().Single(s => s.Name == name);
        foreach (bool push in new[] { false, true })
        {
            BottomLayout layout = TaskbarCover.Place(monitor, work, taskbars, height, push, coverTaskbar: true, strip);
            if (!layout.CoversTaskbar)
            {
                Assert.Equal(Before(monitor, work, strip, height), layout.Window);
                Assert.Equal(push ? height : 0, layout.ReserveHeight);
            }
            else
            {
                // Covering: the same height, lower by the taskbar's height, ending at the bottom of the monitor.
                PixelRect before = Before(monitor, work, strip, height);
                PixelRect window = layout.Window;
                Assert.Equal(before.Y + layout.Taskbar.Height, window.Y);
                Assert.Equal(height, window.Height);
                Assert.Equal(monitor.Bottom, window.Bottom);
                Assert.Equal(push ? Math.Max(0, height - layout.Taskbar.Height) : 0, layout.ReserveHeight);

                // As wide as before, and over the whole taskbar, but not off the monitor.
                Assert.True(window.X <= before.X && window.Right >= before.Right);
                Assert.True(window.X <= Math.Max(layout.Taskbar.X, monitor.X) && window.Right >= Math.Min(layout.Taskbar.Right, monitor.Right));
                Assert.True(window.X >= monitor.X && window.Right <= monitor.Right);
            }
        }
    }

    /// <summary>
    /// Where the keyboard went at the bottom of the screen before the option existed (MainWindow.ApplyPlacement and
    /// TryDock of version 0.2.0): ending at the bottom of a strip the shell still keeps on the monitor, else at the
    /// bottom of the work area, as wide as the work area.
    /// </summary>
    private static PixelRect Before(PixelRect monitor, PixelRect work, PixelRect strip, int height)
    {
        int monitorBottom = monitor.Y + monitor.Height;
        bool onMonitor = !strip.IsEmpty
            && strip.X < monitor.X + monitor.Width && monitor.X < strip.Right
            && strip.Y < monitorBottom && monitor.Y < strip.Bottom;
        int bottom = onMonitor ? Math.Clamp(strip.Bottom, work.Bottom, Math.Max(work.Bottom, monitorBottom)) : work.Bottom;
        return new PixelRect(work.X, bottom - height, work.Width, height);
    }

    private static IEnumerable<(string Name, PixelRect Monitor, PixelRect Work, PixelRect[] Taskbars, PixelRect Strip, int Height)> AllScreens()
    {
        var right = new PixelRect(3840, 0, 1920, 1080);
        yield return ("bottom 200 %", Monitor200, Work200, [Taskbar200], default, Keyboard200);
        yield return ("bottom 100 %", Monitor100, Work100, [Taskbar100], default, Keyboard100);
        yield return ("auto-hidden", Monitor200, Monitor200, [new PixelRect(0, 2158, 3840, 2)], default, Keyboard200);
        yield return ("top edge", Monitor200, new PixelRect(0, 96, 3840, 2064), [new PixelRect(0, 0, 3840, 96)], default, Keyboard200);
        yield return ("left edge", Monitor200, new PixelRect(96, 0, 3744, 2160), [new PixelRect(0, 0, 96, 2160)], default, Keyboard200);
        yield return ("right edge", Monitor200, new PixelRect(0, 0, 3744, 2160), [new PixelRect(3744, 0, 96, 2160)], default, Keyboard200);
        yield return ("no taskbar", Monitor200, Monitor200, [], default, Keyboard200);
        yield return ("second monitor without one", right, right, [Taskbar200], default, Keyboard100);
        yield return ("second monitor with one", right, new PixelRect(3840, 0, 1920, 1032), [Taskbar200, new PixelRect(3840, 1032, 1920, 48)], default, Keyboard100);
        yield return ("appbar above the taskbar", Monitor200, new PixelRect(0, 0, 3840, 1964), [Taskbar200], default, Keyboard200);
        yield return ("appbar below the taskbar", Monitor200, new PixelRect(0, 0, 3840, 1964), [new PixelRect(0, 1964, 3840, 96)], default, Keyboard200);
        yield return ("not taller than the taskbar", Monitor200, Work200, [Taskbar200], default, 80);
        yield return ("docked over the taskbar", Monitor200, new PixelRect(0, 0, 3840, 1460), [Taskbar200], new PixelRect(0, 1460, 3840, 604), Keyboard200);
        yield return ("docked above the taskbar", Monitor200, new PixelRect(0, 0, 3840, 1364), [Taskbar200], new PixelRect(0, 1364, 3840, 700), Keyboard200);
        yield return ("strip on another monitor", Monitor200, Work200, [Taskbar200], new PixelRect(3840, 380, 1920, 700), Keyboard200);
        yield return ("bar on the left edge", Monitor200, new PixelRect(200, 0, 3640, 2064), [Taskbar200], default, Keyboard200);
        yield return ("bar on the right edge", Monitor200, new PixelRect(0, 0, 3640, 2064), [Taskbar200], default, Keyboard200);
    }
}
