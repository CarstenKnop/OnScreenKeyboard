using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using OnScreenKeyboard.App.Native;
using OnScreenKeyboard.App.Services;
using OnScreenKeyboard.App.Views;
using OnScreenKeyboard.Core.Engine;
using OnScreenKeyboard.Core.Layout;

namespace OnScreenKeyboard.App;

/// <summary>
/// The keyboard window. It never takes keyboard focus (so typing goes to the application behind
/// it), stays on top, and can float, lie over the bottom of the screen or reserve the bottom of
/// the screen. This file builds the window; the other parts of the class handle placement,
/// input and the test-state dump.
/// </summary>
internal sealed partial class MainWindow : Window
{
    private const double ToolbarHeight = 44;
    private const double SuggestionRowHeight = 46;
    private const double FooterHeight = 22;

    /// <summary>From this window width (in DIPs) the suggestions sit inside the toolbar instead of on their own row.</summary>
    private const double WideLayoutWidth = 1480;

    private readonly AppOptions _options;
    private readonly AppSettings _settings;
    private readonly InputSender _sender;
    private readonly KeyboardEngine _engine;
    private readonly TypingTracker _tracker = new();
    private readonly IReadOnlyList<KeyboardLayout> _layouts;
    private readonly Dictionary<string, FrameworkElement> _controls = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ToggleButton> _layoutButtons = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ToggleButton> _dictionaryButtons = new(StringComparer.Ordinal);
    private readonly StackPanel _dictionaryGroup = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 0, 0) };
    private readonly TextBlock _dictionaryIcon = Ui.Icon(Ui.GlyphDictionary, 16);

    private readonly Border _chrome = new() { BorderThickness = new Thickness(1) };
    private readonly Grid _toolbar = new() { Height = ToolbarHeight, Background = Brushes.Transparent };
    private readonly StackPanel _toolbarLeft = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
    private readonly StackPanel _toolbarRight = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
    private readonly DockPanel _toolbarMiddle = new() { LastChildFill = true, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _toolbarSuggestions = new() { Margin = new Thickness(12, 0, 12, 0) };
    private readonly Border _rowSuggestions = new() { Height = SuggestionRowHeight, Padding = new Thickness(6, 0, 6, 4), Visibility = Visibility.Collapsed };
    private readonly Grid _content = new();
    private readonly Grid _keysHost = new() { Margin = new Thickness(4, 0, 4, 4) };
    private readonly Border _panelHost = new() { Visibility = Visibility.Collapsed };
    private readonly Border _touchpadHost = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 4, 4) };
    private readonly Grid _footer = new() { Height = FooterHeight, Background = Brushes.Transparent, Visibility = Visibility.Collapsed };
    private readonly KeyboardView _keys = new();
    private readonly SuggestionBar _suggestions = new();
    private readonly TextBlock _badge;
    private readonly TextBlock _grip;
    private readonly TextBlock _placementLabel;
    private ToggleButton _functionToggle = null!;
    private ToggleButton _navToggle = null!;
    private ToggleButton _numpadToggle = null!;
    private ToggleButton _emojiToggle = null!;
    private ToggleButton _clipboardToggle = null!;
    private ToggleButton _touchpadToggle = null!;
    private ToggleButton _settingsToggle = null!;
    private ToggleButton _trayToggle = null!;
    private ToggleButton _editorToggle = null!;

    /// <summary>Toolbar buttons that make room on a narrow keyboard, the first to go first (see <see cref="FitToolbar"/>).</summary>
    private FrameworkElement[] _collapsible = [];

    private EmojiPanel? _emojiPanel;
    private TouchpadPanel? _touchpadPanel;

    /// <summary>The last moments of the mouse pad, for the report (see <see cref="SavePadReport"/>).</summary>
    private readonly PadTrace _padTrace = new();
    private string _padReportNote = "";
    private SettingsPanel? _settingsPanel;
    private KeyboardLayout _layout;
    private ActivePanel _panel = ActivePanel.Keys;
    private nint _hwnd;

    public MainWindow(AppOptions options, AppSettings settings, InputSender sender)
    {
        _options = options;
        _settings = settings;
        _sender = sender;
        _engine = new KeyboardEngine(new EngineSink(this)) { StickyModifiers = settings.StickyModifiers };

        // Before anything can be touched: the keys and buttons ask it about every mouse click.
        MouseOrigin.Watch();
        MouseOrigin.Noted = OnMouseButtonNoted;

        _layouts = [.. LayoutLoader.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "Layouts")).Select(CompactArrows.Apply)];
        if (_layouts.Count == 0)
        {
            throw new LayoutFormatException("No keyboard layout files were found in the Layouts folder.");
        }

        _layout = _layouts.FirstOrDefault(l => string.Equals(l.Id, settings.Layout, StringComparison.OrdinalIgnoreCase))
            ?? _layouts.FirstOrDefault(l => l.Id == "da-DK")
            ?? _layouts[0];

        Title = "On-Screen Keyboard";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        FontFamily = Ui.TextFont;
        SetResourceReference(BackgroundProperty, Theme.WindowBg);
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

        // The warning sits in the toolbar's flexible middle: on a narrow keyboard it is shortened, never the buttons.
        _badge = Ui.Text("", 12.5, Theme.Warn, FontWeights.SemiBold);
        _badge.Margin = new Thickness(10, 0, 0, 0);
        _badge.TextWrapping = TextWrapping.NoWrap;
        _badge.TextTrimming = TextTrimming.CharacterEllipsis;
        _badge.Visibility = Visibility.Collapsed;

        _grip = Ui.Icon(Ui.GlyphMove, 16);
        _grip.Margin = new Thickness(6, 0, 8, 0);
        _grip.SetResourceReference(TextBlock.ForegroundProperty, Theme.KeyTextDim);

        _placementLabel = new TextBlock { IsHitTestVisible = false };

        BuildWindow();

        _keys.ShowFunctionRow = settings.ShowFunctionRow;
        _keys.ShowNav = settings.ShowNav;
        _keys.ShowNumpad = settings.ShowNumpad;
        _keys.SetLayout(_layout, _engine);
        _keys.KeysArranged += RequestStateDump;

        _engine.StateChanged += RequestStateDump;
        _engine.StateChanged += UpdateSuggestionBar;
        _engine.RepeatKeyChanged += OnRepeatKeyChanged;
        _engine.KeyTyped += OnKeyTyped;

        _tracker.Enabled = settings.ShowSuggestions;
        _tracker.SuggestionsChanged += OnSuggestionsChanged;
        _suggestions.Picked += AcceptSuggestion;
        LoadDictionary();

        InitializeInput();
        SizeChanged += (_, _) => OnWindowSizeChanged();
        Closed += (_, _) => OnWindowClosed();

        if (settings.ShowTouchpad)
        {
            ShowTouchpad(true);
        }

        UpdateToolbar();
    }

    private enum ActivePanel
    {
        Keys,
        Emoji,
        Clipboard,
        Settings,
        Heatmap,
    }

    /// <summary>Raised after the user changed a setting (the app saves and reacts).</summary>
    public event Action? SettingsChanged;

    /// <summary>Raised when the user asks to close the program.</summary>
    public event Action? ExitRequested;

    /// <summary>Set by the app when another program has the hotkey.</summary>
    public bool HotkeyTaken { get; set; }

    /// <summary>The native handle; valid after <see cref="Prepare"/>.</summary>
    public nint Handle => _hwnd;

    /// <summary>Creates the native window without showing it.</summary>
    public void Prepare()
    {
        if (_hwnd == 0)
        {
            new WindowInteropHelper(this).EnsureHandle();
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var helper = new WindowInteropHelper(this);
        _hwnd = helper.Handle;
        WindowInterop.MakeNoActivate(_hwnd);
        WindowInterop.DisableTouchFeedback(_hwnd);
        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
        NativeMethods.AddClipboardFormatListener(_hwnd);
        InitializePlacement();
    }

    private void BuildWindow()
    {
        _chrome.SetResourceReference(Border.BackgroundProperty, Theme.WindowBg);
        _chrome.SetResourceReference(Border.BorderBrushProperty, Theme.WindowBorder);
        Content = _chrome;

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _chrome.Child = root;

        BuildToolbar();
        root.Children.Add(_toolbar);

        Grid.SetRow(_rowSuggestions, 1);
        root.Children.Add(_rowSuggestions);

        _content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetRow(_content, 2);
        root.Children.Add(_content);

        _keysHost.Children.Add(_keys);
        _keysHost.SizeChanged += (_, _) => UpdateKeyWidth();
        _panelHost.SetResourceReference(Border.BackgroundProperty, Theme.WindowBg);
        _keysHost.Children.Add(_panelHost);
        _content.Children.Add(_keysHost);

        Grid.SetColumn(_touchpadHost, 1);
        _content.Children.Add(_touchpadHost);

        // Floating only: a strip along the bottom to grab for moving, with the resize corner at its right end.
        var resize = new Border
        {
            Width = 64,
            Background = Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Right,
            Child = Ui.Icon(Ui.GlyphResize, 13),
        };
        ((TextBlock)resize.Child).SetResourceReference(TextBlock.ForegroundProperty, Theme.KeyTextDim);
        _footer.Children.Add(resize);
        Grid.SetRow(_footer, 3);
        root.Children.Add(_footer);

        AttachResizeDrag(resize);
    }

    private void BuildToolbar()
    {
        _toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        StackPanel left = _toolbarLeft;
        left.Children.Add(_grip);
        foreach (KeyboardLayout layout in _layouts)
        {
            KeyboardLayout target = layout;
            ToggleButton button = Ui.Toggle(layout.ShortName, _ => SelectLayout(target));
            _layoutButtons[layout.Id] = button;
            _controls["layout:" + layout.Id] = button;
            left.Children.Add(button);
        }

        // The same languages once more, for the dictionary: writing English on Danish keys, say.
        _dictionaryIcon.Margin = new Thickness(0, 0, 6, 0);
        _dictionaryGroup.ToolTip = "Language of the word suggestions";
        _dictionaryGroup.Children.Add(_dictionaryIcon);
        foreach (KeyboardLayout layout in _layouts)
        {
            KeyboardLayout target = layout;
            ToggleButton button = Ui.Toggle(layout.ShortName, _ => SelectDictionary(target));
            button.MinWidth = 38;
            button.Padding = new Thickness(6, 0, 6, 0);
            System.Windows.Automation.AutomationProperties.SetName(button, "Dictionary " + layout.Name);
            _dictionaryButtons[layout.Id] = button;
            _controls["dictionary:" + layout.Id] = button;
            _dictionaryGroup.Children.Add(button);
        }

        left.Children.Add(_dictionaryGroup);
        _toolbar.Children.Add(left);

        DockPanel.SetDock(_badge, Dock.Left);
        _toolbarMiddle.Children.Add(_badge);
        _toolbarMiddle.Children.Add(_toolbarSuggestions);
        Grid.SetColumn(_toolbarMiddle, 1);
        _toolbar.Children.Add(_toolbarMiddle);

        StackPanel right = _toolbarRight;
        Grid.SetColumn(right, 2);
        _toolbar.Children.Add(right);

        _editorToggle = AddToggle(right, "toggle:editor", Ui.Icon(Ui.GlyphEdit, 17), _ => AfterTouch(ToggleEditor));
        _editorToggle.ToolTip = "Write in a text editor first, then send";
        System.Windows.Automation.AutomationProperties.SetName(_editorToggle, "Text editor");

        // The sections change the size of a floating keyboard, the placement button moves it and the close
        // button hides it: after a tap with a finger they wait until Windows is done with it (AfterTouch).
        _functionToggle = AddToggle(right, "toggle:function", "F1-12", on =>
        {
            _settings.ShowFunctionRow = on;
            AfterTouch(ApplySettings);
        });
        _navToggle = AddToggle(right, "toggle:nav", "Nav", on =>
        {
            _settings.ShowNav = on;
            AfterTouch(ApplySettings);
        });
        _numpadToggle = AddToggle(right, "toggle:numpad", "123", on =>
        {
            _settings.ShowNumpad = on;
            AfterTouch(ApplySettings);
        });
        _emojiToggle = AddToggle(right, "toggle:emoji", Ui.Icon(Ui.GlyphEmoji, 18), on => ShowPanel(on ? ActivePanel.Emoji : ActivePanel.Keys));
        _clipboardToggle = AddToggle(right, "toggle:clipboard", Ui.Icon(Ui.GlyphClipboard, 17), on => ShowPanel(on ? ActivePanel.Clipboard : ActivePanel.Keys));
        _clipboardToggle.ToolTip = "Paste a text copied lately, or one you keep";
        System.Windows.Automation.AutomationProperties.SetName(_clipboardToggle, "Clipboard");
        _touchpadToggle = AddToggle(right, "toggle:touchpad", Ui.Icon(Ui.GlyphMouse, 18), on =>
        {
            _settings.ShowTouchpad = on;
            AfterTouch(ApplySettings);
        });

        Button placement = Ui.Button(_placementLabel, () => AfterTouch(CyclePlacement));
        placement.MinWidth = 84;
        placement.SetResourceReference(Control.BorderBrushProperty, Theme.KeyBorder);
        _controls["placement"] = placement;
        right.Children.Add(placement);

        Button theme = Ui.Button(Ui.Icon(Ui.GlyphTheme, 17), () =>
        {
            _settings.DarkTheme = !_settings.DarkTheme;
            AfterTouch(ApplySettings);
        });
        _controls["toggle:theme"] = theme;
        right.Children.Add(theme);

        _settingsToggle = AddToggle(right, "toggle:settings", Ui.Icon(Ui.GlyphSettings, 17), on => ShowPanel(on ? ActivePanel.Settings : ActivePanel.Keys));

        // "Stay in the tray": on, the keyboard goes to the tray at once and no longer opens by itself.
        _trayToggle = AddToggle(right, "toggle:tray", "Tray", on => AfterTouch(() => SetStayInTray(on, hide: on)));

        Button close = Ui.Button(Ui.Icon(Ui.GlyphClose, 14), () => AfterTouch(OnCloseButton));
        _controls["close"] = close;
        right.Children.Add(close);

        // On a keyboard too narrow for every button (a portrait screen) these make room, the first
        // first. The settings page has all of them but the last three; the layouts, settings and close stay.
        _collapsible = [theme, _trayToggle, _dictionaryGroup, placement, _navToggle, _functionToggle, _numpadToggle, _touchpadToggle, _clipboardToggle, _emojiToggle, _editorToggle];
        _toolbar.SizeChanged += (_, _) => FitToolbar();

        AttachMoveDrag();
    }

    /// <summary>Hides toolbar buttons (see <see cref="_collapsible"/>) until the rest fits the toolbar, and shows them again when there is room.</summary>
    private void FitToolbar()
    {
        double available = _toolbar.ActualWidth;
        if (available <= 0)
        {
            return;
        }

        (double needed, double[] widths) = MeasureToolbar(withGrip: _grip.Visibility == Visibility.Visible);
        for (int i = 0; i < _collapsible.Length; i++)
        {
            bool unused = ReferenceEquals(_collapsible[i], _dictionaryGroup) && !_settings.ShowSuggestions;
            bool hide = unused || needed > available;
            if (hide && !unused)
            {
                needed -= widths[i];
            }

            Visibility wanted = hide ? Visibility.Collapsed : Visibility.Visible;
            if (_collapsible[i].Visibility != wanted)
            {
                _collapsible[i].Visibility = wanted;
            }
        }
    }

    /// <summary>
    /// The width the toolbar needs with every button shown (DIP, inside the window's border, with a little
    /// room for the middle), and the width each button of <see cref="_collapsible"/> takes of it. Measured
    /// with all of them shown: a collapsed element reports no size at all.
    /// </summary>
    private (double Width, double[] ButtonWidths) MeasureToolbar(bool withGrip)
    {
        Visibility[] before = [.. _collapsible.Select(b => b.Visibility)];
        Visibility gripBefore = _grip.Visibility;
        foreach (FrameworkElement button in _collapsible)
        {
            button.Visibility = Visibility.Visible;
        }

        _grip.Visibility = withGrip ? Visibility.Visible : Visibility.Collapsed;

        var unlimited = new Size(double.PositiveInfinity, ToolbarHeight);
        _toolbarLeft.Measure(unlimited);
        _toolbarRight.Measure(unlimited);
        double width = _toolbarLeft.DesiredSize.Width + _toolbarRight.DesiredSize.Width + 24;
        double[] widths = [.. _collapsible.Select(b => b.DesiredSize.Width)];
        if (!_settings.ShowSuggestions)
        {
            // Without suggestions there is nothing to choose a dictionary for.
            width -= _dictionaryGroup.DesiredSize.Width;
        }

        for (int i = 0; i < _collapsible.Length; i++)
        {
            _collapsible[i].Visibility = before[i];
        }

        _grip.Visibility = gripBefore;
        return (width, widths);
    }

    private ToggleButton AddToggle(Panel parent, string id, object content, Action<bool> changed)
    {
        ToggleButton toggle = Ui.Toggle(content, changed);
        _controls[id] = toggle;
        parent.Children.Add(toggle);
        return toggle;
    }

    /// <summary>
    /// The narrowest the floating keyboard may get, in DIP: every button of the toolbar must fit
    /// (the warning and the suggestions in the middle make do with what is left), except the dictionary's.
    /// </summary>
    /// <remarks>
    /// The floating keyboard always shows its grip, also when it is only about to float. Plus 3 for the
    /// window's border: 1 DIP a side, which layout rounding makes up to 1.5 DIP (2 pixels at 150 %).
    /// </remarks>
    private double MinFloatingWidthDip()
    {
        (double width, double[] widths) = MeasureToolbar(withGrip: true);
        double optional = _settings.ShowSuggestions ? widths[Array.IndexOf(_collapsible, _dictionaryGroup)] : 0;
        return Math.Max(MinFloatingWidthBaseDip, Math.Ceiling(width - optional + 3));
    }

    /// <summary>A finger swiping at the edge of a page must not move the whole window (WPF's default).</summary>
    protected override void OnManipulationBoundaryFeedback(System.Windows.Input.ManipulationBoundaryFeedbackEventArgs e) => e.Handled = true;

    /// <summary>Makes the toolbar show the real state; the buttons never decide their own state.</summary>
    private void UpdateToolbar()
    {
        foreach ((string id, ToggleButton button) in _layoutButtons)
        {
            button.IsChecked = id == _layout.Id;
        }

        string dictionary = DictionaryLayout.Id;
        foreach ((string id, ToggleButton button) in _dictionaryButtons)
        {
            button.IsChecked = id == dictionary;
        }

        // The book lights up while the dictionary is not the one of the keys.
        _dictionaryIcon.SetResourceReference(TextBlock.ForegroundProperty, dictionary == _layout.Id ? Theme.KeyTextDim : Theme.Accent);
        _editorToggle.IsChecked = _editor is { IsVisible: true };

        _functionToggle.IsChecked = _settings.ShowFunctionRow;
        _navToggle.IsChecked = _settings.ShowNav;
        _numpadToggle.IsChecked = _settings.ShowNumpad;
        _emojiToggle.IsChecked = _panel == ActivePanel.Emoji;
        _clipboardToggle.IsChecked = _panel == ActivePanel.Clipboard;
        _touchpadToggle.IsChecked = _settings.ShowTouchpad;
        _settingsToggle.IsChecked = _panel is ActivePanel.Settings or ActivePanel.Heatmap;
        _trayToggle.IsChecked = StaysInTray;
        _placementLabel.Text = _placement switch
        {
            Placement.Overlay => "On top",
            Placement.Push => "Push up",
            _ => "Floating",
        };

        bool floating = _placement == Placement.Floating;
        _grip.Visibility = floating ? Visibility.Visible : Visibility.Collapsed;
        _footer.Visibility = floating ? Visibility.Visible : Visibility.Collapsed;

        // The grip takes room too.
        FitToolbar();
    }

    /// <summary>Switches between the keys, the emoji picker and the settings page.</summary>
    private void ShowPanel(ActivePanel panel)
    {
        if (panel == _panel)
        {
            UpdateToolbar();
            return;
        }

        // The keys are about to disappear under whatever finger is on them.
        ReleaseAllInput();

        // The panel is built first: if that fails, the keyboard stays on the page it was on.
        switch (panel)
        {
            case ActivePanel.Emoji:
                if (_emojiPanel is null)
                {
                    var emojiPanel = new EmojiPanel(EmojiCatalog.Load(Path.Combine(AppContext.BaseDirectory, "Assets", "emoji.json")), _settings);
                    emojiPanel.EmojiPicked += OnEmojiPicked;
                    emojiPanel.KeyPressed += OnPanelKeyPressed;
                    emojiPanel.KeyReleased += OnPanelKeyReleased;
                    emojiPanel.SettingsTouched += () => SettingsChanged?.Invoke();
                    emojiPanel.LayoutUpdated += (_, _) => RequestStateDumpIfEmoji();
                    emojiPanel.Scrolled += RequestStateDump;
                    _emojiPanel = emojiPanel;
                }

                _panelHost.Child = _emojiPanel;
                break;

            case ActivePanel.Clipboard:
                if (_clipboardPanel is null)
                {
                    _clipboardPanel = new ClipboardPanel(_clipboard, () => _settings.RememberClipboard);
                    _clipboardPanel.PasteRequested += PasteClip;
                }

                _panelHost.Child = _clipboardPanel;
                break;

            case ActivePanel.Settings:
                if (_settingsPanel is null)
                {
                    _settingsPanel = new SettingsPanel(_settings, new SettingsActions(
                        Apply: () => AfterTouch(ApplySettings),
                        Exit: () => AfterTouch(() => ExitRequested?.Invoke()),
                        ShowHeatmap: () => ShowPanel(ActivePanel.Heatmap),
                        ClearHeatmap: ClearHeatmap,
                        ForgetWords: ForgetWords,
                        HotkeyTaken: () => HotkeyTaken,
                        PadNote: () => string.Join(
                            "\n",
                            new[]
                            {
                                _touchpadPanel is { ByWindows: true, Engine: "own" }
                                    ? "Windows did not take the keyboard's touchpad on this PC: the keyboard moves the pointer itself."
                                    : "",
                                _padReportNote,
                            }.Where(line => line.Length > 0)),
                        SavePadReport: () =>
                        {
                            _padReportNote = SavePadReport();
                            _settingsPanel?.Refresh();
                        },
                        Languages: [.. _layouts.Select(l => (l.Name, l.Id))]));
                    _settingsPanel.Scrolled += RequestStateDump;
                    _settingsPanel.PlacementPicked += forAutomatic => _placementPicked = forAutomatic;
                }

                _settingsPanel.Refresh();
                _panelHost.Child = _settingsPanel;
                break;

            case ActivePanel.Heatmap:
                _heatmapView ??= new HeatmapView(_heatmap, () => ShowPanel(ActivePanel.Settings), ClearHeatmap, SaveHeatmapPicture);
                _heatmapView.Show(_layout, _settings, _keys.BottomExtension);
                _panelHost.Child = _heatmapView;
                break;

            default:
                _panelHost.Child = null;
                break;
        }

        _panel = panel;
        bool keys = panel == ActivePanel.Keys;
        _panelHost.Visibility = keys ? Visibility.Collapsed : Visibility.Visible;
        _keys.Visibility = keys ? Visibility.Visible : Visibility.Hidden;
        UpdateToolbar();
        RequestStateDump();
    }

    private void ShowTouchpad(bool show)
    {
        if (show && _touchpadPanel is null)
        {
            _touchpadPanel = new TouchpadPanel(_sender, () => WindowInterop.GetBounds(_hwnd), _padTrace)
            {
                Speed = _settings.PointerSpeed,
                ByWindows = _options.TouchpadByWindows ?? _settings.TouchpadByWindows,
            };
            _touchpadPanel.Clicked += _tracker.StartAfresh;
            _touchpadPanel.EngineChanged += () =>
            {
                RequestStateDump();
                _settingsPanel?.Refresh();
            };
            _touchpadHost.Child = _touchpadPanel;
            _controls["touchpad:surface"] = _touchpadPanel.Surface;
            _controls["touchpad:left"] = _touchpadPanel.LeftButton;
            _controls["touchpad:right"] = _touchpadPanel.RightButton;
        }

        if (!show)
        {
            _touchpadPanel?.Cancel();
        }

        _touchpadHost.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        UpdateTouchpadWidth();
    }

    private void UpdateTouchpadWidth()
    {
        if (_touchpadHost.Visibility == Visibility.Visible && ActualWidth > 0)
        {
            double height = Math.Max(_content.ActualHeight, 120);
            _touchpadHost.Width = Math.Clamp(height * TouchpadAspect, 170, Math.Max(170, ActualWidth * 0.3));
        }
    }

    /// <summary>Puts the suggestion bar inside the toolbar on a wide keyboard and on its own row on a narrow one.</summary>
    private void UpdateBars()
    {
        bool show = _settings.ShowSuggestions;
        bool wide = ActualWidth >= WideLayoutWidth;
        Border? host = !show ? null : wide ? _toolbarSuggestions : _rowSuggestions;

        if (!ReferenceEquals(_toolbarSuggestions.Child, null) && !ReferenceEquals(host, _toolbarSuggestions))
        {
            _toolbarSuggestions.Child = null;
        }

        if (!ReferenceEquals(_rowSuggestions.Child, null) && !ReferenceEquals(host, _rowSuggestions))
        {
            _rowSuggestions.Child = null;
        }

        if (host is not null && !ReferenceEquals(host.Child, _suggestions))
        {
            host.Child = _suggestions;
        }

        _rowSuggestions.Visibility = show && !wide ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnWindowSizeChanged()
    {
        UpdateBars();
        UpdateTouchpadWidth();
        RequestStateDump();
        if (_editor is { IsVisible: true })
        {
            PlaceEditor();
        }
    }

    /// <summary>Applies the settings object to the running keyboard, then saves it.</summary>
    private void ApplySettings()
    {
        _settings.Normalize();
        if (Theme.IsDark != _settings.DarkTheme)
        {
            Theme.Apply(_settings.DarkTheme);
        }

        _engine.StickyModifiers = _settings.StickyModifiers;
        if (_tracker.Enabled != _settings.ShowSuggestions)
        {
            _tracker.Enabled = _settings.ShowSuggestions;
        }

        LoadDictionary();
        ApplyRememberWords();
        ApplyRememberClipboard();
        _editor?.Refresh();
        ApplySections();
        if ((_touchpadHost.Visibility == Visibility.Visible) != _settings.ShowTouchpad)
        {
            ShowTouchpad(_settings.ShowTouchpad);
        }

        if (_touchpadPanel is not null)
        {
            _touchpadPanel.Speed = _settings.PointerSpeed;
            _touchpadPanel.ByWindows = _options.TouchpadByWindows ?? _settings.TouchpadByWindows;
        }

        UpdateBars();
        if (_shown)
        {
            // Only a change of the placement setting the keyboard follows moves it; any other
            // setting keeps it where it is (also after a keyboard that opened by itself was taken over by hand).
            Placement previous = _placement;
            if (!_options.TestMode)
            {
                // A tap on the row that governs the keyboard counts even when it picks the value already
                // stored: with --placement in force that value is not where the keyboard is.
                bool changed = _placementPicked == _placementFromAuto || (_placementFromAuto
                    ? _settings.AutoPlacement != _seenAutoPlacement
                    : _settings.ManualPlacement != _seenManualPlacement);
                if (changed)
                {
                    // Picked on the settings page: that wins over --placement from now on.
                    _placement = _placementFromAuto ? _settings.AutoPlacement : _settings.ManualPlacement;
                    _placementOverride = null;
                }
                else if (_placementPicked is not null || _settings.AutoPlacement != _seenAutoPlacement || _settings.ManualPlacement != _seenManualPlacement)
                {
                    // Picked for the other way of opening: the keyboard stays as it is, but --placement no
                    // longer decides how it opens next.
                    _placementOverride = null;
                }
            }

            ApplyPlacement(push: _placement == Placement.Push && previous != Placement.Push);
        }

        _placementPicked = null;
        _seenAutoPlacement = _settings.AutoPlacement;
        _seenManualPlacement = _settings.ManualPlacement;
        UpdateToolbar();
        SettingsChanged?.Invoke();
        _settingsPanel?.Refresh();
        RequestStateDump();
    }

    /// <summary>
    /// True when the keyboard stays in the tray: it does not open by itself when a text field is touched (the
    /// setting "Open by itself" is off), only from the tray icon, the hotkey or the Start menu.
    /// </summary>
    public bool StaysInTray => !_settings.AutoShow;

    /// <summary>Turns "Stay in the tray" on or off; with <paramref name="hide"/> turning it on also hides the keyboard.</summary>
    public void SetStayInTray(bool stay, bool hide)
    {
        _settings.AutoShow = !stay;

        // Hidden first, so the settings are not applied to a keyboard about to go. In a test run nothing
        // else could bring the keyboard back: it stays.
        if (stay && hide && !_options.TestMode)
        {
            HideKeyboard();
        }

        ApplySettings();
    }

    private void OnCloseButton()
    {
        if (_options.TestMode)
        {
            // In a test run nothing else could bring the keyboard back: closing ends the program.
            ExitRequested?.Invoke();
        }
        else
        {
            HideKeyboard();
        }
    }

    private void OnWindowClosed()
    {
        ReleaseAllInput();
        _touchpadPanel?.Close();
        if (_options is { TestMode: true, DumpStatePath: not null })
        {
            // A test run leaves the mouse pad's record next to its state file, for whoever looks into a failure.
            SavePadReport();
        }

        _repeatTimer.Stop();
        _pollTimer.Stop();
        _autoHideTimer.Stop();
        _reapplyTimer.Stop();
        _coverRaiseTimer.Stop();
        _afterTouchTimer.Stop();
        _afterTouch = null;
        _editorTimer.Stop();
        _recordTimer.Stop();
        _editor?.CloseForGood();
        UndockAndRestore();
        _dock?.Dispose();
        _dock = null;
        _foreground?.Dispose();
        _foreground = null;
        _emojiPanel?.Dispose();
        FlushStateDump();
    }
}
