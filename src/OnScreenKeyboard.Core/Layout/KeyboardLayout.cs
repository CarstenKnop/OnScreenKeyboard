namespace OnScreenKeyboard.Core.Layout;

/// <summary>A keyboard layout loaded from a JSON file: the keys plus the Windows layout it mirrors.</summary>
public sealed class KeyboardLayout
{
    private readonly ILookup<string, KeyDefinition> _byId;

    public KeyboardLayout(
        string id,
        string name,
        string shortName,
        string klid,
        string geometry,
        bool hasAltGr,
        IReadOnlyList<KeyDefinition> keys)
    {
        Id = id;
        Name = name;
        ShortName = shortName;
        Klid = klid;
        Geometry = geometry;
        HasAltGr = hasAltGr;
        Keys = keys;
        _byId = keys.ToLookup(k => k.Id, StringComparer.Ordinal);
    }

    /// <summary>BCP-47 tag, for example <c>da-DK</c>.</summary>
    public string Id { get; }

    /// <summary>Name shown to the user, in the layout's own language.</summary>
    public string Name { get; }

    /// <summary>Two or three letters for the toolbar, for example <c>DA</c>.</summary>
    public string ShortName { get; }

    /// <summary>The Windows keyboard layout identifier this file mirrors, for example <c>00000406</c>.</summary>
    public string Klid { get; }

    /// <summary><c>iso</c> or <c>ansi</c>.</summary>
    public string Geometry { get; }

    /// <summary>True when right Alt is AltGr on this layout.</summary>
    public bool HasAltGr { get; }

    public IReadOnlyList<KeyDefinition> Keys { get; }

    /// <summary>Returns the key with the given id (its first variant), or null.</summary>
    public KeyDefinition? Find(string id) => _byId[id].FirstOrDefault();

    /// <summary>
    /// The low word of the KLID: for the standard layouts this equals the "device" half of the
    /// HKL Windows reports for a thread that uses the layout.
    /// </summary>
    public ushort DeviceId => Convert.ToUInt16(Klid[^4..], 16);

    public override string ToString() => Id;
}
