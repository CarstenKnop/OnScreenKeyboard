using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace OnScreenKeyboard.LayoutGen;

/// <summary>
/// Loads Windows keyboard layouts for querying and puts the list of loaded layouts back when it is
/// disposed. A layout is loaded without activating it and without telling the shell, so the active
/// input language of the user does not change.
/// </summary>
internal sealed class KeyboardLayoutSession : IDisposable
{
    private const string LayoutsRegistryKey = @"SYSTEM\CurrentControlSet\Control\Keyboard Layouts";

    private readonly TextWriter _diagnostics;
    private readonly nint[] _layoutsAtStart;
    private readonly List<nint> _loadedHere = [];
    private readonly Dictionary<string, KeyboardLayoutProbe> _probes = new(StringComparer.OrdinalIgnoreCase);
    private volatile bool _cancelRequested;
    private bool _disposed;

    /// <summary>Records which layouts are loaded right now, before the tool loads any.</summary>
    /// <param name="diagnostics">Receives a warning when a layout cannot be unloaded again.</param>
    public KeyboardLayoutSession(TextWriter diagnostics)
    {
        _diagnostics = diagnostics;
        _layoutsAtStart = GetLoadedLayouts();
        Console.CancelKeyPress += OnCancelKeyPress;
    }

    /// <summary>
    /// Loads the layout with the given KLID, or returns the probe from an earlier call for it.
    /// </summary>
    /// <exception cref="LayoutGenException">The KLID is malformed, not installed, or Windows loaded something else.</exception>
    public KeyboardLayoutProbe Open(string klid)
    {
        ThrowIfUnusable();
        if (_probes.TryGetValue(klid, out KeyboardLayoutProbe? known))
        {
            return known;
        }

        if (!JsonNames.IsKlid(klid))
        {
            throw new LayoutGenException($"\"{klid}\" is not a keyboard layout id; expected eight hex digits such as 00000406.");
        }

        using (RegistryKey? registered = Registry.LocalMachine.OpenSubKey($@"{LayoutsRegistryKey}\{klid}"))
        {
            if (registered is null)
            {
                throw new LayoutGenException($"Windows has no keyboard layout with the id {klid} on this PC.");
            }
        }

        nint hkl = NativeMethods.LoadKeyboardLayout(klid, NativeMethods.KLF_NOTELLSHELL);
        if (hkl == 0)
        {
            throw new LayoutGenException($"Windows could not load keyboard layout {klid} (error {Marshal.GetLastPInvokeError()}).");
        }

        if (!_layoutsAtStart.Contains(hkl) && !_loadedHere.Contains(hkl))
        {
            _loadedHere.Add(hkl);
        }

        // The low word of a layout handle is the language the KLID names. Anything else means
        // Windows substituted another layout, and its labels would be wrong for this file.
        ushort requestedLanguage = ushort.Parse(klid.AsSpan(4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        if ((ushort)(hkl & 0xFFFF) != requestedLanguage)
        {
            throw new LayoutGenException($"Windows loaded {FormatHandle(hkl)} when asked for keyboard layout {klid}.");
        }

        KeyboardLayoutProbe probe = new(this, klid, hkl);
        _probes.Add(klid, probe);
        return probe;
    }

    /// <summary>
    /// Unloads every layout this session added that was not loaded before, and warns when the list
    /// of loaded layouts still differs from the one found at the start.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Console.CancelKeyPress -= OnCancelKeyPress;

        foreach (nint hkl in _loadedHere)
        {
            if (!NativeMethods.UnloadKeyboardLayout(hkl))
            {
                _diagnostics.WriteLine($"warning: could not unload keyboard layout {FormatHandle(hkl)} (error {Marshal.GetLastPInvokeError()}).");
            }
        }

        nint[] left = [.. GetLoadedLayouts().Except(_layoutsAtStart)];
        if (left.Length > 0)
        {
            _diagnostics.WriteLine($"warning: still loaded and not there at the start: {string.Join(", ", left.Select(FormatHandle))}.");
        }
    }

    /// <summary>
    /// Stops work on a session that was disposed or that the user cancelled with Ctrl+C, before a
    /// layout handle that may no longer be loaded is used.
    /// </summary>
    internal void ThrowIfUnusable()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_cancelRequested)
        {
            throw new OperationCanceledException();
        }
    }

    private static string FormatHandle(nint hkl) => $"0x{(uint)(hkl & 0xFFFFFFFF):X8}";

    private static unsafe nint[] GetLoadedLayouts()
    {
        int count = NativeMethods.GetKeyboardLayoutList(0, null);
        if (count <= 0)
        {
            return [];
        }

        nint[] layouts = new nint[count];
        fixed (nint* first = layouts)
        {
            count = NativeMethods.GetKeyboardLayoutList(layouts.Length, first);
        }

        return layouts[..Math.Clamp(count, 0, layouts.Length)];
    }

    // Ctrl+C must not kill the process while layouts are loaded: the main thread is told to stop,
    // unwinds normally and unloads them in Dispose.
    private void OnCancelKeyPress(object? sender, ConsoleCancelEventArgs e)
    {
        e.Cancel = true;
        _cancelRequested = true;
    }
}

/// <summary>Answers what the keys of one loaded Windows keyboard layout produce.</summary>
internal sealed class KeyboardLayoutProbe
{
    private const int KeyStateLength = 256;
    private const int BufferLength = 16;
    private const byte KeyDown = 0x80;
    private const byte KeyToggledOn = 0x01;
    private const int VK_SHIFT = 0x10;
    private const int VK_CONTROL = 0x11;
    private const int VK_MENU = 0x12;
    private const int VK_NUMLOCK = 0x90;
    private const uint VK_DECIMAL = 0x6E;
    private const byte NumpadDecimalScan = 0x53;

    private readonly KeyboardLayoutSession _session;
    private readonly nint _hkl;

    /// <summary>Wraps a layout handle that <paramref name="session"/> keeps loaded.</summary>
    internal KeyboardLayoutProbe(KeyboardLayoutSession session, string klid, nint hkl)
    {
        _session = session;
        _hkl = hkl;
        Klid = klid;
    }

    /// <summary>The KLID the layout was loaded by.</summary>
    public string Klid { get; }

    /// <summary>
    /// Returns what the text key with the given scan code produces unshifted, with Shift and with
    /// AltGr (Ctrl+Alt). An AltGr level equal to the unshifted level is left out.
    /// </summary>
    public CharLevels QueryCharKey(byte scan)
    {
        _session.ThrowIfUnusable();
        uint virtualKey = NativeMethods.MapVirtualKeyEx(scan, NativeMethods.MAPVK_VSC_TO_VK_EX, _hkl);
        if (virtualKey == 0)
        {
            return CharLevels.None;
        }

        KeyLevel? label = Translate(virtualKey, scan, []);
        KeyLevel? shift = Translate(virtualKey, scan, [VK_SHIFT]);
        KeyLevel? altGr = Translate(virtualKey, scan, [VK_CONTROL, VK_MENU]);
        return new CharLevels(label, shift, altGr == label ? null : altGr);
    }

    /// <summary>
    /// Returns what the numeric keypad decimal key (scan 0x53, VK_DECIMAL) types while NumLock is
    /// on, or null when the layout produces nothing for it.
    /// </summary>
    public string? QueryNumpadDecimal() => Translate(VK_DECIMAL, NumpadDecimalScan, [], VK_NUMLOCK)?.Text;

    private unsafe KeyLevel? Translate(uint virtualKey, byte scan, ReadOnlySpan<int> keysDown, int toggledKey = 0)
    {
        _session.ThrowIfUnusable();

        Span<byte> keyState = stackalloc byte[KeyStateLength];
        keyState.Clear();
        foreach (int key in keysDown)
        {
            keyState[key] = KeyDown;
        }

        if (toggledKey != 0)
        {
            keyState[toggledKey] = KeyToggledOn;
        }

        Span<char> buffer = stackalloc char[BufferLength];
        buffer.Clear();
        int result;
        fixed (byte* statePointer = keyState)
        fixed (char* bufferPointer = buffer)
        {
            result = NativeMethods.ToUnicodeEx(virtualKey, scan, statePointer, bufferPointer, BufferLength, NativeMethods.TOUNICODE_KEEP_STATE, _hkl);
        }

        if (result == 0)
        {
            return null;
        }

        // A negative result is a dead key; the buffer then holds its one-character spacing accent.
        // Control characters (Ctrl combinations such as Escape or Backspace) are not legends.
        bool dead = result < 0;
        ReadOnlySpan<char> text = buffer[..(dead ? 1 : Math.Min(result, BufferLength))];
        foreach (char c in text)
        {
            if (c < 0x20 || c == 0x7F)
            {
                return null;
            }
        }

        return new KeyLevel(text.ToString(), dead);
    }
}
