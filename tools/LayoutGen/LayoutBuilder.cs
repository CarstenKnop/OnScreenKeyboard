namespace OnScreenKeyboard.LayoutGen;

/// <summary>Combines the physical keyboard with what a Windows layout produces into a layout file.</summary>
internal static class LayoutBuilder
{
    /// <summary>Builds the document for one layout.</summary>
    /// <param name="spec">Names and geometry of the file to build.</param>
    /// <param name="probe">The loaded Windows layout to take the legends from.</param>
    /// <param name="warnings">Receives a line for every text key that Windows gives no character for.</param>
    /// <exception cref="LayoutGenException">Windows produces nothing for the numeric keypad decimal key.</exception>
    public static LayoutDocument Build(LayoutSpec spec, KeyboardLayoutProbe probe, ICollection<string> warnings)
    {
        List<LayoutKey> keys = [];
        foreach (LayoutKey key in PhysicalKeyboard.CreateKeys(spec.Geometry))
        {
            if (key.Type == KeyType.Char)
            {
                CharLevels levels = probe.QueryCharKey(key.Scan);
                if (levels.Label is null || levels.Shift is null)
                {
                    string missing = levels.Label is null ? "unshifted" : "Shift";
                    warnings.Add($"{key.Id} (scan {JsonNames.HexByte(key.Scan)}): layout {probe.Klid} has no character at the {missing} level; that legend is empty.");
                }

                keys.Add(key with { Levels = levels });
            }
            else if (key.Id == PhysicalKeyboard.NumpadDecimalId)
            {
                string label = probe.QueryNumpadDecimal()
                    ?? throw new LayoutGenException($"Layout {probe.Klid} produces no character for the numeric keypad decimal key.");
                keys.Add(key with { Label = label });
            }
            else
            {
                keys.Add(key);
            }
        }

        // On a layout with an AltGr level the right Alt key is that modifier.
        bool hasAltGr = keys.Any(key => key.Levels?.AltGr is not null);
        if (hasAltGr)
        {
            int altRight = keys.FindIndex(key => key.Id == PhysicalKeyboard.AltRightId);
            keys[altRight] = keys[altRight] with
            {
                Modifier = ModifierKind.AltGr,
                Label = PhysicalKeyboard.ModifierLabel(ModifierKind.AltGr),
            };
        }

        return new LayoutDocument
        {
            Id = spec.Id,
            Name = spec.Name,
            ShortName = spec.ShortName,
            Klid = spec.Klid,
            Geometry = spec.Geometry,
            HasAltGr = hasAltGr,
            Keys = keys,
        };
    }
}
