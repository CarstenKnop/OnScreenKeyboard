using System.Globalization;
using System.Text.Json;
using System.Text.Unicode;

namespace OnScreenKeyboard.LayoutGen;

/// <summary>
/// Reads a layout file strictly: every property must be known, of the right JSON type and allowed
/// on that type of key. Problems are collected as readable lines instead of being thrown.
/// </summary>
internal static class LayoutJsonReader
{
    /// <summary>
    /// Largest "x" or "w" the reader accepts, in key units. No block is anywhere near this wide;
    /// whether a key fits its block is the verifier's question.
    /// </summary>
    private const int MaxUnits = 100;

    private static ReadOnlySpan<byte> Utf8Bom => [0xEF, 0xBB, 0xBF];

    /// <summary>
    /// Parses the bytes of a layout file. Returns null, with at least one line added to
    /// <paramref name="problems"/>, when the file does not follow the schema. A file that only
    /// breaks the encoding rules (byte order mark, carriage returns) is reported and still returned.
    /// </summary>
    public static LayoutDocument? Read(ReadOnlyMemory<byte> content, ICollection<string> problems)
    {
        if (!Utf8.IsValid(content.Span))
        {
            problems.Add("the file is not valid UTF-8");
            return null;
        }

        // A byte order mark or carriage returns break the file rules but not the JSON, so they are
        // reported and the content is still read and checked.
        if (content.Span.StartsWith(Utf8Bom))
        {
            problems.Add("the file starts with a byte order mark; save it as UTF-8 without BOM");
            content = content[Utf8Bom.Length..];
        }

        if (content.Span.Contains((byte)'\r'))
        {
            problems.Add("the file has CR LF line ends; save it with LF line ends");
        }

        int problemsBefore = problems.Count;
        JsonDocument json;
        try
        {
            json = JsonDocument.Parse(content);
        }
        catch (JsonException ex)
        {
            problems.Add($"not valid JSON: {ex.Message}");
            return null;
        }

        using (json)
        {
            LayoutDocument? document = ReadDocument(json.RootElement, problems);
            return problems.Count == problemsBefore ? document : null;
        }
    }

    private static LayoutDocument? ReadDocument(JsonElement root, ICollection<string> problems)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            problems.Add("the top level must be a JSON object");
            return null;
        }

        Fields fields = new(root, "document", problems);
        int? schema = fields.Int("schema");
        string? id = fields.String("id");
        string? name = fields.String("name");
        string? shortName = fields.String("shortName");
        string? klid = fields.String("klid");
        KeyboardGeometry? geometry = fields.Named("geometry", JsonNames.Geometry);
        bool? hasAltGr = fields.Bool("hasAltGr");
        JsonElement? keysElement = fields.Array("keys");
        fields.ReportUnused("");

        if (schema is int version && version != LayoutDocument.CurrentSchema)
        {
            problems.Add($"\"schema\" is {version}; this tool reads schema {LayoutDocument.CurrentSchema}");
        }

        if (id is not null && !JsonNames.IsLayoutId(id))
        {
            problems.Add($"\"id\" is \"{id}\"; expected a language tag such as \"da-DK\"");
        }

        if (name is { Length: 0 })
        {
            problems.Add("\"name\" must not be empty");
        }

        if (shortName is { Length: 0 })
        {
            problems.Add("\"shortName\" must not be empty");
        }

        if (klid is not null && !JsonNames.IsKlid(klid))
        {
            problems.Add($"\"klid\" is \"{klid}\"; expected eight hex digits such as \"00000406\"");
        }

        List<LayoutKey> keys = [];
        if (keysElement is JsonElement array)
        {
            int index = 0;
            foreach (JsonElement element in array.EnumerateArray())
            {
                if (ReadKey(element, index, problems) is LayoutKey key)
                {
                    keys.Add(key);
                }

                index++;
            }
        }

        if (schema is null || id is null || name is null || shortName is null || klid is null || geometry is null || hasAltGr is null)
        {
            return null;
        }

        return new LayoutDocument
        {
            Id = id,
            Name = name,
            ShortName = shortName,
            Klid = klid,
            Geometry = geometry.Value,
            HasAltGr = hasAltGr.Value,
            Keys = keys,
        };
    }

    private static LayoutKey? ReadKey(JsonElement element, int index, ICollection<string> problems)
    {
        string where = $"keys[{index}]";
        if (element.ValueKind != JsonValueKind.Object)
        {
            problems.Add($"{where}: expected an object");
            return null;
        }

        if (element.TryGetProperty("id", out JsonElement idElement) && idElement.ValueKind == JsonValueKind.String)
        {
            where = $"{where} ({idElement.GetString()})";
        }

        int problemsBefore = problems.Count;
        Fields fields = new(element, where, problems);
        string? id = fields.String("id");
        byte? scan = fields.HexByte("scan");
        bool? extended = fields.Bool("ext");
        KeyBlock? block = fields.Named("block", JsonNames.Block);
        int? row = fields.Int("row");
        decimal? x = fields.Number("x");
        decimal? width = fields.Number("w");
        int rowSpan = fields.Int("h", required: false) ?? 1;
        KeyType? type = fields.Named("type", JsonNames.Type);
        string? label = fields.String("label");
        bool repeat = fields.Bool("repeat", required: false) ?? true;

        CharLevels? levels = null;
        string? sub = null;
        byte? virtualKey = null;
        ModifierKind? modifier = null;
        bool? lockable = null;
        ToggleKind? toggle = null;
        switch (type)
        {
            case KeyType.Char:
                levels = ReadLevels(fields, label);
                break;
            case KeyType.Key:
                sub = fields.String("sub", required: false);
                virtualKey = fields.HexByte("vk", required: false);
                break;
            case KeyType.Modifier:
                modifier = fields.Named("modifier", JsonNames.Modifier);
                lockable = fields.Bool("lockable", required: false);
                break;
            case KeyType.Toggle:
                toggle = fields.Named("toggle", JsonNames.Toggle);
                break;
        }

        if (type is KeyType knownType)
        {
            fields.ReportUnused($" on a key of type \"{JsonNames.Type.NameOf(knownType)}\"");
        }

        if (id is { Length: 0 })
        {
            fields.Report("\"id\" must not be empty");
        }

        // The limits below also keep every later sum of rows, positions and sizes far from overflow.
        bool rowInRange = row is >= PhysicalKeyboard.FunctionRow and <= PhysicalKeyboard.SpaceRow;
        if (row is not null && !rowInRange)
        {
            fields.Report($"\"row\" is {row}; expected {PhysicalKeyboard.FunctionRow} to {PhysicalKeyboard.SpaceRow}");
        }

        if (rowSpan < 1 || (rowInRange && rowSpan > PhysicalKeyboard.SpaceRow - row + 1))
        {
            fields.Report($"\"h\" is {rowSpan}; the key must span at least one row and end at row {PhysicalKeyboard.SpaceRow} or above");
        }

        if (x < 0 || x > MaxUnits)
        {
            fields.Report($"\"x\" must be between 0 and {MaxUnits}");
        }

        if (width <= 0 || width > MaxUnits)
        {
            fields.Report($"\"w\" must be greater than 0 and at most {MaxUnits}");
        }

        if (problems.Count != problemsBefore)
        {
            return null;
        }

        return new LayoutKey
        {
            Id = id!,
            Scan = scan!.Value,
            Extended = extended!.Value,
            VirtualKey = virtualKey,
            Block = block!.Value,
            Row = row!.Value,
            X = x!.Value,
            Width = width!.Value,
            RowSpan = rowSpan,
            Type = type!.Value,
            Label = levels is null ? label! : "",
            Levels = levels,
            Sub = sub,
            Modifier = modifier,
            Lockable = lockable,
            Toggle = toggle,
            Repeat = repeat,
        };
    }

    /// <summary>Reads "shift", "altgr" and "dead" of a text key; an empty string means no character.</summary>
    private static CharLevels ReadLevels(Fields fields, string? label)
    {
        string? shift = fields.String("shift");
        string? altGr = fields.String("altgr", required: false);
        IReadOnlyList<CharLevel> dead = fields.NamedList("dead", JsonNames.Level);

        if (altGr is { Length: 0 })
        {
            fields.Report("\"altgr\" must not be empty; leave the property out when the key has no AltGr level");
        }

        if (dead.Distinct().Count() != dead.Count)
        {
            fields.Report("\"dead\" names a level more than once");
        }

        KeyLevel? Level(CharLevel level, string? text)
        {
            if (!string.IsNullOrEmpty(text))
            {
                return new KeyLevel(text, dead.Contains(level));
            }

            if (dead.Contains(level))
            {
                fields.Report($"\"dead\" names \"{JsonNames.Level.NameOf(level)}\" but the key has no character at that level");
            }

            return null;
        }

        return new CharLevels(Level(CharLevel.Label, label), Level(CharLevel.Shift, shift), Level(CharLevel.AltGr, altGr));
    }

    /// <summary>
    /// The properties of one JSON object, read with type checks. Remembers which properties were
    /// asked for so the rest can be reported as unexpected.
    /// </summary>
    private sealed class Fields
    {
        private readonly Dictionary<string, JsonElement> _values = new(StringComparer.Ordinal);
        private readonly HashSet<string> _used = new(StringComparer.Ordinal);
        private readonly string _where;
        private readonly ICollection<string> _problems;

        public Fields(JsonElement element, string where, ICollection<string> problems)
        {
            _where = where;
            _problems = problems;
            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (!_values.TryAdd(property.Name, property.Value))
                {
                    Report($"property \"{property.Name}\" appears more than once");
                }
            }
        }

        public void Report(string problem) => _problems.Add($"{_where}: {problem}");

        public void ReportUnused(string onWhat)
        {
            foreach (string name in _values.Keys)
            {
                if (!_used.Contains(name))
                {
                    Report($"unexpected property \"{name}\"{onWhat}");
                }
            }
        }

        public string? String(string name, bool required = true)
        {
            if (!TryTake(name, required, out JsonElement value))
            {
                return null;
            }

            if (value.ValueKind == JsonValueKind.String)
            {
                return value.GetString();
            }

            Report($"\"{name}\" must be a string");
            return null;
        }

        public bool? Bool(string name, bool required = true)
        {
            if (!TryTake(name, required, out JsonElement value))
            {
                return null;
            }

            if (value.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                return value.GetBoolean();
            }

            Report($"\"{name}\" must be true or false");
            return null;
        }

        public int? Int(string name, bool required = true)
        {
            if (!TryTake(name, required, out JsonElement value))
            {
                return null;
            }

            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number))
            {
                return number;
            }

            Report($"\"{name}\" must be a whole number");
            return null;
        }

        public decimal? Number(string name)
        {
            if (!TryTake(name, required: true, out JsonElement value))
            {
                return null;
            }

            if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out decimal number))
            {
                return number;
            }

            Report($"\"{name}\" must be a number");
            return null;
        }

        public byte? HexByte(string name, bool required = true)
        {
            if (String(name, required) is not string text)
            {
                return null;
            }

            if (JsonNames.IsHexByte(text))
            {
                return byte.Parse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
            }

            Report($"\"{name}\" is \"{text}\"; expected \"0x\" and two hex digits such as \"0x1E\"");
            return null;
        }

        public T? Named<T>(string name, NameMap<T> names)
            where T : struct, Enum
        {
            if (String(name) is not string text)
            {
                return null;
            }

            if (names.TryParse(text, out T value))
            {
                return value;
            }

            Report($"\"{name}\" is \"{text}\"; expected one of {names.Choices}");
            return null;
        }

        public IReadOnlyList<T> NamedList<T>(string name, NameMap<T> names)
            where T : struct, Enum
        {
            List<T> values = [];
            if (!TryTake(name, required: false, out JsonElement value))
            {
                return values;
            }

            if (value.ValueKind != JsonValueKind.Array)
            {
                Report($"\"{name}\" must be an array");
                return values;
            }

            foreach (JsonElement item in value.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String && names.TryParse(item.GetString()!, out T parsed))
                {
                    values.Add(parsed);
                }
                else
                {
                    Report($"\"{name}\" holds {item.GetRawText()}; expected only {names.Choices}");
                }
            }

            return values;
        }

        public JsonElement? Array(string name)
        {
            if (!TryTake(name, required: true, out JsonElement value))
            {
                return null;
            }

            if (value.ValueKind == JsonValueKind.Array)
            {
                return value;
            }

            Report($"\"{name}\" must be an array");
            return null;
        }

        private bool TryTake(string name, bool required, out JsonElement value)
        {
            _used.Add(name);
            if (_values.TryGetValue(name, out value))
            {
                return true;
            }

            if (required)
            {
                Report($"missing property \"{name}\"");
            }

            return false;
        }
    }
}
