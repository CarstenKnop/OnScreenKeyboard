using OnScreenKeyboard.Core.Layout;

namespace OnScreenKeyboard.Core.Tests;

/// <summary>
/// Key definitions for the engine tests, shaped like the ones in the shipped layout files, so the
/// engine tests do not depend on those files.
/// </summary>
internal static class TestKeys
{
    public static readonly KeyDefinition A = Char("KeyA", 0x1E, "a", "A");
    public static readonly KeyDefinition B = Char("KeyB", 0x30, "b", "B");
    public static readonly KeyDefinition C = Char("KeyC", 0x2E, "c", "C");
    public static readonly KeyDefinition D = Char("KeyD", 0x20, "d", "D");
    public static readonly KeyDefinition E = Char("KeyE", 0x12, "e", "E");
    public static readonly KeyDefinition H = Char("KeyH", 0x23, "h", "H");
    public static readonly KeyDefinition L = Char("KeyL", 0x26, "l", "L");
    public static readonly KeyDefinition O = Char("KeyO", 0x18, "o", "O");
    public static readonly KeyDefinition T = Char("KeyT", 0x14, "t", "T");
    public static readonly KeyDefinition V = Char("KeyV", 0x2F, "v", "V");

    public static readonly KeyDefinition Space = Plain("Space", 0x39, "", repeat: true);
    public static readonly KeyDefinition Backspace = Plain("Backspace", 0x0E, "Backspace", repeat: true);
    public static readonly KeyDefinition Escape = Plain("Escape", 0x01, "Esc", repeat: false);

    public static readonly KeyDefinition CapsLock = new()
    {
        Id = "CapsLock",
        ScanCode = 0x3A,
        Row = 2,
        Width = 1.75,
        Type = KeyType.Toggle,
        Toggle = ToggleKind.Caps,
        Label = "Caps Lock",
        Repeat = false,
    };

    /// <summary>The up arrow of the navigation block.</summary>
    public static readonly KeyDefinition ArrowUp = new()
    {
        Id = "ArrowUp",
        ScanCode = 0x48,
        Extended = true,
        Block = KeyBlock.Nav,
        Row = 3,
        X = 1,
        Type = KeyType.Key,
        Label = "↑",
    };

    /// <summary>The same up arrow inside the main block, as <see cref="CompactArrows"/> adds it.</summary>
    public static readonly KeyDefinition ArrowUpCompact = ArrowUp.MovedTo(KeyCondition.NavHidden, KeyBlock.Main, 3, 14, 1);

    public static readonly KeyDefinition ShiftLeft = Modifier("ShiftLeft", 0x2A, ModifierKind.Shift, "Shift");
    public static readonly KeyDefinition ShiftRight = Modifier("ShiftRight", 0x36, ModifierKind.Shift, "Shift");
    public static readonly KeyDefinition ControlLeft = Modifier("ControlLeft", 0x1D, ModifierKind.Ctrl, "Ctrl");
    public static readonly KeyDefinition AltLeft = Modifier("AltLeft", 0x38, ModifierKind.Alt, "Alt");
    public static readonly KeyDefinition AltGr = Modifier("AltRight", 0x38, ModifierKind.AltGr, "Alt Gr", extended: true);
    public static readonly KeyDefinition MetaLeft = Modifier("MetaLeft", 0x5B, ModifierKind.Win, "Win", extended: true, lockable: false);
    public static readonly KeyDefinition MetaRight = Modifier("MetaRight", 0x5C, ModifierKind.Win, "Win", extended: true, lockable: false);

    /// <summary>Every key above, for lookups by id from theory data.</summary>
    public static readonly IReadOnlyList<KeyDefinition> All =
    [
        A, B, C, D, E, H, L, O, T, V, Space, Backspace, Escape, CapsLock, ArrowUp,
        ShiftLeft, ShiftRight, ControlLeft, AltLeft, AltGr, MetaLeft, MetaRight,
    ];

    public static KeyDefinition ById(string id) => All.Single(k => k.Id == id);

    private static KeyDefinition Char(string id, ushort scan, string label, string shift) => new()
    {
        Id = id,
        ScanCode = scan,
        Type = KeyType.Char,
        Label = label,
        Shift = shift,
    };

    private static KeyDefinition Plain(string id, ushort scan, string label, bool repeat) => new()
    {
        Id = id,
        ScanCode = scan,
        Type = KeyType.Key,
        Label = label,
        Repeat = repeat,
    };

    private static KeyDefinition Modifier(string id, ushort scan, ModifierKind kind, string label, bool extended = false, bool lockable = true) => new()
    {
        Id = id,
        ScanCode = scan,
        Extended = extended,
        Type = KeyType.Modifier,
        Modifier = kind,
        Label = label,
        Lockable = lockable,
        Repeat = false,
    };
}
