using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using OnScreenKeyboard.Core.Clipboard;

namespace OnScreenKeyboard.App.Views;

/// <summary>
/// The clipboard panel that takes the place of the keys: the texts the user kept, then the ones copied lately.
/// A tap on a text pastes it into the window the user types in; the pin keeps a text (also after a restart) and
/// the cross forgets it.
/// </summary>
internal sealed class ClipboardPanel : Grid
{
    private const string GlyphPin = "\uE718";
    private const string GlyphPinned = "\uE840";
    private const string GlyphForget = "\uE711";

    private readonly ClipboardHistory _history;
    private readonly Func<bool> _listing;
    private readonly StackPanel _rows = new() { Margin = new Thickness(0, 0, 8, 0) };
    private readonly ScrollViewer _scroll;
    private readonly TouchScroller _scroller;
    private readonly TextBlock _empty;
    private bool _stale = true;

    /// <param name="history">The texts to show; the panel follows its changes.</param>
    /// <param name="listing">True while the settings let the keyboard list what the user copies.</param>
    public ClipboardPanel(ClipboardHistory history, Func<bool> listing)
    {
        _history = history;
        _listing = listing;
        Focusable = false;

        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new Grid { Margin = new Thickness(8, 4, 8, 4) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        TextBlock hint = Ui.Text("Tap a text to paste it. The pin keeps a text until you take the pin away.", 13, Theme.KeyTextDim);
        header.Children.Add(hint);
        Button clear = HeatmapView.ConfirmButton("Clear recent", "Tap again to clear", history.ClearRecent);
        clear.Margin = new Thickness(8, 0, 0, 0);
        SetColumn(clear, 1);
        header.Children.Add(clear);
        Children.Add(header);

        _scroll = new ScrollViewer
        {
            Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = _rows,
            Margin = new Thickness(8, 0, 4, 4),
        };
        SetRow(_scroll, 1);
        Children.Add(_scroll);
        _scroller = TouchScroller.Attach(_scroll);

        _empty = Ui.Text("", 15, Theme.KeyTextDim);
        _empty.HorizontalAlignment = HorizontalAlignment.Center;
        _empty.TextAlignment = TextAlignment.Center;
        _empty.Margin = new Thickness(24, 0, 24, 0);
        _empty.IsHitTestVisible = false;
        SetRow(_empty, 1);
        Children.Add(_empty);

        // Built while in sight only: the clipboard changes all day, the panel is open now and then.
        history.Changed += () =>
        {
            _stale = true;
            if (IsVisible)
            {
                Build();
            }
        };
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && _stale)
            {
                Build();
            }
        };
    }

    /// <summary>The user tapped a text to paste it.</summary>
    public event Action<string>? PasteRequested;

    /// <summary>Lets go of every finger on the list.</summary>
    public void CancelPointers() => _scroller.Cancel();

    /// <summary>Builds the list again (the setting that lets the keyboard list copies may have changed).</summary>
    public void Refresh()
    {
        _stale = true;
        if (IsVisible)
        {
            Build();
        }
    }

    private void Build()
    {
        _stale = false;
        _scroller.Cancel();
        _rows.Children.Clear();

        if (_history.Kept.Count > 0)
        {
            _rows.Children.Add(Heading("Kept"));
            foreach (string text in _history.Kept)
            {
                _rows.Children.Add(Row(text, kept: true));
            }
        }

        if (_history.Recent.Count > 0)
        {
            _rows.Children.Add(Heading("Copied lately"));
            foreach (string text in _history.Recent)
            {
                _rows.Children.Add(Row(text, kept: false));
            }
        }

        _empty.Text = !_history.IsEmpty ? ""
            : _listing() ? "The texts you copy show up here."
            : "Listing the texts you copy is switched off on the settings page (Clipboard).";
        _empty.Visibility = _history.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
    }

    private static TextBlock Heading(string text)
    {
        TextBlock heading = Ui.Text(text, 12.5, Theme.KeyTextDim, FontWeights.SemiBold);
        heading.Margin = new Thickness(4, 6, 0, 2);
        return heading;
    }

    private Grid Row(string text, bool kept)
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        TextBlock preview = Ui.Text(ClipboardHistory.Preview(text), 15, Theme.KeyText);
        preview.TextWrapping = TextWrapping.NoWrap;
        preview.TextTrimming = TextTrimming.CharacterEllipsis;
        preview.IsHitTestVisible = false;
        Button paste = Ui.Button(preview, () => PasteRequested?.Invoke(text), "ClipButton");
        AutomationProperties.SetName(paste, "Paste");
        row.Children.Add(paste);

        ToggleButton pin = Ui.Toggle(Ui.Icon(kept ? GlyphPinned : GlyphPin, 17), on =>
        {
            if (on)
            {
                _history.Keep(text);
            }
            else
            {
                _history.LetGo(text);
            }
        });
        pin.IsChecked = kept;
        pin.Height = 48;
        pin.Margin = new Thickness(6, 2, 0, 2);
        pin.ToolTip = kept ? "Stop keeping this text" : "Keep this text";
        AutomationProperties.SetName(pin, kept ? "Stop keeping" : "Keep");
        SetColumn(pin, 1);
        row.Children.Add(pin);

        Button forget = Ui.Button(Ui.Icon(GlyphForget, 14), () => _history.Remove(text));
        forget.Height = 48;
        forget.Margin = new Thickness(4, 2, 0, 2);
        forget.ToolTip = "Forget this text";
        AutomationProperties.SetName(forget, "Forget");
        SetColumn(forget, 2);
        row.Children.Add(forget);
        return row;
    }
}
