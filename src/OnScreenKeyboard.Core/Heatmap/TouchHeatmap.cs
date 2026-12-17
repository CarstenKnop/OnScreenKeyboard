using System.Text.Json;
using System.Text.Json.Nodes;

namespace OnScreenKeyboard.Core.Heatmap;

/// <summary>What is known about the touches on one key.</summary>
public sealed class KeyTouches
{
    /// <summary>Rows of the grid that the places on a key are counted in.</summary>
    public const int Rows = 8;

    internal KeyTouches(int columns) => Bins = new int[columns * Rows];

    /// <summary>How many touches fell in each part of the key, row by row.</summary>
    public int[] Bins { get; }

    /// <summary>Columns of the grid.</summary>
    public int Columns => Bins.Length / Rows;

    /// <summary>All touches on the key.</summary>
    public int Count { get; internal set; }

    /// <summary>How many of them were taken back with Backspace right away.</summary>
    public int Corrected { get; internal set; }

    internal double SumX { get; set; }

    internal double SumY { get; set; }

    /// <summary>The middle of all touches, from 0 (left) to 1 (right); it may lie a little outside the key.</summary>
    public double MeanX => Count == 0 ? 0.5 : SumX / Count;

    /// <summary>The middle of all touches, from 0 (top) to 1 (bottom).</summary>
    public double MeanY => Count == 0 ? 0.5 : SumY / Count;
}

/// <summary>
/// Counts where on the keys the user's fingers come down, to show why wrong keys get hit. Only sums are kept: how
/// often each part of each key was touched, how often a key was taken back with Backspace, and which key was typed
/// instead. Neither the order of the touches nor their time is kept, so what was typed cannot be read from it.
/// </summary>
/// <remarks>Not thread-safe: use it from one thread.</remarks>
public sealed class TouchHeatmap
{
    /// <summary>Columns and rows of the grid over the toolbar.</summary>
    public const int ToolbarColumns = 96;

    /// <inheritdoc cref="ToolbarColumns"/>
    public const int ToolbarRows = 4;

    private const int BinsPerUnit = 8;
    private const int MaxColumns = 64;

    /// <summary>A Backspace later than this is editing, not taking back a key hit by mistake.</summary>
    private static readonly TimeSpan CorrectionTime = TimeSpan.FromSeconds(3);

    private readonly Dictionary<string, KeyTouches> _keys = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Hit, string Meant), int> _mixUps = [];

    // Only in memory, and only the last key: enough to see that it was taken back, and what replaced it.
    private string? _lastKey;
    private TimeSpan _lastTime;
    private string? _takenBack;

    /// <summary>The touches per key, by key id.</summary>
    public IReadOnlyDictionary<string, KeyTouches> Keys => _keys;

    /// <summary>The touches on the toolbar, row by row.</summary>
    public int[] Toolbar { get; } = new int[ToolbarColumns * ToolbarRows];

    /// <summary>All touches on keys.</summary>
    public int Total => _keys.Values.Sum(key => key.Count);

    /// <summary>True when nothing has been recorded.</summary>
    public bool IsEmpty => _keys.Count == 0 && Toolbar.All(count => count == 0);

    /// <summary>Records a touch on a key.</summary>
    /// <param name="keyId">The key.</param>
    /// <param name="width">The key's width in key units (a letter is 1 wide).</param>
    /// <param name="x">Where on the key: 0 at its left edge, 1 at its right edge; a touch just beside the key is a little outside.</param>
    /// <param name="y">0 at the top edge, 1 at the bottom edge.</param>
    /// <param name="typesText">True for a key that types a character.</param>
    /// <param name="time">The time of the touch, from any fixed point; it is not kept.</param>
    public void RecordKey(string keyId, double width, double x, double y, bool typesText, TimeSpan time)
    {
        ArgumentException.ThrowIfNullOrEmpty(keyId);
        if (!double.IsFinite(x) || !double.IsFinite(y))
        {
            return;
        }

        if (!_keys.TryGetValue(keyId, out KeyTouches? key))
        {
            int columns = double.IsFinite(width) ? (int)Math.Clamp(Math.Round(width * BinsPerUnit), BinsPerUnit, MaxColumns) : BinsPerUnit;
            key = new KeyTouches(columns);
            _keys.Add(keyId, key);
        }

        key.Bins[(Bin(y, KeyTouches.Rows) * key.Columns) + Bin(x, key.Columns)]++;
        key.Count++;
        key.SumX += Math.Clamp(x, -1, 2);
        key.SumY += Math.Clamp(y, -1, 2);

        if (keyId == "Backspace")
        {
            string? last = time - _lastTime <= CorrectionTime ? _lastKey : null;
            if (last is not null && _keys.TryGetValue(last, out KeyTouches? taken))
            {
                taken.Corrected++;
            }

            // A second Backspace in a row deletes more than one key hit by mistake.
            _takenBack = last;
            _lastKey = null;
        }
        else if (typesText)
        {
            if (_takenBack is { } hit && hit != keyId)
            {
                _mixUps[(hit, keyId)] = _mixUps.GetValueOrDefault((hit, keyId)) + 1;
            }

            _takenBack = null;
            _lastKey = keyId;
            _lastTime = time;
        }
        else
        {
            Pause();
        }
    }

    /// <summary>Records a touch on the toolbar; both places run from 0 to 1.</summary>
    public void RecordToolbar(double x, double y)
    {
        if (double.IsFinite(x) && double.IsFinite(y))
        {
            Toolbar[(Bin(y, ToolbarRows) * ToolbarColumns) + Bin(x, ToolbarColumns)]++;
        }
    }

    /// <summary>Forgets the last key: what comes next has nothing to do with it (another field, a password).</summary>
    public void Pause()
    {
        _lastKey = null;
        _takenBack = null;
    }

    /// <summary>The keys most often hit instead of another one, most frequent first.</summary>
    public IReadOnlyList<(string Hit, string Meant, int Count)> MixUps(int max) =>
        [.. _mixUps.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key.Hit, StringComparer.Ordinal).Take(max).Select(pair => (pair.Key.Hit, pair.Key.Meant, pair.Value))];

    /// <summary>Forgets everything.</summary>
    public void Clear()
    {
        _keys.Clear();
        _mixUps.Clear();
        Array.Clear(Toolbar);
        Pause();
    }

    /// <summary>The counts as JSON text.</summary>
    public string ToJson()
    {
        var keys = new JsonObject();
        foreach ((string id, KeyTouches key) in _keys.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            keys[id] = new JsonObject
            {
                ["bins"] = Numbers(key.Bins),
                ["sumX"] = Math.Round(key.SumX, 3),
                ["sumY"] = Math.Round(key.SumY, 3),
                ["corrected"] = key.Corrected,
            };
        }

        var mixUps = new JsonArray();
        foreach (((string hit, string meant), int count) in _mixUps.OrderBy(pair => pair.Key.Hit, StringComparer.Ordinal).ThenBy(pair => pair.Key.Meant, StringComparer.Ordinal))
        {
            mixUps.Add(new JsonObject { ["hit"] = hit, ["meant"] = meant, ["count"] = count });
        }

        return new JsonObject { ["version"] = 1, ["keys"] = keys, ["mixUps"] = mixUps, ["toolbar"] = Numbers(Toolbar) }.ToJsonString();

        static JsonArray Numbers(int[] values) => [.. values.Select(value => (JsonNode)value)];
    }

    /// <summary>Reads counts written by <see cref="ToJson"/>; whatever is damaged is left out.</summary>
    public static TouchHeatmap FromJson(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        var map = new TouchHeatmap();
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return map;
            }

            if (root.TryGetProperty("keys", out JsonElement keys) && keys.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty entry in keys.EnumerateObject())
                {
                    int[]? bins = entry.Value.ValueKind == JsonValueKind.Object && entry.Value.TryGetProperty("bins", out JsonElement list) ? Counts(list) : null;
                    if (bins is null || entry.Name.Length is 0 or > 40 || bins.Length % KeyTouches.Rows != 0 || bins.Length / KeyTouches.Rows is < 1 or > MaxColumns)
                    {
                        continue;
                    }

                    var key = new KeyTouches(bins.Length / KeyTouches.Rows);
                    bins.CopyTo(key.Bins, 0);
                    key.Count = (int)Math.Min(int.MaxValue / 2, bins.Sum(count => (long)count));
                    key.SumX = Sum(entry.Value, "sumX", key.Count);
                    key.SumY = Sum(entry.Value, "sumY", key.Count);
                    key.Corrected = entry.Value.TryGetProperty("corrected", out JsonElement corrected) ? Math.Min(key.Count, Count(corrected)) : 0;
                    map._keys[entry.Name] = key;
                }
            }

            if (root.TryGetProperty("toolbar", out JsonElement toolbar) && Counts(toolbar) is { } strip && strip.Length == map.Toolbar.Length)
            {
                strip.CopyTo(map.Toolbar, 0);
            }

            if (root.TryGetProperty("mixUps", out JsonElement mixUps) && mixUps.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement pair in mixUps.EnumerateArray())
                {
                    if (pair.ValueKind == JsonValueKind.Object
                        && pair.TryGetProperty("hit", out JsonElement hit) && hit.ValueKind == JsonValueKind.String && hit.GetString() is { Length: > 0 } hitKey
                        && pair.TryGetProperty("meant", out JsonElement meant) && meant.ValueKind == JsonValueKind.String && meant.GetString() is { Length: > 0 } meantKey
                        && pair.TryGetProperty("count", out JsonElement count) && Count(count) is > 0 and int times)
                    {
                        map._mixUps[(hitKey, meantKey)] = times;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // A damaged file: what was read so far is better than nothing.
        }

        return map;
    }

    private static int Bin(double place, int count) => Math.Clamp((int)Math.Floor(place * count), 0, count - 1);

    private static int Count(JsonElement element) =>
        element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out int value) ? Math.Clamp(value, 0, int.MaxValue / 1024) : 0;

    private static int[]? Counts(JsonElement element) =>
        element.ValueKind == JsonValueKind.Array && element.GetArrayLength() <= 1024 ? [.. element.EnumerateArray().Select(Count)] : null;

    private static double Sum(JsonElement key, string name, int count) =>
        key.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double sum) && double.IsFinite(sum) && Math.Abs(sum) <= 2.0 * count
            ? sum
            : count / 2.0;
}
