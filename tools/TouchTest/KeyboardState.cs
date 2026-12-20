using System.Globalization;
using System.Text;
using System.Text.Json;

namespace TouchTest;

/// <summary>A control of the keyboard that is not a key: layout buttons, section toggles, suggestions, emoji cells, the touchpad.</summary>
internal sealed record ControlInfo(PixelRect Rect, string Text);

/// <summary>One snapshot of the state file that the keyboard app writes in test mode (the --dump-state contract).</summary>
internal sealed class KeyboardState
{
    private KeyboardState()
    {
    }

    /// <summary>Increases on every write of the file.</summary>
    public required long Seq { get; init; }

    /// <summary>Process id of the keyboard app.</summary>
    public required uint Pid { get; init; }

    /// <summary>Handle of the keyboard window.</summary>
    public required nint Hwnd { get; init; }

    /// <summary>The layout selected in the app, for example "da-DK".</summary>
    public required string Layout { get; init; }

    /// <summary>The Windows layout of the foreground window as the app sees it ("" when unknown).</summary>
    public required string TargetKlid { get; init; }

    /// <summary>The keyboard window in physical screen pixels.</summary>
    public required PixelRect Window { get; init; }

    /// <summary>The visible sections by name (function, nav, numpad, emoji, touchpad, suggestions).</summary>
    public required IReadOnlyDictionary<string, bool> Visible { get; init; }

    /// <summary>The visible keys by W3C code name.</summary>
    public required IReadOnlyDictionary<string, PixelRect> Keys { get; init; }

    /// <summary>The visible controls by id.</summary>
    public required IReadOnlyDictionary<string, ControlInfo> Controls { get; init; }

    /// <summary>Modifier states by key id: Up, Held, Latched or Locked.</summary>
    public required IReadOnlyDictionary<string, string> Modifiers { get; init; }

    /// <summary>locks.caps.</summary>
    public required bool CapsLock { get; init; }

    /// <summary>locks.num.</summary>
    public required bool NumLock { get; init; }

    /// <summary>The current word suggestions.</summary>
    public required IReadOnlyList<string> Suggestions { get; init; }

    /// <summary>"failedSends" (not part of the contract): SendInput calls of the app that failed, or null when the file has no such member.</summary>
    public long? FailedSends { get; init; }

    /// <summary>
    /// "padEngine" (not part of the contract): who works the pointer for the mouse pad: "windows" (Windows' touchpad
    /// engine), "windows-preparing" (not ready yet), "own" (the keyboard's), or "" when the pad is closed or the file
    /// has no such member.
    /// </summary>
    public string PadEngine { get; init; } = "";

    /// <summary>
    /// "touches" (not part of the contract): how many fingers have come down on the keyboard outside the mouse pad
    /// since it started, or -1 when the file has no such member.
    /// </summary>
    public long Touches { get; init; } = -1;

    /// <summary>
    /// "fingerCopies" (not part of the contract): how many mouse button messages the keyboard ignored as the copy
    /// Windows makes of a finger, or -1 when the file has no such member.
    /// </summary>
    public long FingerCopies { get; init; } = -1;

    /// <summary>
    /// "fingerCopiesWpfMissed" (not part of the contract): how many of <see cref="FingerCopies"/> WPF alone would
    /// have taken for a real mouse click, or -1 when the file has no such member.
    /// </summary>
    public long FingerCopiesWpfMissed { get; init; } = -1;

    /// <summary>"badge" (not part of the contract): the warning the keyboard shows, or "" when there is none or the file has no such member.</summary>
    public string Badge { get; init; } = "";

    /// <summary>The id of the layout whose dictionary suggests words, and whether it has been loaded.</summary>
    public string Dictionary { get; init; } = "";

    /// <inheritdoc cref="Dictionary"/>
    public bool DictionaryLoaded { get; init; }

    /// <summary>The text editor: whether it is on screen, whether it has the keys, and its text.</summary>
    public bool EditorVisible { get; init; }

    /// <inheritdoc cref="EditorVisible"/>
    public bool EditorActive { get; init; }

    /// <inheritdoc cref="EditorVisible"/>
    public string EditorText { get; init; } = "";

    /// <summary>The window the editor would send its text to.</summary>
    public nint EditorTarget { get; init; }

    /// <summary>How many touches on keys the heatmap has counted.</summary>
    public long HeatmapTouches { get; init; }

    /// <summary>"scroll": the vertical scroll offset (DIP) of the emoji and settings pages that exist, by page name.</summary>
    public IReadOnlyDictionary<string, double> ScrollOffsets { get; init; } = new Dictionary<string, double>();

    /// <summary>The vertical scroll offset of a page ("emoji" or "settings"), or null when the file does not report it.</summary>
    public double? Scroll(string page) => ScrollOffsets.TryGetValue(page, out double offset) ? offset : null;

    /// <summary>True when the named section is reported as visible.</summary>
    public bool IsVisible(string section) => Visible.TryGetValue(section, out bool visible) && visible;

    /// <summary>The state of a modifier key, or "(missing)" when the map has no entry for it.</summary>
    public string Modifier(string id) => Modifiers.TryGetValue(id, out string? value) ? value : "(missing)";

    /// <summary>The rectangle of a key or control, or null when it is not visible.</summary>
    public PixelRect? Find(string id)
    {
        if (Keys.TryGetValue(id, out PixelRect key))
        {
            return key;
        }

        return Controls.TryGetValue(id, out ControlInfo? control) ? control.Rect : null;
    }

    /// <summary>The "text" of a control (the word of a suggestion, the emoji of an emoji cell), or null when the control is not visible.</summary>
    public string? ControlText(string id) => Controls.TryGetValue(id, out ControlInfo? control) ? control.Text : null;

    /// <summary>The ids of the visible keys as a new set.</summary>
    public HashSet<string> KeyIdSet() => new(Keys.Keys, StringComparer.Ordinal);

    /// <summary>Parses the JSON text of the state file. Throws <see cref="FormatException"/> when a required member is missing or has the wrong type.</summary>
    public static KeyboardState Parse(string json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new FormatException("not valid JSON: " + ex.Message, ex);
        }

        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new FormatException("the root is not a JSON object");
            }

            var keys = new Dictionary<string, PixelRect>(StringComparer.Ordinal);
            foreach (JsonElement key in Array(root, "keys", required: true))
            {
                keys.TryAdd(Text(key, "id", "keys[]"), Rect(key, "keys[]"));
            }

            var controls = new Dictionary<string, ControlInfo>(StringComparer.Ordinal);
            foreach (JsonElement control in Array(root, "controls", required: false))
            {
                string text = control.TryGetProperty("text", out JsonElement t) && t.ValueKind == JsonValueKind.String ? t.GetString()! : "";
                controls.TryAdd(Text(control, "id", "controls[]"), new ControlInfo(Rect(control, "controls[]"), text));
            }

            var visible = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (JsonProperty property in Members(root, "visible"))
            {
                visible[property.Name] = property.Value.ValueKind == JsonValueKind.True;
            }

            var modifiers = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (JsonProperty property in Members(root, "modifiers"))
            {
                modifiers[property.Name] = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString()! : property.Value.GetRawText();
            }

            bool caps = false;
            bool num = false;
            foreach (JsonProperty property in Members(root, "locks"))
            {
                bool on = property.Value.ValueKind == JsonValueKind.True;
                caps |= on && property.Name == "caps";
                num |= on && property.Name == "num";
            }

            var suggestions = new List<string>();
            foreach (JsonElement suggestion in Array(root, "suggestions", required: false))
            {
                suggestions.Add(suggestion.ValueKind == JsonValueKind.String ? suggestion.GetString()! : suggestion.GetRawText());
            }

            var scroll = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (JsonProperty property in Members(root, "scroll"))
            {
                if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetDouble(out double offset) && double.IsFinite(offset))
                {
                    scroll[property.Name] = offset;
                }
            }

            if (!root.TryGetProperty("window", out JsonElement window) || window.ValueKind != JsonValueKind.Object)
            {
                throw new FormatException("member \"window\" is missing or not an object");
            }

            return new KeyboardState
            {
                Seq = Number(root, "seq", "root"),
                Pid = (uint)Number(root, "pid", "root"),
                Hwnd = (nint)Number(root, "hwnd", "root"),
                Layout = OptionalText(root, "layout"),
                TargetKlid = OptionalText(root, "targetKlid"),
                Window = Rect(window, "window"),
                Visible = visible,
                Keys = keys,
                Controls = controls,
                Modifiers = modifiers,
                CapsLock = caps,
                NumLock = num,
                Suggestions = suggestions,
                FailedSends = root.TryGetProperty("failedSends", out JsonElement failed) && failed.ValueKind == JsonValueKind.Number && failed.TryGetInt64(out long count)
                    ? count
                    : null,
                Badge = OptionalText(root, "badge"),
                PadEngine = OptionalText(root, "padEngine"),
                Touches = root.TryGetProperty("touches", out JsonElement seen) && seen.ValueKind == JsonValueKind.Number && seen.TryGetInt64(out long fingers) ? fingers : -1,
                FingerCopies = root.TryGetProperty("fingerCopies", out JsonElement copies) && copies.ValueKind == JsonValueKind.Number && copies.TryGetInt64(out long ignored) ? ignored : -1,
                FingerCopiesWpfMissed = root.TryGetProperty("fingerCopiesWpfMissed", out JsonElement missed) && missed.ValueKind == JsonValueKind.Number && missed.TryGetInt64(out long byWpf)
                    ? byWpf
                    : -1,
                Dictionary = OptionalText(root, "dictionary"),
                DictionaryLoaded = IsTrue(root, "dictionaryLoaded"),
                EditorVisible = root.TryGetProperty("editor", out JsonElement editor) && IsTrue(editor, "visible"),
                EditorActive = root.TryGetProperty("editor", out editor) && IsTrue(editor, "active"),
                EditorText = root.TryGetProperty("editor", out editor) && editor.ValueKind == JsonValueKind.Object ? OptionalText(editor, "text") : "",
                EditorTarget = root.TryGetProperty("editor", out editor) && editor.ValueKind == JsonValueKind.Object ? (nint)Number(editor, "target", "editor") : 0,
                HeatmapTouches = root.TryGetProperty("heatmapTouches", out JsonElement touches) && touches.ValueKind == JsonValueKind.Number && touches.TryGetInt64(out long recorded)
                    ? recorded
                    : 0,
                ScrollOffsets = scroll,
            };
        }
    }

    private static IEnumerable<JsonElement> Array(JsonElement parent, string name, bool required)
    {
        if (!parent.TryGetProperty(name, out JsonElement array) || array.ValueKind == JsonValueKind.Null)
        {
            return required ? throw new FormatException($"member \"{name}\" is missing") : [];
        }

        return array.ValueKind == JsonValueKind.Array
            ? array.EnumerateArray()
            : throw new FormatException($"member \"{name}\" is not an array");
    }

    private static IEnumerable<JsonProperty> Members(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Object ? value.EnumerateObject() : [];

    private static bool IsTrue(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.True;

    private static string OptionalText(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";

    private static string Text(JsonElement parent, string name, string where) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()!
            : throw new FormatException($"{where}: member \"{name}\" is missing or not a string");

    private static long Number(JsonElement parent, string name, string where)
    {
        if (parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out JsonElement value))
        {
            if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double number) && double.IsFinite(number))
            {
                return (long)Math.Round(number, MidpointRounding.AwayFromZero);
            }

            if (value.ValueKind == JsonValueKind.String &&
                long.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed))
            {
                return parsed;
            }
        }

        throw new FormatException($"{where}: member \"{name}\" is missing or not a number");
    }

    private static PixelRect Rect(JsonElement element, string where) =>
        new((int)Number(element, "x", where), (int)Number(element, "y", where), (int)Number(element, "w", where), (int)Number(element, "h", where));
}

/// <summary>Reads the state file of the keyboard app. The app replaces the file atomically, so a read can collide with a write and is retried.</summary>
internal sealed class StateFile(string path)
{
    private const int Attempts = 40;
    private const int RetryDelayMs = 15;

    /// <summary>The full path of the state file.</summary>
    public string Path => path;

    /// <summary>Reads the current state, or returns null when the file does not exist or cannot be read or parsed right now.</summary>
    public KeyboardState? TryRead(out string? problem)
    {
        problem = null;
        try
        {
            // Maximum sharing, so that the app can replace or delete the file while it is open here.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return KeyboardState.Parse(reader.ReadToEnd());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
        {
            problem = ex.Message;
            return null;
        }
    }

    /// <summary>Reads the current state. Throws <see cref="RunAbortedException"/> when the file stays unreadable for about 600 ms.</summary>
    public KeyboardState Read()
    {
        string? problem = null;
        for (int attempt = 0; attempt < Attempts; attempt++)
        {
            if (TryRead(out problem) is { } state)
            {
                return state;
            }

            Thread.Sleep(RetryDelayMs);
        }

        throw new RunAbortedException($"the state file {path} cannot be read: {problem}");
    }
}
