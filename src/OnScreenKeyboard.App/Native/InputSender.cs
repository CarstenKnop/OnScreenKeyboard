using System.Runtime.InteropServices;
using OnScreenKeyboard.Core.Engine;
using OnScreenKeyboard.Core.Layout;
using OnScreenKeyboard.Touchpad;
using static OnScreenKeyboard.App.Native.NativeMethods;

namespace OnScreenKeyboard.App.Native;

/// <summary>
/// Injects key and mouse events with SendInput.
/// Keys are sent as hardware scan codes, so Windows translates them through the active
/// keyboard layout exactly as for a physical keyboard. Text that no key can produce
/// (emoji, word completions with letters the layout lacks) is sent as Unicode.
/// </summary>
internal sealed class InputSender : IKeySink
{
    /// <summary>Marks every event this app injects (dwExtraInfo), so they can be recognised.</summary>
    public const uint ExtraInfoTag = 0x4F534B31; // "OSK1"

    private const ushort ScanLeftCtrl = 0x1D;
    private const ushort ScanLeftShift = 0x2A;
    private const ushort ScanAlt = 0x38;

    /// <summary>An unassigned virtual key: pressed while Alt or Win is down, it makes Windows treat them as used.</summary>
    private const ushort VkMask = 0xE8;

    private const uint ButtonDownFlags = MOUSEEVENTF_LEFTDOWN | MOUSEEVENTF_RIGHTDOWN | MOUSEEVENTF_MIDDLEDOWN;

    private static readonly int InputSize = Marshal.SizeOf<INPUT>();

    private readonly Lock _gate = new();
    private readonly HashSet<KeyCode> _down = [];

    // Alt, AltGr and Win keys among _down: releasing one of them alone opens a menu bar or Start.
    private readonly HashSet<KeyCode> _menuKeysDown = [];

    // The MOUSEEVENTF_*DOWN flags of the mouse buttons this sender holds down.
    private uint _buttonsDown;

    /// <summary>
    /// When true, left Ctrl is sent around right Alt. Windows normally adds that itself on
    /// AltGr layouts; this is the fallback the specification asks for if it ever does not.
    /// </summary>
    public bool AltGrSendsLeftCtrl { get; set; }

    /// <summary>Number of SendInput calls that Windows refused.</summary>
    public int FailedSends { get; private set; }

    public void KeyDown(KeyDefinition key)
    {
        KeyCode code = KeyCode.Of(key);
        lock (_gate)
        {
            _down.Add(code);
            if (key.Modifier is ModifierKind.Alt or ModifierKind.AltGr or ModifierKind.Win)
            {
                _menuKeysDown.Add(code);
            }

            if (key.Modifier == ModifierKind.AltGr && AltGrSendsLeftCtrl)
            {
                var ctrl = new KeyCode(ScanLeftCtrl, false, 0);
                _down.Add(ctrl);
                Send([KeyInput(ctrl, up: false), KeyInput(code, up: false)]);
                return;
            }

            Send([KeyInput(code, up: false)]);
        }
    }

    public void KeyUp(KeyDefinition key)
    {
        KeyCode code = KeyCode.Of(key);
        lock (_gate)
        {
            _down.Remove(code);
            _menuKeysDown.Remove(code);
            if (key.Modifier == ModifierKind.AltGr && AltGrSendsLeftCtrl)
            {
                var ctrl = new KeyCode(ScanLeftCtrl, false, 0);
                _down.Remove(ctrl);
                Send([KeyInput(code, up: true), KeyInput(ctrl, up: true)]);
                return;
            }

            Send([KeyInput(code, up: true)]);
        }
    }

    /// <summary>
    /// Sends key-up for every key and button-up for every mouse button this sender still holds
    /// down. Safe to call from any thread and more than once; used on hide, exit and from the
    /// crash handlers.
    /// </summary>
    public void ReleaseEverything()
    {
        lock (_gate)
        {
            if (_down.Count == 0 && _buttonsDown == 0)
            {
                return;
            }

            var inputs = new List<INPUT>();
            if (_menuKeysDown.Count > 0)
            {
                inputs.AddRange(MaskInputs());
            }

            inputs.AddRange(_down.Select(code => KeyInput(code, up: true)));
            foreach (uint down in new[] { MOUSEEVENTF_LEFTDOWN, MOUSEEVENTF_RIGHTDOWN, MOUSEEVENTF_MIDDLEDOWN })
            {
                if ((_buttonsDown & down) != 0)
                {
                    // Each UP flag is its DOWN flag shifted left by one.
                    inputs.Add(MouseInput(down << 1, 0, 0, 0));
                }
            }

            _down.Clear();
            _menuKeysDown.Clear();
            _buttonsDown = 0;
            Send([.. inputs]);
        }
    }

    /// <summary>
    /// Call before the keyboard itself (not the user's tap on the key) releases modifiers. An Alt
    /// or Win that goes up without another key having been pressed with it would open the window's
    /// menu bar or the Start menu. An unassigned key pressed first makes Windows treat it as used.
    /// </summary>
    public void MaskMenuKeys()
    {
        lock (_gate)
        {
            if (_menuKeysDown.Count > 0)
            {
                Send(MaskInputs());
            }
        }
    }

    /// <summary>Presses and releases one key by scan code.</summary>
    public void Tap(ushort scanCode, bool extended, int count = 1)
    {
        if (count <= 0)
        {
            return;
        }

        var code = new KeyCode(scanCode, extended, 0);
        var inputs = new INPUT[count * 2];
        for (int i = 0; i < count; i++)
        {
            inputs[i * 2] = KeyInput(code, up: false);
            inputs[(i * 2) + 1] = KeyInput(code, up: true);
        }

        lock (_gate)
        {
            Send(inputs);
        }
    }

    /// <summary>Presses and releases one key while Shift is down.</summary>
    public void TapWithShift(ushort scanCode)
    {
        var shift = new KeyCode(ScanLeftShift, false, 0);
        var code = new KeyCode(scanCode, false, 0);
        lock (_gate)
        {
            Send([KeyInput(shift, up: false), KeyInput(code, up: false), KeyInput(code, up: true), KeyInput(shift, up: true)]);
        }
    }

    /// <summary>
    /// Presses Ctrl+V. The V goes as a virtual key, not a scan code: programs look for the virtual key, and on a
    /// layout that has the V somewhere else the scan code would be another letter.
    /// </summary>
    public void Paste()
    {
        const ushort VkV = 0x56;
        var ctrl = new KeyCode(ScanLeftCtrl, false, 0);
        var v = new KeyCode(0, false, VkV);
        lock (_gate)
        {
            Send([KeyInput(ctrl, up: false), KeyInput(v, up: false), KeyInput(v, up: true), KeyInput(ctrl, up: true)]);
        }
    }

    /// <summary>Sends text as Unicode characters, independent of the keyboard layout.</summary>
    public void SendUnicode(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var inputs = new List<INPUT>((text.Length * 2) + 2);
        inputs.AddRange(WakeInputs());
        foreach (char c in text)
        {
            AddUnicode(inputs, c);
        }

        lock (_gate)
        {
            Send([.. inputs]);
        }
    }

    /// <summary>
    /// Types text the way a keyboard would where the layout allows it (scan codes with Shift or
    /// AltGr), and falls back to Unicode for characters the layout cannot produce with one key.
    /// </summary>
    /// <param name="text">The text to type.</param>
    /// <param name="hkl">Keyboard layout of the window that receives the text; zero when unknown.</param>
    /// <param name="forceUnicode">
    /// True to send every character as Unicode, for example while Caps Lock or a locked Shift would
    /// change the case of keystrokes.
    /// </param>
    public void TypeText(string text, nint hkl, bool forceUnicode)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var inputs = new List<INPUT>(text.Length * 4);
        inputs.AddRange(WakeInputs());
        foreach (char c in text)
        {
            if (hkl == 0 || forceUnicode || char.IsSurrogate(c) || !TryAddAsKeystroke(inputs, c, hkl))
            {
                AddUnicode(inputs, c);
            }
        }

        lock (_gate)
        {
            Send([.. inputs]);
        }
    }

    /// <summary>
    /// Moves the pointer by mouse counts. Windows applies the user's mouse speed and "enhance pointer precision"
    /// to them, so the pointer does not travel exactly that far: use <see cref="MouseMoveTo"/> to place it.
    /// </summary>
    public void MouseMove(int dx, int dy)
    {
        if (dx != 0 || dy != 0)
        {
            SendMouse(MOUSEEVENTF_MOVE, dx, dy, 0);
        }
    }

    /// <summary>
    /// Moves the pointer to a pixel of the virtual desktop, as mouse input (so windows see the movement and a
    /// pointer hidden by touch shows again). Windows does not change an absolute movement by the mouse speed.
    /// </summary>
    public void MouseMoveTo(int x, int y)
    {
        int nx = PadGeometry.ToAbsolute(x, GetSystemMetrics(SM_XVIRTUALSCREEN), GetSystemMetrics(SM_CXVIRTUALSCREEN));
        int ny = PadGeometry.ToAbsolute(y, GetSystemMetrics(SM_YVIRTUALSCREEN), GetSystemMetrics(SM_CYVIRTUALSCREEN));
        SendMouse(MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK, nx, ny, 0);
    }

    /// <summary>Presses or releases a mouse button (one MOUSEEVENTF_*DOWN or *UP flag).</summary>
    public void MouseButton(uint flag)
    {
        lock (_gate)
        {
            // Remembered, so that ReleaseEverything can let go of a button after a crash.
            if ((flag & ButtonDownFlags) != 0)
            {
                _buttonsDown |= flag & ButtonDownFlags;
            }
            else
            {
                _buttonsDown &= ~((flag >> 1) & ButtonDownFlags);
            }

            Send([MouseInput(flag, 0, 0, 0)]);
        }
    }

    public void MouseWheel(int delta, bool horizontal)
    {
        if (delta != 0)
        {
            SendMouse(horizontal ? MOUSEEVENTF_HWHEEL : MOUSEEVENTF_WHEEL, 0, 0, unchecked((uint)delta));
        }
    }

    /// <summary>
    /// Releases modifier keys that Windows still believes are down. Called at start-up: if an
    /// earlier instance was killed while Shift was locked, this un-sticks it.
    /// </summary>
    public static void ReleaseStuckModifiers()
    {
        (int Vk, ushort Scan, bool Ext)[] modifiers =
        [
            (VK_LSHIFT, ScanLeftShift, false),
            (VK_RSHIFT, 0x36, false),
            (VK_LCONTROL, ScanLeftCtrl, false),
            (VK_RCONTROL, ScanLeftCtrl, true),
            (VK_LMENU, ScanAlt, false),
            (VK_RMENU, ScanAlt, true),
            (VK_LWIN, 0x5B, true),
            (VK_RWIN, 0x5C, true),
        ];

        INPUT[] inputs =
        [
            .. modifiers
                .Where(m => GetAsyncKeyState(m.Vk) < 0)
                .Select(m => KeyInput(new KeyCode(m.Scan, m.Ext, 0), up: true)),
        ];

        if (inputs.Length > 0)
        {
            SendInput((uint)inputs.Length, inputs, InputSize);
        }
    }

    private static bool TryAddAsKeystroke(List<INPUT> inputs, char c, nint hkl)
    {
        // Not the others: a key press for a tab would leave the field, and one for an accent would wait for the next letter.
        if (!char.IsLetterOrDigit(c) && c is not (' ' or ',' or '.'))
        {
            return false;
        }

        short result = VkKeyScanEx(c, hkl);
        if (result == -1)
        {
            return false;
        }

        uint vk = (uint)(result & 0xFF);
        int shiftState = (result >> 8) & 0xFF;
        bool shift = (shiftState & 1) != 0;
        bool ctrl = (shiftState & 2) != 0;
        bool alt = (shiftState & 4) != 0;

        // Ctrl+Alt together means AltGr. Anything else (Ctrl alone, Alt alone, kana bits) is not text.
        if ((shiftState & ~7) != 0 || ctrl != alt)
        {
            return false;
        }

        uint scan = MapVirtualKeyEx(vk, MAPVK_VK_TO_VSC, hkl);
        if (scan is 0 or > 0x7F)
        {
            return false;
        }

        var key = new KeyCode((ushort)scan, false, 0);
        var shiftKey = new KeyCode(ScanLeftShift, false, 0);
        var altGrKey = new KeyCode(ScanAlt, true, 0);

        if (shift)
        {
            inputs.Add(KeyInput(shiftKey, up: false));
        }

        if (ctrl)
        {
            inputs.Add(KeyInput(altGrKey, up: false));
        }

        inputs.Add(KeyInput(key, up: false));
        inputs.Add(KeyInput(key, up: true));

        if (ctrl)
        {
            inputs.Add(KeyInput(altGrKey, up: true));
        }

        if (shift)
        {
            inputs.Add(KeyInput(shiftKey, up: true));
        }

        return true;
    }

    private static void AddUnicode(List<INPUT> inputs, char c)
    {
        inputs.Add(UnicodeInput(c, up: false));
        inputs.Add(UnicodeInput(c, up: true));
    }

    private static INPUT KeyInput(KeyCode code, bool up)
    {
        var input = new INPUT { type = INPUT_KEYBOARD };
        uint flags = up ? KEYEVENTF_KEYUP : 0;
        if (code.Vk != 0)
        {
            // Pause has an unusual scan sequence, so it is sent as a virtual key.
            input.U.ki = new KEYBDINPUT { wVk = code.Vk, dwFlags = flags, dwExtraInfo = ExtraInfoTag };
        }
        else
        {
            flags |= KEYEVENTF_SCANCODE;
            if (code.Extended)
            {
                flags |= KEYEVENTF_EXTENDEDKEY;
            }

            input.U.ki = new KEYBDINPUT { wScan = code.Scan, dwFlags = flags, dwExtraInfo = ExtraInfoTag };
        }

        return input;
    }

    private static INPUT UnicodeInput(char c, bool up)
    {
        var input = new INPUT { type = INPUT_KEYBOARD };
        input.U.ki = new KEYBDINPUT
        {
            wScan = c,
            dwFlags = KEYEVENTF_UNICODE | (up ? KEYEVENTF_KEYUP : 0),
            dwExtraInfo = ExtraInfoTag,
        };
        return input;
    }

    /// <summary>
    /// A key that does nothing, to go out before Unicode characters. A program is slow with the first key it ever gets, and
    /// Windows then gives it the character of the next Unicode event instead of the first one ("rrodi" for "Frodi").
    /// </summary>
    private static INPUT[] WakeInputs() => MaskInputs();

    private static INPUT[] MaskInputs()
    {
        var mask = new KeyCode(0, false, VkMask);
        return [KeyInput(mask, up: false), KeyInput(mask, up: true)];
    }

    private static INPUT MouseInput(uint flags, int dx, int dy, uint data)
    {
        var input = new INPUT { type = INPUT_MOUSE };
        input.U.mi = new MOUSEINPUT { dx = dx, dy = dy, mouseData = data, dwFlags = flags, dwExtraInfo = ExtraInfoTag };
        return input;
    }

    private void SendMouse(uint flags, int dx, int dy, uint data)
    {
        lock (_gate)
        {
            Send([MouseInput(flags, dx, dy, data)]);
        }
    }

    private void Send(INPUT[] inputs)
    {
        if (inputs.Length == 0)
        {
            return;
        }

        // SendInput returns the number of events it inserted. It does NOT report input that
        // Windows later drops for privilege reasons (an elevated target window).
        if (SendInput((uint)inputs.Length, inputs, InputSize) != inputs.Length)
        {
            FailedSends++;
        }
    }

    private readonly record struct KeyCode(ushort Scan, bool Extended, ushort Vk)
    {
        public static KeyCode Of(KeyDefinition key) =>
            key.VirtualKey != 0 ? new KeyCode(0, false, key.VirtualKey) : new KeyCode(key.ScanCode, key.Extended, 0);
    }
}
