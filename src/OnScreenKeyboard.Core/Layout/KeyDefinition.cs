namespace OnScreenKeyboard.Core.Layout;

/// <summary>What a key does when it is pressed.</summary>
public enum KeyType
{
    /// <summary>A text key of the main block. Windows decides the character from the active layout.</summary>
    Char,

    /// <summary>Any other non-modifier key (Enter, F5, arrows, numpad, ...).</summary>
    Key,

    /// <summary>Shift, Ctrl, Alt, AltGr or Win. These can latch and lock.</summary>
    Modifier,

    /// <summary>Caps Lock, Num Lock or Scroll Lock. The indicator follows the real system state.</summary>
    Toggle,
}

/// <summary>The modifier a <see cref="KeyType.Modifier"/> key stands for.</summary>
public enum ModifierKind
{
    None,
    Shift,
    Ctrl,
    Alt,
    AltGr,
    Win,
}

/// <summary>The lock a <see cref="KeyType.Toggle"/> key switches.</summary>
public enum ToggleKind
{
    None,
    Caps,
    Num,
    Scroll,
}

/// <summary>The part of the keyboard a key belongs to. Each block can be hidden separately.</summary>
public enum KeyBlock
{
    Main,
    Nav,
    Numpad,
}

/// <summary>Lets a layout offer two arrangements of the same area.</summary>
public enum KeyCondition
{
    /// <summary>The key is always part of the layout.</summary>
    Always,

    /// <summary>Only while the navigation block is shown (the wide right Shift, right Win, Menu).</summary>
    NavShown,

    /// <summary>Only while the navigation block is hidden (arrow keys and Delete inside the main block).</summary>
    NavHidden,
}

/// <summary>The levels of a character key that are dead keys (accents waiting for a letter).</summary>
[Flags]
public enum DeadLevels
{
    None = 0,
    Label = 1,
    Shift = 2,
    AltGr = 4,
}

/// <summary>One key of a layout file: where it sits, what it sends and what is printed on it.</summary>
public sealed class KeyDefinition
{
    /// <summary>The row number used for the function row (F1-F12 and the system keys).</summary>
    public const int FunctionRow = -1;

    /// <summary>
    /// Name of the physical key (W3C <c>KeyboardEvent.code</c>). Unique inside a layout, except that
    /// one key may be listed once per <see cref="When"/> condition with a different position.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>PC "set 1" make code of the physical key.</summary>
    public ushort ScanCode { get; init; }

    /// <summary>True when the key needs <c>KEYEVENTF_EXTENDEDKEY</c>.</summary>
    public bool Extended { get; init; }

    /// <summary>When not zero the key is sent as this virtual key instead of its scan code (Pause).</summary>
    public ushort VirtualKey { get; init; }

    public KeyBlock Block { get; init; }

    /// <summary>When the key is part of the keyboard.</summary>
    public KeyCondition When { get; init; }

    /// <summary>-1 = function row, 0 = number row ... 4 = space row.</summary>
    public int Row { get; init; }

    /// <summary>Left edge in key units, relative to the block.</summary>
    public double X { get; init; }

    /// <summary>Width in key units; a letter key is 1.</summary>
    public double Width { get; init; } = 1;

    /// <summary>Number of rows the key spans downward.</summary>
    public double Height { get; init; } = 1;

    public KeyType Type { get; init; }

    /// <summary>Unshifted character of a text key, or the legend of any other key.</summary>
    public string Label { get; init; } = "";

    /// <summary>Character with Shift (text keys only).</summary>
    public string? Shift { get; init; }

    /// <summary>Character with AltGr (text keys only).</summary>
    public string? AltGr { get; init; }

    /// <summary>Second legend of a numpad key: what it does while Num Lock is off.</summary>
    public string? Sub { get; init; }

    public DeadLevels Dead { get; init; }

    public ModifierKind Modifier { get; init; }

    public ToggleKind Toggle { get; init; }

    /// <summary>False for modifiers where a second tap should release instead of lock (the Win keys).</summary>
    public bool Lockable { get; init; } = true;

    /// <summary>False for keys that must not auto-repeat while held.</summary>
    public bool Repeat { get; init; } = true;

    /// <summary>True for a text key whose Shift level is simply the upper-case form of its label.</summary>
    public bool IsLetter =>
        Type == KeyType.Char
        && Shift is not null
        && Label.Length > 0
        && char.IsLetter(Label, 0)
        && !string.Equals(Label, Shift, StringComparison.Ordinal)
        && string.Equals(Label.ToUpperInvariant(), Shift, StringComparison.Ordinal);

    /// <summary>A copy of this key at another position. What the key sends and shows stays the same.</summary>
    public KeyDefinition MovedTo(KeyCondition when, KeyBlock block, int row, double x, double width) => new()
    {
        Id = Id,
        ScanCode = ScanCode,
        Extended = Extended,
        VirtualKey = VirtualKey,
        Block = block,
        When = when,
        Row = row,
        X = x,
        Width = width,
        Height = 1,
        Type = Type,
        Label = Label,
        Shift = Shift,
        AltGr = AltGr,
        Sub = Sub,
        Dead = Dead,
        Modifier = Modifier,
        Toggle = Toggle,
        Lockable = Lockable,
        Repeat = Repeat,
    };

    public override string ToString() => Id;
}
