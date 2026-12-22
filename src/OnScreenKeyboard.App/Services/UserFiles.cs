using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OnScreenKeyboard.Core.Heatmap;
using OnScreenKeyboard.Prediction;

namespace OnScreenKeyboard.App.Services;

/// <summary>
/// The files beside the settings that hold what the keyboard learned: the user's own words, one file per
/// dictionary, and the touch heatmap. Nothing here throws: a file that cannot be read or written is left alone.
/// </summary>
internal static class UserFiles
{
    private const int MaxWords = 5000;
    private const string WordFilePrefix = "learned-";

    /// <summary>Where the files are; a test uses a folder of its own.</summary>
    public static string Folder { get; set; } = Path.GetDirectoryName(AppSettings.DefaultPath)!;

    private static string HeatmapPath => Path.Combine(Folder, "heatmap.json");

    private static string WordPath(string dictionary) => Path.Combine(Folder, WordFilePrefix + dictionary + ".txt");

    private static string KeptClipsPath => Path.Combine(Folder, "clipboard-kept.dat");

    private static byte[] KeptClipsEntropy => "OnScreenKeyboard kept clipboard texts"u8.ToArray();

    /// <summary>Gives an engine the words learned in earlier sessions.</summary>
    public static void RestoreWords(string dictionary, PredictionEngine engine) =>
        Try(() =>
        {
            string path = WordPath(dictionary);
            if (!File.Exists(path))
            {
                return;
            }

            foreach (string line in File.ReadLines(path).Take(MaxWords))
            {
                string[] parts = line.Split('\t');
                if (parts.Length == 2 && int.TryParse(parts[1], CultureInfo.InvariantCulture, out int uses) && IsSavable(parts[0]))
                {
                    engine.Restore(parts[0], Math.Min(uses, 100_000));
                }
            }
        });

    /// <summary>Saves the words an engine learned (one that is not in the word list is learned the second time it is typed).</summary>
    public static void SaveWords(string dictionary, PredictionEngine engine)
    {
        string[] lines =
        [
            .. engine.LearnedWords
                .Where(learned => IsSavable(learned.Word))
                .OrderByDescending(learned => learned.Uses)
                .Take(MaxWords)
                .Select(learned => string.Create(CultureInfo.InvariantCulture, $"{learned.Word}\t{learned.Uses}")),
        ];
        if (lines.Length > 0)
        {
            Write(WordPath(dictionary), string.Join(Environment.NewLine, lines) + Environment.NewLine);
        }
    }

    /// <summary>Deletes the saved words of every dictionary.</summary>
    public static void DeleteWords() =>
        Try(() =>
        {
            if (Directory.Exists(Folder))
            {
                foreach (string file in Directory.GetFiles(Folder, WordFilePrefix + "*.txt"))
                {
                    File.Delete(file);
                }
            }
        });

    public static TouchHeatmap LoadHeatmap()
    {
        var map = new TouchHeatmap();
        Try(() =>
        {
            if (File.Exists(HeatmapPath))
            {
                map = TouchHeatmap.FromJson(File.ReadAllText(HeatmapPath));
            }
        });
        return map;
    }

    /// <summary>Saves the heatmap; an empty one has no file.</summary>
    public static void SaveHeatmap(TouchHeatmap map)
    {
        if (map.IsEmpty)
        {
            Try(() => File.Delete(HeatmapPath));
        }
        else
        {
            Write(HeatmapPath, map.ToJson());
        }
    }

    /// <summary>
    /// The clipboard texts the user keeps, as kept last (<see cref="SaveKeptClips"/>); empty when there are none or the
    /// file cannot be read.
    /// </summary>
    public static IReadOnlyList<string> LoadKeptClips()
    {
        IReadOnlyList<string> kept = [];
        Try(() =>
        {
            if (File.Exists(KeptClipsPath))
            {
                byte[] plain = ProtectedData.Unprotect(File.ReadAllBytes(KeptClipsPath), KeptClipsEntropy, DataProtectionScope.CurrentUser);
                kept = JsonSerializer.Deserialize<string[]>(plain) ?? [];
            }
        });
        return kept;
    }

    /// <summary>
    /// Saves the clipboard texts the user keeps, encrypted for the Windows user (DPAPI): another user of the PC, or
    /// the file taken to another PC, cannot read them. No kept text, no file.
    /// </summary>
    public static void SaveKeptClips(IReadOnlyList<string> kept)
    {
        if (kept.Count == 0)
        {
            Try(() => File.Delete(KeptClipsPath));
            return;
        }

        Try(() =>
        {
            byte[] secret = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(kept), KeptClipsEntropy, DataProtectionScope.CurrentUser);
            Directory.CreateDirectory(Folder);
            string temp = KeptClipsPath + ".tmp";
            File.WriteAllBytes(temp, secret);
            File.Move(temp, KeptClipsPath, overwrite: true);
        });
    }

    /// <summary>Only plain words are kept: anything with a digit or a sign may be a code or a password.</summary>
    private static bool IsSavable(string word) =>
        word.Length is > 1 and <= 40 && word.All(c => char.IsLetter(c) || c is '\'' or '’' or '-');

    private static void Write(string path, string content) =>
        Try(() =>
        {
            Directory.CreateDirectory(Folder);
            string temp = path + ".tmp";
            File.WriteAllText(temp, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(temp, path, overwrite: true);
        });

    private static void Try(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or CryptographicException or JsonException)
        {
            // Not worth interrupting typing for.
        }
    }
}
