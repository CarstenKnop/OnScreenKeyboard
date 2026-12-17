using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OnScreenKeyboard.Core.Engine;
using OnScreenKeyboard.Core.Heatmap;
using OnScreenKeyboard.Core.Layout;

namespace OnScreenKeyboard.App.Views;

/// <summary>What the heatmap shows on the keys.</summary>
internal enum HeatmapMode
{
    /// <summary>Where the fingers came down.</summary>
    Touches,

    /// <summary>How far from the middle of each key they came down on average.</summary>
    Aim,

    /// <summary>How often each key was taken back with Backspace right away.</summary>
    TakenBack,
}

/// <summary>
/// The page with the touch heatmap: a picture of the toolbar and the keys with the recorded touches on top, the
/// numbers of a tapped key, and what stands out.
/// </summary>
internal sealed class HeatmapView : Grid
{
    /// <summary>Fewer touches than this say nothing about how a key is hit.</summary>
    private const int MinTouches = 5;

    /// <summary>A key taken back this often is as bad as the picture shows.</summary>
    private const double WorstShare = 0.25;

    /// <summary>Height of the strip that stands for the toolbar, in key units.</summary>
    private const double ToolbarUnits = 0.6;

    private readonly TouchHeatmap _map;
    private readonly KeyboardView _keys = new() { IsHitTestVisible = false };
    private readonly Overlay _overlay;
    private readonly Grid _host = new();
    private readonly Grid _picture = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly RowDefinition _toolbarRow = new();
    private readonly TextBlock _summary = Ui.Text("", 14, Theme.KeyText);
    private readonly Dictionary<HeatmapMode, ToggleButton> _modes = [];
    private readonly StackPanel _legend = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
    private HeatmapMode _mode = HeatmapMode.Touches;
    private KeyCap? _selected;

    public HeatmapView(TouchHeatmap map, Action back, Action clear, Func<FrameworkElement, string> savePicture)
    {
        _map = map;
        Focusable = false;
        _overlay = new Overlay(this);
        _keys.KeysArranged += _overlay.InvalidateVisual;

        var bar = new DockPanel { Height = 44, LastChildFill = false };
        Button backButton = Ui.Button("Back", back);
        backButton.SetResourceReference(Control.BorderBrushProperty, Theme.KeyBorder);
        bar.Children.Add(backButton);
        AddMode(bar, HeatmapMode.Touches, "Touches");
        AddMode(bar, HeatmapMode.Aim, "Aim");
        AddMode(bar, HeatmapMode.TakenBack, "Taken back");
        bar.Children.Add(_legend);

        Button clearButton = ConfirmButton("Clear", "Tap again to clear", () =>
        {
            clear();
            _selected = null;
            Refresh();
        });
        DockPanel.SetDock(clearButton, Dock.Right);
        bar.Children.Add(clearButton);
        Button save = Ui.Button("Save picture", () => _summary.Text = savePicture(_picture));
        save.SetResourceReference(Control.BorderBrushProperty, Theme.KeyBorder);
        DockPanel.SetDock(save, Dock.Right);
        bar.Children.Add(save);

        // The toolbar above the keys, as a plain strip.
        _picture.SetResourceReference(BackgroundProperty, Theme.WindowBg);
        _picture.RowDefinitions.Add(_toolbarRow);
        _picture.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var strip = new Border { CornerRadius = new CornerRadius(4), Margin = new Thickness(2), Child = Ui.Text("Toolbar", 12, Theme.KeyTextDim) };
        ((TextBlock)strip.Child).HorizontalAlignment = HorizontalAlignment.Center;
        strip.SetResourceReference(Border.BackgroundProperty, Theme.PanelBg);
        _picture.Children.Add(strip);
        SetRow(_keys, 1);
        _picture.Children.Add(_keys);
        SetRowSpan(_overlay, 2);
        _picture.Children.Add(_overlay);
        _host.Children.Add(_picture);
        _host.SizeChanged += (_, _) => FitPicture();

        _summary.Margin = new Thickness(10, 4, 10, 8);
        _summary.MinHeight = 40;

        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Children.Add(bar);
        SetRow(_host, 1);
        Children.Add(_host);
        SetRow(_summary, 2);
        Children.Add(_summary);

        _overlay.TouchDown += (_, e) =>
        {
            Select(e.GetTouchPoint(_keys).Position);
            e.Handled = true;
        };
        _overlay.MouseLeftButtonDown += (_, e) => Select(e.GetPosition(_keys));
    }

    /// <summary>A button that asks for a second tap before it does something that cannot be undone.</summary>
    public static Button ConfirmButton(string text, string confirm, Action action)
    {
        bool armed = false;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        Button button = null!;
        button = Ui.Button(text, () =>
        {
            timer.Stop();
            armed = !armed;
            button.Content = armed ? confirm : text;
            if (armed)
            {
                timer.Start();
            }
            else
            {
                action();
            }
        });
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            armed = false;
            button.Content = text;
        };
        button.SetResourceReference(Control.BorderBrushProperty, Theme.KeyBorder);
        return button;
    }

    /// <summary>Shows the keys as they are on the keyboard now, with what has been recorded.</summary>
    public void Show(KeyboardLayout layout, AppSettings settings, double bottomExtension)
    {
        _selected = null;
        _keys.ShowFunctionRow = settings.ShowFunctionRow;
        _keys.ShowNav = settings.ShowNav;
        _keys.ShowNumpad = settings.ShowNumpad;
        _keys.BottomExtension = bottomExtension;
        _keys.SetLayout(layout, new KeyboardEngine(new NoKeys()));
        FitPicture();
        Refresh();
    }

    private static Color Heat(double share)
    {
        // One hue from nothing to strong.
        double s = Math.Clamp(share, 0, 1);
        byte alpha = (byte)(Math.Pow(s, 0.7) * 180);
        return Theme.IsDark
            ? Color.FromArgb(alpha, 255, (byte)(90 + (110 * s)), (byte)(20 + (60 * s)))
            : Color.FromArgb(alpha, (byte)(250 - (70 * s)), (byte)(130 - (85 * s)), 10);
    }

    private static string Percent(double share) => Math.Round(share * 100).ToString(CultureInfo.InvariantCulture) + " %";

    private static string NameOf(KeyDefinition key) =>
        key.IsLetter ? key.Label.ToUpperInvariant() : key.Type == KeyType.Char ? key.Label : key.Id;

    private static string Place(double x, double y)
    {
        const double Noticeable = 0.03;
        var parts = new List<string>();
        if (Math.Abs(y) >= Noticeable)
        {
            parts.Add($"{Percent(Math.Abs(y))} of its height {(y > 0 ? "below" : "above")} the middle");
        }

        if (Math.Abs(x) >= Noticeable)
        {
            parts.Add($"{Percent(Math.Abs(x))} of its width to the {(x > 0 ? "right" : "left")}");
        }

        return parts.Count == 0 ? "in the middle" : string.Join(" and ", parts);
    }

    private void AddMode(DockPanel bar, HeatmapMode mode, string text)
    {
        ToggleButton button = Ui.Toggle(text, _ => ShowMode(mode));
        _modes[mode] = button;
        bar.Children.Add(button);
    }

    public void ShowMode(HeatmapMode mode)
    {
        _mode = mode;
        Refresh();
    }

    private void FitPicture()
    {
        if (_host.ActualWidth > 0 && _host.ActualHeight > 0)
        {
            double unit = Math.Min(_host.ActualWidth / _keys.UnitsWide, _host.ActualHeight / (_keys.UnitsHigh + ToolbarUnits));
            _picture.Width = unit * _keys.UnitsWide;
            _picture.Height = unit * (_keys.UnitsHigh + ToolbarUnits);
            _toolbarRow.Height = new GridLength(unit * ToolbarUnits);
        }
    }

    private void Refresh()
    {
        foreach ((HeatmapMode mode, ToggleButton button) in _modes)
        {
            button.IsChecked = mode == _mode;
        }

        ShowLegend();
        _summary.Text = _selected is { } cap ? Describe(cap.Key) : Summarize();
        _overlay.InvalidateVisual();
    }

    private void Select(Point position)
    {
        KeyCap? hit = _keys.Caps.FirstOrDefault(cap => cap.Cell.Contains(position));
        _selected = ReferenceEquals(hit, _selected) ? null : hit;
        Refresh();
    }

    private void ShowLegend()
    {
        _legend.Children.Clear();
        if (_mode == HeatmapMode.Aim)
        {
            Add("The dot is where you hit the key on average; the line starts in its middle");
            return;
        }

        Add(_mode == HeatmapMode.Touches ? "Few" : "Never");
        _legend.Children.Add(new Border
        {
            Width = 120,
            Height = 12,
            CornerRadius = new CornerRadius(3),
            Margin = new Thickness(8, 0, 8, 0),
            Background = new LinearGradientBrush([.. Enumerable.Range(0, 9).Select(i => new GradientStop(Heat(i / 8.0), i / 8.0))], 0),
        });
        Add(_mode == HeatmapMode.Touches ? "many" : $"{Percent(WorstShare)} of the time or more");

        void Add(string text) => _legend.Children.Add(Ui.Text(text, 13, Theme.KeyTextDim));
    }

    private string Describe(KeyDefinition key)
    {
        string name = NameOf(key);
        if (!_map.Keys.TryGetValue(key.Id, out KeyTouches? touches) || touches.Count == 0)
        {
            return $"{name}: not touched yet.";
        }

        string text = $"{name}: {touches.Count} touches, on average {Place(touches.MeanX - 0.5, touches.MeanY - 0.5)}.";
        if (touches.Corrected > 0)
        {
            text += $" Taken back with Backspace: {touches.Corrected} ({Percent((double)touches.Corrected / touches.Count)}).";
        }

        string instead = string.Join(", ", _map.MixUps(200).Where(m => m.Hit == key.Id).Take(4).Select(m => $"{NameOf(m.Meant)} ({m.Count})"));
        return instead.Length > 0 ? $"{text} Typed instead: {instead}." : text;
    }

    private string Summarize()
    {
        if (_map.IsEmpty)
        {
            return "Nothing recorded yet. Turn on \"Record where I touch the keys\" in the settings, use the keyboard for a while and come back.";
        }

        KeyTouches[] characters =
        [
            .. _keys.Caps.Where(cap => cap.Key.Type == KeyType.Char && _map.Keys.ContainsKey(cap.Key.Id)).Select(cap => _map.Keys[cap.Key.Id]),
        ];
        double count = characters.Sum(key => (double)key.Count);
        string text = $"{_map.Total} touches.";
        if (count >= 50)
        {
            text += $" You hit a letter or sign on average {Place(characters.Sum(k => (k.MeanX - 0.5) * k.Count) / count, characters.Sum(k => (k.MeanY - 0.5) * k.Count) / count)}.";
        }

        string mixUps = string.Join(", ", _map.MixUps(5).Select(m => $"{NameOf(m.Hit)} instead of {NameOf(m.Meant)} ({m.Count})"));
        return text + (mixUps.Length > 0 ? $" Most often hit by mistake: {mixUps}." : "") + " Tap a key for its numbers.";
    }

    private string NameOf(string keyId) => _keys.Caps.FirstOrDefault(cap => cap.Key.Id == keyId) is { } cap ? NameOf(cap.Key) : keyId;

    /// <summary>The picture of the keyboard types nothing.</summary>
    private sealed class NoKeys : IKeySink
    {
        public void KeyDown(KeyDefinition key)
        {
        }

        public void KeyUp(KeyDefinition key)
        {
        }
    }

    /// <summary>Draws the recorded touches over the toolbar and the keys.</summary>
    private sealed class Overlay(HeatmapView owner) : FrameworkElement
    {
        /// <summary>Points of the heat picture per key unit.</summary>
        private const int Resolution = 12;

        private static readonly double[] Kernel = [0.06, 0.24, 0.4, 0.24, 0.06];

        protected override HitTestResult HitTestCore(PointHitTestParameters hitTestParameters) =>
            new PointHitTestResult(this, hitTestParameters.HitPoint);

        protected override void OnRender(DrawingContext drawingContext)
        {
            double unit = ActualWidth / owner._keys.UnitsWide;
            if (unit <= 0 || ActualHeight <= 0)
            {
                return;
            }

            double top = owner._toolbarRow.ActualHeight;
            switch (owner._mode)
            {
                case HeatmapMode.Touches:
                    DrawTouches(drawingContext, top, Resolution / unit);
                    break;
                case HeatmapMode.Aim:
                    DrawAim(drawingContext, top);
                    break;
                default:
                    DrawTakenBack(drawingContext, top);
                    break;
            }

            if (owner._selected is { } selected)
            {
                Rect cell = Offset(selected.Cell, top);
                cell.Inflate(-1.5, -1.5);
                drawingContext.DrawRoundedRectangle(null, new Pen((Brush)FindResource(Theme.Accent), 2.5), cell, 6, 6);
            }
        }

        private static Rect Offset(Rect cell, double top) => new(cell.X, cell.Y + top, cell.Width, cell.Height);

        private void DrawTouches(DrawingContext drawingContext, double top, double scale)
        {
            int width = Math.Max(1, (int)Math.Ceiling(ActualWidth * scale));
            int height = Math.Max(1, (int)Math.Ceiling(ActualHeight * scale));
            var heat = new double[width * height];
            Add(owner._map.Toolbar, TouchHeatmap.ToolbarColumns, new Rect(0, 0, ActualWidth, top));
            foreach (KeyCap cap in owner._keys.Caps)
            {
                if (owner._map.Keys.TryGetValue(cap.Key.Id, out KeyTouches? touches))
                {
                    Add(touches.Bins, touches.Columns, Offset(cap.Cell, top));
                }
            }

            // Every touch spreads a little, about as wide as the tip of a finger is sure of.
            heat = Blur(Blur(heat, width, height), width, height);

            // A few very busy places (the space bar) must not make all the others look cold.
            double[] busy = [.. heat.Where(h => h > 0.01).Order()];
            if (busy.Length == 0)
            {
                return;
            }

            double strongest = busy[(int)((busy.Length - 1) * 0.985)];
            var pixels = new byte[width * height * 4];
            for (int i = 0; i < heat.Length; i++)
            {
                Color color = Heat(heat[i] / strongest);
                pixels[i * 4] = (byte)(color.B * color.A / 255);
                pixels[(i * 4) + 1] = (byte)(color.G * color.A / 255);
                pixels[(i * 4) + 2] = (byte)(color.R * color.A / 255);
                pixels[(i * 4) + 3] = color.A;
            }

            BitmapSource picture = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, width * 4);
            picture.Freeze();
            drawingContext.DrawImage(picture, new Rect(0, 0, width / scale, height / scale));

            void Add(int[] bins, int columns, Rect area)
            {
                int rows = bins.Length / columns;
                for (int i = 0; i < bins.Length; i++)
                {
                    if (bins[i] > 0)
                    {
                        double x = area.X + (((i % columns) + 0.5) / columns * area.Width);
                        double y = area.Y + (((i / columns) + 0.5) / rows * area.Height);
                        heat[(Math.Clamp((int)(y * scale), 0, height - 1) * width) + Math.Clamp((int)(x * scale), 0, width - 1)] += bins[i];
                    }
                }
            }
        }

        private static double[] Blur(double[] heat, int width, int height)
        {
            var across = new double[heat.Length];
            var result = new double[heat.Length];
            for (int i = 0; i < heat.Length; i++)
            {
                int x = i % width;
                for (int k = -2; k <= 2; k++)
                {
                    across[i] += x + k >= 0 && x + k < width ? heat[i + k] * Kernel[k + 2] : 0;
                }
            }

            for (int i = 0; i < heat.Length; i++)
            {
                int y = i / width;
                for (int k = -2; k <= 2; k++)
                {
                    result[i] += y + k >= 0 && y + k < height ? across[i + (k * width)] * Kernel[k + 2] : 0;
                }
            }

            return result;
        }

        private void DrawAim(DrawingContext drawingContext, double top)
        {
            var mark = (Brush)FindResource(Theme.Warn);
            var ring = new Pen((Brush)FindResource(Theme.WindowBg), 1.5);
            var line = new Pen(mark, 2);
            foreach (KeyCap cap in owner._keys.Caps)
            {
                if (owner._map.Keys.TryGetValue(cap.Key.Id, out KeyTouches? touches) && touches.Count >= MinTouches)
                {
                    Rect cell = Offset(cap.Cell, top);
                    var middle = new Point(cell.X + (cell.Width / 2), cell.Y + (cell.Height / 2));
                    var mean = new Point(cell.X + (cell.Width * touches.MeanX), cell.Y + (cell.Height * touches.MeanY));
                    drawingContext.DrawLine(line, middle, mean);
                    drawingContext.DrawEllipse(mark, ring, mean, 4, 4);
                }
            }
        }

        private void DrawTakenBack(DrawingContext drawingContext, double top)
        {
            var ink = (Brush)FindResource(Theme.KeyText);
            var typeface = new Typeface(Ui.TextFont, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
            double pixels = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            foreach (KeyCap cap in owner._keys.Caps)
            {
                if (!owner._map.Keys.TryGetValue(cap.Key.Id, out KeyTouches? touches) || touches.Count < MinTouches || touches.Corrected == 0)
                {
                    continue;
                }

                double share = (double)touches.Corrected / touches.Count;
                Rect cell = Offset(cap.Cell, top);
                cell.Inflate(-2, -2);
                drawingContext.DrawRoundedRectangle(new SolidColorBrush(Heat(share / WorstShare)), null, cell, 5, 5);
                var text = new FormattedText(Percent(share), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 12, ink, pixels);
                drawingContext.DrawText(text, new Point(cell.Right - text.Width - 5, cell.Top + 2));
            }
        }
    }
}
