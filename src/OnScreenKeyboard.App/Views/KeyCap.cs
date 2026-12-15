using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using OnScreenKeyboard.Core.Engine;
using OnScreenKeyboard.Core.Layout;

namespace OnScreenKeyboard.App.Views;

/// <summary>Everything a key cap needs to know to draw itself.</summary>
internal readonly record struct CapState(
    bool Pressed,
    ModifierState Modifier,
    bool LedOn,
    bool Shift,
    bool AltGr,
    bool CapsLock,
    bool NumLock);

/// <summary>
/// The visual for one key: a rounded cap with up to three legends (normal, Shift, AltGr).
/// It does no input handling; <see cref="KeyboardView"/> hit-tests by rectangle.
/// UI Automation sees it as a button (see <see cref="KeyAutomationPeer"/>).
/// </summary>
internal sealed class KeyCap : Border, IAutomationKey
{
    private const double DimOpacity = 0.42;

    private readonly TextBlock _main = NewText();
    private readonly TextBlock? _shift;
    private readonly TextBlock? _altGr;
    private readonly TextBlock? _sub;
    private readonly Ellipse? _led;
    private readonly CapStyle _style;
    private CapState? _last;

    public KeyCap(KeyDefinition key)
    {
        Key = key;
        Focusable = false;
        IsHitTestVisible = false;
        BorderThickness = new Thickness(1);
        SnapsToDevicePixels = true;

        var grid = new Grid();
        Child = grid;

        if (key.IsLetter)
        {
            _style = CapStyle.Letter;
            _main.HorizontalAlignment = HorizontalAlignment.Center;
            _main.VerticalAlignment = VerticalAlignment.Center;
        }
        else if (key.Type == KeyType.Char)
        {
            _style = CapStyle.Symbol;
            _main.HorizontalAlignment = HorizontalAlignment.Center;
            _main.VerticalAlignment = key.Shift is null ? VerticalAlignment.Center : VerticalAlignment.Bottom;
            if (key.Shift is not null)
            {
                _shift = NewText();
                _shift.Text = key.Shift;
                _shift.HorizontalAlignment = HorizontalAlignment.Center;
                _shift.VerticalAlignment = VerticalAlignment.Top;
                grid.Children.Add(_shift);
            }
        }
        else
        {
            _style = CapStyle.Legend;
            _main.HorizontalAlignment = HorizontalAlignment.Center;
            _main.VerticalAlignment = VerticalAlignment.Center;
            _main.TextAlignment = TextAlignment.Center;
            _main.Text = DisplayLegend(key);

            if (!string.IsNullOrEmpty(key.Sub))
            {
                _sub = NewText();
                _sub.Text = key.Sub;
                _sub.HorizontalAlignment = HorizontalAlignment.Center;
                _sub.VerticalAlignment = VerticalAlignment.Bottom;
                _main.VerticalAlignment = VerticalAlignment.Top;
                grid.Children.Add(_sub);
            }
        }

        grid.Children.Add(_main);

        if (key.AltGr is not null)
        {
            _altGr = NewText();
            _altGr.Text = key.AltGr;
            _altGr.HorizontalAlignment = HorizontalAlignment.Right;
            _altGr.VerticalAlignment = VerticalAlignment.Bottom;
            grid.Children.Add(_altGr);
        }

        if (key.Type == KeyType.Toggle)
        {
            _led = new Ellipse
            {
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
            };
            grid.Children.Add(_led);
        }
    }

    private enum CapStyle
    {
        Letter,
        Symbol,
        Legend,
    }

    public KeyDefinition Key { get; }

    /// <summary>The full cell of the key in view coordinates, including half the gap to its neighbours.</summary>
    public Rect Cell { get; private set; }

    string IAutomationKey.KeyId => Key.Id;

    /// <summary>A letter by the letter it shows now ("q" or "Q"), any other key by <see cref="KeyNames"/>.</summary>
    string IAutomationKey.AutomationName => _style == CapStyle.Letter && _main.Text.Length > 0 ? _main.Text : KeyNames.Of(Key);

    /// <summary>
    /// The key's cell in screen pixels: a touch anywhere in it hits the key (see <see cref="KeyboardView"/>), and the
    /// test state dump reports the same rectangle.
    /// </summary>
    Rect? IAutomationKey.ScreenBounds
    {
        get
        {
            if (VisualTreeHelper.GetParent(this) is not UIElement view || PresentationSource.FromVisual(view) is null)
            {
                return null;
            }

            try
            {
                return new Rect(view.PointToScreen(Cell.TopLeft), view.PointToScreen(Cell.BottomRight));
            }
            catch (InvalidOperationException)
            {
                // Taken off the screen meanwhile.
                return null;
            }
        }
    }

    /// <summary>Positions and sizes the cap inside its cell. <paramref name="unit"/> is the size of one key unit.</summary>
    public void Place(Rect cell, double gap, double unit)
    {
        Cell = cell;
        double width = Math.Max(1, cell.Width - gap);
        double height = Math.Max(1, cell.Height - gap);
        Canvas.SetLeft(this, cell.X + (gap / 2));
        Canvas.SetTop(this, cell.Y + (gap / 2));
        Width = width;
        Height = height;
        CornerRadius = new CornerRadius(Math.Clamp(unit * 0.11, 3, 9));

        double pad = Math.Max(2, unit * 0.09);
        ((Grid)Child).Margin = new Thickness(pad, pad * 0.55, pad, pad * 0.55);

        switch (_style)
        {
            case CapStyle.Letter:
                _main.FontSize = unit * 0.38;
                break;

            case CapStyle.Symbol:
                _main.FontSize = unit * (_shift is null ? 0.36 : 0.31);
                if (_shift is not null)
                {
                    _shift.FontSize = unit * 0.22;
                }

                break;

            default:
                int length = Math.Max(1, _main.Text.Length);
                double byWidth = (width - (2 * pad)) / (length * 0.58);
                // The function row keeps one size for F1 to F12; elsewhere short legends (arrows) may be larger.
                double wanted = Key.Row == KeyDefinition.FunctionRow ? unit * 0.24 : unit * (length <= 2 ? 0.34 : 0.23);
                _main.FontSize = Math.Max(8, Math.Min(wanted, byWidth));
                if (_sub is not null)
                {
                    _main.FontSize = unit * 0.32;
                    _sub.FontSize = unit * 0.17;
                }

                break;
        }

        if (_altGr is not null)
        {
            _altGr.FontSize = unit * 0.21;
        }

        if (_led is not null)
        {
            _led.Width = _led.Height = Math.Max(4, unit * 0.11);
        }
    }

    /// <summary>Applies colours, case and legend emphasis. Cheap when nothing changed.</summary>
    public void Update(in CapState state)
    {
        if (_last == state)
        {
            return;
        }

        _last = state;

        bool locked = state.Modifier == ModifierState.Locked;
        bool latched = state.Modifier is ModifierState.Latched or ModifierState.Held;
        bool hot = state.Pressed || locked;

        SetResourceReference(BackgroundProperty, hot ? Theme.KeyPressedBg
            : latched ? Theme.KeyLatchedBg
            : Key.Type == KeyType.Char ? Theme.KeyBg
            : Theme.KeyAltBg);
        SetResourceReference(BorderBrushProperty, latched || locked ? Theme.Accent : Theme.KeyBorder);

        string text = hot ? Theme.KeyPressedText : Theme.KeyText;
        _main.SetResourceReference(TextBlock.ForegroundProperty, text);
        _shift?.SetResourceReference(TextBlock.ForegroundProperty, Dead(DeadLevels.Shift) && !hot ? Theme.DeadText : text);
        _sub?.SetResourceReference(TextBlock.ForegroundProperty, text);
        _altGr?.SetResourceReference(
            TextBlock.ForegroundProperty,
            hot ? Theme.KeyPressedText : Dead(DeadLevels.AltGr) ? Theme.DeadText : Theme.Accent);

        switch (_style)
        {
            case CapStyle.Letter:
                bool upper = state.Shift ^ state.CapsLock;
                _main.Text = upper ? Key.Shift! : Key.Label;
                _main.Opacity = state.AltGr ? DimOpacity : 1;
                if (_altGr is not null)
                {
                    _altGr.Opacity = state.AltGr ? 1 : 0.8;
                }

                break;

            case CapStyle.Symbol:
                _main.Text = Key.Label;
                if (Dead(DeadLevels.Label) && !hot)
                {
                    _main.SetResourceReference(TextBlock.ForegroundProperty, Theme.DeadText);
                }

                _main.Opacity = state.Shift || state.AltGr ? DimOpacity : 1;
                if (_shift is not null)
                {
                    _shift.Opacity = state.Shift && !state.AltGr ? 1 : 0.6;
                }

                if (_altGr is not null)
                {
                    _altGr.Opacity = state.AltGr ? 1 : 0.8;
                }

                break;

            default:
                if (_sub is not null)
                {
                    // Numpad: the digit counts while Num Lock is on, the small legend while it is off.
                    _main.Opacity = state.NumLock ? 1 : DimOpacity;
                    _sub.Opacity = state.NumLock ? DimOpacity : 1;
                }

                break;
        }

        _led?.SetResourceReference(Shape.FillProperty, state.LedOn ? Theme.Led : Theme.LedOff);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new KeyAutomationPeer(this, this);

    private static TextBlock NewText() => new()
    {
        IsHitTestVisible = false,
        FontWeight = FontWeights.SemiBold,
        TextTrimming = TextTrimming.None,
    };

    /// <summary>A few legends read better as symbols on a small cap.</summary>
    private static string DisplayLegend(KeyDefinition key) => key.Id switch
    {
        "Backspace" => "⌫",
        "MetaLeft" or "MetaRight" => "⊞",
        "ContextMenu" => "☰",
        _ => key.Label,
    };

    private bool Dead(DeadLevels level) => (Key.Dead & level) != 0;
}
