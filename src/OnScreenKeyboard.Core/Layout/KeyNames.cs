namespace OnScreenKeyboard.Core.Layout;

/// <summary>
/// Readable names for keys, as UI Automation reports them to screen readers and test tools. A key is named by its
/// legend, unless the legend is a symbol, an abbreviation or empty: then it gets a name of its own ("Space",
/// "Up arrow", "Page Up"). A letter key is named by its letter (the keyboard window names it in the case it
/// shows).
/// </summary>
public static class KeyNames
{
    /// <summary>The keys whose legend makes a poor name, by key id.</summary>
    private static readonly Dictionary<string, string> OwnNames = new(StringComparer.Ordinal)
    {
        ["Space"] = "Space",
        ["ArrowUp"] = "Up arrow",
        ["ArrowDown"] = "Down arrow",
        ["ArrowLeft"] = "Left arrow",
        ["ArrowRight"] = "Right arrow",
        ["Escape"] = "Escape",
        ["PrintScreen"] = "Print Screen",
        ["ScrollLock"] = "Scroll Lock",
        ["NumLock"] = "Num Lock",
        ["Insert"] = "Insert",
        ["Delete"] = "Delete",
        ["PageUp"] = "Page Up",
        ["PageDown"] = "Page Down",
        ["MetaLeft"] = "Windows",
        ["MetaRight"] = "Windows",
    };

    /// <summary>The readable name of <paramref name="key"/>.</summary>
    public static string Of(KeyDefinition key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Of(key.Id, key.Label);
    }

    /// <summary>
    /// The readable name of the key with this id (W3C <c>KeyboardEvent.code</c>) and legend; the id itself when the
    /// key has neither a name of its own nor a legend.
    /// </summary>
    public static string Of(string id, string? label)
    {
        ArgumentNullException.ThrowIfNull(id);
        return OwnNames.TryGetValue(id, out string? name) ? name : string.IsNullOrWhiteSpace(label) ? id : label;
    }
}
