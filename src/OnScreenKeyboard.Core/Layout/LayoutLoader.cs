using System.Globalization;
using System.Text.Json;

namespace OnScreenKeyboard.Core.Layout;

/// <summary>Thrown when a layout file cannot be used. The message names the file and the key.</summary>
public sealed class LayoutFormatException : Exception
{
    public LayoutFormatException(string message)
        : base(message)
    {
    }

    public LayoutFormatException(string message, Exception inner)
        : base(message, inner)
    {
    }
}

/// <summary>Reads layout JSON files (schema 1). See docs/layout-format.md.</summary>
public static class LayoutLoader
{
    private static readonly JsonDocumentOptions Options = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    /// <summary>Loads every <c>*.json</c> file of a folder, sorted by layout id.</summary>
    public static IReadOnlyList<KeyboardLayout> LoadDirectory(string directory)
    {
        if (!Directory.Exists(directory))
        {
            throw new LayoutFormatException($"Layout folder not found: {directory}");
        }

        return Directory.EnumerateFiles(directory, "*.json")
            .Select(Load)
            .OrderBy(l => l.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static KeyboardLayout Load(string path) => Parse(File.ReadAllText(path), Path.GetFileName(path));

    /// <summary>Parses layout JSON. <paramref name="source"/> is only used in error messages.</summary>
    public static KeyboardLayout Parse(string json, string source)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, Options);
        }
        catch (JsonException ex)
        {
            throw new LayoutFormatException($"{source}: not valid JSON ({ex.Message})", ex);
        }

        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new LayoutFormatException($"{source}: the file must contain one JSON object");
            }

            if (!root.TryGetProperty("schema", out JsonElement schema) || schema.ValueKind != JsonValueKind.Number
                || !schema.TryGetInt32(out int version) || version != 1)
            {
                throw new LayoutFormatException($"{source}: \"schema\" must be 1");
            }

            string id = RequiredString(root, "id", source);
            string klid = RequiredString(root, "klid", source);
            if (klid.Length != 8 || !klid.All(char.IsAsciiHexDigit))
            {
                throw new LayoutFormatException($"{source}: \"klid\" must be 8 hex digits, for example 00000406");
            }

            if (!root.TryGetProperty("keys", out JsonElement keysElement) || keysElement.ValueKind != JsonValueKind.Array)
            {
                throw new LayoutFormatException($"{source}: \"keys\" must be an array");
            }

            var keys = new List<KeyDefinition>();
            var seen = new HashSet<(string, KeyCondition)>();
            foreach (JsonElement element in keysElement.EnumerateArray())
            {
                KeyDefinition key = ParseKey(element, source);
                bool clash = key.When == KeyCondition.Always
                    ? seen.Any(k => k.Item1 == key.Id)
                    : seen.Contains((key.Id, key.When)) || seen.Contains((key.Id, KeyCondition.Always));
                if (clash)
                {
                    throw new LayoutFormatException($"{source}: key id \"{key.Id}\" is used twice for the same \"when\" condition");
                }

                seen.Add((key.Id, key.When));

                keys.Add(key);
            }

            if (keys.Count == 0)
            {
                throw new LayoutFormatException($"{source}: the layout has no keys");
            }

            return new KeyboardLayout(
                id,
                OptionalString(root, "name", source) ?? id,
                OptionalString(root, "shortName", source) ?? id[..Math.Min(2, id.Length)].ToUpperInvariant(),
                klid.ToUpperInvariant(),
                OptionalString(root, "geometry", source) ?? "iso",
                OptionalBool(root, "hasAltGr", source) ?? keys.Any(k => k.Modifier == ModifierKind.AltGr),
                keys);
        }
    }

    private static KeyDefinition ParseKey(JsonElement e, string source)
    {
        if (e.ValueKind != JsonValueKind.Object)
        {
            throw new LayoutFormatException($"{source}: every entry of \"keys\" must be an object");
        }

        string id = RequiredString(e, "id", source);
        string where = $"{source}: key \"{id}\"";

        KeyType type = OptionalString(e, "type", where) switch
        {
            null or "char" => KeyType.Char,
            "key" => KeyType.Key,
            "modifier" => KeyType.Modifier,
            "toggle" => KeyType.Toggle,
            string other => throw new LayoutFormatException($"{where}: unknown type \"{other}\""),
        };

        ModifierKind modifier = ModifierKind.None;
        if (type == KeyType.Modifier)
        {
            modifier = OptionalString(e, "modifier", where) switch
            {
                "shift" => ModifierKind.Shift,
                "ctrl" => ModifierKind.Ctrl,
                "alt" => ModifierKind.Alt,
                "altgr" => ModifierKind.AltGr,
                "win" => ModifierKind.Win,
                string other => throw new LayoutFormatException($"{where}: unknown modifier \"{other}\""),
                null => throw new LayoutFormatException($"{where}: a modifier key needs \"modifier\""),
            };
        }

        ToggleKind toggle = ToggleKind.None;
        if (type == KeyType.Toggle)
        {
            toggle = OptionalString(e, "toggle", where) switch
            {
                "caps" => ToggleKind.Caps,
                "num" => ToggleKind.Num,
                "scroll" => ToggleKind.Scroll,
                string other => throw new LayoutFormatException($"{where}: unknown toggle \"{other}\""),
                null => throw new LayoutFormatException($"{where}: a toggle key needs \"toggle\""),
            };
        }

        KeyBlock block = OptionalString(e, "block", where) switch
        {
            null or "main" => KeyBlock.Main,
            "nav" => KeyBlock.Nav,
            "numpad" => KeyBlock.Numpad,
            string other => throw new LayoutFormatException($"{where}: unknown block \"{other}\""),
        };

        KeyCondition when = OptionalString(e, "when", where) switch
        {
            null or "always" => KeyCondition.Always,
            "nav" => KeyCondition.NavShown,
            "no-nav" => KeyCondition.NavHidden,
            string other => throw new LayoutFormatException($"{where}: unknown \"when\" value \"{other}\" (use \"nav\" or \"no-nav\")"),
        };

        DeadLevels dead = DeadLevels.None;
        if (e.TryGetProperty("dead", out JsonElement deadElement))
        {
            if (deadElement.ValueKind != JsonValueKind.Array)
            {
                throw new LayoutFormatException($"{where}: \"dead\" must be an array of level names");
            }

            foreach (JsonElement level in deadElement.EnumerateArray())
            {
                dead |= (level.ValueKind == JsonValueKind.String ? level.GetString() : null) switch
                {
                    "label" => DeadLevels.Label,
                    "shift" => DeadLevels.Shift,
                    "altgr" => DeadLevels.AltGr,
                    string other => throw new LayoutFormatException($"{where}: unknown dead level \"{other}\""),
                    null => throw new LayoutFormatException($"{where}: \"dead\" entries must be strings"),
                };
            }
        }

        ushort scan = Hex(e, "scan", where) ?? throw new LayoutFormatException($"{where}: \"scan\" is missing");
        if (scan is 0 or > 0x7F)
        {
            throw new LayoutFormatException($"{where}: \"scan\" must be between 0x01 and 0x7F");
        }

        double width = OptionalNumber(e, "w", where) ?? 1;
        double height = OptionalNumber(e, "h", where) ?? 1;
        if (width <= 0 || height <= 0)
        {
            throw new LayoutFormatException($"{where}: \"w\" and \"h\" must be greater than 0");
        }

        int row = e.TryGetProperty("row", out JsonElement rowElement) && rowElement.ValueKind == JsonValueKind.Number && rowElement.TryGetInt32(out int r)
            ? r
            : throw new LayoutFormatException($"{where}: \"row\" must be a whole number");
        if (row is < KeyDefinition.FunctionRow or > 4)
        {
            throw new LayoutFormatException($"{where}: \"row\" must be between -1 and 4");
        }

        bool repeatDefault = type is KeyType.Char or KeyType.Key;

        return new KeyDefinition
        {
            Id = id,
            ScanCode = scan,
            Extended = OptionalBool(e, "ext", where) ?? false,
            VirtualKey = Hex(e, "vk", where) ?? 0,
            Block = block,
            When = when,
            Row = row,
            X = OptionalNumber(e, "x", where) ?? throw new LayoutFormatException($"{where}: \"x\" is missing"),
            Width = width,
            Height = height,
            Type = type,
            Label = OptionalString(e, "label", where) ?? "",
            Shift = OptionalString(e, "shift", where),
            AltGr = OptionalString(e, "altgr", where),
            Sub = OptionalString(e, "sub", where),
            Dead = dead,
            Modifier = modifier,
            Toggle = toggle,
            Lockable = OptionalBool(e, "lockable", where) ?? true,
            Repeat = OptionalBool(e, "repeat", where) ?? repeatDefault,
        };
    }

    private static string RequiredString(JsonElement e, string name, string where) =>
        OptionalString(e, name, where) is { Length: > 0 } value
            ? value
            : throw new LayoutFormatException($"{where}: \"{name}\" is missing or empty");

    /// <summary>The value of a string property; null when it is missing or JSON null.</summary>
    private static string? OptionalString(JsonElement e, string name, string where) =>
        !e.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null ? null
        : value.ValueKind == JsonValueKind.String ? value.GetString()
        : throw new LayoutFormatException($"{where}: \"{name}\" must be a string");

    /// <summary>The value of a true/false property; null when it is missing or JSON null.</summary>
    private static bool? OptionalBool(JsonElement e, string name, string where) =>
        !e.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null ? null
        : value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean()
        : throw new LayoutFormatException($"{where}: \"{name}\" must be true or false");

    private static double? OptionalNumber(JsonElement e, string name, string where)
    {
        if (!e.TryGetProperty(name, out JsonElement value))
        {
            return null;
        }

        // A number too large for a double reads as infinity; that is no position or size either.
        return value.ValueKind == JsonValueKind.Number && value.GetDouble() is var number && double.IsFinite(number)
            ? number
            : throw new LayoutFormatException($"{where}: \"{name}\" must be a number");
    }

    private static ushort? Hex(JsonElement e, string name, string where)
    {
        string? text = OptionalString(e, name, where);
        if (text is null)
        {
            return null;
        }

        ReadOnlySpan<char> digits = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? text.AsSpan(2) : text.AsSpan();
        return ushort.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort value)
            ? value
            : throw new LayoutFormatException($"{where}: \"{name}\" must be a hex string such as \"0x1E\"");
    }
}
