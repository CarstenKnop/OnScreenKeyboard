using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using OnScreenKeyboard.App.Native;
using OnScreenKeyboard.App.Views;
using static OnScreenKeyboard.App.Native.NativeMethods;

namespace OnScreenKeyboard.App;

/// <summary>The text editor: opens above the keyboard, gets the keys while it is in front, and sends its text to the window behind.</summary>
internal sealed partial class MainWindow
{
    /// <summary>How many characters go out at a time, so that the program that gets them keeps up.</summary>
    private const int SendChunk = 24;

    private readonly DispatcherTimer _editorTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private TextEditorWindow? _editor;
    private bool _editorSending;

    /// <summary>True while the text editor has the keys: suggestions and corrections are its own then.</summary>
    private bool EditorActive => _editor is { IsVisible: true, IsActive: true };

    /// <summary>True while the text editor is on screen or sends its text: the keyboard does not close by itself then.</summary>
    private bool EditorInUse => _editorSending || _editor is { IsVisible: true };

    private void InitializeEditor() =>
        _editorTimer.Tick += (_, _) =>
        {
            if (IsTouched())
            {
                return;
            }

            _editorTimer.Stop();
            if (_shown && !_passwordField && _settings.EditorAutoOpen && !EditorInUse)
            {
                OpenEditor();
            }
        };

    private void ToggleEditor()
    {
        if (_editor is { IsVisible: true })
        {
            CloseEditor(giveFocusBack: true);
        }
        else
        {
            OpenEditor();
        }
    }

    /// <summary>The setting "open by itself": a moment after a text field was touched, once the touched program has settled.</summary>
    private void OpenEditorSoon()
    {
        _editorTimer.Stop();
        _editorTimer.Start();
    }

    private void OpenEditor()
    {
        if (!_shown || _editorSending)
        {
            return;
        }

        bool forPicture = _options.ScreenshotPath is not null;
        TextEditorWindow editor = _editor ??= CreateEditor();
        ShowPanel(ActivePanel.Keys);
        editor.ShowMessage("");
        editor.Refresh();
        editor.ShowActivated = !forPicture;
        new WindowInteropHelper(editor).EnsureHandle();
        PlaceEditor();
        if (forPicture)
        {
            editor.ShowTarget("Notes");
        }
        else
        {
            ShowEditorTarget();
        }

        editor.Show();

        // Again: on a monitor with another scale Windows may have changed the size when it was shown.
        PlaceEditor();
        if (!forPicture)
        {
            editor.Activate();
            SetForegroundWindow(editor.Handle);
            editor.FocusText();
        }

        UpdateToolbar();
        RequestStateDump();
    }

    private TextEditorWindow CreateEditor()
    {
        var editor = new TextEditorWindow(_settings, () => SettingsChanged?.Invoke());
        editor.SetEngine(_dictionary?.Engine);
        editor.SendRequested += withEnter => _ = SendEditorTextAsync(withEnter);
        editor.CloseRequested += () => CloseEditor(giveFocusBack: true);
        editor.SuggestionsChanged += UpdateSuggestionBar;
        editor.Activated += (_, _) => OnEditorActiveChanged();
        editor.Deactivated += (_, _) => OnEditorActiveChanged();
        return editor;
    }

    private void OnEditorActiveChanged()
    {
        // While the editor has the keys, what is typed is none of the tracker's business: it follows the window behind.
        UpdateTrackerPrivacy();
        if (EditorActive)
        {
            ShowEditorTarget();
        }

        PollTarget();
        UpdateSuggestionBar();
        RequestStateDump();
    }

    private void ShowEditorTarget()
    {
        nint target = _foreground?.LastApplicationWindow ?? 0;
        _editor?.ShowTarget(target != 0 && IsWindow(target) && !ForegroundTracker.IsDesktop(target) ? WindowInterop.GetTitle(target) : "");
    }

    /// <summary>Puts the editor away; its text stays for the next time.</summary>
    private void CloseEditor(bool giveFocusBack)
    {
        _editorTimer.Stop();
        if (_editor is not { IsVisible: true } editor)
        {
            return;
        }

        ReleaseAllInput();
        if (giveFocusBack)
        {
            // Before the editor goes: only the program in front may hand the focus on.
            _foreground?.RestoreApplicationWindow();
        }

        editor.Hide();
        _tracker.StartAfresh();
        UpdateTrackerPrivacy();
        UpdateSuggestionBar();
        UpdateToolbar();
        RequestStateDump();
    }

    /// <summary>The editor sits right above the keyboard, or where there is room near a floating one.</summary>
    private void PlaceEditor()
    {
        if (_editor is not { } editor || editor.Handle == 0 || _hwnd == 0)
        {
            return;
        }

        Int32Rect keyboard = WindowInterop.GetBounds(_hwnd);
        ScreenInfo screen = WindowInterop.GetScreen(_hwnd);
        int Pixels(double dip) => (int)Math.Round(dip * screen.Scale);

        int gap = Pixels(6);
        int wanted = Pixels(270);
        int least = Pixels(190);
        int width = Math.Min(Math.Min(Math.Max(keyboard.Width, Pixels(760)), screen.Work.Width), Pixels(1200));
        int x = Math.Clamp(keyboard.X + ((keyboard.Width - width) / 2), screen.Work.X, Math.Max(screen.Work.X, screen.WorkRight - width));

        int above = keyboard.Y - gap - screen.Work.Y;
        int below = screen.WorkBottom - keyboard.Y - keyboard.Height - gap;
        bool onTop = above >= wanted || above >= below;
        int height = Math.Min(wanted, onTop ? above : below);
        int y = onTop ? keyboard.Y - gap - height : keyboard.Y + keyboard.Height + gap;
        if (height < least)
        {
            // No room on either side: at the top of the screen, over the keyboard's upper edge if need be.
            height = least;
            y = screen.Work.Y;
        }

        WindowInterop.SetBounds(editor.Handle, x, y, width, height);
    }

    /// <summary>Types the editor's text into the window the user came from.</summary>
    private async Task SendEditorTextAsync(bool withEnter)
    {
        if (_editorSending || _editor is not { IsVisible: true } editor || editor.Text.Length == 0)
        {
            return;
        }

        nint target = _foreground?.LastApplicationWindow ?? 0;
        if (target == 0 || !IsWindow(target) || !IsWindowVisible(target))
        {
            editor.ShowMessage("The window to send to is gone. Tap a text field, then tap here and send again.");
            return;
        }

        GetWindowThreadProcessId(target, out uint processId);
        if (ProcessIntegrity.IsInputBlocked(processId))
        {
            editor.ShowMessage("That window runs as administrator: the keyboard cannot type into it.");
            return;
        }

        _editorSending = true;
        string text = editor.Text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        try
        {
            ReleaseAllInput();
            SetForegroundWindow(target);
            for (int waited = 0; GetForegroundWindow() != target && waited < 1000; waited += 20)
            {
                await Task.Delay(20);
            }

            if (GetForegroundWindow() != target)
            {
                editor.ShowMessage("The other window did not come forward. Tap its text field, then tap here and send again.");
                return;
            }

            // The window gives its text field the focus back by itself; that takes a moment.
            editor.Hide();
            await Task.Delay(180);
            int sent = await TypeIntoAsync(target, text);
            if (sent < text.Length)
            {
                // Another window came to the front: it must not get the rest.
                editor.Text = text[sent..].Replace("\n", Environment.NewLine, StringComparison.Ordinal);
                editor.ShowMessage("Another window came forward. What was not sent is still here.");
                editor.ShowActivated = false;
                editor.Show();
                PlaceEditor();
                return;
            }

            if (withEnter)
            {
                await Task.Delay(60);
                if (GetForegroundWindow() == target)
                {
                    _sender.Tap(ScanEnter, extended: false);
                }
            }

            if (!_passwordField)
            {
                _tracker.LearnWords(editor.PlainWords());
            }

            editor.Text = "";
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            // The program is closing, or a window went away meanwhile.
            _sender.ReleaseEverything();
        }
        finally
        {
            _editorSending = false;
            _tracker.StartAfresh();
            UpdateTrackerPrivacy();
            UpdateSuggestionBar();
            UpdateToolbar();
            RequestStateDump();
        }
    }

    /// <summary>Types text into a window for as long as it stays in front; returns how much of it went out.</summary>
    private async Task<int> TypeIntoAsync(nint target, string text)
    {
        int sent = 0;
        while (sent < text.Length && GetForegroundWindow() == target)
        {
            if (text[sent] == '\n')
            {
                // Shift+Enter: a new line also where Enter alone would send the message.
                _sender.TapWithShift(ScanEnter);
                sent++;
            }
            else
            {
                int lineEnd = text.IndexOf('\n', sent);
                int length = Math.Min((lineEnd < 0 ? text.Length : lineEnd) - sent, SendChunk);
                if (char.IsHighSurrogate(text[sent + length - 1]) && sent + length < text.Length)
                {
                    // Never half an emoji.
                    length++;
                }

                // Key presses where the window's layout has the character: every program knows those.
                _sender.TypeText(text.Substring(sent, length), InputLanguage.GetForegroundLayout(out _, out _), forceUnicode: _capsLock);
                sent += length;
            }

            await Task.Delay(12);
        }

        return sent;
    }
}
