using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Threading;
using OnScreenKeyboard.App.Native;
using OnScreenKeyboard.App.Services;
using static OnScreenKeyboard.App.Native.NativeMethods;

namespace OnScreenKeyboard.App;

/// <summary>
/// The application: owns the settings, the keyboard window, the tray icon, the hotkey and the
/// text-field watcher, and makes sure no key stays pressed when the program ends in any way.
/// </summary>
internal sealed class App : Application
{
    /// <summary>Posted by a second copy of the program to the running one: "show the keyboard".</summary>
    private const string ShowMessageName = "OnScreenKeyboard.ShowKeyboard";

    /// <summary>Posted by the setup and the uninstaller before they replace or remove the files: "close" (installer/Shared/Product.cs).</summary>
    private const string ExitMessageName = "OnScreenKeyboard.Exit";
    private const string MessageWindowTitle = "OnScreenKeyboard.Messages";

    private readonly AppOptions _options;
    private readonly InputSender _sender = new();
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private readonly List<DateTime> _recentErrors = [];
    private readonly Dictionary<string, Override> _overrides = new(StringComparer.Ordinal);
    private AppSettings _settings = new();

    // The settings file as last read or written, and the settings as they were then (in the terms of
    // SettingsToSave): what changed here since is saved, everything else keeps what the file has.
    private SettingsFileState? _settingsFile;
    private JsonObject? _savedSettings;

    // Sections shown or hidden on the command line: the floating keyboard's size and place from the file stay.
    private bool _keepSavedFloatingBounds;
    private int[]? _savedFloatingBounds;
    private MainWindow? _window;
    private MessageWindow? _messages;
    private TrayIcon? _tray;
    private GlobalHotKey? _hotKey;
    private string? _registeredHotkey;
    private AutoShow? _autoShow;
    private uint _showMessage;
    private uint _exitMessage;

    /// <summary>True while the message window is told when the session is locked and unlocked.</summary>
    private bool _sessionNotifications;
    private int _cleanedUp;
    private bool _started;

    public App(AppOptions options)
    {
        _options = options;
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
    }

    /// <summary>Asks the copy of the program that is already running to show the keyboard.</summary>
    public static void SignalRunningInstance()
    {
        uint message = RegisterWindowMessageW(ShowMessageName);
        if (message == 0)
        {
            return;
        }

        // The running copy may still be starting (its message window is made last): wait for it a while.
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            nint window = FindWindowW(null, MessageWindowTitle);
            if (window != 0)
            {
                PostMessage(window, (int)message, 0, 0);
                return;
            }

            if (waited.Elapsed > TimeSpan.FromSeconds(10))
            {
                return;
            }

            Thread.Sleep(200);
        }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        AppDomain.CurrentDomain.UnhandledException += OnFatalException;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Cleanup();
        DispatcherUnhandledException += OnDispatcherException;
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            LogError(args.Exception);
            args.SetObserved();
        };

        // A previous copy that crashed may have left Shift or Ctrl down.
        InputSender.ReleaseStuckModifiers();

        _settings = _options.TestMode ? new AppSettings() : AppSettings.Load(AppSettings.DefaultPath, out _settingsFile);
        ApplyCommandLine(_settings);
        if (_options.TestMode)
        {
            // Nothing a test taps may change the user's system: "Start with Windows" stays in memory.
            StartupRegistration.UseTestValue();
        }
        else
        {
            _savedSettings = SettingsToSave().ToJson();
        }

        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/OnScreenKeyboard;component/Themes/Controls.xaml", UriKind.Absolute),
        });
        Theme.Apply(_settings.DarkTheme);

        _window = new MainWindow(_options, _settings, _sender);
        _window.SettingsChanged += OnSettingsChanged;
        _window.ExitRequested += () => Shutdown();

        // However the window gets closed (a test harness, the session ending), the program ends with it.
        _window.Closed += (_, _) => Shutdown();
        _window.Prepare();
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            SaveSettings();
        };

        if (!_options.TestMode)
        {
            StartShellIntegration();
        }

        if (!_options.TestMode || _options.AutoShow)
        {
            StartAutoShow();
        }

        if (_options.ScreenshotPath is { } screenshot)
        {
            _window.ShowKeyboard(automatic: false);
            _window.ApplyStartupPanels();
            _started = true;
            TakeScreenshotAndExit(screenshot);
            return;
        }

        if (_options.TestMode || !_options.StartHidden)
        {
            _window.ShowKeyboard(automatic: false);
            _window.ApplyStartupPanels();
        }

        _started = true;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _saveTimer.Stop();

        // After a failed start the settings may not even have been read: never save then.
        if (_started)
        {
            if (!_options.TestMode)
            {
                SaveSettings();
            }

            _window?.SaveRecords();
        }

        Cleanup();
        base.OnExit(e);
    }

    /// <summary>Command-line options win over saved settings for this session; they are not saved.</summary>
    private void ApplyCommandLine(AppSettings settings)
    {
        if (_options.Layout is { Length: > 0 } layout)
        {
            Use(nameof(AppSettings.Layout), s => s.Layout, (s, v) => s.Layout = v, layout);
        }

        if (_options.Dark is bool dark)
        {
            Use(nameof(AppSettings.DarkTheme), s => s.DarkTheme, (s, v) => s.DarkTheme = v, dark);
        }

        int sectionOverrides = 0;
        foreach ((string name, bool on) in _options.Show.Select(s => (s, true)).Concat(_options.Hide.Select(s => (s, false))))
        {
            switch (name.ToLowerInvariant())
            {
                case "function":
                    Use(nameof(AppSettings.ShowFunctionRow), s => s.ShowFunctionRow, (s, v) => s.ShowFunctionRow = v, on);
                    sectionOverrides++;
                    break;
                case "nav":
                    Use(nameof(AppSettings.ShowNav), s => s.ShowNav, (s, v) => s.ShowNav = v, on);
                    sectionOverrides++;
                    break;
                case "numpad":
                    Use(nameof(AppSettings.ShowNumpad), s => s.ShowNumpad, (s, v) => s.ShowNumpad = v, on);
                    sectionOverrides++;
                    break;
                case "touchpad":
                    Use(nameof(AppSettings.ShowTouchpad), s => s.ShowTouchpad, (s, v) => s.ShowTouchpad = v, on);
                    sectionOverrides++;
                    break;
                case "suggestions":
                    Use(nameof(AppSettings.ShowSuggestions), s => s.ShowSuggestions, (s, v) => s.ShowSuggestions = v, on);
                    sectionOverrides++;
                    break;
            }
        }

        if (sectionOverrides > 0)
        {
            // The floating keyboard's size goes with the sections it shows. While the command line shows
            // other sections than the saved ones, this session's size and place are not saved; the saved
            // ones stay (see SettingsToSave).
            _savedFloatingBounds = settings.FloatingBounds is { } bounds ? [.. bounds] : null;
            _keepSavedFloatingBounds = true;
        }

        settings.Normalize();

        void Use<T>(string setting, Func<AppSettings, T> get, Action<AppSettings, T> set, T value)
            where T : notnull
        {
            // Named twice (--show nav --hide nav): the last one wins, and the value from the file is still the one to keep.
            object saved = _overrides.TryGetValue(setting, out Override? earlier) ? earlier.Saved : get(settings);
            _overrides[setting] = new Override(s => get(s), (s, v) => set(s, (T)v), saved, value);
            set(settings, value);
        }
    }

    /// <summary>Tray icon, hotkey, the message a second copy of the program sends, and the locking of the session.</summary>
    private void StartShellIntegration()
    {
        MainWindow window = _window!;
        _messages = new MessageWindow(MessageWindowTitle);

        _showMessage = RegisterWindowMessageW(ShowMessageName);
        if (_showMessage != 0)
        {
            ChangeWindowMessageFilterEx(_messages.Handle, _showMessage, MSGFLT_ALLOW, 0);
        }

        // Not let through from processes with fewer rights: only the user's own programs may close the keyboard.
        _exitMessage = RegisterWindowMessageW(ExitMessageName);
        _messages.AddHook(OnMessage);

        // The keyboard hides while the session is locked (see MainWindow.OnSessionLocked). Windows itself sends
        // these notifications, so no message filter lets them through: programs with fewer rights than the
        // keyboard cannot fake an unlock.
        _sessionNotifications = WTSRegisterSessionNotification(_messages.Handle, NOTIFY_FOR_THIS_SESSION);

        // Tray and hotkey commands run on their own turn of the dispatcher, never inside another
        // operation: the tray's message is sent, and arrives while the keyboard waits for Explorer (a
        // cross-process call handles incoming sent messages). A hide in the middle of a show would leave
        // the screen space reserved for a keyboard that is gone.
        _tray = new TrayIcon(_messages, () => window.IsKeyboardVisible, () => window.StaysInTray);
        _tray.Command += command => Dispatcher.BeginInvoke(() =>
        {
            switch (command)
            {
                case TrayCommand.Toggle:
                    window.ToggleKeyboard();
                    break;
                case TrayCommand.StayInTray:
                    // Only the setting changes: a keyboard in sight stays (the icon is right there to hide it).
                    window.SetStayInTray(!window.StaysInTray, hide: false);
                    break;
                case TrayCommand.Settings:
                    window.OpenSettings();
                    break;
                case TrayCommand.Exit:
                    Shutdown();
                    break;
            }
        });

        _hotKey = new GlobalHotKey(_messages);
        _hotKey.Pressed += () => Dispatcher.BeginInvoke(window.ToggleKeyboard);
        RegisterHotkey();
    }

    /// <summary>Registers the hotkey of the settings, and says on the settings page when another program has it.</summary>
    private void RegisterHotkey()
    {
        if (_hotKey is not null && _registeredHotkey != _settings.Hotkey)
        {
            _registeredHotkey = _settings.Hotkey;
            bool registered = _hotKey.Register(_settings.Hotkey);
            _window!.HotkeyTaken = !registered && !string.IsNullOrWhiteSpace(_settings.Hotkey);
        }
    }

    private nint OnMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (_showMessage != 0 && message == (int)_showMessage)
        {
            _window?.ShowKeyboard(automatic: false);
            handled = true;
        }
        else if (_exitMessage != 0 && message == (int)_exitMessage)
        {
            // Settings are saved and every key let go on the way out (OnExit).
            handled = true;
            Shutdown();
        }
        else if (message == WM_WTSSESSION_CHANGE)
        {
            // On a turn of the dispatcher of its own, like the tray's commands: never inside another operation.
            switch ((int)wParam)
            {
                case WTS_SESSION_LOCK:
                    Dispatcher.BeginInvoke(() => _window?.OnSessionLocked());
                    break;
                case WTS_SESSION_UNLOCK:
                    Dispatcher.BeginInvoke(() => _window?.OnSessionUnlocked());
                    break;
            }
        }

        return 0;
    }

    /// <summary>Opens the keyboard when a text field is touched (and closes it again when focus leaves text).</summary>
    private void StartAutoShow()
    {
        try
        {
            _autoShow = new AutoShow(_window!, _settings);
            _window!.SeesPasswordFields = true;
        }
        catch (Exception ex)
        {
            // Whatever went wrong (UI Automation, touch input registration), the keyboard still
            // works; it just does not open by itself.
            LogError(ex);
            _autoShow = null;
        }
    }

    private void OnSettingsChanged()
    {
        // The watcher reads its options on its own threads: pass a changed option on at once, in tests too.
        _autoShow?.ApplySettings();
        RegisterHotkey();
        if (_options.TestMode)
        {
            return;
        }

        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SaveSettings()
    {
        try
        {
            // Defaults that stand in for a settings file that could not be read never replace it.
            string path = AppSettings.DefaultPath;
            if (_settings.StandIn && File.Exists(path))
            {
                return;
            }

            JsonObject settings = SettingsToSave().ToJson();
            if (_savedSettings is not null && JsonNode.DeepEquals(settings, _savedSettings))
            {
                // Nothing changed here since the settings were read or last saved: the file stays as it
                // is (the user may have edited it by hand meanwhile, the hotkey for example).
                return;
            }

            if (AppSettings.SaveKeepingOtherChanges(path, settings, _savedSettings, _settingsFile) is { } written)
            {
                // The file is this session's own now.
                _settingsFile = written;
                _savedSettings = settings;
                _settings.StandIn = false;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or NotSupportedException
            or ArgumentException or InvalidOperationException)
        {
            // Whatever is wrong with the file, saving must never take the keyboard down: it is logged,
            // and the next change tries again.
            LogError(ex);
        }
    }

    /// <summary>The settings as they are to be saved: a setting the command line changed keeps its saved value, unless the user changed it since.</summary>
    private AppSettings SettingsToSave()
    {
        AppSettings settings = _settings;
        if (_overrides.Count > 0)
        {
            settings = _settings.Clone();
            foreach (Override o in _overrides.Values.Where(o => Equals(o.Get(settings), o.Value)))
            {
                o.Set(settings, o.Saved);
            }

            if (_keepSavedFloatingBounds && !SameSections(settings, _settings))
            {
                // The floating keyboard's size goes with the sections it shows: a size made for the
                // sections the command line added or took away would not suit the saved ones.
                settings.FloatingBounds = _savedFloatingBounds is { } bounds ? [.. bounds] : null;
            }
        }

        return settings;
    }

    /// <summary>True when both show the same sections (the floating keyboard's size goes with them).</summary>
    private static bool SameSections(AppSettings a, AppSettings b) =>
        a.ShowFunctionRow == b.ShowFunctionRow && a.ShowNav == b.ShowNav && a.ShowNumpad == b.ShowNumpad
        && a.ShowTouchpad == b.ShowTouchpad && a.ShowSuggestions == b.ShowSuggestions;

    private void TakeScreenshotAndExit(string path)
    {
        // Give layout, rendering and the emoji images a moment.
        var timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromMilliseconds(700) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            try
            {
                _window!.SaveScreenshot(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                LogError(ex);
            }

            Shutdown();
        };
        timer.Start();
    }

    /// <summary>
    /// An exception reached the dispatcher. The keyboard lets go of everything and carries on, so
    /// the user keeps a working keyboard; if errors keep coming it gives up and closes. An error
    /// while starting ends the program at once: a keyboard that is half set up and cannot be seen
    /// would only keep the next start from working.
    /// </summary>
    private void OnDispatcherException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogError(e.Exception);
        if (!_started)
        {
            e.Handled = true;
            Cleanup();
            ReportStartupFailure(e.Exception);
            Shutdown(1);
            return;
        }

        DateTime now = DateTime.UtcNow;
        _recentErrors.RemoveAll(t => now - t > TimeSpan.FromSeconds(10));
        _recentErrors.Add(now);
        e.Handled = _recentErrors.Count < 3 && !_options.TestMode;
        if (e.Handled)
        {
            // Carry on in the same place, holding nothing: every key, finger and button let go.
            _window?.RecoverAfterError();
        }
        else
        {
            Cleanup();
        }
    }

    private void ReportStartupFailure(Exception ex)
    {
        if (_options.TestMode)
        {
            return;
        }

        try
        {
            MessageBox.Show(
                $"The on-screen keyboard could not start.{Environment.NewLine}{Environment.NewLine}{ex.Message}{Environment.NewLine}{Environment.NewLine}Details: {ErrorLogPath()}",
                "On-Screen Keyboard",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        catch (Exception)
        {
            // Nothing more can be done; the error is in the log.
        }
    }

    private void OnFatalException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            LogError(ex);
        }

        Cleanup();
    }

    /// <summary>
    /// Lets go of every key and button, gives the screen space back and moves a window that was
    /// pushed up back down. Safe to call more than once, from any thread.
    /// </summary>
    private void Cleanup()
    {
        if (Interlocked.Exchange(ref _cleanedUp, 1) != 0)
        {
            return;
        }

        try
        {
            _window?.EmergencyCleanup();
            _sender.ReleaseEverything();
        }
        catch (Exception)
        {
            // Nothing more can be done while the process ends.
        }

        if (Dispatcher.CheckAccess())
        {
            _autoShow?.Dispose();
            _hotKey?.Dispose();
            _tray?.Dispose();
            if (_sessionNotifications && _messages is not null)
            {
                WTSUnRegisterSessionNotification(_messages.Handle);
                _sessionNotifications = false;
            }

            _messages?.Dispose();
        }

        InputLanguage.UnloadLoaded();
    }

    private void LogError(Exception ex)
    {
        try
        {
            string path = ErrorLogPath();
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
            File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (Exception)
        {
            // Logging must never cause a second failure.
        }
    }

    private string ErrorLogPath()
    {
        string folder = _options.DumpStatePath is { } dump
            ? Path.GetDirectoryName(Path.GetFullPath(dump)) ?? "."
            : Path.GetDirectoryName(AppSettings.DefaultPath) ?? ".";
        return Path.Combine(folder, "errors.log");
    }

    /// <summary>A setting the command line changed for this session, with the value it had in the file.</summary>
    private sealed record Override(Func<AppSettings, object> Get, Action<AppSettings, object> Set, object Saved, object Value);
}
