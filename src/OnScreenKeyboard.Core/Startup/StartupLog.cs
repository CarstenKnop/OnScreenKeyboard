using System.Buffers;
using System.Globalization;
using System.Text;

namespace OnScreenKeyboard.Core.Startup;

/// <summary>
/// The pure parts of the start-up log (startup.log next to the settings): one line per start that says what
/// the program ran as, the newest last, and only the latest lines kept. The log never holds anything the user
/// typed; text that comes from outside (a path, a desktop name, an argument) is made safe for one line first.
/// </summary>
public static class StartupLog
{
    /// <summary>How many lines the log keeps.</summary>
    public const int KeptLines = 200;

    /// <summary>The most arguments <see cref="DescribeArguments"/> names one by one.</summary>
    private const int MaxNamedArguments = 10;

    /// <summary>The longest option <see cref="DescribeArguments"/> shows as it is.</summary>
    private const int MaxOptionLength = 32;

    /// <summary>What an option may consist of after its "--" and first letter.</summary>
    private static readonly SearchValues<char> OptionCharacters =
        SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-");

    /// <summary>
    /// The lines of the log after <paramref name="line"/> was added: the last <paramref name="keep"/> lines,
    /// oldest first. Empty lines (a file that ended with a line break, say) are dropped.
    /// </summary>
    public static IReadOnlyList<string> Append(IEnumerable<string> lines, string line, int keep = KeptLines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(line);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(keep);

        List<string> all = [.. lines.Where(l => l.Length > 0), line];
        return all.Count <= keep ? all : all.GetRange(all.Count - keep, keep);
    }

    /// <summary>
    /// <paramref name="text"/> made safe for one line of the log: every control character (line breaks, tabs,
    /// escapes) and every Unicode line or paragraph separator becomes '?', and text longer than
    /// <paramref name="maxLength"/> is cut, ending in "...". Null becomes an empty string.
    /// </summary>
    public static string Clean(string? text, int maxLength)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLength, 4);
        if (string.IsNullOrEmpty(text))
        {
            return "";
        }

        var result = new StringBuilder(Math.Min(text.Length, maxLength));
        foreach (char c in text)
        {
            if (result.Length == maxLength)
            {
                result.Length = maxLength - 3;
                result.Append("...");
                break;
            }

            bool breaksLine = char.IsControl(c)
                || char.GetUnicodeCategory(c) is UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;
            result.Append(breaksLine ? '?' : c);
        }

        return result.ToString();
    }

    /// <summary>
    /// Names command-line arguments without repeating what they carry: an option such as "--test-mode" is shown
    /// as it is (in lower case), anything else (a value, a path, text) as "&lt;value&gt;". At most ten are named;
    /// the rest are counted. Empty when there are none.
    /// </summary>
    public static string DescribeArguments(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);

        string named = string.Join(" ", args.Take(MaxNamedArguments).Select(a => IsOption(a) ? a.ToLowerInvariant() : "<value>"));
        return args.Count > MaxNamedArguments ? $"{named} (+{args.Count - MaxNamedArguments} more)" : named;
    }

    /// <summary>
    /// The log line of one start: when, what happened (<paramref name="outcome"/>), what the start-up rules say
    /// (<paramref name="verdict"/>, which only the signed copy acts on), and how the program runs. Runtime variables
    /// appear by name only and ignored arguments as <see cref="DescribeArguments"/> shows them, so no value from
    /// outside gets into the log; the program path, the account and the desktop are made safe with <see cref="Clean"/>.
    /// </summary>
    public static string Line(DateTime time, StartupFacts facts, StartupVerdict verdict, string outcome)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(outcome);

        CultureInfo invariant = CultureInfo.InvariantCulture;
        var line = new StringBuilder(400);
        line.Append(time.ToString("yyyy-MM-dd HH:mm:ss", invariant)).Append("  ").Append(Clean(outcome, 160));
        line.Append(" | policy=").Append(verdict.ToString());
        line.Append(" build=").Append(facts.SignedBuild ? "signed" : "development");
        line.Append(" version=").Append(Clean(facts.Version, 40));
        line.Append(" pid=").Append(facts.ProcessId.ToString(invariant));
        line.Append(" uiaccess=").Append(facts.UiAccess switch { true => "yes", false => "no", null => "?" });
        line.Append(" integrity=").Append(Integrity(facts.IntegrityLevel));
        line.Append(" elevation=").Append(facts.Elevation.ToString());
        if (facts.Elevation == ElevationType.Full)
        {
            // Explorer's elevation decides whether a restart through it helps.
            line.Append(" shell=").Append(facts.ShellElevation.ToString());
        }

        line.Append(" user=").Append(Clean(facts.UserSid ?? "?", 100));
        line.Append(" session=").Append(facts.SessionId?.ToString(invariant) ?? "?");
        line.Append(" desktop=").Append(Clean(facts.Desktop ?? "?", 100));
        line.Append(" exe=\"").Append(Clean(facts.ExePath ?? "?", 300)).Append('"');
        line.Append(" ignored=").Append(facts.IgnoredArguments.Count == 0 ? "none" : DescribeArguments(facts.IgnoredArguments));
        line.Append(" variables=").Append(facts.Variables.Count == 0
            ? "none"
            : string.Join(",", facts.Variables.Select(v => v.LoadsCode ? v.Name + "(loads code)" : v.Name)));
        return line.ToString();
    }

    /// <summary>True for "--", a letter, then only letters, digits and dashes (all ASCII), at most <see cref="MaxOptionLength"/> long.</summary>
    private static bool IsOption(string arg) =>
        arg.Length is > 2 and <= MaxOptionLength
        && arg.StartsWith("--", StringComparison.Ordinal)
        && char.IsAsciiLetter(arg[2])
        && !arg.AsSpan(3).ContainsAnyExcept(OptionCharacters);

    /// <summary>An integrity level by name and number, "high(0x3000)"; "?" when unknown.</summary>
    private static string Integrity(int? level)
    {
        if (level is not int value)
        {
            return "?";
        }

        string name = value switch
        {
            < 0x1000 => "untrusted",
            < 0x2000 => "low",
            < 0x3000 => "medium",
            < 0x4000 => "high",
            _ => "system",
        };

        return string.Create(CultureInfo.InvariantCulture, $"{name}(0x{value:X4})");
    }
}
