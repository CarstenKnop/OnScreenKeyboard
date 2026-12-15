namespace OnScreenKeyboard.LayoutGen;

/// <summary>Physical shape of the main block.</summary>
internal enum KeyboardGeometry
{
    /// <summary>Two-row Enter and an extra key next to the left Shift.</summary>
    Iso,

    /// <summary>One-row Enter and a wide left Shift.</summary>
    Ansi,
}

/// <summary>The part of the keyboard a key belongs to. Each block has its own x origin.</summary>
internal enum KeyBlock
{
    /// <summary>Function row, text keys and the space row.</summary>
    Main,

    /// <summary>Print Screen, Insert, Delete and the arrow keys.</summary>
    Nav,

    /// <summary>The numeric keypad.</summary>
    Numpad,
}

/// <summary>What kind of key an entry describes.</summary>
internal enum KeyType
{
    /// <summary>A text key whose legends come from the Windows layout.</summary>
    Char,

    /// <summary>Any other key that is neither a modifier nor a toggle.</summary>
    Key,

    /// <summary>Shift, Ctrl, Alt, Alt Gr or Win.</summary>
    Modifier,

    /// <summary>Caps Lock, Num Lock or Scroll Lock.</summary>
    Toggle,
}

/// <summary>The modifier a key of type <see cref="KeyType.Modifier"/> holds down.</summary>
internal enum ModifierKind
{
    /// <summary>Either Shift key.</summary>
    Shift,

    /// <summary>Either Ctrl key.</summary>
    Ctrl,

    /// <summary>The left Alt key, or the right one on a layout without AltGr.</summary>
    Alt,

    /// <summary>The right Alt key on a layout with an AltGr level.</summary>
    AltGr,

    /// <summary>Either Windows key.</summary>
    Win,
}

/// <summary>The lock a key of type <see cref="KeyType.Toggle"/> switches.</summary>
internal enum ToggleKind
{
    /// <summary>Caps Lock.</summary>
    Caps,

    /// <summary>Num Lock.</summary>
    Num,

    /// <summary>Scroll Lock.</summary>
    Scroll,
}

/// <summary>The shift levels of a text key that the layout file records.</summary>
internal enum CharLevel
{
    /// <summary>No modifier held; the JSON property "label".</summary>
    Label,

    /// <summary>Shift held; the JSON property "shift".</summary>
    Shift,

    /// <summary>AltGr (Ctrl+Alt) held; the JSON property "altgr".</summary>
    AltGr,
}

/// <summary>What a text key produces at one level.</summary>
/// <param name="Text">The characters, or for a dead key its spacing accent.</param>
/// <param name="IsDead">True when the key is a dead key at this level.</param>
internal readonly record struct KeyLevel(string Text, bool IsDead);

/// <summary>The three recorded levels of a text key; a level is null when the key produces nothing there.</summary>
/// <param name="Label">No modifier held.</param>
/// <param name="Shift">Shift held.</param>
/// <param name="AltGr">AltGr held.</param>
internal sealed record CharLevels(KeyLevel? Label, KeyLevel? Shift, KeyLevel? AltGr)
{
    /// <summary>A key that produces nothing at any level.</summary>
    public static CharLevels None { get; } = new(null, null, null);

    /// <summary>Returns one level by name.</summary>
    public KeyLevel? this[CharLevel level] => level switch
    {
        CharLevel.Label => Label,
        CharLevel.Shift => Shift,
        CharLevel.AltGr => AltGr,
        _ => throw new ArgumentOutOfRangeException(nameof(level), level, null),
    };
}

/// <summary>One key of a layout file.</summary>
internal sealed record LayoutKey
{
    /// <summary>W3C KeyboardEvent.code name of the physical key; unique in the file.</summary>
    public required string Id { get; init; }

    /// <summary>Set 1 make code.</summary>
    public required byte Scan { get; init; }

    /// <summary>True when the key is sent with KEYEVENTF_EXTENDEDKEY.</summary>
    public required bool Extended { get; init; }

    /// <summary>Virtual key the app sends instead of the scan code; only Pause has one.</summary>
    public byte? VirtualKey { get; init; }

    /// <summary>Block the key is drawn in.</summary>
    public required KeyBlock Block { get; init; }

    /// <summary>Row of the key's top edge: -1 function row, 0 number row, up to 4 for the space row.</summary>
    public required int Row { get; init; }

    /// <summary>Left edge in key units from the left edge of the block.</summary>
    public required decimal X { get; init; }

    /// <summary>Width in key units.</summary>
    public required decimal Width { get; init; }

    /// <summary>Number of rows the key spans downward.</summary>
    public int RowSpan { get; init; } = 1;

    /// <summary>Kind of key.</summary>
    public required KeyType Type { get; init; }

    /// <summary>Legend of a key that is not a text key. Empty on text keys, which use <see cref="Levels"/>.</summary>
    public string Label { get; init; } = "";

    /// <summary>Legends of a text key; null on every other type.</summary>
    public CharLevels? Levels { get; init; }

    /// <summary>NumLock-off legend of a numeric keypad key.</summary>
    public string? Sub { get; init; }

    /// <summary>Modifier held by a key of type <see cref="KeyType.Modifier"/>.</summary>
    public ModifierKind? Modifier { get; init; }

    /// <summary>Written as false on the Windows keys, which the app must not latch.</summary>
    public bool? Lockable { get; init; }

    /// <summary>Lock switched by a key of type <see cref="KeyType.Toggle"/>.</summary>
    public ToggleKind? Toggle { get; init; }

    /// <summary>False when holding the key must not auto-repeat.</summary>
    public bool Repeat { get; init; } = true;
}

/// <summary>A complete layout file.</summary>
internal sealed record LayoutDocument
{
    /// <summary>The only schema version this tool reads and writes.</summary>
    public const int CurrentSchema = 1;

    /// <summary>BCP-47 tag; also the file name without extension.</summary>
    public required string Id { get; init; }

    /// <summary>Native name of the layout.</summary>
    public required string Name { get; init; }

    /// <summary>Short badge text for the toolbar.</summary>
    public required string ShortName { get; init; }

    /// <summary>Windows keyboard layout id the labels mirror, eight hex digits.</summary>
    public required string Klid { get; init; }

    /// <summary>Shape of the main block.</summary>
    public required KeyboardGeometry Geometry { get; init; }

    /// <summary>True when any text key has an AltGr level.</summary>
    public required bool HasAltGr { get; init; }

    /// <summary>The keys in file order.</summary>
    public required IReadOnlyList<LayoutKey> Keys { get; init; }
}

/// <summary>What to generate: which Windows layout, under which name, on which geometry.</summary>
/// <param name="Klid">Windows keyboard layout id, eight hex digits.</param>
/// <param name="Id">BCP-47 tag.</param>
/// <param name="Name">Native name of the layout.</param>
/// <param name="ShortName">Short badge text.</param>
/// <param name="Geometry">Shape of the main block.</param>
internal sealed record LayoutSpec(string Klid, string Id, string Name, string ShortName, KeyboardGeometry Geometry)
{
    /// <summary>The three layouts that ship with the app.</summary>
    public static IReadOnlyList<LayoutSpec> BuiltIn { get; } =
    [
        new("00000406", "da-DK", "Dansk", "DA", KeyboardGeometry.Iso),
        new("00000409", "en-US", "English (US)", "US", KeyboardGeometry.Ansi),
        new("00000809", "en-GB", "English (UK)", "UK", KeyboardGeometry.Iso),
    ];
}
