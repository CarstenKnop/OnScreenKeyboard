using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using OnScreenKeyboard.App.Native;
using OnScreenKeyboard.App.Views;
using OnScreenKeyboard.Core.Engine;
using OnScreenKeyboard.Core.Layout;

namespace OnScreenKeyboard.App;

/// <summary>
/// Test mode only (--dump-state FILE): after anything changes, the keyboard writes what it shows
/// to a JSON file, so a test can find keys and buttons on the screen and check the result of
/// every touch. All rectangles are physical screen pixels. Writes are bundled (a few tens of
/// milliseconds) and atomic (written next to the file, then moved over it).
/// </summary>
internal sealed partial class MainWindow
{
    private DispatcherTimer? _dumpTimer;
    private long _dumpSequence;

    /// <summary>Writes the state file a moment from now (several requests in a row give one write).</summary>
    private void RequestStateDump()
    {
        if (_options.DumpStatePath is null)
        {
            return;
        }

        if (_dumpTimer is null)
        {
            _dumpTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(30) };
            _dumpTimer.Tick += (_, _) =>
            {
                _dumpTimer.Stop();
                WriteStateDump();
            };
        }

        if (!_dumpTimer.IsEnabled)
        {
            _dumpTimer.Start();
        }
    }

    private void RequestStateDumpIfEmoji()
    {
        if (_panel == ActivePanel.Emoji)
        {
            RequestStateDump();
        }
    }

    /// <summary>Writes the state file now; used before the program exits.</summary>
    public void FlushStateDump()
    {
        if (_dumpTimer is { IsEnabled: true })
        {
            _dumpTimer.Stop();
            WriteStateDump();
        }
    }

    private void WriteStateDump()
    {
        string? path = _options.DumpStatePath;
        if (path is null)
        {
            return;
        }

        try
        {
            string temp = path + ".tmp";
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            {
                WriteState(json);
            }

            File.Move(temp, path, overwrite: true);
        }
        catch (IOException)
        {
            // The test is reading the file right now: try again shortly.
            RequestStateDump();
        }
        catch (UnauthorizedAccessException)
        {
            RequestStateDump();
        }
    }

    private void WriteState(Utf8JsonWriter json)
    {
        json.WriteStartObject();
        json.WriteNumber("seq", ++_dumpSequence);
        json.WriteNumber("pid", Environment.ProcessId);
        json.WriteNumber("hwnd", (long)_hwnd);
        json.WriteString("layout", _layout.Id);
        json.WriteString("targetKlid", _targetKlid);
        json.WriteString("placement", _placement.ToString());
        json.WriteBoolean("shown", _shown);
        json.WriteBoolean("autoShown", _autoShown);
        json.WriteString("panel", _panel.ToString());
        json.WriteString("badge", _badge.Text);

        json.WriteStartObject("window");
        Int32Rect window = _hwnd != 0 ? WindowInterop.GetBounds(_hwnd) : default;
        WriteRect(json, window.X, window.Y, window.Width, window.Height);
        json.WriteEndObject();

        json.WriteStartObject("visible");
        json.WriteBoolean("function", _keys.ShowFunctionRow);
        json.WriteBoolean("nav", _keys.ShowNav);
        json.WriteBoolean("numpad", _keys.ShowNumpad);
        json.WriteBoolean("emoji", _panel == ActivePanel.Emoji);
        json.WriteBoolean("settings", _panel == ActivePanel.Settings);
        json.WriteBoolean("touchpad", _touchpadHost.Visibility == Visibility.Visible);
        json.WriteBoolean("suggestions", _settings.ShowSuggestions);
        json.WriteEndObject();

        // Who moves the pointer for the mouse pad: "windows" (its touchpad engine), "windows-preparing" or "own".
        json.WriteString("padEngine", _touchpadPanel?.Engine ?? "");
        json.WriteNumber("touches", _touchNumber);

        // Mouse button messages ignored as the copy Windows makes of a finger, and how many of them WPF alone
        // would have taken for a real mouse click.
        json.WriteNumber("fingerCopies", _fingerCopies);
        json.WriteNumber("fingerCopiesWpfMissed", _fingerCopiesWpfMissed);

        bool onScreen = _shown && IsVisible;

        json.WriteStartArray("keys");
        if (onScreen && _panel == ActivePanel.Keys)
        {
            foreach (KeyCap cap in _keys.Caps)
            {
                if (TryScreenRect(_keys, cap.Cell, out Int32Rect r))
                {
                    json.WriteStartObject();
                    json.WriteString("id", cap.Key.Id);
                    WriteRect(json, r.X, r.Y, r.Width, r.Height);
                    json.WriteEndObject();
                }
            }
        }

        json.WriteEndArray();

        json.WriteStartArray("controls");
        if (onScreen)
        {
            foreach ((string id, FrameworkElement element) in _controls)
            {
                WriteControl(json, id, element, null, window);
            }

            foreach ((int i, FrameworkElement element, string text) in _suggestions.Items)
            {
                WriteControl(json, "suggestion:" + i, element, text, window);
            }

            if (_editor is { IsVisible: true } editor)
            {
                Int32Rect editorWindow = WindowInterop.GetBounds(editor.Handle);
                foreach ((string id, FrameworkElement element) in editor.Controls)
                {
                    WriteControl(json, id, element, null, editorWindow);
                }
            }

            if (_panel == ActivePanel.Emoji && _emojiPanel is not null)
            {
                int n = 0;
                foreach ((FrameworkElement element, string emoji) in _emojiPanel.VisibleCells())
                {
                    WriteControl(json, "emoji:" + n, element, emoji, window);
                    n++;
                }

                foreach ((string id, FrameworkElement element) in _emojiPanel.VisibleControls())
                {
                    WriteControl(json, id, element, null, window);
                }
            }
            else if (_panel == ActivePanel.Settings && _settingsPanel is not null)
            {
                // Numbered from the top of the page, so a button keeps its id while the page scrolls.
                foreach ((int index, FrameworkElement button) in _settingsPanel.VisibleChoices())
                {
                    WriteControl(json, "setting:" + index, button, null, window);
                }
            }
        }

        json.WriteEndArray();

        // How far the pages that exist are scrolled (DIP).
        json.WriteStartObject("scroll");
        if (_emojiPanel is not null)
        {
            json.WriteNumber("emoji", Math.Round(_emojiPanel.ScrollOffset, 1));
        }

        if (_settingsPanel is not null)
        {
            json.WriteNumber("settings", Math.Round(_settingsPanel.ScrollOffset, 1));
        }

        json.WriteEndObject();

        json.WriteStartObject("modifiers");
        foreach (KeyDefinition key in _layout.Keys.Where(k => k.Type == KeyType.Modifier).DistinctBy(k => k.Id))
        {
            json.WriteString(key.Id, _engine.GetModifierState(key).ToString());
        }

        json.WriteEndObject();

        json.WriteStartObject("locks");
        json.WriteBoolean("caps", _capsLock);
        json.WriteBoolean("num", _numLock);
        json.WriteBoolean("scroll", _scrollLock);
        json.WriteEndObject();

        // What the suggestion bar shows (it shows nothing while Ctrl, Alt, Win or AltGr is down).
        json.WriteStartArray("suggestions");
        foreach (var suggestion in _shownSuggestions)
        {
            json.WriteStringValue(suggestion.Text);
        }

        json.WriteEndArray();

        json.WriteString("dictionary", DictionaryLayout.Id);
        json.WriteBoolean("dictionaryLoaded", _dictionary is not null);
        json.WriteStartObject("editor");
        json.WriteBoolean("visible", _editor is { IsVisible: true });
        json.WriteBoolean("active", EditorActive);
        json.WriteString("text", _editor?.Text ?? "");
        json.WriteNumber("target", (long)(_foreground?.LastApplicationWindow ?? 0));
        json.WriteEndObject();
        json.WriteNumber("heatmapTouches", _heatmap.Total);

        json.WriteNumber("failedSends", _sender.FailedSends);
        json.WriteEndObject();
    }

    /// <summary>Saves a picture of the keyboard as it is drawn now (PNG, physical pixels).</summary>
    public void SaveScreenshot(string path)
    {
        UpdateLayout();
        DpiScale dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this);
        int width = (int)Math.Ceiling(_chrome.ActualWidth * dpi.DpiScaleX);
        int height = (int)Math.Ceiling(_chrome.ActualHeight * dpi.DpiScaleY);
        if (width <= 0 || height <= 0)
        {
            throw new InvalidOperationException("The keyboard has not been laid out yet.");
        }

        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(
            width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(_chrome);
        if (_editor is { IsVisible: true } editor)
        {
            bitmap = WithEditorAbove(bitmap, editor, dpi);
        }

        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        string? folder = Path.GetDirectoryName(Path.GetFullPath(path));
        if (folder is not null)
        {
            Directory.CreateDirectory(folder);
        }

        using var file = File.Create(path);
        encoder.Save(file);
    }

    /// <summary>A picture of the text editor above one of the keyboard, as they stand on the screen.</summary>
    private static System.Windows.Media.Imaging.RenderTargetBitmap WithEditorAbove(
        System.Windows.Media.Imaging.BitmapSource keyboard, TextEditorWindow editor, DpiScale dpi)
    {
        editor.UpdateLayout();
        int width = (int)Math.Ceiling(editor.Chrome.ActualWidth * dpi.DpiScaleX);
        int height = (int)Math.Ceiling(editor.Chrome.ActualHeight * dpi.DpiScaleY);
        var top = new System.Windows.Media.Imaging.RenderTargetBitmap(
            width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, System.Windows.Media.PixelFormats.Pbgra32);
        top.Render(editor.Chrome);

        double gap = 6;
        var both = new System.Windows.Media.DrawingVisual();
        using (System.Windows.Media.DrawingContext context = both.RenderOpen())
        {
            context.DrawImage(top, new Rect((keyboard.Width - top.Width) / 2, 0, top.Width, top.Height));
            context.DrawImage(keyboard, new Rect(0, top.Height + gap, keyboard.Width, keyboard.Height));
        }

        var result = new System.Windows.Media.Imaging.RenderTargetBitmap(
            keyboard.PixelWidth,
            height + keyboard.PixelHeight + (int)Math.Ceiling(gap * dpi.DpiScaleY),
            dpi.PixelsPerInchX,
            dpi.PixelsPerInchY,
            System.Windows.Media.PixelFormats.Pbgra32);
        result.Render(both);
        return result;
    }

    /// <summary>Writes a control, unless it is hidden or cut off (its centre outside the window), so a test never taps beside the keyboard.</summary>
    private static void WriteControl(Utf8JsonWriter json, string id, FrameworkElement element, string? text, Int32Rect window)
    {
        if (!element.IsVisible || element.ActualWidth <= 0 || element.ActualHeight <= 0)
        {
            return;
        }

        if (!TryScreenRect(element, new Rect(0, 0, element.ActualWidth, element.ActualHeight), out Int32Rect r))
        {
            return;
        }

        int centreX = r.X + (r.Width / 2);
        int centreY = r.Y + (r.Height / 2);
        if (centreX < window.X || centreY < window.Y || centreX >= window.X + window.Width || centreY >= window.Y + window.Height)
        {
            return;
        }

        json.WriteStartObject();
        json.WriteString("id", id);
        WriteRect(json, r.X, r.Y, r.Width, r.Height);
        text ??= element switch
        {
            System.Windows.Controls.Primitives.ToggleButton toggle => toggle.IsChecked == true ? "on" : "off",
            System.Windows.Controls.ContentControl { Content: string s } => s,
            _ => null,
        };

        if (text is not null)
        {
            json.WriteString("text", text);
        }

        json.WriteEndObject();
    }

    private static void WriteRect(Utf8JsonWriter json, int x, int y, int w, int h)
    {
        json.WriteNumber("x", x);
        json.WriteNumber("y", y);
        json.WriteNumber("w", w);
        json.WriteNumber("h", h);
    }

    /// <summary>A rectangle of an element in physical screen pixels (rounded inwards by less than a pixel).</summary>
    private static bool TryScreenRect(UIElement element, Rect rect, out Int32Rect result)
    {
        result = default;
        if (PresentationSource.FromVisual(element) is null)
        {
            return false;
        }

        try
        {
            Point a = element.PointToScreen(rect.TopLeft);
            Point b = element.PointToScreen(rect.BottomRight);
            int x = (int)Math.Round(Math.Min(a.X, b.X));
            int y = (int)Math.Round(Math.Min(a.Y, b.Y));
            int w = (int)Math.Round(Math.Abs(b.X - a.X));
            int h = (int)Math.Round(Math.Abs(b.Y - a.Y));
            result = new Int32Rect(x, y, w, h);
            return w > 0 && h > 0;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }
}
