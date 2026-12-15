using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using OnScreenKeyboard.App.Services;
using OnScreenKeyboard.EmojiRendering;

namespace OnScreenKeyboard.App.Views;

/// <summary>
/// The emoji picker that takes the place of the keys: category tabs, a finger-scrollable grid,
/// skin tones and the most recently used emoji. Emoji are drawn in colour with DirectWrite,
/// because WPF text can only draw them in one colour. Backspace, space and Enter beside the grid
/// work like the keys of the keyboard (held down, they repeat).
/// </summary>
internal sealed class EmojiPanel : Grid, IDisposable
{
    private const string RecentId = "recent";
    private const double CellSize = 56;
    private const double GlyphSize = 34;
    private const double TabGlyphSize = 26;
    private const int BatchSize = 40;

    private static readonly Color[] ToneColors =
    [
        Color.FromRgb(0xFF, 0xC8, 0x3D),
        Color.FromRgb(0xF7, 0xDE, 0xCE),
        Color.FromRgb(0xF3, 0xD2, 0xA2),
        Color.FromRgb(0xD5, 0xAB, 0x88),
        Color.FromRgb(0xAF, 0x7E, 0x57),
        Color.FromRgb(0x7C, 0x53, 0x3E),
    ];

    private readonly IReadOnlyList<EmojiCategory> _categories;
    private readonly AppSettings _settings;
    private readonly Dictionary<(string Emoji, int Pixels), ImageSource?> _images = [];
    private readonly List<(Button Button, string Emoji)> _cells = [];
    private readonly Dictionary<string, ToggleButton> _tabs = [];
    private readonly List<ToggleButton> _tabOrder = [];
    private readonly List<(ToggleButton Tab, string Icon)> _categoryTabs = [];
    private readonly List<ToggleButton> _toneButtons = [];
    private readonly List<HoldKey> _sideKeys = [];
    private readonly WrapPanel _grid = new() { Orientation = Orientation.Horizontal };
    private readonly ScrollViewer _header;
    private readonly TouchScroller _headerScroller;
    private readonly ScrollViewer _scroll;
    private readonly TouchScroller _scroller;
    private readonly TextBlock _empty;
    private ColorEmojiRenderer? _renderer;
    private string _current;
    private int _generation;
    private double _renderedDpi;

    public EmojiPanel(IReadOnlyList<EmojiCategory> categories, AppSettings settings)
    {
        _categories = categories;
        _settings = settings;
        _current = settings.RecentEmoji.Count > 0 ? RecentId : categories.FirstOrDefault()?.Id ?? RecentId;
        Focusable = false;

        try
        {
            _renderer = new ColorEmojiRenderer();
        }
        catch (Exception ex) when (ex is COMException or ArgumentException or DllNotFoundException or EntryPointNotFoundException)
        {
            // No colour rendering on this machine: the grid falls back to plain text glyphs.
            _renderer = null;
        }

        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(84) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // Tabs first, then the skin tones, on one line. On a narrow keyboard the line scrolls sideways
        // (finger or mouse wheel) instead of wrapping: a second line would leave a short keyboard
        // hardly any room for the emoji themselves.
        var headerItems = new StackPanel { Orientation = Orientation.Horizontal };
        _header = new ScrollViewer
        {
            Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            Content = headerItems,
            Margin = new Thickness(4, 2, 4, 2),
        };
        Children.Add(_header);
        _headerScroller = TouchScroller.Attach(_header, Orientation.Horizontal);
        _header.PreviewMouseWheel += OnHeaderWheel;

        headerItems.Children.Add(NewTab(RecentId, Ui.Icon(Ui.GlyphRecent, 20)));
        foreach (EmojiCategory category in categories)
        {
            ToggleButton tab = NewTab(category.Id, null);
            _categoryTabs.Add((tab, category.Icon));
            headerItems.Children.Add(tab);
        }

        var tones = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        for (int tone = 0; tone < ToneColors.Length; tone++)
        {
            tones.Children.Add(NewToneButton(tone));
        }

        headerItems.Children.Add(tones);

        _scroll = new ScrollViewer
        {
            Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = _grid,
            Margin = new Thickness(4, 0, 0, 4),
        };
        SetRow(_scroll, 1);
        Children.Add(_scroll);
        _scroller = TouchScroller.Attach(_scroll);
        _scroll.ScrollChanged += (_, _) => Scrolled?.Invoke();
        _header.ScrollChanged += (_, _) => Scrolled?.Invoke();

        _empty = Ui.Text("The emoji you use will show up here.", 15, Theme.KeyTextDim);
        _empty.HorizontalAlignment = HorizontalAlignment.Center;
        _empty.Visibility = Visibility.Collapsed;
        _empty.IsHitTestVisible = false;
        SetRow(_empty, 1);
        Children.Add(_empty);

        var side = new UniformGrid { Columns = 1, Margin = new Thickness(4, 2, 4, 4) };
        side.Children.Add(NewSideKey("Backspace", Ui.Icon(Ui.GlyphBackspace, 22)));
        TextBlock spaceLabel = Ui.Text("space", 14, Theme.KeyText);
        spaceLabel.HorizontalAlignment = HorizontalAlignment.Center;
        spaceLabel.IsHitTestVisible = false;
        side.Children.Add(NewSideKey("Space", spaceLabel));
        side.Children.Add(NewSideKey("Enter", Ui.Icon(Ui.GlyphEnter, 22)));
        SetColumn(side, 1);
        SetRowSpan(side, 2);
        Children.Add(side);

        UpdateTones();

        // The images are drawn for the monitor the panel is shown on, so only once it is in the window.
        Loaded += (_, _) => OnLoaded();
        Theme.Changed += OnThemeChanged;
    }

    /// <summary>The user tapped an emoji; the argument is the text to insert.</summary>
    public event Action<string>? EmojiPicked;

    /// <summary>A side key went down: its key id ("Backspace", "Space", "Enter") and the pointer that pressed it.</summary>
    public event Action<string, int>? KeyPressed;

    /// <summary>A side key was let go: its key id and the pointer.</summary>
    public event Action<string, int>? KeyReleased;

    /// <summary>The recent emoji or the skin tone changed: the settings should be saved.</summary>
    public event Action? SettingsTouched;

    /// <summary>The grid or the tab line scrolled (or changed size).</summary>
    public event Action? Scrolled;

    /// <summary>How far the grid is scrolled down (DIP), for the test-state dump.</summary>
    public double ScrollOffset => _scroll.VerticalOffset;

    /// <summary>
    /// The tabs (emojitab:N, the recent emoji first) and the keys beside the grid (emojikey:Backspace,
    /// emojikey:Space, emojikey:Enter) that are wholly on screen, for the test-state dump.
    /// </summary>
    public IEnumerable<(string Id, FrameworkElement Element)> VisibleControls()
    {
        if (!IsVisible)
        {
            yield break;
        }

        for (int i = 0; i < _tabOrder.Count; i++)
        {
            ToggleButton tab = _tabOrder[i];
            if (tab.IsVisible && _header.ViewportWidth > 0)
            {
                Point left = tab.TranslatePoint(default, _header);
                if (left.X >= 0 && left.X + tab.ActualWidth <= _header.ViewportWidth + 0.5)
                {
                    yield return ($"emojitab:{i}", tab);
                }
            }
        }

        foreach (HoldKey key in _sideKeys)
        {
            yield return ($"emojikey:{key.KeyId}", key);
        }
    }

    /// <summary>The emoji cells that are on screen right now, top-left first (for the test-state dump).</summary>
    public IEnumerable<(FrameworkElement Element, string Emoji)> VisibleCells()
    {
        if (!IsVisible || _scroll.ViewportHeight <= 0)
        {
            yield break;
        }

        int count = 0;
        foreach ((Button button, string emoji) in _cells)
        {
            if (count >= 64 || !button.IsVisible)
            {
                break;
            }

            Point top = button.TranslatePoint(default, _scroll);
            if (top.Y >= 0 && top.Y + button.ActualHeight <= _scroll.ViewportHeight)
            {
                count++;
                yield return (button, emoji);
            }
        }
    }

    /// <summary>Lets go of every finger: held side keys, the scrolling page and the tab line.</summary>
    public void CancelPointers()
    {
        foreach (HoldKey key in _sideKeys)
        {
            key.Cancel();
        }

        _scroller.Cancel();
        _headerScroller.Cancel();
    }

    public void Dispose()
    {
        Theme.Changed -= OnThemeChanged;
        _generation++;
        _renderer?.Dispose();
        _renderer = null;
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        if (IsLoaded)
        {
            RenderAll();
        }
    }

    private void OnLoaded()
    {
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerInchX;
        if (dpi != _renderedDpi)
        {
            RenderAll();
        }
        else if (_current == RecentId)
        {
            // Emoji may have been used since the panel was last open.
            Select(RecentId);
        }
    }

    /// <summary>Draws the tab icons and the current page again, for the current monitor and colours.</summary>
    private void RenderAll()
    {
        _renderedDpi = VisualTreeHelper.GetDpi(this).PixelsPerInchX;
        _images.Clear();
        foreach ((ToggleButton tab, string icon) in _categoryTabs)
        {
            tab.Content = NewGlyph(icon, TabGlyphSize);
        }

        Select(_current);
    }

    private ToggleButton NewTab(string id, UIElement? content)
    {
        var tab = new TouchToggleButton
        {
            Style = Ui.Style("ToolToggle"),
            Content = content,
            Width = 50,
            Height = 42,
            Padding = new Thickness(0),
        };
        tab.Click += (_, _) => Select(id);
        _tabs[id] = tab;
        _tabOrder.Add(tab);
        return tab;
    }

    /// <summary>The mouse wheel moves the tab line sideways when it does not fit.</summary>
    private void OnHeaderWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        if (_header.ScrollableWidth > 0)
        {
            _header.ScrollToHorizontalOffset(_header.HorizontalOffset - (e.Delta / 2.0));
            e.Handled = true;
        }
    }

    private ToggleButton NewToneButton(int tone)
    {
        var swatch = new Ellipse
        {
            Width = 20,
            Height = 20,
            Fill = new SolidColorBrush(ToneColors[tone]),
            IsHitTestVisible = false,
        };
        var button = new TouchToggleButton
        {
            Style = Ui.Style("ToolToggle"),
            Content = swatch,
            MinWidth = 0,
            Width = 36,
            Height = 36,
            Padding = new Thickness(0),
        };
        button.Click += (_, _) =>
        {
            _settings.EmojiTone = tone;
            UpdateTones();
            Select(_current);
            SettingsTouched?.Invoke();
        };
        _toneButtons.Add(button);
        return button;
    }

    private HoldKey NewSideKey(string keyId, UIElement content)
    {
        var key = new HoldKey(keyId, content);
        key.Pressed += (k, pointer) => KeyPressed?.Invoke(k.KeyId, pointer);
        key.Released += (k, pointer) => KeyReleased?.Invoke(k.KeyId, pointer);
        _sideKeys.Add(key);
        return key;
    }

    private void UpdateTones()
    {
        for (int i = 0; i < _toneButtons.Count; i++)
        {
            _toneButtons[i].IsChecked = i == _settings.EmojiTone;
        }
    }

    private void Select(string id)
    {
        _current = id;
        foreach ((string tabId, ToggleButton tab) in _tabs)
        {
            tab.IsChecked = tabId == id;
        }

        IEnumerable<string> emoji = id == RecentId
            ? [.. _settings.RecentEmoji]
            : _categories.FirstOrDefault(c => c.Id == id)?.Emoji.Select(e => EmojiCatalog.ApplyTone(e, _settings.EmojiTone)) ?? [];

        _scroller.Cancel();
        _generation++;
        _cells.Clear();
        _grid.Children.Clear();
        foreach (string text in emoji)
        {
            var button = new TouchButton
            {
                Style = Ui.Style("EmojiButton"),
                Width = CellSize,
                Height = CellSize,
                Padding = new Thickness(0),
            };
            string picked = text;
            button.Click += (_, _) => Pick(picked);
            _cells.Add((button, text));
            _grid.Children.Add(button);
        }

        _empty.Visibility = _cells.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _scroll.ScrollToTop();
        Fill(_generation, 0);
    }

    /// <summary>Draws the emoji a batch at a time, so a large category does not freeze the keyboard.</summary>
    private void Fill(int generation, int index)
    {
        if (generation != _generation)
        {
            return;
        }

        int end = Math.Min(index + BatchSize, _cells.Count);
        for (; index < end; index++)
        {
            (Button button, string emoji) = _cells[index];
            button.Content = NewGlyph(emoji, GlyphSize);
        }

        if (index < _cells.Count)
        {
            int next = index;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () => Fill(generation, next));
        }
    }

    private UIElement NewGlyph(string emoji, double size)
    {
        if (Render(emoji, size) is { } image)
        {
            return new Image
            {
                Source = image,
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                IsHitTestVisible = false,
                SnapsToDevicePixels = true,
            };
        }

        var text = new TextBlock
        {
            Text = emoji,
            FontFamily = new FontFamily("Segoe UI Emoji"),
            FontSize = size * 0.8,
            IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        text.SetResourceReference(TextBlock.ForegroundProperty, Theme.KeyText);
        return text;
    }

    private ImageSource? Render(string emoji, double size)
    {
        if (_renderer is null || emoji.Length == 0)
        {
            return null;
        }

        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int pixels = Math.Clamp((int)Math.Ceiling(size * scale), ColorEmojiRenderer.MinPixelSize, 256);
        if (_images.TryGetValue((emoji, pixels), out ImageSource? cached))
        {
            return cached;
        }

        ImageSource? image = null;
        try
        {
            // Glyphs without colours of their own (the letters of a flag the font lacks) take the text colour.
            Color ink = ((SolidColorBrush)Theme.Brush(Theme.KeyText)).Color;
            uint argb = 0xFF000000u | ((uint)ink.R << 16) | ((uint)ink.G << 8) | ink.B;
            EmojiBitmap bitmap = _renderer.Render(emoji, pixels, argb);
            var source = BitmapSource.Create(bitmap.Width, bitmap.Height, 96 * scale, 96 * scale, PixelFormats.Pbgra32, null, bitmap.Pixels, bitmap.Stride);
            source.Freeze();
            image = source;
        }
        catch (Exception ex) when (ex is COMException or ArgumentException or ObjectDisposedException)
        {
            // Leave this one to the text fallback.
        }

        _images[(emoji, pixels)] = image;
        return image;
    }

    private void Pick(string emoji)
    {
        _settings.RecentEmoji.Remove(emoji);
        _settings.RecentEmoji.Insert(0, emoji);
        if (_settings.RecentEmoji.Count > AppSettings.MaxRecentEmoji)
        {
            _settings.RecentEmoji.RemoveRange(AppSettings.MaxRecentEmoji, _settings.RecentEmoji.Count - AppSettings.MaxRecentEmoji);
        }

        EmojiPicked?.Invoke(emoji);
        SettingsTouched?.Invoke();
    }

    private void OnThemeChanged()
    {
        if (IsLoaded)
        {
            RenderAll();
        }
        else
        {
            // Drawn again with the new colours when the panel is shown next.
            _renderedDpi = 0;
        }
    }
}
