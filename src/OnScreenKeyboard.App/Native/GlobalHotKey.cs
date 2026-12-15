using static OnScreenKeyboard.App.Native.NativeMethods;

namespace OnScreenKeyboard.App.Native;

/// <summary>A system-wide hotkey such as Ctrl+Alt+K that shows or hides the keyboard.</summary>
internal sealed class GlobalHotKey : IDisposable
{
    private const int HotKeyId = 0x4F4B;

    private readonly MessageWindow _window;
    private bool _registered;

    public GlobalHotKey(MessageWindow window)
    {
        _window = window;
        _window.AddHook(WndProc);
    }

    public event Action? Pressed;

    /// <summary>
    /// Registers the hotkey described by text such as "Ctrl+Alt+K". Returns false when the text
    /// is empty or not understood, or when another program already owns the combination.
    /// </summary>
    public bool Register(string? gesture)
    {
        Unregister();
        if (!TryParse(gesture, out uint modifiers, out uint key))
        {
            return false;
        }

        _registered = RegisterHotKey(_window.Handle, HotKeyId, modifiers | MOD_NOREPEAT, key);
        return _registered;
    }

    public void Dispose()
    {
        Unregister();
        _window.RemoveHook(WndProc);
    }

    /// <summary>Parses "Ctrl+Alt+K", "Win+Shift+F12" and the like. At least one modifier is required.</summary>
    internal static bool TryParse(string? gesture, out uint modifiers, out uint key)
    {
        modifiers = 0;
        key = 0;
        foreach (string part in (gesture ?? "").Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (part.ToUpperInvariant())
            {
                case "CTRL" or "CONTROL":
                    modifiers |= MOD_CONTROL;
                    break;
                case "ALT":
                    modifiers |= MOD_ALT;
                    break;
                case "SHIFT":
                    modifiers |= MOD_SHIFT;
                    break;
                case "WIN":
                    modifiers |= MOD_WIN;
                    break;
                case { Length: 1 } letter when char.IsAsciiLetterOrDigit(letter[0]):
                    // The virtual-key codes of A-Z and 0-9 are their ASCII codes.
                    key = letter[0];
                    break;
                case { Length: > 1 } function when function[0] == 'F' && int.TryParse(function.AsSpan(1), out int n) && n is >= 1 and <= 24:
                    key = (uint)(0x70 + n - 1);
                    break;
                default:
                    return false;
            }
        }

        return modifiers != 0 && key != 0;
    }

    private void Unregister()
    {
        if (_registered)
        {
            UnregisterHotKey(_window.Handle, HotKeyId);
            _registered = false;
        }
    }

    private nint WndProc(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == WM_HOTKEY && wParam == HotKeyId)
        {
            handled = true;
            Pressed?.Invoke();
        }

        return 0;
    }
}
