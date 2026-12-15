using OnScreenKeyboard.Core.Startup;

namespace OnScreenKeyboard.Core.Tests;

/// <summary><see cref="StartupLog"/>: keeping the latest lines, one-line text, arguments named without their values, and the line of a start.</summary>
public class StartupLogTests
{
    private static readonly DateTime Time = new(2026, 12, 14, 9, 5, 7, DateTimeKind.Local);

    /// <summary>An administrator's normal start of the signed copy through the shell.</summary>
    private static readonly StartupFacts Facts = new()
    {
        Version = "0.2.0",
        SignedBuild = true,
        ProcessId = 4242,
        ExePath = @"C:\Program Files\OnScreenKeyboard\OnScreenKeyboard.exe",
        UserSid = "S-1-5-21-1111111111-2222222222-3333333333-1001",
        SessionId = 1,
        Desktop = @"WinSta0\Default",
        UiAccess = true,
        IntegrityLevel = 0x3000,
        Elevation = ElevationType.Limited,
    };

    [Fact]
    public void Append_adds_the_line_at_the_end()
    {
        IReadOnlyList<string> lines = StartupLog.Append(["one", "two"], "three");

        Assert.Equal(["one", "two", "three"], lines);
    }

    [Fact]
    public void Append_to_an_empty_log_gives_the_line_alone()
    {
        Assert.Equal(["first"], StartupLog.Append([], "first"));
    }

    [Fact]
    public void Append_keeps_only_the_latest_lines()
    {
        IEnumerable<string> old = Enumerable.Range(1, StartupLog.KeptLines).Select(i => $"line {i}");

        IReadOnlyList<string> lines = StartupLog.Append(old, "new");

        Assert.Equal(StartupLog.KeptLines, lines.Count);
        Assert.Equal("line 2", lines[0]);
        Assert.Equal($"line {StartupLog.KeptLines}", lines[^2]);
        Assert.Equal("new", lines[^1]);
    }

    [Fact]
    public void Append_cuts_a_log_that_grew_far_too_long_in_one_go()
    {
        IEnumerable<string> old = Enumerable.Range(1, 5000).Select(i => $"line {i}");

        IReadOnlyList<string> lines = StartupLog.Append(old, "new", keep: 3);

        Assert.Equal(["line 4999", "line 5000", "new"], lines);
    }

    [Fact]
    public void Append_drops_empty_lines()
    {
        Assert.Equal(["one", "two", "three"], StartupLog.Append(["one", "", "two", ""], "three"));
    }

    [Theory]
    [InlineData("C:\\Program Files\\OnScreenKeyboard\\OnScreenKeyboard.exe", "C:\\Program Files\\OnScreenKeyboard\\OnScreenKeyboard.exe")]
    [InlineData("two\nlines", "two?lines")]
    [InlineData("two\r\nlines", "two??lines")]
    [InlineData("tab\there", "tab?here")]
    [InlineData("esc\u001b[31m", "esc?[31m")]
    [InlineData("sep\u2028and\u2029", "sep?and?")]
    [InlineData("Dansk tastatur \u00e6\u00f8\u00e5", "Dansk tastatur \u00e6\u00f8\u00e5")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void Clean_makes_text_safe_for_one_line(string? text, string expected)
    {
        Assert.Equal(expected, StartupLog.Clean(text, 100));
    }

    [Fact]
    public void Clean_cuts_long_text_to_the_length_with_an_ellipsis()
    {
        Assert.Equal("abcdefg...", StartupLog.Clean("abcdefghijklmnop", 10));
        Assert.Equal("abcdefghij", StartupLog.Clean("abcdefghij", 10));
    }

    [Fact]
    public void DescribeArguments_shows_options_and_hides_what_the_values_carry()
    {
        string text = StartupLog.DescribeArguments(["--Test-Mode", "--dump-state", @"C:\Users\someone\state.json", "--layout", "en-US", "secret words"]);

        Assert.Equal("--test-mode --dump-state <value> --layout <value> <value>", text);
    }

    [Theory]
    [InlineData("-x")]
    [InlineData("--")]
    [InlineData("--1abc")]
    [InlineData("--dump state")]
    [InlineData("--dump\nstate")]
    [InlineData("--l\u00e6ngde")]
    [InlineData("--an-option-name-that-is-far-too-long-to-show")]
    public void DescribeArguments_shows_anything_that_is_not_a_plain_option_as_a_value(string arg)
    {
        Assert.Equal("<value>", StartupLog.DescribeArguments([arg]));
    }

    [Fact]
    public void DescribeArguments_names_ten_and_counts_the_rest()
    {
        string text = StartupLog.DescribeArguments([.. Enumerable.Repeat("--x", 13)]);

        Assert.Equal(string.Join(" ", Enumerable.Repeat("--x", 10)) + " (+3 more)", text);
    }

    [Fact]
    public void DescribeArguments_of_no_arguments_is_empty()
    {
        Assert.Equal("", StartupLog.DescribeArguments([]));
    }

    [Fact]
    public void Line_says_when_what_happened_and_how_the_program_runs()
    {
        string line = StartupLog.Line(Time, Facts, StartupVerdict.Start, "started");

        Assert.Equal(
            "2026-12-14 09:05:07  started | policy=Start build=signed version=0.2.0 pid=4242 uiaccess=yes integrity=high(0x3000)"
            + @" elevation=Limited user=S-1-5-21-1111111111-2222222222-3333333333-1001 session=1 desktop=WinSta0\Default"
            + @" exe=""C:\Program Files\OnScreenKeyboard\OnScreenKeyboard.exe"" ignored=none variables=none",
            line);
    }

    [Fact]
    public void Line_names_how_Explorer_runs_only_for_an_elevated_start()
    {
        string elevated = StartupLog.Line(Time, Facts with { Elevation = ElevationType.Full, ShellElevation = ElevationType.Limited }, StartupVerdict.RestartUnelevated, "restarted");
        string normal = StartupLog.Line(Time, Facts with { ShellElevation = ElevationType.Limited }, StartupVerdict.Start, "started");

        Assert.Contains(" policy=RestartUnelevated ", elevated, StringComparison.Ordinal);
        Assert.Contains(" elevation=Full shell=Limited ", elevated, StringComparison.Ordinal);
        Assert.DoesNotContain("shell=", normal, StringComparison.Ordinal);
    }

    [Fact]
    public void Line_marks_what_could_not_be_read()
    {
        var unknown = new StartupFacts { Version = "0.2.0", ProcessId = 7 };

        string line = StartupLog.Line(Time, unknown, StartupVerdict.EndAccount, "ended");

        Assert.Equal(
            "2026-12-14 09:05:07  ended | policy=EndAccount build=development version=0.2.0 pid=7 uiaccess=? integrity=?"
            + @" elevation=Unknown user=? session=? desktop=? exe=""?"" ignored=none variables=none",
            line);
    }

    [Fact]
    public void Line_names_ignored_options_and_runtime_variables_but_never_their_values()
    {
        StartupFacts facts = Facts with
        {
            IgnoredArguments = ["--test-mode", "--dump-state", @"C:\Users\someone\state.json", "secret words"],
            Variables =
            [
                new RuntimeVariable("CORECLR_ENABLE_PROFILING", RuntimeVariableKind.Profiler, LoadsCode: true),
                new RuntimeVariable("DOTNET_EnableDiagnostics", RuntimeVariableKind.Diagnostics, LoadsCode: false),
            ],
        };

        string line = StartupLog.Line(Time, facts, StartupVerdict.EndRuntimeVariable, "ended");

        Assert.EndsWith(
            " ignored=--test-mode --dump-state <value> <value> variables=CORECLR_ENABLE_PROFILING(loads code),DOTNET_EnableDiagnostics",
            line,
            StringComparison.Ordinal);
        Assert.DoesNotContain("someone", line, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", line, StringComparison.Ordinal);
    }

    [Fact]
    public void Line_stays_one_line_whatever_the_text_from_outside_holds()
    {
        StartupFacts facts = Facts with { ExePath = "C:\\odd\r\nname.exe", Desktop = "WinSta0\\Default\nX", UserSid = "S-1-5-21\u2028" };

        string line = StartupLog.Line(Time, facts, StartupVerdict.Start, "started\nsecond line");

        Assert.DoesNotContain('\n', line);
        Assert.DoesNotContain('\r', line);
        Assert.DoesNotContain('\u2028', line);
        Assert.Contains(@"exe=""C:\odd??name.exe""", line, StringComparison.Ordinal);
        Assert.StartsWith("2026-12-14 09:05:07  started?second line | ", line, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0x0000, "untrusted(0x0000)")]
    [InlineData(0x1000, "low(0x1000)")]
    [InlineData(0x2000, "medium(0x2000)")]
    [InlineData(0x2010, "medium(0x2010)")]
    [InlineData(0x3000, "high(0x3000)")]
    [InlineData(0x4000, "system(0x4000)")]
    public void Line_names_the_integrity_level(int level, string expected)
    {
        string line = StartupLog.Line(Time, Facts with { IntegrityLevel = level }, StartupVerdict.Start, "started");

        Assert.Contains($" integrity={expected} ", line, StringComparison.Ordinal);
    }
}
