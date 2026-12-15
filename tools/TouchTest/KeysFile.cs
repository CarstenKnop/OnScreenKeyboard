using System.Globalization;
using System.Security.AccessControl;
using System.Text.Json;

namespace TouchTest;

/// <summary>A planned tap: the key and the point on it (UI Automation found that key at this point).</summary>
/// <param name="Id">The key id.</param>
/// <param name="X">The x of the point, in physical pixels.</param>
/// <param name="Y">The y of the point, in physical pixels.</param>
internal sealed record KeyTap(string Id, int X, int Y);

/// <summary>
/// What the admin check found, for the uipi check that runs after it without elevation: the keyboard window and the
/// keys to tap, with their rectangles. A normal-rights program cannot read a keyboard that runs with UI access through
/// UI Automation, so the uipi check taps where this file says, and only while the window has not moved.
/// </summary>
/// <param name="Source"><see cref="InstalledSource"/> or <see cref="DevelopmentSource"/>.</param>
/// <param name="ExePath">The keyboard's exe.</param>
/// <param name="ProcessId">The keyboard's process.</param>
/// <param name="Window">The keyboard window.</param>
/// <param name="WindowRect">The keyboard window's rectangle (GetWindowRect, physical pixels).</param>
/// <param name="Word">The word the taps type.</param>
/// <param name="Taps">The taps, in order: the letters of the word, then Enter.</param>
/// <param name="Keys">Every key found, with its rectangle.</param>
/// <param name="WrittenUtc">When the file was written.</param>
internal sealed record KeysFile(
    string Source,
    string ExePath,
    uint ProcessId,
    nint Window,
    PixelRect WindowRect,
    string Word,
    IReadOnlyList<KeyTap> Taps,
    IReadOnlyList<FoundKey> Keys,
    DateTime WrittenUtc)
{
    /// <summary>The format line at the top of the file.</summary>
    public const string Format = "TouchTest installed-keyboard keys 1";

    /// <summary>The source of a file written for the installed keyboard.</summary>
    public const string InstalledSource = "installed";

    /// <summary>The source of a file written for a development build (a dry run with --app).</summary>
    public const string DevelopmentSource = "development build";

    /// <summary>The longest time between the admin check and the uipi check: later, the keyboard may show other keys.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(30);

    /// <summary>The rectangle of a key id in <see cref="Keys"/>, or null.</summary>
    public PixelRect? RectOf(string id) => Keys.FirstOrDefault(key => key.Id == id)?.Rect;

    /// <summary>
    /// Writes the file (UTF-8 without BOM) at <paramref name="path"/>, a full path that starts with the letter of a local
    /// fixed drive (<see cref="Options.IsUsableKeysPath"/>, checked before any folder is made). The admin check runs
    /// elevated and the file may lie in a folder the normal user can change, so the file is never written through a
    /// junction, symbolic link or hard link and never replaces a file that is not a keys file: an old file is opened
    /// without following a link, read, and deleted through its handle only when it is a keys file; the new file is
    /// created as a new file (never opened if it exists) without following a link, and it is written only after its
    /// handle shows that it is the file at <paramref name="path"/> with one name, on a local drive. With
    /// <paramref name="protection"/> (the installed admin check) the new file, and each folder made for it, gets that
    /// owner and those permissions, and the file is written only when its handle shows them; without it (a development
    /// build's dry run) they get the permissions of the folder above. Throws <see cref="RunAbortedException"/>
    /// otherwise; a new file is deleted again then.
    /// </summary>
    public void Save(string path, KeysFileProtection? protection)
    {
        // Before anything touches the drive: a folder made on a network drive would be made there with administrator rights.
        if (!Options.IsUsableKeysPath(path))
        {
            throw new RunAbortedException($"the keys file needs a full path on a local fixed drive, starting with its drive letter, not \"{path}\" (nothing was made, written or injected)");
        }

        string directory = Path.GetDirectoryName(path) ?? throw new RunAbortedException($"the keys file {path} has no folder (nothing was written or injected)");
        PathSafety.RequireNoReparsePoints(directory);
        MakeFolder(directory, protection?.Folder);
        PathSafety.RequireNoReparsePoints(path);
        string intended = Path.Combine(SafeFile.LongPath(directory), Path.GetFileName(path));
        SafeFile.DeleteIfKeysFile(path, intended, content => Format == ReadFormat(content));
        SafeFile.CreateNew(path, intended, Serialize(), protection?.File);
    }

    /// <summary>
    /// Reads and checks the file through one handle: no link is followed, and it must be the regular file at
    /// <paramref name="path"/> with one name, on a local drive. <paramref name="accessProblem"/> is null when the file
    /// is owned by Administrators and nobody else may change it (<see cref="KeysFileAccess.Problem"/>), otherwise what
    /// is wrong; the caller decides what that means. Throws <see cref="RunAbortedException"/> with the reason when the
    /// file is missing, refused or invalid.
    /// </summary>
    public static KeysFile Load(string path, out string? accessProblem)
    {
        if (!Options.IsUsableKeysPath(path))
        {
            throw new RunAbortedException($"the keys file needs a full path on a local fixed drive, starting with its drive letter, not \"{path}\" (nothing was injected)");
        }

        string missing =
            $"the keys file {path} does not exist: run the admin check first (elevated), and give both checks the same --keys-file in a folder that both consoles can read (nothing was injected)";
        string directory = Path.GetDirectoryName(path) ?? throw new RunAbortedException($"the keys file {path} has no folder (nothing was injected)");
        if (!Directory.Exists(directory))
        {
            throw new RunAbortedException(missing);
        }

        string intended = Path.Combine(SafeFile.LongPath(directory), Path.GetFileName(path));
        (byte[] content, RawSecurityDescriptor security) = SafeFile.ReadChecked(path, intended, missing);
        accessProblem = KeysFileAccess.Problem(security);
        try
        {
            using JsonDocument document = JsonDocument.Parse(content);
            JsonElement root = document.RootElement;
            if (Text(root, "format") != Format)
            {
                throw Invalid(path, $"the format line is not \"{Format}\"");
            }

            DateTime written = DateTime.ParseExact(Text(root, "written"), "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
            var keys = new List<FoundKey>();
            foreach (JsonElement key in root.GetProperty("keys").EnumerateArray())
            {
                keys.Add(new FoundKey(Text(key, "id"), Text(key, "name"), ReadRect(key)));
            }

            var taps = new List<KeyTap>();
            foreach (JsonElement tap in root.GetProperty("taps").EnumerateArray())
            {
                taps.Add(new KeyTap(Text(tap, "id"), tap.GetProperty("x").GetInt32(), tap.GetProperty("y").GetInt32()));
            }
            var file = new KeysFile(
                Text(root, "source"),
                Text(root, "exe"),
                root.GetProperty("pid").GetUInt32(),
                (nint)root.GetProperty("hwnd").GetInt64(),
                ReadRect(root.GetProperty("window")),
                Text(root, "word"),
                taps,
                keys,
                written);
            if (file.Taps.Count == 0 || file.Taps.Any(tap => file.RectOf(tap.Id) == null))
            {
                throw Invalid(path, "a key to tap has no rectangle");
            }

            return file;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or IOException or UnauthorizedAccessException)
        {
            throw Invalid(path, ex.Message);
        }
    }

    /// <summary>
    /// Makes the folder of the keys file when it is missing, with the missing folders above it; with
    /// <paramref name="security"/> each folder made gets it. A folder that exists keeps its permissions.
    /// </summary>
    private static void MakeFolder(string directory, DirectorySecurity? security)
    {
        try
        {
            if (security == null)
            {
                Directory.CreateDirectory(directory);
            }
            else
            {
                new DirectoryInfo(directory).Create(security);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new RunAbortedException($"the folder {directory} for the keys file could not be made: {ex.Message} (nothing was written or injected)");
        }
    }

    /// <summary>The "format" property of a file's content, or null when the content is not a JSON object with one.</summary>
    private static string? ReadFormat(byte[] content)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(content);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("format", out JsonElement format)
                && format.ValueKind == JsonValueKind.String
                ? format.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static RunAbortedException Invalid(string path, string reason) =>
        new($"the keys file {path} is not valid ({reason}): run the admin check again (nothing was injected)");

    private static string Text(JsonElement element, string name) => element.GetProperty(name).GetString() ?? "";

    private static PixelRect ReadRect(JsonElement element) => new(
        element.GetProperty("x").GetInt32(),
        element.GetProperty("y").GetInt32(),
        element.GetProperty("w").GetInt32(),
        element.GetProperty("h").GetInt32());

    private static void WriteRect(Utf8JsonWriter json, string name, PixelRect rect)
    {
        json.WriteStartObject(name);
        json.WriteNumber("x", rect.X);
        json.WriteNumber("y", rect.Y);
        json.WriteNumber("w", rect.W);
        json.WriteNumber("h", rect.H);
        json.WriteEndObject();
    }

    /// <summary>The content of the file: indented JSON with LF line ends, UTF-8 without BOM.</summary>
    private byte[] Serialize()
    {
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, NewLine = "\n" }))
        {
            json.WriteStartObject();
            json.WriteString("format", Format);
            json.WriteString("written", WrittenUtc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
            json.WriteString("source", Source);
            json.WriteString("exe", ExePath);
            json.WriteNumber("pid", ProcessId);
            json.WriteNumber("hwnd", (long)Window);
            WriteRect(json, "window", WindowRect);
            json.WriteString("word", Word);
            json.WriteStartArray("taps");
            foreach (KeyTap tap in Taps)
            {
                json.WriteStartObject();
                json.WriteString("id", tap.Id);
                json.WriteNumber("x", tap.X);
                json.WriteNumber("y", tap.Y);
                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteStartArray("keys");
            foreach (FoundKey key in Keys)
            {
                json.WriteStartObject();
                json.WriteString("id", key.Id);
                json.WriteString("name", key.Name);
                json.WriteNumber("x", key.Rect.X);
                json.WriteNumber("y", key.Rect.Y);
                json.WriteNumber("w", key.Rect.W);
                json.WriteNumber("h", key.Rect.H);
                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        stream.WriteByte((byte)'\n');
        return stream.ToArray();
    }
}

/// <summary>
/// Guards the files an elevated run writes. The admin check may write into a folder that normal-rights programs can
/// change; a junction or symbolic link planted there by such a program would redirect those writes (as administrator)
/// elsewhere.
/// </summary>
internal static class PathSafety
{
    /// <summary>
    /// Throws <see cref="RunAbortedException"/> when <paramref name="path"/> or any folder above it that exists is a
    /// junction, symbolic link or other reparse point.
    /// </summary>
    public static void RequireNoReparsePoints(string path)
    {
        for (string? current = Path.GetFullPath(path); !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
        {
            FileAttributes attributes;
            try
            {
                attributes = File.GetAttributes(current);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                continue;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new RunAbortedException($"could not check {current} for a junction or symbolic link ({ex.Message}); nothing was written there");
            }

            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new RunAbortedException($"{current} is a junction, symbolic link or other reparse point; this program does not write through one (it may run as administrator)");
            }
        }
    }
}
