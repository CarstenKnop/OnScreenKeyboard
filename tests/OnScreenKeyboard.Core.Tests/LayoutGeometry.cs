using OnScreenKeyboard.Core.Layout;
using static System.FormattableString;

namespace OnScreenKeyboard.Core.Tests;

/// <summary>Checks of where keys sit, by the rules of docs/layout-format.md.</summary>
internal static class LayoutGeometry
{
    /// <summary>The rows of the main block that must be covered edge to edge.</summary>
    public static readonly int[] TiledRows = [0, 1, 2, 3, 4];

    private const double Tolerance = 1e-9;

    public static double WidthOf(KeyBlock block) => block switch
    {
        KeyBlock.Main => 16,
        KeyBlock.Nav => 3,
        KeyBlock.Numpad => 4,
        _ => throw new ArgumentOutOfRangeException(nameof(block), block, null),
    };

    /// <summary>True when the key covers the row, counting keys that span several rows (ISO Enter).</summary>
    public static bool Spans(KeyDefinition key, int row) => key.Row <= row && row < key.Row + key.Height;

    /// <summary>The main-block keys drawn with the navigation block shown or hidden.</summary>
    public static List<KeyDefinition> MainKeys(KeyboardLayout layout, bool navShown) =>
        layout.Keys
            .Where(k => k.Block == KeyBlock.Main && IsShown(k, navShown))
            .ToList();

    /// <summary>True when the key is part of the keyboard with the navigation block shown or hidden.</summary>
    public static bool IsShown(KeyDefinition key, bool navShown) => key.When switch
    {
        KeyCondition.NavShown => navShown,
        KeyCondition.NavHidden => !navShown,
        _ => true,
    };

    /// <summary>
    /// Every gap and overlap in the given rows, in words; empty when the keys of each row cover
    /// 0 to <paramref name="width"/> exactly.
    /// </summary>
    public static List<string> TilingProblems(IReadOnlyCollection<KeyDefinition> keys, double width, IEnumerable<int> rows)
    {
        var problems = new List<string>();
        foreach (int row in rows)
        {
            double edge = 0;
            string previous = "the left edge";
            foreach (KeyDefinition key in keys.Where(k => Spans(k, row)).OrderBy(k => k.X))
            {
                if (key.X > edge + Tolerance)
                {
                    problems.Add(Invariant($"row {row}: gap of {key.X - edge} between {previous} and {key.Id}"));
                }
                else if (key.X < edge - Tolerance)
                {
                    problems.Add(Invariant($"row {row}: {key.Id} overlaps {previous} by {edge - key.X}"));
                }

                edge = Math.Max(edge, key.X + key.Width);
                previous = key.Id;
            }

            if (Math.Abs(edge - width) > Tolerance)
            {
                problems.Add(Invariant($"row {row}: the keys end at {edge}, not at {width}"));
            }
        }

        return problems;
    }

    /// <summary>Every pair of keys that cover the same spot of a row, in words.</summary>
    public static List<string> Overlaps(IReadOnlyCollection<KeyDefinition> keys)
    {
        var problems = new List<string>();
        int firstRow = keys.Min(k => k.Row);
        int lastRow = keys.Max(k => k.Row + (int)Math.Ceiling(k.Height) - 1);
        for (int row = firstRow; row <= lastRow; row++)
        {
            KeyDefinition? previous = null;
            foreach (KeyDefinition key in keys.Where(k => Spans(k, row)).OrderBy(k => k.X))
            {
                if (previous is not null && key.X < previous.X + previous.Width - Tolerance)
                {
                    problems.Add($"row {row}: {key.Id} overlaps {previous.Id}");
                }

                if (previous is null || key.X + key.Width > previous.X + previous.Width)
                {
                    previous = key;
                }
            }
        }

        return problems;
    }
}
