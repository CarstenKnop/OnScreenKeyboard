using System.Windows;
using System.Windows.Threading;
using OnScreenKeyboard.FocusTracking;

namespace OnScreenKeyboard.App.Services;

/// <summary>
/// Connects the text-field watcher to the keyboard window: touching a text field in another
/// application opens the keyboard (placed so the field stays visible), and the keyboard that
/// opened by itself closes again when focus leaves text. The watcher reports on background
/// threads; everything is passed on to the UI thread here.
/// </summary>
internal sealed class AutoShow : IDisposable
{
    private readonly TextFocusWatcher _watcher = new();
    private readonly MainWindow _window;
    private readonly AppSettings _settings;
    private readonly Dispatcher _dispatcher;
    private bool _disposed;

    public AutoShow(MainWindow window, AppSettings settings)
    {
        _window = window;
        _settings = settings;
        _dispatcher = window.Dispatcher;

        _watcher.IgnoreWindow(window.Handle);
        ApplySettings();
        _watcher.TextFieldTouched += info => Post(() => _window.OnTextFieldTouched(info.IsPassword, info.IsTerminal, ToRect(info.Bounds), info.WindowHandle, info.TouchTimestamp));
        _watcher.TextFocusGained += info => Post(() => _window.OnTextFocusGained(info.IsPassword, info.IsTerminal, info.FocusTimestamp));

        // Only while a tap must hit the field: a touch that only brought a window forward opens nothing, but
        // an open keyboard still follows its field (to its monitor, pushing its window up, in front), as it
        // did before the option. The watcher raises this once the finger lifted and no other finger is down,
        // so the window is not moved under a finger.
        _watcher.TextFieldBroughtForward += info => Post(() => _window.FollowTouchedField(ToRect(info.Bounds), info.WindowHandle));
        _watcher.TextFocusLost += () => Post(_window.OnTextFocusLost);
        _watcher.TouchedElsewhere += () => Post(_window.OnTouchedElsewhere);
        _watcher.Start();
    }

    /// <summary>Passes the settings the watcher uses on to it; called again after every settings change.</summary>
    public void ApplySettings()
    {
        if (!_disposed)
        {
            // "Only when I tap right on the text field": a tap that only brings a window forward does not count.
            _watcher.TapMustHitField = _settings.AutoShowTapOnFieldOnly;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _watcher.Stop();
        _watcher.Dispose();
    }

    private static Int32Rect? ToRect(ScreenRect? bounds) =>
        bounds is { IsEmpty: false } b ? new Int32Rect(b.X, b.Y, b.Width, b.Height) : null;

    private void Post(Action action)
    {
        if (_disposed || _dispatcher.HasShutdownStarted)
        {
            return;
        }

        _dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
        {
            if (!_disposed)
            {
                action();
            }
        });
    }
}
