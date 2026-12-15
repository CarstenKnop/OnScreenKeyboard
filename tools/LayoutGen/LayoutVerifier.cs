using System.Globalization;

namespace OnScreenKeyboard.LayoutGen;

/// <summary>The outcome of checking one layout file.</summary>
/// <param name="FileName">File name without directory.</param>
/// <param name="Problems">One readable line per problem; empty when the file is good.</param>
/// <param name="KeyCount">Number of keys read, zero when the file could not be parsed.</param>
/// <param name="CharKeyCount">Number of text keys compared with Windows.</param>
/// <param name="Klid">The Windows layout the file mirrors, null when the file could not be parsed.</param>
internal sealed record VerificationReport(string FileName, IReadOnlyList<string> Problems, int KeyCount, int CharKeyCount, string? Klid)
{
    /// <summary>True when nothing was found.</summary>
    public bool Passed => Problems.Count == 0;
}

/// <summary>
/// Checks a layout file: the schema, the set of keys and their scan codes, the geometry, and every
/// legend that comes from Windows against what Windows produces now.
/// </summary>
/// <param name="session">Used to load the Windows layout each file names.</param>
internal sealed class LayoutVerifier(KeyboardLayoutSession session)
{
    /// <summary>Checks the bytes of one layout file.</summary>
    /// <param name="fileName">File name without directory; the layout id must match it.</param>
    /// <param name="content">The raw bytes of the file.</param>
    public VerificationReport Verify(string fileName, ReadOnlyMemory<byte> content)
    {
        List<string> problems = [];
        LayoutDocument? document = LayoutJsonReader.Read(content, problems);
        if (document is null)
        {
            return new VerificationReport(fileName, problems, 0, 0, null);
        }

        string idFromFileName = Path.GetFileNameWithoutExtension(fileName);
        if (!string.Equals(document.Id, idFromFileName, StringComparison.Ordinal))
        {
            problems.Add($"\"id\" is \"{document.Id}\" but the file name says \"{idFromFileName}\"");
        }

        CheckKeys(document, problems);
        CheckScanCodes(document, problems);
        CheckGeometry(document, problems);
        CheckAgainstWindows(document, problems);

        int charKeys = document.Keys.Count(key => key.Type == KeyType.Char);
        return new VerificationReport(fileName, problems, document.Keys.Count, charKeys, document.Klid);
    }

    /// <summary>
    /// Every key of the geometry must be there once, with the scan code, type and modifier or
    /// toggle role the physical keyboard defines. Positions and fixed legends may be edited.
    /// </summary>
    private static void CheckKeys(LayoutDocument document, List<string> problems)
    {
        string geometry = JsonNames.Geometry.NameOf(document.Geometry);
        Dictionary<string, LayoutKey> expectedById = PhysicalKeyboard.CreateKeys(document.Geometry).ToDictionary(key => key.Id, StringComparer.Ordinal);
        HashSet<string> seen = new(StringComparer.Ordinal);

        foreach (LayoutKey key in document.Keys)
        {
            if (!seen.Add(key.Id))
            {
                problems.Add($"{key.Id}: the id is used by more than one key");
                continue;
            }

            if (!expectedById.TryGetValue(key.Id, out LayoutKey? expected))
            {
                problems.Add($"{key.Id}: not a key of the \"{geometry}\" geometry");
                continue;
            }

            if (key.Scan != expected.Scan || key.Extended != expected.Extended)
            {
                problems.Add($"{key.Id}: scan {DescribeScan(key)} in the file, {DescribeScan(expected)} expected");
            }

            if (key.VirtualKey != expected.VirtualKey)
            {
                problems.Add($"{key.Id}: \"vk\" is {DescribeVirtualKey(key)} in the file, {DescribeVirtualKey(expected)} expected");
            }

            if (key.Type != expected.Type)
            {
                problems.Add($"{key.Id}: type \"{JsonNames.Type.NameOf(key.Type)}\" in the file, \"{JsonNames.Type.NameOf(expected.Type)}\" expected");
                continue;
            }

            ModifierKind? expectedModifier = key.Id == PhysicalKeyboard.AltRightId && document.HasAltGr ? ModifierKind.AltGr : expected.Modifier;
            if (key.Modifier is ModifierKind modifier && expectedModifier is ModifierKind wantedModifier && modifier != wantedModifier)
            {
                string reason = key.Id == PhysicalKeyboard.AltRightId ? $" because \"hasAltGr\" is {(document.HasAltGr ? "true" : "false")}" : "";
                problems.Add($"{key.Id}: modifier \"{JsonNames.Modifier.NameOf(modifier)}\" in the file, \"{JsonNames.Modifier.NameOf(wantedModifier)}\" expected{reason}");
            }

            if (key.Toggle is ToggleKind toggle && expected.Toggle is ToggleKind wantedToggle && toggle != wantedToggle)
            {
                problems.Add($"{key.Id}: toggle \"{JsonNames.Toggle.NameOf(toggle)}\" in the file, \"{JsonNames.Toggle.NameOf(wantedToggle)}\" expected");
            }

            if (key.Type is KeyType.Modifier or KeyType.Toggle && key.Repeat)
            {
                problems.Add($"{key.Id}: a {JsonNames.Type.NameOf(key.Type)} key needs \"repeat\": false");
            }
        }

        foreach (string missing in expectedById.Keys.Where(id => !seen.Contains(id)))
        {
            problems.Add($"{missing}: the key is missing");
        }

        bool anyAltGrLevel = document.Keys.Any(key => key.Levels?.AltGr is not null);
        if (document.HasAltGr != anyAltGrLevel)
        {
            problems.Add(anyAltGrLevel
                ? "\"hasAltGr\" is false but at least one key has an \"altgr\" level"
                : "\"hasAltGr\" is true but no key has an \"altgr\" level");
        }
    }

    /// <summary>A (scan, ext) pair may be used once; only Pause and NumLock share 0x45.</summary>
    private static void CheckScanCodes(LayoutDocument document, List<string> problems)
    {
        foreach (IGrouping<(byte Scan, bool Extended), LayoutKey> group in document.Keys.GroupBy(key => (key.Scan, key.Extended)))
        {
            string[] ids = [.. group.Select(key => key.Id).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
            if (ids.Length > 1 && !ids.SequenceEqual(PhysicalKeyboard.SharedScanCodeIds, StringComparer.Ordinal))
            {
                problems.Add($"scan {DescribeScan(group.First())} is used by {string.Join(" and ", ids)}");
            }
        }
    }

    /// <summary>
    /// Keys must stay inside their block and must not overlap, and rows 0 to 4 of the main block
    /// must be covered from edge to edge, counting a key that spans rows in every row it covers.
    /// </summary>
    private static void CheckGeometry(LayoutDocument document, List<string> problems)
    {
        IReadOnlyList<LayoutKey> keys = document.Keys;
        foreach (LayoutKey key in keys)
        {
            decimal blockWidth = PhysicalKeyboard.BlockWidth(key.Block);
            if (key.X + key.Width > blockWidth)
            {
                problems.Add($"{key.Id}: ends at x {Number(key.X + key.Width)}, beyond the {Number(blockWidth)} unit width of block \"{JsonNames.Block.NameOf(key.Block)}\"");
            }
        }

        for (int i = 0; i < keys.Count; i++)
        {
            for (int j = i + 1; j < keys.Count; j++)
            {
                if (Overlap(keys[i], keys[j]))
                {
                    problems.Add($"{keys[i].Id} and {keys[j].Id} overlap in block \"{JsonNames.Block.NameOf(keys[i].Block)}\"");
                }
            }
        }

        decimal mainWidth = PhysicalKeyboard.BlockWidth(KeyBlock.Main);
        for (int row = PhysicalKeyboard.NumberRow; row <= PhysicalKeyboard.SpaceRow; row++)
        {
            decimal covered = 0m;
            foreach (LayoutKey key in keys.Where(key => key.Block == KeyBlock.Main && Covers(key, row)).OrderBy(key => key.X))
            {
                if (key.X > covered)
                {
                    problems.Add($"main row {row}: gap from x {Number(covered)} to x {Number(key.X)}, before {key.Id}");
                }

                covered = Math.Max(covered, key.X + key.Width);
            }

            if (covered < mainWidth)
            {
                problems.Add($"main row {row}: gap from x {Number(covered)} to the right edge at x {Number(mainWidth)}");
            }
        }
    }

    /// <summary>Compares every text key, and the numeric keypad decimal key, with the Windows layout.</summary>
    private void CheckAgainstWindows(LayoutDocument document, List<string> problems)
    {
        KeyboardLayoutProbe probe;
        try
        {
            probe = session.Open(document.Klid);
        }
        catch (LayoutGenException ex)
        {
            problems.Add($"the labels could not be compared with Windows: {ex.Message}");
            return;
        }

        foreach (LayoutKey key in document.Keys)
        {
            if (key.Levels is CharLevels inFile)
            {
                CharLevels inWindows = probe.QueryCharKey(key.Scan);
                foreach (CharLevel level in Enum.GetValues<CharLevel>())
                {
                    if (inFile[level] != inWindows[level])
                    {
                        problems.Add($"{key.Id} {JsonNames.Level.NameOf(level)}: the file has {Describe(inFile[level])}, Windows produces {Describe(inWindows[level])}");
                    }
                }
            }
            else if (key.Id == PhysicalKeyboard.NumpadDecimalId)
            {
                string? inWindows = probe.QueryNumpadDecimal();
                if (!string.Equals(key.Label, inWindows, StringComparison.Ordinal))
                {
                    problems.Add($"{key.Id} label: the file has {Describe(key.Label)}, Windows produces {Describe(inWindows)}");
                }
            }
        }
    }

    private static bool Covers(LayoutKey key, int row) => key.Row <= row && row < key.Row + key.RowSpan;

    private static bool Overlap(LayoutKey a, LayoutKey b) =>
        a.Block == b.Block
        && a.X < b.X + b.Width && b.X < a.X + a.Width
        && a.Row < b.Row + b.RowSpan && b.Row < a.Row + a.RowSpan;

    private static string Number(decimal value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    private static string DescribeScan(LayoutKey key) => $"{JsonNames.HexByte(key.Scan)}{(key.Extended ? " extended" : "")}";

    private static string DescribeVirtualKey(LayoutKey key) => key.VirtualKey is byte virtualKey ? $"\"{JsonNames.HexByte(virtualKey)}\"" : "absent";

    private static string Describe(KeyLevel? level) => level is KeyLevel value
        ? $"{Describe(value.Text)}{(value.IsDead ? " as a dead key" : "")}"
        : "nothing";

    /// <summary>Shows a legend with its code points, so look-alike characters can be told apart.</summary>
    private static string Describe(string? text) => string.IsNullOrEmpty(text)
        ? "nothing"
        : $"\"{text}\" ({string.Join(' ', text.EnumerateRunes().Select(rune => $"U+{rune.Value:X4}"))})";
}
