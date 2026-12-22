using System.Windows.Threading;
using OnScreenKeyboard.App.Native;
using OnScreenKeyboard.App.Services;
using OnScreenKeyboard.App.Views;
using OnScreenKeyboard.Core.Clipboard;

namespace OnScreenKeyboard.App;

/// <summary>
/// The clipboard panel's memory: the texts copied lately (in memory only, and only while the settings allow it) and
/// the ones the user keeps (saved encrypted beside the settings). A tap on a text puts it on the clipboard and
/// presses Ctrl+V in the window the user types in.
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>How often a clipboard that another program holds open is tried again before the copy is let go.</summary>
    private const int ClipboardTries = 8;

    private readonly ClipboardHistory _clipboard = new();
    private readonly DispatcherTimer _clipboardRetry = new() { Interval = TimeSpan.FromMilliseconds(60) };
    private ClipboardPanel? _clipboardPanel;
    private int _clipboardTry;
    private string[] _savedKept = [];

    private void InitializeClipboard()
    {
        // After InitializeRecords: a test with a data folder of its own reads and writes the kept texts there.
        if (_options.KeepsRecords)
        {
            _clipboard.RestoreKept(UserFiles.LoadKeptClips());
            _savedKept = [.. _clipboard.Kept];
        }

        foreach (string clip in _options.Clips)
        {
            _clipboard.Add(clip);
        }

        _clipboard.Changed += SaveKeptClips;
        _clipboardRetry.Tick += (_, _) => ReadClipboard();
    }

    /// <summary>Something new was copied (WM_CLIPBOARDUPDATE); the keyboard's own paste makes one too.</summary>
    private void OnClipboardUpdate()
    {
        _clipboardTry = 0;
        ReadClipboard();
    }

    private void ReadClipboard()
    {
        _clipboardRetry.Stop();

        // Nothing is noted from a password field, nor what a password manager marks as not to be kept. A test never
        // reads what the user copied (it gets its texts from --clip).
        if (!_settings.RememberClipboard || _passwordField || _options.TestMode)
        {
            return;
        }

        switch (ClipboardText.Read(_hwnd, out string? text))
        {
            case ClipboardRead.Text:
                _clipboard.Add(text);
                break;

            case ClipboardRead.Busy when ++_clipboardTry < ClipboardTries:
                _clipboardRetry.Start();
                break;
        }
    }

    /// <summary>Switched off, the texts copied lately are forgotten at once; the kept ones stay.</summary>
    private void ApplyRememberClipboard()
    {
        if (!_settings.RememberClipboard)
        {
            _clipboard.ClearRecent();
        }

        _clipboardPanel?.Refresh();
    }

    /// <summary>Saves the kept texts when they changed.</summary>
    private void SaveKeptClips()
    {
        if (!_options.KeepsRecords || _clipboard.Kept.SequenceEqual(_savedKept, StringComparer.Ordinal))
        {
            return;
        }

        _savedKept = [.. _clipboard.Kept];
        UserFiles.SaveKeptClips(_savedKept);
    }

    /// <summary>
    /// Pastes a text from the panel: back to the keys, then, once Windows is done with the tap, the text goes on the
    /// clipboard and Ctrl+V into the window the user types in (the keyboard never takes the focus from it).
    /// </summary>
    private void PasteClip(string text)
    {
        ShowPanel(ActivePanel.Keys);
        AfterTouch(() =>
        {
            if (!ClipboardText.Set(_hwnd, text))
            {
                return;
            }

            _sender.MaskMenuKeys();
            _engine.ReleaseLatchedModifiers();
            _sender.Paste();
            _tracker.StartAfresh();
        });
    }
}
