using System.Text.RegularExpressions;

namespace OnScreenKeyboard.LayoutGen;

/// <summary>Two-way table between the values of an enum and the words used for them in the JSON.</summary>
/// <typeparam name="T">The enum type.</typeparam>
internal sealed class NameMap<T>
    where T : struct, Enum
{
    private readonly (T Value, string Name)[] _entries;

    /// <summary>Creates the table from its value and name pairs.</summary>
    public NameMap(params (T Value, string Name)[] entries) => _entries = entries;

    /// <summary>The names as a quoted, comma separated list for error messages.</summary>
    public string Choices => string.Join(", ", _entries.Select(entry => $"\"{entry.Name}\""));

    /// <summary>Returns the JSON word for a value.</summary>
    public string NameOf(T value)
    {
        foreach ((T candidate, string name) in _entries)
        {
            if (EqualityComparer<T>.Default.Equals(candidate, value))
            {
                return name;
            }
        }

        throw new ArgumentOutOfRangeException(nameof(value), value, null);
    }

    /// <summary>Finds the value for a JSON word; the comparison is case sensitive.</summary>
    public bool TryParse(string name, out T value)
    {
        foreach ((T candidate, string candidateName) in _entries)
        {
            if (string.Equals(candidateName, name, StringComparison.Ordinal))
            {
                value = candidate;
                return true;
            }
        }

        value = default;
        return false;
    }
}

/// <summary>The words and text patterns of layout schema 1.</summary>
internal static partial class JsonNames
{
    /// <summary>Values of "geometry".</summary>
    public static NameMap<KeyboardGeometry> Geometry { get; } = new(
        (KeyboardGeometry.Iso, "iso"),
        (KeyboardGeometry.Ansi, "ansi"));

    /// <summary>Values of "block".</summary>
    public static NameMap<KeyBlock> Block { get; } = new(
        (KeyBlock.Main, "main"),
        (KeyBlock.Nav, "nav"),
        (KeyBlock.Numpad, "numpad"));

    /// <summary>Values of "type".</summary>
    public static NameMap<KeyType> Type { get; } = new(
        (KeyType.Char, "char"),
        (KeyType.Key, "key"),
        (KeyType.Modifier, "modifier"),
        (KeyType.Toggle, "toggle"));

    /// <summary>Values of "modifier".</summary>
    public static NameMap<ModifierKind> Modifier { get; } = new(
        (ModifierKind.Shift, "shift"),
        (ModifierKind.Ctrl, "ctrl"),
        (ModifierKind.Alt, "alt"),
        (ModifierKind.AltGr, "altgr"),
        (ModifierKind.Win, "win"));

    /// <summary>Values of "toggle".</summary>
    public static NameMap<ToggleKind> Toggle { get; } = new(
        (ToggleKind.Caps, "caps"),
        (ToggleKind.Num, "num"),
        (ToggleKind.Scroll, "scroll"));

    /// <summary>Entries of "dead"; each is also the name of the property that holds that level.</summary>
    public static NameMap<CharLevel> Level { get; } = new(
        (CharLevel.Label, "label"),
        (CharLevel.Shift, "shift"),
        (CharLevel.AltGr, "altgr"));

    /// <summary>True for a Windows keyboard layout id: exactly eight hex digits.</summary>
    public static bool IsKlid(string text) => KlidPattern().IsMatch(text);

    /// <summary>True for a layout id in BCP-47 form such as "da-DK" or "sr-Latn-RS".</summary>
    public static bool IsLayoutId(string text) => LayoutIdPattern().IsMatch(text);

    /// <summary>True for a hex byte as the files write it: "0x" and two hex digits.</summary>
    public static bool IsHexByte(string text) => HexBytePattern().IsMatch(text);

    /// <summary>Writes a byte as the files do, for example "0x1E".</summary>
    public static string HexByte(byte value) => $"0x{value:X2}";

    [GeneratedRegex(@"\A[0-9A-Fa-f]{8}\z")]
    private static partial Regex KlidPattern();

    [GeneratedRegex(@"\A[A-Za-z]{2,3}(-[A-Za-z0-9]{1,8})*\z")]
    private static partial Regex LayoutIdPattern();

    [GeneratedRegex(@"\A0x[0-9A-Fa-f]{2}\z")]
    private static partial Regex HexBytePattern();
}
