namespace OnScreenKeyboard.LayoutGen;

/// <summary>
/// The physical keyboard every layout file describes: which keys exist, their set 1 scan codes,
/// where they sit and what is printed on the keys whose legend does not depend on the layout.
/// </summary>
internal static class PhysicalKeyboard
{
    /// <summary>Row number of the function row.</summary>
    public const int FunctionRow = -1;

    /// <summary>Row number of the number row, the first row that must tile the main block.</summary>
    public const int NumberRow = 0;

    /// <summary>Row number of the space row, the last row.</summary>
    public const int SpaceRow = 4;

    /// <summary>Id of the right Alt key, which is the AltGr modifier on layouts that have that level.</summary>
    public const string AltRightId = "AltRight";

    /// <summary>Id of the numeric keypad decimal key, whose legend Windows decides.</summary>
    public const string NumpadDecimalId = "NumpadDecimal";

    /// <summary>Ids of the two keys that share scan code 0x45; Pause is sent by virtual key instead.</summary>
    public static IReadOnlyList<string> SharedScanCodeIds { get; } = ["NumLock", "Pause"];

    /// <summary>Width of a block in key units.</summary>
    public static decimal BlockWidth(KeyBlock block) => block switch
    {
        KeyBlock.Main => 16m,
        KeyBlock.Nav => 3m,
        KeyBlock.Numpad => 4m,
        _ => throw new ArgumentOutOfRangeException(nameof(block), block, null),
    };

    /// <summary>The legend printed on a modifier key.</summary>
    public static string ModifierLabel(ModifierKind kind) => kind switch
    {
        ModifierKind.Shift => "Shift",
        ModifierKind.Ctrl => "Ctrl",
        ModifierKind.Alt => "Alt",
        ModifierKind.AltGr => "Alt Gr",
        ModifierKind.Win => "Win",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>
    /// Returns every key of the given geometry in file order. What depends on the Windows layout is
    /// left open for <see cref="LayoutBuilder"/>: text keys have no levels, the numeric keypad decimal
    /// key has an empty legend and the right Alt key is a plain Alt.
    /// </summary>
    public static IReadOnlyList<LayoutKey> CreateKeys(KeyboardGeometry geometry)
    {
        bool iso = geometry == KeyboardGeometry.Iso;
        List<LayoutKey> keys = [];

        // Function row: three groups of four keys, each key 1.25 wide, half a unit between groups.
        for (int i = 0; i < 12; i++)
        {
            byte scan = i < 10 ? (byte)(0x3B + i) : (byte)(0x57 + i - 10);
            decimal x = (i / 4 * 5.5m) + (i % 4 * 1.25m);
            keys.Add(Key($"F{i + 1}", scan, KeyBlock.Main, FunctionRow, x, $"F{i + 1}", width: 1.25m));
        }

        // Number row. Escape sits here so it stays reachable when the function row is hidden.
        keys.Add(Key("Escape", 0x01, KeyBlock.Main, 0, 0m, "Esc", repeat: false));
        keys.Add(Char("Backquote", 0x29, 0, 1m));
        for (int i = 0; i < 10; i++)
        {
            keys.Add(Char($"Digit{(i + 1) % 10}", (byte)(0x02 + i), 0, 2m + i));
        }

        keys.Add(Char("Minus", 0x0C, 0, 12m));
        keys.Add(Char("Equal", 0x0D, 0, 13m));
        keys.Add(Key("Backspace", 0x0E, KeyBlock.Main, 0, 14m, "Backspace", width: 2m));

        // Top letter row. The ISO Enter starts here and spans two rows.
        keys.Add(Key("Tab", 0x0F, KeyBlock.Main, 1, 0m, "Tab", width: 1.5m));
        AddLetters(keys, "QWERTYUIOP", 0x10, 1, 1.5m);
        keys.Add(Char("BracketLeft", 0x1A, 1, 11.5m));
        if (iso)
        {
            keys.Add(Char("BracketRight", 0x1B, 1, 12.5m, 1.25m));
            keys.Add(Key("Enter", 0x1C, KeyBlock.Main, 1, 13.75m, "Enter", width: 2.25m, rowSpan: 2));
        }
        else
        {
            keys.Add(Char("BracketRight", 0x1B, 1, 12.5m));
            keys.Add(Char("Backslash", 0x2B, 1, 13.5m, 2.5m));
        }

        // Home row.
        keys.Add(Toggle("CapsLock", 0x3A, KeyBlock.Main, 2, 0m, ToggleKind.Caps, "Caps Lock", 1.75m));
        AddLetters(keys, "ASDFGHJKL", 0x1E, 2, 1.75m);
        keys.Add(Char("Semicolon", 0x27, 2, 10.75m));
        keys.Add(Char("Quote", 0x28, 2, 11.75m));
        keys.Add(iso
            ? Char("Backslash", 0x2B, 2, 12.75m)
            : Key("Enter", 0x1C, KeyBlock.Main, 2, 12.75m, "Enter", width: 3.25m));

        // Bottom row. Only ISO keyboards have the key between the left Shift and Z.
        keys.Add(Modifier("ShiftLeft", 0x2A, 3, 0m, iso ? 1.25m : 2.25m, ModifierKind.Shift));
        if (iso)
        {
            keys.Add(Char("IntlBackslash", 0x56, 3, 1.25m));
        }

        AddLetters(keys, "ZXCVBNM", 0x2C, 3, 2.25m);
        keys.Add(Char("Comma", 0x33, 3, 9.25m));
        keys.Add(Char("Period", 0x34, 3, 10.25m));
        keys.Add(Char("Slash", 0x35, 3, 11.25m));
        keys.Add(Modifier("ShiftRight", 0x36, 3, 12.25m, 3.75m, ModifierKind.Shift));

        // Space row.
        keys.Add(Modifier("ControlLeft", 0x1D, 4, 0m, 1.5m, ModifierKind.Ctrl));
        keys.Add(Modifier("MetaLeft", 0x5B, 4, 1.5m, 1.25m, ModifierKind.Win, extended: true));
        keys.Add(Modifier("AltLeft", 0x38, 4, 2.75m, 1.25m, ModifierKind.Alt));
        keys.Add(Key("Space", 0x39, KeyBlock.Main, 4, 4m, "", width: 6.75m));
        keys.Add(Modifier(AltRightId, 0x38, 4, 10.75m, 1.25m, ModifierKind.Alt, extended: true));
        keys.Add(Modifier("MetaRight", 0x5C, 4, 12m, 1.25m, ModifierKind.Win, extended: true));
        keys.Add(Key("ContextMenu", 0x5D, KeyBlock.Main, 4, 13.25m, "Menu", width: 1.25m, extended: true, repeat: false));
        keys.Add(Modifier("ControlRight", 0x1D, 4, 14.5m, 1.5m, ModifierKind.Ctrl, extended: true));

        // Navigation block. Pause shares scan code 0x45 with NumLock, so the app sends it as VK_PAUSE.
        keys.Add(Key("PrintScreen", 0x37, KeyBlock.Nav, FunctionRow, 0m, "PrtSc", extended: true, repeat: false));
        keys.Add(Toggle("ScrollLock", 0x46, KeyBlock.Nav, FunctionRow, 1m, ToggleKind.Scroll, "ScrLk"));
        keys.Add(Key("Pause", 0x45, KeyBlock.Nav, FunctionRow, 2m, "Pause", repeat: false, virtualKey: 0x13));
        keys.Add(Key("Insert", 0x52, KeyBlock.Nav, 0, 0m, "Ins", extended: true));
        keys.Add(Key("Home", 0x47, KeyBlock.Nav, 0, 1m, "Home", extended: true));
        keys.Add(Key("PageUp", 0x49, KeyBlock.Nav, 0, 2m, "PgUp", extended: true));
        keys.Add(Key("Delete", 0x53, KeyBlock.Nav, 1, 0m, "Del", extended: true));
        keys.Add(Key("End", 0x4F, KeyBlock.Nav, 1, 1m, "End", extended: true));
        keys.Add(Key("PageDown", 0x51, KeyBlock.Nav, 1, 2m, "PgDn", extended: true));
        keys.Add(Key("ArrowUp", 0x48, KeyBlock.Nav, 3, 1m, UpArrow, extended: true));
        keys.Add(Key("ArrowLeft", 0x4B, KeyBlock.Nav, 4, 0m, LeftArrow, extended: true));
        keys.Add(Key("ArrowDown", 0x50, KeyBlock.Nav, 4, 1m, DownArrow, extended: true));
        keys.Add(Key("ArrowRight", 0x4D, KeyBlock.Nav, 4, 2m, RightArrow, extended: true));

        // Numeric keypad. "sub" is the legend that applies while NumLock is off.
        keys.Add(Toggle("NumLock", 0x45, KeyBlock.Numpad, 0, 0m, ToggleKind.Num, "Num"));
        keys.Add(Key("NumpadDivide", 0x35, KeyBlock.Numpad, 0, 1m, "/", extended: true));
        keys.Add(Key("NumpadMultiply", 0x37, KeyBlock.Numpad, 0, 2m, "*"));
        keys.Add(Key("NumpadSubtract", 0x4A, KeyBlock.Numpad, 0, 3m, "-"));
        keys.Add(Key("Numpad7", 0x47, KeyBlock.Numpad, 1, 0m, "7", sub: "Home"));
        keys.Add(Key("Numpad8", 0x48, KeyBlock.Numpad, 1, 1m, "8", sub: UpArrow));
        keys.Add(Key("Numpad9", 0x49, KeyBlock.Numpad, 1, 2m, "9", sub: "PgUp"));
        keys.Add(Key("NumpadAdd", 0x4E, KeyBlock.Numpad, 1, 3m, "+", rowSpan: 2));
        keys.Add(Key("Numpad4", 0x4B, KeyBlock.Numpad, 2, 0m, "4", sub: LeftArrow));
        keys.Add(Key("Numpad5", 0x4C, KeyBlock.Numpad, 2, 1m, "5"));
        keys.Add(Key("Numpad6", 0x4D, KeyBlock.Numpad, 2, 2m, "6", sub: RightArrow));
        keys.Add(Key("Numpad1", 0x4F, KeyBlock.Numpad, 3, 0m, "1", sub: "End"));
        keys.Add(Key("Numpad2", 0x50, KeyBlock.Numpad, 3, 1m, "2", sub: DownArrow));
        keys.Add(Key("Numpad3", 0x51, KeyBlock.Numpad, 3, 2m, "3", sub: "PgDn"));
        keys.Add(Key("NumpadEnter", 0x1C, KeyBlock.Numpad, 3, 3m, "Enter", rowSpan: 2, extended: true));
        keys.Add(Key("Numpad0", 0x52, KeyBlock.Numpad, 4, 0m, "0", width: 2m, sub: "Ins"));
        keys.Add(Key(NumpadDecimalId, 0x53, KeyBlock.Numpad, 4, 2m, "", sub: "Del"));

        return keys;
    }

    private const string UpArrow = "↑";
    private const string LeftArrow = "←";
    private const string DownArrow = "↓";
    private const string RightArrow = "→";

    private static void AddLetters(List<LayoutKey> keys, string letters, byte firstScan, int row, decimal firstX)
    {
        for (int i = 0; i < letters.Length; i++)
        {
            keys.Add(Char($"Key{letters[i]}", (byte)(firstScan + i), row, firstX + i));
        }
    }

    private static LayoutKey Char(string id, byte scan, int row, decimal x, decimal width = 1m) => new()
    {
        Id = id,
        Scan = scan,
        Extended = false,
        Block = KeyBlock.Main,
        Row = row,
        X = x,
        Width = width,
        Type = KeyType.Char,
        Levels = CharLevels.None,
    };

    private static LayoutKey Key(
        string id,
        byte scan,
        KeyBlock block,
        int row,
        decimal x,
        string label,
        decimal width = 1m,
        int rowSpan = 1,
        bool extended = false,
        bool repeat = true,
        string? sub = null,
        byte? virtualKey = null) => new()
    {
        Id = id,
        Scan = scan,
        Extended = extended,
        VirtualKey = virtualKey,
        Block = block,
        Row = row,
        X = x,
        Width = width,
        RowSpan = rowSpan,
        Type = KeyType.Key,
        Label = label,
        Sub = sub,
        Repeat = repeat,
    };

    private static LayoutKey Modifier(string id, byte scan, int row, decimal x, decimal width, ModifierKind kind, bool extended = false) => new()
    {
        Id = id,
        Scan = scan,
        Extended = extended,
        Block = KeyBlock.Main,
        Row = row,
        X = x,
        Width = width,
        Type = KeyType.Modifier,
        Modifier = kind,
        Label = ModifierLabel(kind),
        Lockable = kind == ModifierKind.Win ? false : null,
        Repeat = false,
    };

    private static LayoutKey Toggle(string id, byte scan, KeyBlock block, int row, decimal x, ToggleKind kind, string label, decimal width = 1m) => new()
    {
        Id = id,
        Scan = scan,
        Extended = false,
        Block = block,
        Row = row,
        X = x,
        Width = width,
        Type = KeyType.Toggle,
        Toggle = kind,
        Label = label,
        Repeat = false,
    };
}
