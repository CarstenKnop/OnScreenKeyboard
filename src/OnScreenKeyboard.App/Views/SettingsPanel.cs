using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using OnScreenKeyboard.App.Services;

namespace OnScreenKeyboard.App.Views;

/// <summary>
/// The settings page that takes the place of the keys. Every choice is a row of large buttons:
/// no drop-downs and no text boxes, because the keyboard window never takes focus. The sections
/// stand in two columns on a wide keyboard and one below the other on a narrow one (see
/// <see cref="SettingsColumns"/>). The page scrolls by finger; a row too narrow for its label and
/// its buttons side by side puts the buttons under the label.
/// </summary>
internal sealed class SettingsPanel : Grid
{
    private readonly AppSettings _settings;
    private readonly Action _apply;
    private readonly List<Action> _refreshers = [];
    private readonly List<ToggleButton> _choiceButtons = [];
    private readonly SettingsColumns _sections = new() { Margin = new Thickness(14, 10, 14, 14) };
    private readonly ScrollViewer _scroll;
    private readonly TouchScroller _scroller;

    /// <summary>The rows of the section being built.</summary>
    private StackPanel _rows = new();

    /// <param name="settings">The settings object that is edited in place.</param>
    /// <param name="apply">Called after every change, so the keyboard updates at once and saves.</param>
    /// <param name="exit">Called when the user asks to close the program.</param>
    public SettingsPanel(AppSettings settings, Action apply, Action exit)
    {
        _settings = settings;
        _apply = apply;
        Focusable = false;

        _scroll = new ScrollViewer
        {
            Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = _sections,
        };
        Children.Add(_scroll);
        _scroller = TouchScroller.Attach(_scroll);
        _scroll.ScrollChanged += (_, _) => Scrolled?.Invoke();

        // The same words as the toolbar's placement button.
        (string, Placement)[] placements =
        [
            ("On top", Placement.Overlay),
            ("Push up", Placement.Push),
            ("Floating", Placement.Floating),
        ];
        (string, bool)[] onOff = [("On", true), ("Off", false)];

        // Two columns: on the left how the keyboard opens and how it looks, on the right the keys and the
        // program. One column has them in the order they are added here.
        Section("Opening and closing", column: 0);
        Choice(
            "From the tray icon or the hotkey",
            placements,
            () => _settings.ManualPlacement,
            v => _settings.ManualPlacement = v,
            () => PlacementPicked?.Invoke(false));
        Choice("Open by itself when I touch a text field", onOff, () => _settings.AutoShow, v => _settings.AutoShow = v);
        Choice(
            "Only when I tap right on the text field",
            onOff,
            () => _settings.AutoShowTapOnFieldOnly,
            v => _settings.AutoShowTapOnFieldOnly = v);
        Choice(
            "When it opens by itself",
            placements,
            () => _settings.AutoPlacement,
            v => _settings.AutoPlacement = v,
            () => PlacementPicked?.Invoke(true));
        Choice("Cover the taskbar (more room above the keyboard)", onOff, () => _settings.CoverTaskbar, v => _settings.CoverTaskbar = v);
        Choice("Close by itself when I leave the text field", onOff, () => _settings.AutoHide, v => _settings.AutoHide = v);

        Section("Keys", column: 1);
        Choice("Function keys (F1 to F12)", onOff, () => _settings.ShowFunctionRow, v => _settings.ShowFunctionRow = v);
        Choice("Navigation keys (Home, End, Page Up ...)", onOff, () => _settings.ShowNav, v => _settings.ShowNav = v);
        Choice("Numeric keypad", onOff, () => _settings.ShowNumpad, v => _settings.ShowNumpad = v);
        Choice("Word suggestions", onOff, () => _settings.ShowSuggestions, v => _settings.ShowSuggestions = v);
        Choice(
            "Sticky Shift, Ctrl, Alt and Win (tap once for the next key, twice to lock)",
            onOff,
            () => _settings.StickyModifiers,
            v => _settings.StickyModifiers = v);
        Choice(
            "A held key starts repeating after",
            [("0.25 s", 250), ("0.5 s", 500), ("0.75 s", 750), ("1 s", 1000)],
            () => _settings.RepeatDelayMs,
            v => _settings.RepeatDelayMs = v);
        Choice(
            "Repeat speed",
            [("Slow", 10), ("Medium", 20), ("Fast", 30)],
            () => _settings.RepeatPerSecond,
            v => _settings.RepeatPerSecond = v);
        Choice(
            "Keep the window I type in on the same keyboard layout",
            onOff,
            () => _settings.MatchWindowsLayout,
            v => _settings.MatchWindowsLayout = v);

        Section("Look", column: 0);
        Choice("Colours", [("Dark", true), ("Light", false)], () => _settings.DarkTheme, v => _settings.DarkTheme = v);
        Choice(
            "Key size at the bottom of the screen",
            [("Small", 0.85), ("Normal", 1.0), ("Large", 1.15)],
            () => _settings.KeySize,
            v => _settings.KeySize = v);
        Choice(
            "Floating window",
            [("Solid", 1.0), ("Slightly see-through", 0.85), ("See-through", 0.7)],
            () => _settings.FloatingOpacity,
            v => _settings.FloatingOpacity = v);

        Section("Mouse pad", column: 0);
        Choice(
            "Pointer speed",
            [("Slow", 0.6), ("Normal", 1.0), ("Fast", 1.6)],
            () => _settings.PointerSpeed,
            v => _settings.PointerSpeed = v);

        Section("Program", column: 1);
        Choice("Start with Windows", onOff, () => StartupRegistration.IsEnabled, v => StartupRegistration.Set(v));

        // Windows' own touch keyboard may pop up next to this one when a text field is touched.
        TextBlock windowsLabel = Ui.Text(
            "If the Windows touch keyboard also pops up, set \"Show the touch keyboard\" to \"Never\" in Windows Settings > Typing > Touch keyboard",
            14,
            Theme.KeyText);
        windowsLabel.TextWrapping = TextWrapping.Wrap;
        Button openTyping = Ui.Button("Open typing settings", OpenTypingSettings);
        openTyping.Height = 38;
        openTyping.SetResourceReference(BackgroundProperty, Theme.KeyAltBg);
        openTyping.SetResourceReference(Control.BorderBrushProperty, Theme.KeyBorder);
        var openTypingHost = new WrapPanel();
        openTypingHost.Children.Add(openTyping);
        _rows.Children.Add(new ChoiceRow(windowsLabel, openTypingHost));

        // Under both columns: the way out, and where the hotkey and the settings file are.
        var exitButton = Ui.Button("Exit the keyboard", exit);
        exitButton.VerticalAlignment = VerticalAlignment.Center;
        exitButton.Margin = new Thickness(0);
        exitButton.Height = 40;
        exitButton.SetResourceReference(BackgroundProperty, Theme.KeyAltBg);
        exitButton.SetResourceReference(Control.BorderBrushProperty, Theme.KeyBorder);

        string hotkey = string.IsNullOrWhiteSpace(settings.Hotkey) ? "none" : settings.Hotkey;
        TextBlock note = Ui.Text($"Hotkey to show or hide: {hotkey}\nSettings file: {AppSettings.DefaultPath}", 12, Theme.KeyTextDim);
        note.Margin = new Thickness(16, 0, 0, 0);

        var footer = new Grid { Margin = new Thickness(4, 2, 4, 0) };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.Children.Add(exitButton);
        SetColumn(note, 1);
        footer.Children.Add(note);
        _sections.SetFooter(footer);

        Refresh();
    }

    /// <summary>The page scrolled (or its size changed).</summary>
    public event Action? Scrolled;

    /// <summary>
    /// A placement was tapped, also the one already selected; true for the row of a keyboard that opens
    /// by itself. Raised after the setting is set and before the change is applied.
    /// </summary>
    public event Action<bool>? PlacementPicked;

    /// <summary>How far the page is scrolled down (DIP), for the test-state dump.</summary>
    public double ScrollOffset => _scroll.VerticalOffset;

    /// <summary>
    /// The choice buttons that are wholly on screen, with their number on the page (counted from
    /// the top, whatever is scrolled into view), for the test-state dump.
    /// </summary>
    public IEnumerable<(int Index, FrameworkElement Button)> VisibleChoices()
    {
        if (!IsVisible || _scroll.ViewportHeight <= 0)
        {
            yield break;
        }

        for (int i = 0; i < _choiceButtons.Count; i++)
        {
            ToggleButton button = _choiceButtons[i];
            if (!button.IsVisible)
            {
                continue;
            }

            Point top = button.TranslatePoint(default, _scroll);
            if (top.X >= 0 && top.Y >= 0 && top.X + button.ActualWidth <= _scroll.ViewportWidth && top.Y + button.ActualHeight <= _scroll.ViewportHeight)
            {
                yield return (i, button);
            }
        }
    }

    /// <summary>Shows the current values (call when the panel opens or a setting changed elsewhere).</summary>
    public void Refresh()
    {
        foreach (Action refresh in _refreshers)
        {
            refresh();
        }
    }

    /// <summary>Lets go of every finger on the page.</summary>
    public void CancelPointers() => _scroller.Cancel();

    /// <summary>Starts a section: a card with a heading, which the next rows go into.</summary>
    /// <param name="title">The heading.</param>
    /// <param name="column">Its column when the page has two: 0 left, 1 right.</param>
    private void Section(string title, int column)
    {
        TextBlock heading = Ui.Text(title, 15, Theme.Accent, FontWeights.SemiBold);
        heading.Margin = new Thickness(0, 0, 0, 4);
        _rows = new StackPanel();
        _rows.Children.Add(heading);

        var card = new Border
        {
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 10, 12, 10),
            Child = _rows,
        };
        card.SetResourceReference(Border.BackgroundProperty, Theme.PanelBg);
        card.SetResourceReference(Border.BorderBrushProperty, Theme.WindowBorder);
        _sections.AddSection(card, column);
    }

    /// <param name="title">The row's label.</param>
    /// <param name="options">The buttons: label and value.</param>
    /// <param name="get">Reads the current value.</param>
    /// <param name="set">Stores a tapped value.</param>
    /// <param name="picked">Called on every tap, also of the button already selected, before the change is applied.</param>
    private void Choice<T>(string title, (string Label, T Value)[] options, Func<T> get, Action<T> set, Action? picked = null)
        where T : notnull
    {
        TextBlock label = Ui.Text(title, 14, Theme.KeyText);
        var buttons = new WrapPanel { Orientation = Orientation.Horizontal };
        var row = new ChoiceRow(label, buttons);

        var toggles = new List<(ToggleButton Button, T Value)>();
        foreach ((string text, T value) in options)
        {
            var toggle = new TouchToggleButton
            {
                Style = Ui.Style("ToolToggle"),
                Content = text,
                Height = 38,
                MinWidth = 76,
                Margin = new Thickness(2),
            };
            toggle.Click += (_, _) =>
            {
                set(value);
                picked?.Invoke();
                _apply();
                Refresh();
            };
            toggles.Add((toggle, value));
            _choiceButtons.Add(toggle);
            buttons.Children.Add(toggle);
        }

        _refreshers.Add(() =>
        {
            T current = get();
            foreach ((ToggleButton button, T value) in toggles)
            {
                button.IsChecked = Same(value, current);
            }
        });

        _rows.Children.Add(row);
    }

    private static void OpenTypingSettings()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:typing") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // Settings could not be opened (for example on Windows editions without the Settings app).
        }
    }

    private static bool Same<T>(T a, T b)
        where T : notnull =>
        a is double x && b is double y ? Math.Abs(x - y) < 0.001 : EqualityComparer<T>.Default.Equals(a, b);
}
