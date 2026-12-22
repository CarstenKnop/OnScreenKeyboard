using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace OnScreenKeyboard.App;

/// <summary>What the settings file held when this program last read or wrote it, and when that was.</summary>
internal sealed record SettingsFileState(JsonObject Content, DateTime WriteTimeUtc, long Length);

/// <summary>Where the keyboard window sits.</summary>
internal enum Placement
{
    /// <summary>A free window the user can move and resize.</summary>
    Floating,

    /// <summary>Across the bottom of the screen, lying on top of whatever is there.</summary>
    Overlay,

    /// <summary>Across the bottom of the screen, reserving the space so other windows end above it.</summary>
    Push,
}

/// <summary>Where keys narrower than the screen stand.</summary>
internal enum KeySide
{
    Left,
    Middle,
    Right,
}

/// <summary>User settings, saved per user as JSON in %AppData%\OnScreenKeyboard\settings.json.</summary>
internal sealed class AppSettings
{
    /// <summary>How many recently used emoji are remembered.</summary>
    public const int MaxRecentEmoji = 48;

    public const double MinKeyHeight = 0.6;
    public const double MaxKeyHeight = 1.6;
    public const double MinKeyWidth = 0.5;

    // A hand-edited file may have a comment, a comma too many, or a number in quotes: still read it.
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        Converters = { new JsonStringEnumConverter() },
    };

    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    public string Layout { get; set; } = "da-DK";

    public bool ShowFunctionRow { get; set; } = true;

    public bool ShowNav { get; set; }

    public bool ShowNumpad { get; set; }

    public bool ShowSuggestions { get; set; } = true;

    /// <summary>The layout id whose dictionary suggests words (<c>en-GB</c>); empty for the one of the keys in use.</summary>
    public string DictionaryLanguage { get; set; } = "";

    /// <summary>Keep the words the user types for the next start, in files beside the settings.</summary>
    public bool RememberWords { get; set; } = true;

    /// <summary>
    /// List the texts the user copies lately in the clipboard panel (in memory only; kept texts are saved encrypted).
    /// </summary>
    public bool RememberClipboard { get; set; } = true;

    /// <summary>Open the text editor when the user touches a text field.</summary>
    public bool EditorAutoOpen { get; set; }

    /// <summary>In the text editor, put a finished word right when it is clear what was meant.</summary>
    public bool EditorAutoCorrect { get; set; } = true;

    /// <summary>In the text editor, start every sentence with a capital letter.</summary>
    public bool EditorAutoCapitals { get; set; } = true;

    /// <summary>Count where on the keys the fingers come down, for the heatmap. Off until the user asks for it.</summary>
    public bool RecordHeatmap { get; set; }

    public bool DarkTheme { get; set; } = true;

    /// <summary>How the keyboard appears when it is opened from the tray icon or the hotkey.</summary>
    public Placement ManualPlacement { get; set; } = Placement.Overlay;

    /// <summary>Open the keyboard when the user touches a text field.</summary>
    public bool AutoShow { get; set; } = true;

    /// <summary>
    /// Open by itself only for a tap right on the text field: not for a tap that only brings a window
    /// forward (its title bar, its taskbar button, a button that opens a window) whose text field then
    /// gets focus, nor for a tap on another window lying over the field. An open keyboard still follows
    /// a field that such a tap put the cursor in.
    /// </summary>
    public bool AutoShowTapOnFieldOnly { get; set; } = true;

    /// <summary>How the keyboard appears when it opens by itself for a text field.</summary>
    public Placement AutoPlacement { get; set; } = Placement.Push;

    /// <summary>
    /// At the bottom of the screen ("On top" and "Push up", never floating), lie over the taskbar while the
    /// keyboard is open: the keys sit lower and there is more room above them. Only a taskbar along the bottom
    /// edge that is not hidden by itself is covered. No Windows setting changes: when the keyboard hides, the
    /// taskbar is there as before.
    /// </summary>
    public bool CoverTaskbar { get; set; } = true;

    /// <summary>Close the keyboard again when focus leaves the text field (only if it opened by itself).</summary>
    public bool AutoHide { get; set; } = true;

    /// <summary>Ask the focused window to use the Windows keyboard layout that matches the selected layout.</summary>
    public bool MatchWindowsLayout { get; set; } = true;

    public bool StickyModifiers { get; set; } = true;

    public int RepeatDelayMs { get; set; } = 500;

    public int RepeatPerSecond { get; set; } = 30;

    public double PointerSpeed { get; set; } = 1.0;

    /// <summary>
    /// The mouse pad works as a Windows touchpad: the keyboard tells Windows where the fingers are, and Windows
    /// moves the pointer, clicks and scrolls as it does for the touchpad of a laptop, with the touchpad settings
    /// of Windows. Off, or where Windows cannot do it, the keyboard moves the pointer itself.
    /// </summary>
    public bool TouchpadByWindows { get; set; } = true;

    /// <summary>Height of the keys in the two bottom placements, as a share of the normal height.</summary>
    public double KeySize { get; set; } = 1.0;

    /// <summary>Width of the keys in the two bottom placements, as a share of the room there is.</summary>
    public double KeyWidth { get; set; } = 1.0;

    /// <summary>Where keys that do not use the full width stand.</summary>
    public KeySide KeySide { get; set; } = KeySide.Middle;

    /// <summary>Last floating window rectangle in physical pixels: x, y, width, height.</summary>
    public int[]? FloatingBounds { get; set; }

    /// <summary>How see-through the floating keyboard is: 1 = solid, 0.7 = clearly transparent.</summary>
    public double FloatingOpacity { get; set; } = 1.0;

    /// <summary>Show the mouse pad next to the keys.</summary>
    public bool ShowTouchpad { get; set; }

    /// <summary>System-wide hotkey that shows or hides the keyboard; empty for none.</summary>
    public string Hotkey { get; set; } = "Ctrl+Alt+K";

    /// <summary>Skin tone for emoji that have one: 0 = none (yellow), 1 to 5 = light to dark.</summary>
    public int EmojiTone { get; set; }

    /// <summary>The emoji used most recently, newest first.</summary>
    public List<string> RecentEmoji { get; set; } = [];

    /// <summary>
    /// True when these are only defaults standing in for a settings file that could not be read
    /// at start (locked, no access, a profile folder on the network that was not there yet).
    /// They must never replace that file. Not saved.
    /// </summary>
    [JsonIgnore]
    public bool StandIn { get; set; }

    /// <summary>Puts every value into its allowed range, so a hand-edited file cannot break the keyboard.</summary>
    public void Normalize()
    {
        RepeatDelayMs = Math.Clamp(RepeatDelayMs, 150, 2000);
        RepeatPerSecond = Math.Clamp(RepeatPerSecond, 2, 60);
        PointerSpeed = double.IsFinite(PointerSpeed) ? Math.Clamp(PointerSpeed, 0.25, 4) : 1;
        KeySize = double.IsFinite(KeySize) ? Math.Clamp(KeySize, MinKeyHeight, MaxKeyHeight) : 1;
        KeyWidth = double.IsFinite(KeyWidth) ? Math.Clamp(KeyWidth, MinKeyWidth, 1) : 1;
        FloatingOpacity = double.IsFinite(FloatingOpacity) ? Math.Clamp(FloatingOpacity, 0.4, 1) : 1;
        EmojiTone = Math.Clamp(EmojiTone, 0, 5);
        Layout ??= "da-DK";
        Hotkey ??= "";
        DictionaryLanguage ??= "";

        // The JSON reader also accepts numbers for enums, so an edited file can hold values that do not exist.
        if (!Enum.IsDefined(ManualPlacement))
        {
            ManualPlacement = Placement.Overlay;
        }

        if (!Enum.IsDefined(KeySide))
        {
            KeySide = KeySide.Middle;
        }

        if (!Enum.IsDefined(AutoPlacement))
        {
            AutoPlacement = Placement.Push;
        }

        RecentEmoji ??= [];
        RecentEmoji.RemoveAll(string.IsNullOrEmpty);
        if (RecentEmoji.Count > MaxRecentEmoji)
        {
            RecentEmoji.RemoveRange(MaxRecentEmoji, RecentEmoji.Count - MaxRecentEmoji);
        }

        if (FloatingBounds is { Length: not 4 })
        {
            FloatingBounds = null;
        }
    }

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OnScreenKeyboard", "settings.json");

    /// <summary>
    /// Loads the settings; a missing file gives the defaults. A file whose contents are broken
    /// also gives the defaults, but is first copied aside (settings.damaged-DATE.json), so the
    /// next save does not destroy what the user had. A file that cannot be read at all right now
    /// gives defaults marked <see cref="StandIn"/>, which are never saved over it.
    /// </summary>
    public static AppSettings Load(string path) => Load(path, out _);

    /// <summary>
    /// Loads the settings like <see cref="Load(string)"/>, and also returns what the file held and when
    /// it was written (null when there was no readable file), for <see cref="SaveKeepingOtherChanges"/>.
    /// </summary>
    public static AppSettings Load(string path, out SettingsFileState? file)
    {
        file = null;
        for (int attempt = 1; ; attempt++)
        {
            // The time first: a change made while reading then shows up as a change at the next save.
            var info = new FileInfo(path);
            try
            {
                string json;
                try
                {
                    info.Refresh();
                    json = File.ReadAllText(path);
                }
                catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
                {
                    // No settings yet (the first start), unless the user's profile folder itself is
                    // missing: then it is a network folder that is not back yet, and a file may be there.
                    return new AppSettings { StandIn = !ProfileFolderExists(path) };
                }

                AppSettings settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
                settings.Normalize();
                file = ParseObject(json) is { } content && info.Exists
                    ? new SettingsFileState(content, info.LastWriteTimeUtc, info.Length)
                    : null;
                return settings;
            }
            catch (IOException) when (attempt < 3)
            {
                // Briefly locked (an editor or a backup program saving it): try again.
                Thread.Sleep(150);
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                // A broken settings file must never stop the keyboard. Once a copy is kept, the defaults
                // replace it at once: else every start would find it broken (and copy it) again.
                if (!KeepDamagedFile(path))
                {
                    return new AppSettings { StandIn = true };
                }

                var defaults = new AppSettings();
                file = WriteFile(path, defaults.ToJson())
                    ?? (info.Exists ? new SettingsFileState([], info.LastWriteTimeUtc, info.Length) : null);
                return defaults;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                // Locked for longer, no access, or the folder is away: defaults for now, the file stays as it is.
                return new AppSettings { StandIn = true };
            }
        }
    }

    /// <summary>A copy of these settings (used to save them with some values changed).</summary>
    public AppSettings Clone()
    {
        AppSettings copy = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(this, JsonOptions), JsonOptions) ?? new AppSettings();
        copy.StandIn = StandIn;
        return copy;
    }

    /// <summary>The settings as the JSON object they are saved as.</summary>
    public JsonObject ToJson() => JsonSerializer.SerializeToNode(this, JsonOptions)!.AsObject();

    /// <summary>Writes the settings; false when that was not possible (nothing is thrown).</summary>
    public bool Save(string path) => WriteFile(path, ToJson()) is not null;

    /// <summary>
    /// Saves the settings without undoing what someone else changed in the file since this program last
    /// read or wrote it (<paramref name="file"/>): a setting that did not change here since then
    /// (<paramref name="baseline"/>, the settings as last loaded or saved) keeps the file's value. So a
    /// hand edit, such as another hotkey, survives, and so does a file deleted to start afresh (only
    /// the settings changed here are written then). Returns the file as written, or null when nothing
    /// could be written (nothing is thrown).
    /// </summary>
    public static SettingsFileState? SaveKeepingOtherChanges(string path, JsonObject settings, JsonObject? baseline, SettingsFileState? file)
    {
        if (!TryReadCurrent(path, file, out JsonObject? current))
        {
            // Changed by someone else and unreadable (half saved, or broken), and no copy could be
            // kept: leave it, rather than destroy the only copy of what the user wrote.
            return null;
        }

        // A setting changed here since the last load or save gets this program's value; every other one
        // keeps what the file has (or lacks: the default then applies, as it does here).
        JsonObject merged = current is null ? new JsonObject() : (JsonObject)current.DeepClone();
        foreach ((string name, JsonNode? value) in settings)
        {
            if (current is null || baseline is null || !baseline.TryGetPropertyValue(name, out JsonNode? before) || !JsonNode.DeepEquals(value, before))
            {
                merged[name] = value?.DeepClone();
            }
        }

        return WriteFile(path, merged);
    }

    /// <summary>
    /// What the file holds now: <paramref name="file"/>'s content when nobody changed it since, the new
    /// content when someone did, an empty object when it was deleted since, and null when there never was
    /// one (everything is then written). False when it changed but cannot be read and cannot be copied aside.
    /// </summary>
    private static bool TryReadCurrent(string path, SettingsFileState? file, out JsonObject? current)
    {
        current = null;
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                var info = new FileInfo(path);
                info.Refresh();
                if (!info.Exists)
                {
                    // Deleted since it was read: the user starts afresh; only this session's changes go in.
                    current = file is null ? null : new JsonObject();
                    return true;
                }

                if (file is not null && info.LastWriteTimeUtc == file.WriteTimeUtc && info.Length == file.Length)
                {
                    current = file.Content;
                    return true;
                }

                string json = File.ReadAllText(path);
                if (ParseObject(json) is { } content)
                {
                    current = content;
                    return true;
                }

                // Valid JSON, but not settings ("null", a list): what this program knew is the best base.
                current = file?.Content;
                return true;
            }
            catch (IOException) when (attempt < 3)
            {
                // Briefly locked (an editor saving it): try again.
                Thread.Sleep(150);
            }
            catch (JsonException)
            {
                // Broken by a hand edit: keep that aside, and write on top of what was known before.
                current = file?.Content;
                return KeepDamagedFile(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Writes the JSON to the file through a temporary file that is flushed to the disk first, so a power
    /// cut leaves either the old or the new file, never one full of zeros. Null when it failed.
    /// </summary>
    private static SettingsFileState? WriteFile(string path, JsonObject content)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temp = path + ".tmp";
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                // Readable for a person editing it: "Ctrl+Alt+K", not "Ctrl+Alt+K". The file is
                // never embedded in a web page, so escaping for HTML only gets in the way here.
                var options = new JsonWriterOptions { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
                using (var writer = new Utf8JsonWriter(stream, options))
                {
                    content.WriteTo(writer);
                }

                stream.Flush(flushToDisk: true);
            }

            File.Move(temp, path, overwrite: true);
            var info = new FileInfo(path);
            info.Refresh();
            return new SettingsFileState((JsonObject)content.DeepClone(), info.LastWriteTimeUtc, info.Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // Settings that cannot be saved are not worth interrupting typing for.
            return null;
        }
    }

    /// <summary>
    /// The JSON object a settings file holds, or null when it holds something else. It is built in full
    /// at once, and a name written twice keeps its last value, as when the settings are read: an object
    /// parsed lazily would fail on such a name only later, at the first value the keyboard sets in it.
    /// </summary>
    /// <exception cref="JsonException">The text is not JSON, or holds a name or a text that is not text.</exception>
    private static JsonObject? ParseObject(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json, DocumentOptions);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        try
        {
            return (JsonObject?)Materialize(document.RootElement);
        }
        catch (InvalidOperationException ex)
        {
            // Half an emoji written by hand (\uD83D alone), in a name or a text that the settings themselves
            // skip: it could never be written back either, so the file counts as damaged.
            throw new JsonException(ex.Message, ex);
        }
    }

    /// <summary>A JSON element as a node that no longer depends on its document.</summary>
    /// <exception cref="InvalidOperationException">A name or a text is not valid text (half an emoji).</exception>
    private static JsonNode? Materialize(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                // A name written twice: the last value wins, in the place of the first, and only that value
                // is read (every name is): an earlier one is never written back, so it cannot spoil the file.
                var last = new Dictionary<string, JsonElement>();
                var order = new List<string>();
                foreach (JsonProperty property in element.EnumerateObject())
                {
                    string name = property.Name;
                    if (!last.ContainsKey(name))
                    {
                        order.Add(name);
                    }

                    last[name] = property.Value;
                }

                var result = new JsonObject();
                foreach (string name in order)
                {
                    result[name] = Materialize(last[name]);
                }

                return result;

            case JsonValueKind.Array:
                var array = new JsonArray();
                foreach (JsonElement item in element.EnumerateArray())
                {
                    array.Add(Materialize(item));
                }

                return array;

            case JsonValueKind.Null or JsonValueKind.Undefined:
                return null;

            case JsonValueKind.String:
                // Read once now: a text that is not text fails here, while the file is read, and not at
                // every save.
                _ = element.GetString();
                return JsonValue.Create(element.Clone());

            default:
                return JsonValue.Create(element.Clone());
        }
    }

    /// <summary>True when the folder that holds the settings folder (normally %AppData%) is there.</summary>
    private static bool ProfileFolderExists(string path)
    {
        string? settingsFolder = Path.GetDirectoryName(Path.GetFullPath(path));
        string? profileFolder = settingsFolder is null ? null : Path.GetDirectoryName(settingsFolder);
        return profileFolder is null || Directory.Exists(profileFolder);
    }

    /// <summary>
    /// Copies a damaged settings file aside (settings.damaged-DATE.json), unless an identical copy is
    /// there already; false when no copy could be made.
    /// </summary>
    private static bool KeepDamagedFile(string path)
    {
        try
        {
            string folder = Path.GetDirectoryName(path) ?? ".";
            string name = Path.GetFileNameWithoutExtension(path);
            byte[] damaged = File.ReadAllBytes(path);
            foreach (string kept in Directory.EnumerateFiles(folder, $"{name}.damaged-*.json"))
            {
                if (Holds(kept, damaged))
                {
                    return true;
                }
            }

            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            for (int n = 1; ; n++)
            {
                string copy = Path.Combine(folder, n == 1 ? $"{name}.damaged-{stamp}.json" : $"{name}.damaged-{stamp}-{n}.json");
                if (!File.Exists(copy))
                {
                    File.WriteAllBytes(copy, damaged);
                    return true;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // The keyboard starts with the defaults either way, but they must not replace the only copy.
            return false;
        }
    }

    /// <summary>
    /// True when the file holds exactly <paramref name="content"/>. One that cannot be read (open in another
    /// program, or deleted meanwhile) does not count: it must not stop a new copy from being made.
    /// </summary>
    private static bool Holds(string file, byte[] content)
    {
        try
        {
            return new FileInfo(file).Length == content.Length && File.ReadAllBytes(file).AsSpan().SequenceEqual(content);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }
    }
}
