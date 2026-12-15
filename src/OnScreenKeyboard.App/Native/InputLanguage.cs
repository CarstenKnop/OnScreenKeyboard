using System.Text;
using static OnScreenKeyboard.App.Native.NativeMethods;

namespace OnScreenKeyboard.App.Native;

/// <summary>What a key produces on a given Windows keyboard layout.</summary>
/// <param name="Text">The character(s); empty when the key produces no text.</param>
/// <param name="IsDead">True when the key is a dead key and <paramref name="Text"/> is its accent.</param>
internal readonly record struct KeyTranslation(string Text, bool IsDead)
{
    private readonly string? _text = Text;

    /// <summary>No text at all: the key types nothing (no layout, or nothing on this level, such as AltGr+Q).</summary>
    public static KeyTranslation None => new("", false);

    /// <summary>The character(s); empty, never null, when the key produces no text (also for <c>default</c>).</summary>
    public string Text
    {
        get => _text ?? "";
        init => _text = value;
    }
}

/// <summary>Helpers around Windows keyboard layouts (HKL) of other windows.</summary>
internal static class InputLanguage
{
    /// <summary>Layout handles that were not in the user's list until this app loaded them.</summary>
    private static readonly HashSet<nint> LoadedByUs = [];

    /// <summary>
    /// The "device" half of an HKL. For the standard layouts it equals the low word of the KLID
    /// (0x0406 Danish, 0x0409 US, 0x0809 UK), whatever the input language half says.
    /// </summary>
    public static ushort DeviceOf(nint hkl) => (ushort)((hkl >> 16) & 0xFFFF);

    /// <summary>The KLID of a standard layout handle, or an empty string when it cannot be derived.</summary>
    public static string KlidOf(nint hkl)
    {
        ushort device = DeviceOf(hkl);

        // 0xFxxx is an index into the registry for variant layouts (Dvorak and friends), not a KLID.
        return hkl == 0 || (device & 0xF000) == 0xF000 ? "" : $"0000{device:X4}";
    }

    /// <summary>The foreground window, its process and the keyboard layout its thread uses.</summary>
    public static nint GetForegroundLayout(out nint window, out uint processId)
    {
        window = GetForegroundWindow();
        processId = 0;
        if (window == 0)
        {
            return 0;
        }

        uint thread = GetWindowThreadProcessId(window, out processId);
        return thread == 0 ? 0 : GetKeyboardLayout(thread);
    }

    /// <summary>
    /// Returns a layout handle for the KLID. A handle the user already has is preferred, so
    /// their input language (and with it spell checking) stays what it was; only when none
    /// matches is the layout loaded, which adds it to the language switcher for this session.
    /// </summary>
    public static nint FindOrLoad(string klid)
    {
        ushort device = Convert.ToUInt16(klid[^4..], 16);

        int count = GetKeyboardLayoutList(0, null);
        if (count > 0)
        {
            var list = new nint[count];
            count = GetKeyboardLayoutList(count, list);
            for (int i = 0; i < count; i++)
            {
                if (DeviceOf(list[i]) == device)
                {
                    return list[i];
                }
            }
        }

        nint loaded = LoadKeyboardLayoutW(klid, KLF_NOTELLSHELL);
        if (loaded != 0)
        {
            lock (LoadedByUs)
            {
                LoadedByUs.Add(loaded);
            }
        }

        return loaded;
    }

    /// <summary>
    /// Removes the layouts this app added to the session, so the user's language switcher looks
    /// the way it did before the keyboard started. Windows that still use such a layout fall back
    /// to the user's default one.
    /// </summary>
    public static void UnloadLoaded()
    {
        nint[] handles;
        lock (LoadedByUs)
        {
            handles = [.. LoadedByUs];
            LoadedByUs.Clear();
        }

        foreach (nint hkl in handles)
        {
            UnloadKeyboardLayout(hkl);
        }
    }

    /// <summary>The virtual key that a physical (non-extended) key has in a layout; 0 when unknown.</summary>
    public static uint VirtualKeyOf(ushort scanCode, nint hkl) =>
        hkl == 0 ? 0 : MapVirtualKeyEx(scanCode, MAPVK_VSC_TO_VK_EX, hkl);

    /// <summary>Asks a window to switch to the given keyboard layout.</summary>
    public static bool RequestSwitch(nint window, nint hkl) =>
        window != 0 && hkl != 0 && PostMessage(window, WM_INPUTLANGCHANGEREQUEST, 0, hkl);

    /// <summary>
    /// Asks Windows which character a physical key produces. Nothing is typed and the
    /// dead-key state of the system is left alone.
    /// </summary>
    public static KeyTranslation Translate(ushort scanCode, nint hkl, bool shift, bool altGr, bool capsLock)
    {
        if (hkl == 0)
        {
            return KeyTranslation.None;
        }

        uint vk = MapVirtualKeyEx(scanCode, MAPVK_VSC_TO_VK_EX, hkl);
        if (vk == 0)
        {
            return KeyTranslation.None;
        }

        var state = new byte[256];
        if (shift)
        {
            state[VK_SHIFT] = 0x80;
        }

        if (altGr)
        {
            state[VK_CONTROL] = 0x80;
            state[VK_MENU] = 0x80;
        }

        if (capsLock)
        {
            state[VK_CAPITAL] = 0x01;
        }

        var buffer = new char[8];

        // Flag bit 2: do not change the kernel keyboard state (Windows 10 1607 and later).
        int result = ToUnicodeEx(vk, scanCode, state, buffer, buffer.Length, 4, hkl);
        if (result == 0)
        {
            return KeyTranslation.None;
        }

        int length = Math.Min(Math.Abs(result), buffer.Length);
        var text = new StringBuilder(length);
        for (int i = 0; i < length; i++)
        {
            if (!char.IsControl(buffer[i]))
            {
                text.Append(buffer[i]);
            }
        }

        return new KeyTranslation(text.ToString(), result < 0);
    }

    /// <summary>
    /// Combines a waiting accent (dead key) with the next character the way Windows does for the
    /// layout <paramref name="hkl"/>: acute + e gives é, an accent followed by a space gives the
    /// accent itself, and a pair the layout does not combine gives both characters (also two
    /// accents in a row). The result is itself an accent that waits again only where the layout
    /// says so. The layout's own accent table decides; without it (no layout known, or a table that
    /// cannot be read) the common accents combine with letters of Latin-1 only.
    /// </summary>
    public static KeyTranslation ComposeDeadKey(string accent, string next, nint hkl)
    {
        if (accent.Length == 0 || next.Length == 0)
        {
            return new KeyTranslation(accent + next, false);
        }

        if (accent.Length == 1 && next.Length == 1 && DeadKeyTable.For(hkl) is { } table)
        {
            return table.TryGetValue(DeadKeyTable.Key(accent[0], next[0]), out DeadKeyTable.Entry entry)
                ? new KeyTranslation(entry.Composed.ToString(), entry.IsDead)
                : new KeyTranslation(accent + next, false);
        }

        return new KeyTranslation(ComposeLatin1(accent, next), false);
    }

    /// <summary>
    /// The fallback: what the Danish, German, French and similar layouts do. The five common
    /// accents combine with a letter when the result is in Latin-1 (é, ü, ñ, but no ś or ǹ, which
    /// such layouts type as two characters), and a space gives the accent itself.
    /// </summary>
    private static string ComposeLatin1(string accent, string next)
    {
        if (next == " ")
        {
            return accent;
        }

        char combining = accent switch
        {
            "´" => '́', // acute
            "`" => '̀', // grave
            "¨" => '̈', // diaeresis
            "^" => '̂', // circumflex
            "~" => '̃', // tilde
            _ => '\0',
        };

        if (combining != '\0' && next.Length == 1 && char.IsLetter(next[0]))
        {
            string composed = (next + combining).Normalize(NormalizationForm.FormC);
            if (composed.Length == 1 && composed[0] <= 'ÿ')
            {
                return composed;
            }
        }

        return accent + next;
    }
}
