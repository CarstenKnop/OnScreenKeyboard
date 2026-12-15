using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace OnScreenKeyboard.LayoutGen;

/// <summary>
/// Writes a layout document in the fixed file form: LF line ends, two-space indent, one key object
/// per line, and characters such as the Danish letters or the euro sign written literally.
/// </summary>
internal static class LayoutJsonWriter
{
    private const string NumberFormat = "0.####";

    // Escapes only what JSON requires (quote, backslash, control characters), so the legends stay
    // readable in the file.
    private static readonly JavaScriptEncoder Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping;

    /// <summary>Returns the complete file text, ending with a line feed.</summary>
    public static string Write(LayoutDocument document)
    {
        StringBuilder text = new(capacity: 16 * 1024);
        text.Append("{\n");
        text.Append("  \"schema\": ").Append(LayoutDocument.CurrentSchema.ToString(CultureInfo.InvariantCulture)).Append(",\n");
        text.Append("  \"id\": ").Append(Quote(document.Id)).Append(",\n");
        text.Append("  \"name\": ").Append(Quote(document.Name)).Append(",\n");
        text.Append("  \"shortName\": ").Append(Quote(document.ShortName)).Append(",\n");
        text.Append("  \"klid\": ").Append(Quote(document.Klid)).Append(",\n");
        text.Append("  \"geometry\": ").Append(Quote(JsonNames.Geometry.NameOf(document.Geometry))).Append(",\n");
        text.Append("  \"hasAltGr\": ").Append(Literal(document.HasAltGr)).Append(",\n");
        text.Append("  \"keys\": [\n");
        for (int i = 0; i < document.Keys.Count; i++)
        {
            text.Append("    ");
            AppendKey(text, document.Keys[i]);
            text.Append(i < document.Keys.Count - 1 ? ",\n" : "\n");
        }

        text.Append("  ]\n");
        text.Append("}\n");
        return text.ToString();
    }

    private static void AppendKey(StringBuilder text, LayoutKey key)
    {
        InlineObject json = new(text);
        json.Add("id", Quote(key.Id));
        json.Add("scan", Quote(JsonNames.HexByte(key.Scan)));
        json.Add("ext", Literal(key.Extended));
        if (key.VirtualKey is byte virtualKey)
        {
            json.Add("vk", Quote(JsonNames.HexByte(virtualKey)));
        }

        json.Add("block", Quote(JsonNames.Block.NameOf(key.Block)));
        json.Add("row", key.Row.ToString(CultureInfo.InvariantCulture));
        json.Add("x", key.X.ToString(NumberFormat, CultureInfo.InvariantCulture));
        json.Add("w", key.Width.ToString(NumberFormat, CultureInfo.InvariantCulture));
        if (key.RowSpan != 1)
        {
            json.Add("h", key.RowSpan.ToString(CultureInfo.InvariantCulture));
        }

        json.Add("type", Quote(JsonNames.Type.NameOf(key.Type)));
        if (key.Modifier is ModifierKind modifier)
        {
            json.Add("modifier", Quote(JsonNames.Modifier.NameOf(modifier)));
        }

        if (key.Toggle is ToggleKind toggle)
        {
            json.Add("toggle", Quote(JsonNames.Toggle.NameOf(toggle)));
        }

        if (key.Levels is CharLevels levels)
        {
            json.Add("label", Quote(levels.Label?.Text ?? ""));
            json.Add("shift", Quote(levels.Shift?.Text ?? ""));
            if (levels.AltGr is KeyLevel altGr)
            {
                json.Add("altgr", Quote(altGr.Text));
            }

            string[] dead = [.. Enum.GetValues<CharLevel>()
                .Where(level => levels[level] is { IsDead: true })
                .Select(level => Quote(JsonNames.Level.NameOf(level)))];
            if (dead.Length > 0)
            {
                json.Add("dead", $"[{string.Join(", ", dead)}]");
            }
        }
        else
        {
            json.Add("label", Quote(key.Label));
        }

        if (key.Sub is not null)
        {
            json.Add("sub", Quote(key.Sub));
        }

        if (key.Lockable is bool lockable)
        {
            json.Add("lockable", Literal(lockable));
        }

        if (!key.Repeat)
        {
            json.Add("repeat", Literal(false));
        }

        json.Close();
    }

    private static string Quote(string value) => $"\"{JsonEncodedText.Encode(value, Encoder)}\"";

    private static string Literal(bool value) => value ? "true" : "false";

    /// <summary>Appends one JSON object on a single line: <c>{ "a": 1, "b": 2 }</c>.</summary>
    private ref struct InlineObject(StringBuilder text)
    {
        private bool _hasProperties;

        /// <summary>Appends a property whose value is already JSON text.</summary>
        public void Add(string name, string valueJson)
        {
            text.Append(_hasProperties ? ", " : "{ ");
            _hasProperties = true;
            text.Append('"').Append(name).Append("\": ").Append(valueJson);
        }

        /// <summary>Appends the closing brace.</summary>
        public readonly void Close() => text.Append(" }");
    }
}
