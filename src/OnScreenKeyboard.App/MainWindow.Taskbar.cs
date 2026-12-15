using System.Windows;
using System.Windows.Threading;
using OnScreenKeyboard.App.Native;
using OnScreenKeyboard.Docking;
using static OnScreenKeyboard.App.Native.NativeMethods;

namespace OnScreenKeyboard.App;

/// <summary>
/// "Cover the taskbar" (setting <see cref="AppSettings.CoverTaskbar"/>): at the bottom of the screen the keyboard
/// reaches down over the taskbar of its monitor while it is open, so it sits lower and leaves more room above it.
/// "Push up" then reserves only the part of the keyboard above the taskbar. The geometry is in
/// <see cref="TaskbarCover"/>.
/// </summary>
/// <remarks>
/// No Windows setting changes, and the taskbar is never moved, hidden or re-ordered: it is only looked at. When
/// the keyboard hides, the taskbar is there as before, and there is nothing to put back after a crash.
/// </remarks>
internal sealed partial class MainWindow
{
    /// <summary>The window classes of the taskbar: on the main monitor, and on each of the others.</summary>
    private static readonly string[] TaskbarClasses = ["Shell_TrayWnd", "Shell_SecondaryTrayWnd"];

    /// <summary>More taskbar windows of one class than any PC has: the search stops there.</summary>
    private const int MaxTaskbarsPerClass = 32;

    /// <summary>
    /// The waits before the keyboard comes in front of the taskbar again after the foreground changed (see
    /// <see cref="OnForegroundChangedForCover"/>), each counted from the one before: Explorer raises the taskbar a
    /// little after that change (30 to 60 milliseconds later on the PC this was made on). So once 100 milliseconds
    /// after the change, and once more 400 milliseconds after it.
    /// </summary>
    private static readonly TimeSpan[] CoverRaiseWaits = [TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(300)];

    /// <summary>Brings the keyboard in front of the taskbar again a moment after the foreground changed (see <see cref="CoverRaiseWaits"/>).</summary>
    private readonly DispatcherTimer _coverRaiseTimer = new();

    /// <summary>How many of <see cref="CoverRaiseWaits"/> have passed since the foreground changed last.</summary>
    private int _coverRaises;

    /// <summary>The taskbar the keyboard lies over now; empty when it covers none.</summary>
    private PixelRect _coveredTaskbar;

    /// <summary>The taskbar the dock found right below its strip when it last asked the shell (see <see cref="ReachBelowStrip"/>).</summary>
    private PixelRect _taskbarBelowStrip;

    /// <summary>Hooks up what keeps the keyboard in front of the taskbar it covers. Called once the window exists.</summary>
    private void InitializeTaskbarCover()
    {
        if (_foreground is not null)
        {
            // The taskbar comes in front of the keyboard when Explorer raises it: see OnForegroundChangedForCover.
            _foreground.Changed += _ => OnForegroundChangedForCover();
        }

        _coverRaiseTimer.Tick += (_, _) =>
        {
            KeepInFrontOfTaskbar();
            _coverRaises++;
            if (_coverRaises < CoverRaiseWaits.Length)
            {
                _coverRaiseTimer.Interval = CoverRaiseWaits[_coverRaises];
            }
            else
            {
                _coverRaiseTimer.Stop();
            }
        };
    }

    /// <summary>
    /// Where the keyboard of <paramref name="height"/> pixels goes at the bottom of <paramref name="screen"/> in the
    /// current placement, and how much of it "Push up" reserves (see <see cref="TaskbarCover.Place"/>).
    /// </summary>
    /// <param name="screen">The keyboard's monitor.</param>
    /// <param name="height">The keyboard's height (see <see cref="BottomHeight"/>).</param>
    /// <param name="keptStrip">A strip the shell may still keep reserved (see <see cref="ApplyPlacement"/>).</param>
    private BottomLayout PlanBottom(ScreenInfo screen, int height, PixelRect keptStrip)
    {
        bool cover = _settings.CoverTaskbar;
        return TaskbarCover.Place(
            ToPixelRect(screen.Monitor),
            ToPixelRect(screen.Work),
            cover ? FindTaskbars() : [],
            height,
            reserve: _placement == Placement.Push,
            cover,
            keptStrip);
    }

    /// <summary>
    /// For the dock (see <see cref="AppBarDock.ReachBeyondStrip"/>): how far the keyboard reaches below a strip that
    /// the shell offers to end at <paramref name="stripBottom"/>. That is the height of the taskbar right below it
    /// when the keyboard may cover that taskbar, else 0. Asked while the dock talks to the shell, so a single
    /// negotiation reserves the right part, also when the taskbar has just changed (it hides by itself now, say).
    /// Only reads.
    /// </summary>
    private int ReachBelowStrip(int stripBottom)
    {
        _taskbarBelowStrip = CoverableBelow(stripBottom);
        return _taskbarBelowStrip.Height;
    }

    /// <summary>The taskbar right below a strip that ends at <paramref name="stripBottom"/>, if the keyboard may cover it; else empty.</summary>
    private PixelRect CoverableBelow(int stripBottom)
    {
        if (!_settings.CoverTaskbar)
        {
            return default;
        }

        ScreenInfo screen = WindowInterop.GetScreen(_hwnd);
        return TaskbarCover.FindCoverable(ToPixelRect(screen.Monitor), stripBottom, FindTaskbars());
    }

    /// <summary>
    /// The window of the docked keyboard over <paramref name="strip"/>, the strip the shell granted: down over the
    /// taskbar right below it when the dock reserved only the part above that taskbar (see
    /// <see cref="TaskbarCover.Docked"/>). Notes the taskbar it covers.
    /// </summary>
    private PixelRect DockedWindow(PixelRect strip)
    {
        BottomLayout docked = TaskbarCover.Docked(
            strip,
            _dock?.Reach ?? 0,
            _taskbarBelowStrip,
            ToPixelRect(WindowInterop.GetScreen(_hwnd).Monitor));
        _coveredTaskbar = docked.Taskbar;
        return docked.Window;
    }

    /// <summary>
    /// The rectangles of the visible taskbars on all monitors. Only reads: FindWindowEx and GetWindowRect, which
    /// send nothing to Explorer, so a busy Explorer cannot hold the keyboard up.
    /// </summary>
    private static List<PixelRect> FindTaskbars()
    {
        var found = new List<PixelRect>();
        foreach (string className in TaskbarClasses)
        {
            nint window = 0;
            for (int i = 0; i < MaxTaskbarsPerClass; i++)
            {
                window = FindWindowExW(0, window, className, null);
                if (window == 0)
                {
                    break;
                }

                if (IsWindowVisible(window) && GetWindowRect(window, out RECT r) && r.Width > 0 && r.Height > 0)
                {
                    found.Add(new PixelRect(r.Left, r.Top, r.Width, r.Height));
                }
            }
        }

        return found;
    }

    /// <summary>
    /// The foreground changed: while the keyboard covers a taskbar, it comes in front of it again (see
    /// <see cref="KeepInFrontOfTaskbar"/>), now and twice more a moment later. Explorer raises the taskbar when it
    /// is activated, but only some tens of milliseconds after the change, and also when Start or a flyout of the
    /// taskbar opens, which never makes the taskbar the foreground window. So any change counts, and the keyboard
    /// also comes back in front once Start or the flyout has closed again.
    /// </summary>
    private void OnForegroundChangedForCover()
    {
        if (_coveredTaskbar.IsEmpty || ProcessIntegrity.HasUiAccess)
        {
            return;
        }

        KeepInFrontOfTaskbar();
        _coverRaiseTimer.Stop();
        _coverRaises = 0;
        _coverRaiseTimer.Interval = CoverRaiseWaits[0];
        _coverRaiseTimer.Start();
    }

    /// <summary>
    /// Keeps the keyboard in front of the taskbar it covers. The installed keyboard (UI access) is in a band of the
    /// z-order above the taskbar anyway. Any other copy is put back to the top of the topmost windows: the taskbar
    /// is topmost too, and comes in front when it is activated or created anew. Never activates the keyboard, and
    /// leaves one that stepped back behind a full-screen application where it is.
    /// </summary>
    private void KeepInFrontOfTaskbar()
    {
        if (_hwnd == 0 || !_shown || _steppedBack || _coveredTaskbar.IsEmpty || ProcessIntegrity.HasUiAccess)
        {
            return;
        }

        SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOACTIVATE | SWP_NOMOVE | SWP_NOSIZE);
    }

    /// <summary>The same rectangle as the docking library's type.</summary>
    private static PixelRect ToPixelRect(Int32Rect r) => new(r.X, r.Y, r.Width, r.Height);
}
