using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using OnScreenKeyboard.App.Native;
using OnScreenKeyboard.Prediction;

namespace OnScreenKeyboard.App.Views;

/// <summary>
/// The text editor: a window of the keyboard's own in which a text is written in peace, with auto-correction,
/// suggestions for any word the caret is in and undo, and then sent to the text field of another program. Unlike
/// the keyboard it takes the focus, so the keys type into it like into any other window.
/// </summary>
internal sealed class TextEditorWindow : Window
{
    private const string AttachingPunctuation = ".,!?:;)";
    private const int MaxSuggestions = 4;

    /// <summary>How long <see cref="AfterTouch"/> waits after a finger left the window.</summary>
    private const int AfterTouchMs = 150;

    private readonly AppSettings _settings;
    private readonly Action _settingsChanged;
    private readonly TextBox _box;
    private readonly TextBlock _target;
    private readonly TextBlock _message;
    private readonly TextBlock _hint;
    private readonly ToggleButton _autoCorrect;
    private readonly ToggleButton _autoCapitals;
    private readonly Button _undo;
    private readonly Button _redo;
    private readonly Button _send;
    private readonly Button _sendEnter;
    private readonly Dictionary<string, bool> _known = new(StringComparer.Ordinal);

    /// <summary>Words whose correction the user took back: left alone from now on.</summary>
    private readonly HashSet<string> _kept = new(StringComparer.OrdinalIgnoreCase);

    private UnknownWordMarks? _marks;
    private PredictionEngine? _engine;
    private string _text = "";
    private bool _editing;
    private bool _refreshPending;
    private long _lastTouchUp;
    private bool _closing;

    /// <summary>The last automatic correction, while the caret is still right behind it: Backspace takes it back.</summary>
    private Correction? _correction;

    /// <summary>Where the space that a suggestion added ends; punctuation typed right there takes its place.</summary>
    private int _autoSpaceEnd = -1;

    /// <summary>Where a capital letter was put last, and where the user took one back.</summary>
    private int _capitalAt = -1;
    private int _declinedCapitalAt = -1;

    public TextEditorWindow(AppSettings settings, Action settingsChanged)
    {
        _settings = settings;
        _settingsChanged = settingsChanged;

        Title = "Text editor";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ShowInTaskbar = false;
        Topmost = true;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        FontFamily = Ui.TextFont;
        SetResourceReference(BackgroundProperty, Theme.WindowBg);
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

        _box = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            FontSize = 20,
            Padding = new Thickness(8),
            BorderThickness = new Thickness(1),
            UndoLimit = 1000,
            IsInactiveSelectionHighlightEnabled = true,
        };
        _box.SetResourceReference(BackgroundProperty, Theme.PanelBg);
        _box.SetResourceReference(ForegroundProperty, Theme.KeyText);
        _box.SetResourceReference(BorderBrushProperty, Theme.KeyBorder);
        _box.SetResourceReference(TextBoxBase.CaretBrushProperty, Theme.KeyText);
        _box.SetResourceReference(TextBoxBase.SelectionBrushProperty, Theme.Accent);
        AutomationProperties.SetName(_box, "Text to send");
        _box.TextChanged += (_, _) => OnTextChanged();
        _box.SelectionChanged += (_, _) => RefreshSoon();
        _box.PreviewKeyDown += OnPreviewKeyDown;
        _box.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => _marks?.InvalidateVisual()));
        _box.SizeChanged += (_, _) => _marks?.InvalidateVisual();

        _hint = Ui.Text("Write here, then send it to the text field you came from", 18, Theme.KeyTextDim);
        _hint.Margin = new Thickness(14, 10, 10, 0);
        _hint.VerticalAlignment = VerticalAlignment.Top;
        _hint.IsHitTestVisible = false;

        _target = Ui.Text("", 13, Theme.KeyTextDim);
        _target.TextWrapping = TextWrapping.NoWrap;
        _target.TextTrimming = TextTrimming.CharacterEllipsis;
        _target.Margin = new Thickness(8, 0, 12, 0);

        _message = Ui.Text("", 13, Theme.Warn, FontWeights.SemiBold);
        _message.Margin = new Thickness(8, 0, 8, 0);

        _autoCorrect = Ui.Toggle("Auto-correct", on => Change(() => _settings.EditorAutoCorrect = on));
        _autoCapitals = Ui.Toggle("Capitals", on => Change(() => _settings.EditorAutoCapitals = on));
        _autoCapitals.ToolTip = "Start every sentence with a capital letter";
        _undo = Ui.Button(Ui.Icon("", 17), () => Do(() => _box.Undo()));
        _redo = Ui.Button(Ui.Icon("", 17), () => Do(() => _box.Redo()));
        SetName(_undo, "Undo");
        SetName(_redo, "Redo");

        var top = new DockPanel { Height = 42, LastChildFill = true };
        var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(tools, Dock.Right);
        foreach (FrameworkElement tool in new FrameworkElement[]
        {
            _undo,
            _redo,
            Ui.Button("Cut", () => Do(_box.Cut)),
            Ui.Button("Copy", () => Do(_box.Copy)),
            Ui.Button("Paste", () => Do(_box.Paste)),
            Ui.Button("Select all", () => Do(_box.SelectAll)),
            Ui.Button("Clear", () => Do(() => Replace(0, _box.Text.Length, ""))),
            _autoCorrect,
            _autoCapitals,
        })
        {
            tools.Children.Add(tool);
        }

        top.Children.Add(tools);
        top.Children.Add(_target);

        Button close = Ui.Button("Close", () => AfterTouch(() => CloseRequested?.Invoke()));
        _sendEnter = Ui.Button("Send + Enter", () => AfterTouch(() => SendRequested?.Invoke(true)));
        _send = Ui.Button("Send", () => AfterTouch(() => SendRequested?.Invoke(false)));
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(actions, Dock.Right);
        foreach (Button button in new[] { close, _sendEnter, _send })
        {
            button.Height = 40;
            button.MinWidth = 110;
            button.FontSize = 15;
            button.SetResourceReference(BorderBrushProperty, Theme.KeyBorder);
            button.SetResourceReference(BackgroundProperty, Theme.KeyAltBg);
            actions.Children.Add(button);
        }

        _send.SetResourceReference(BackgroundProperty, Theme.Accent);
        _send.SetResourceReference(ForegroundProperty, Theme.AccentText);

        var bottom = new DockPanel { Height = 48, LastChildFill = true };
        bottom.Children.Add(actions);
        bottom.Children.Add(_message);

        var root = new Grid { Margin = new Thickness(6, 2, 6, 2) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.Children.Add(top);
        var middle = new AdornerDecorator { Child = _box };
        Grid.SetRow(middle, 1);
        root.Children.Add(middle);
        Grid.SetRow(_hint, 1);
        root.Children.Add(_hint);
        Grid.SetRow(bottom, 2);
        root.Children.Add(bottom);

        Chrome = new Border { BorderThickness = new Thickness(1), Child = root };
        Chrome.SetResourceReference(Border.BackgroundProperty, Theme.WindowBg);
        Chrome.SetResourceReference(Border.BorderBrushProperty, Theme.Accent);
        Content = Chrome;

        Controls = new Dictionary<string, FrameworkElement>
        {
            ["editor:text"] = _box,
            ["editor:send"] = _send,
            ["editor:sendenter"] = _sendEnter,
            ["editor:close"] = close,
            ["editor:undo"] = _undo,
        };

        _box.Loaded += (_, _) =>
        {
            if (_marks is null && AdornerLayer.GetAdornerLayer(_box) is { } layer)
            {
                _marks = new UnknownWordMarks(_box, IsKnown);
                layer.Add(_marks);
            }
        };
        Activated += (_, _) => _box.Focus();
        Refresh();
    }

    /// <summary>The user asks to send the text; true to press Enter after it.</summary>
    public event Action<bool>? SendRequested;

    public event Action? CloseRequested;

    /// <summary>The suggestions for the word at the caret changed.</summary>
    public event Action? SuggestionsChanged;

    public IReadOnlyList<Suggestion> Suggestions { get; private set; } = [];

    /// <summary>The whole window's content, for a picture of it.</summary>
    public Border Chrome { get; }

    /// <summary>The controls a test looks for.</summary>
    public IReadOnlyDictionary<string, FrameworkElement> Controls { get; }

    public nint Handle => new WindowInteropHelper(this).Handle;

    public string Text
    {
        get => _box.Text;
        set
        {
            // Taken as it is: nothing in it was typed here.
            _editing = true;
            _box.Text = value;
            _box.CaretIndex = value.Length;
            _editing = false;
            _correction = null;
            OnTextReplaced();
        }
    }

    /// <summary>Sets the engine that knows the words of the chosen dictionary; null while it loads.</summary>
    public void SetEngine(PredictionEngine? engine)
    {
        _engine = engine;
        _known.Clear();
        RefreshSoon();
    }

    /// <summary>Says which window the text will go to.</summary>
    public void ShowTarget(string title) => _target.Text = title.Length == 0 ? "" : "Goes to: " + title;

    public void ShowMessage(string text) => _message.Text = text;

    public void FocusText() => _box.Focus();

    /// <summary>The words of the text that the user's own ranking may learn from.</summary>
    public IReadOnlyList<string> PlainWords()
    {
        string text = _box.Text;
        return
        [
            .. EditorText.Words(text, 0, text.Length)
                .Where(word => EditorText.IsPlainWord(text, word.Start, word.Length))
                .Select(word => text.Substring(word.Start, word.Length)),
        ];
    }

    /// <summary>Puts a suggestion in the place of the word the caret is in.</summary>
    public void Accept(Suggestion suggestion)
    {
        string text = _box.Text;
        (int start, int length) = EditorText.WordAt(text, _box.CaretIndex);
        bool atEnd = start + length >= text.Length;
        string inserted = suggestion.Text + (atEnd ? " " : "");
        Replace(start, length, inserted);
        _box.CaretIndex = start + inserted.Length;
        _autoSpaceEnd = atEnd ? start + inserted.Length : -1;
        _correction = null;
        RefreshSoon();
    }

    /// <summary>Shows the settings as they are now.</summary>
    public void Refresh()
    {
        _autoCorrect.IsChecked = _settings.EditorAutoCorrect;
        _autoCapitals.IsChecked = _settings.EditorAutoCapitals;
        UpdateButtons();
        _marks?.InvalidateVisual();
    }

    /// <summary>Closes the window for good, when the program ends.</summary>
    public void CloseForGood()
    {
        _closing = true;
        Close();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        WindowInterop.HideFromAltTab(Handle);
        WindowInterop.RoundCorners(Handle);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Alt+F4 only puts the editor away; the text stays.
        if (!_closing)
        {
            e.Cancel = true;
            CloseRequested?.Invoke();
        }

        base.OnClosing(e);
    }

    /// <summary>A finger swiping at the edge of the text must not move the whole window (WPF's default).</summary>
    protected override void OnManipulationBoundaryFeedback(ManipulationBoundaryFeedbackEventArgs e) => e.Handled = true;

    /// <summary>
    /// Does something that puts the window away, a moment after the finger left it: Windows follows up every touch with a
    /// mouse click at the same place, which would otherwise land on whatever lies behind the window.
    /// </summary>
    private void AfterTouch(Action action)
    {
        long wait = AfterTouchMs - (Environment.TickCount64 - _lastTouchUp);
        if (wait <= 0)
        {
            action();
            return;
        }

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(wait) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            action();
        };
        timer.Start();
    }

    /// <inheritdoc/>
    protected override void OnPreviewTouchUp(TouchEventArgs e)
    {
        _lastTouchUp = Environment.TickCount64;
        base.OnPreviewTouchUp(e);
    }

    private static void SetName(Button button, string name)
    {
        button.ToolTip = name;
        AutomationProperties.SetName(button, name);
    }

    private void Change(Action change)
    {
        change();
        _settingsChanged();
        Refresh();
        _box.Focus();
    }

    private void Do(Action action)
    {
        try
        {
            action();
        }
        catch (ExternalException)
        {
            ShowMessage("Another program is using the clipboard. Try again.");
        }

        _box.Focus();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                e.Handled = true;
                CloseRequested?.Invoke();
                break;

            case Key.Enter when Keyboard.Modifiers == ModifierKeys.Control:
                e.Handled = true;
                SendRequested?.Invoke(false);
                break;

            case Key.Back when _box.SelectionLength == 0 && Keyboard.Modifiers == ModifierKeys.None:
                int caret = _box.CaretIndex;
                if (_correction is { } correction && caret == correction.CaretAfter)
                {
                    // Straight after a correction, Backspace takes it back, and the word is left alone from now on.
                    e.Handled = true;
                    _correction = null;
                    _kept.Add(correction.Typed);
                    Replace(correction.Start, correction.Corrected.Length, correction.Typed);
                }
                else if (caret > 0 && caret - 1 == _capitalAt)
                {
                    _declinedCapitalAt = _capitalAt;
                }

                break;
        }
    }

    private void OnTextChanged()
    {
        if (_editing)
        {
            return;
        }

        string before = _text;
        _text = _box.Text;
        _correction = null;
        _message.Text = "";
        int added = _text.Length - before.Length;
        int caret = _box.CaretIndex;
        bool typed = added == 1 || (added == 2 && caret >= 2 && _text[caret - 2] == '\r' && _text[caret - 1] == '\n');
        int autoSpaceEnd = _autoSpaceEnd;
        _autoSpaceEnd = -1;
        if (typed && caret >= added && _box.SelectionLength == 0)
        {
            OnTyped(caret - added, added, autoSpaceEnd);
        }

        OnTextReplaced();
    }

    private void OnTextReplaced()
    {
        _text = _box.Text;
        UpdateButtons();
        RefreshSoon();
    }

    /// <summary>One character (or a line break) was typed at <paramref name="at"/>.</summary>
    private void OnTyped(int at, int length, int autoSpaceEnd)
    {
        string text = _box.Text;
        char c = text[at];
        if (autoSpaceEnd == at && at > 0 && AttachingPunctuation.Contains(c, StringComparison.Ordinal))
        {
            // "word ." becomes "word." when the space came from a suggestion.
            Replace(at - 1, 1, "");
            return;
        }

        if (char.IsLetter(c))
        {
            if (_settings.EditorAutoCapitals && char.IsLower(c) && at != _declinedCapitalAt
                && (at + 1 == text.Length || !char.IsLetterOrDigit(text[at + 1])) && EditorText.IsSentenceStart(text, at))
            {
                Replace(at, 1, char.ToUpper(c, CultureInfo.CurrentCulture).ToString());
                _capitalAt = at;
            }

            return;
        }

        _declinedCapitalAt = -1;
        if (_settings.EditorAutoCorrect && _engine is not null && (char.IsWhiteSpace(c) || c is ',' or '!' or '?' or ';' or ')'))
        {
            // A full stop may be part of an address: the word before it is looked at once a space follows.
            int end = at;
            while (end > 0 && text[end - 1] is '.' or ':')
            {
                end--;
            }

            CorrectWordBefore(end, at + length);
        }
    }

    private void CorrectWordBefore(int end, int caret)
    {
        string text = _box.Text;
        (int start, int length) = EditorText.WordBefore(text, end);
        string word = text.Substring(start, length);
        if (length == 0 || _kept.Contains(word) || !EditorText.IsPlainWord(text, start, length)
            || _engine!.AutoCorrect(word) is not { } corrected || corrected == word)
        {
            return;
        }

        Replace(start, length, corrected);
        _correction = new Correction(start, word, corrected, caret + corrected.Length - length);
    }

    /// <summary>Replaces a part of the text; the caret keeps its place in the text around it. Undo takes it back on its own.</summary>
    private void Replace(int start, int length, string text)
    {
        int caret = _box.CaretIndex;
        if (caret >= start + length)
        {
            caret += text.Length - length;
        }

        _editing = true;
        try
        {
            _box.Select(start, length);
            _box.SelectedText = text;
            _box.Select(Math.Clamp(caret, 0, _box.Text.Length), 0);
        }
        finally
        {
            _editing = false;
        }

        OnTextReplaced();
    }

    private void UpdateButtons()
    {
        bool any = _box.Text.Length > 0;
        _hint.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        _send.IsEnabled = any;
        _sendEnter.IsEnabled = any;
        _undo.IsEnabled = _box.CanUndo;
        _redo.IsEnabled = _box.CanRedo;
    }

    private bool IsKnown(string word)
    {
        if (_engine is null || _kept.Contains(word))
        {
            return true;
        }

        if (!_known.TryGetValue(word, out bool known))
        {
            if (_known.Count > 5000)
            {
                _known.Clear();
            }

            known = _engine.Knows(word);
            _known[word] = known;
        }

        return known;
    }

    /// <summary>Updates the suggestions and the marks once the keys typed by now are in the text.</summary>
    private void RefreshSoon()
    {
        if (_refreshPending)
        {
            return;
        }

        _refreshPending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _refreshPending = false;
            string text = _box.Text;
            (int start, int length) = _box.SelectionLength == 0 ? EditorText.WordAt(text, _box.CaretIndex) : default;
            IReadOnlyList<Suggestion> suggestions =
                length == 0 || _engine is null ? [] : _engine.Suggest(text.Substring(start, length), MaxSuggestions);
            if (suggestions.Count > 0 || Suggestions.Count > 0)
            {
                Suggestions = suggestions;
                SuggestionsChanged?.Invoke();
            }

            _marks?.InvalidateVisual();
        });
    }

    private sealed record Correction(int Start, string Typed, string Corrected, int CaretAfter);
}
