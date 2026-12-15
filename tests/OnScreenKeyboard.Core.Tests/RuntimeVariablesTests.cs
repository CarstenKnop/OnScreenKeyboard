using OnScreenKeyboard.Core.Startup;

namespace OnScreenKeyboard.Core.Tests;

/// <summary><see cref="RuntimeVariables.Find"/>: which runtime variables are set, and which of them load code.</summary>
public class RuntimeVariablesTests
{
    [Fact]
    public void Nothing_is_found_in_an_environment_without_runtime_variables()
    {
        IReadOnlyList<RuntimeVariable> found = Find(("PATH", @"C:\Windows"), ("DOTNET_CLI_TELEMETRY_OPTOUT", "1"), ("TEMP", @"C:\Temp"));

        Assert.Empty(found);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("0x1")]
    [InlineData(" 1 ")]
    [InlineData("true")]
    public void A_switched_on_profiler_loads_code_with_every_profiler_variable(string value)
    {
        IReadOnlyList<RuntimeVariable> found = Find(
            ("CORECLR_ENABLE_PROFILING", value),
            ("CORECLR_PROFILER", "{11111111-2222-3333-4444-555555555555}"),
            ("CORECLR_PROFILER_PATH_64", @"C:\Users\Public\profiler.dll"));

        Assert.Equal(
            [
                new RuntimeVariable("CORECLR_ENABLE_PROFILING", RuntimeVariableKind.Profiler, LoadsCode: true),
                new RuntimeVariable("CORECLR_PROFILER", RuntimeVariableKind.Profiler, LoadsCode: true),
                new RuntimeVariable("CORECLR_PROFILER_PATH_64", RuntimeVariableKind.Profiler, LoadsCode: true),
            ],
            found);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("00")]
    [InlineData("0x0")]
    [InlineData(" 0 ")]
    public void A_profiler_that_is_switched_off_loads_nothing_but_is_still_reported(string value)
    {
        IReadOnlyList<RuntimeVariable> found = Find(("CORECLR_ENABLE_PROFILING", value), ("CORECLR_PROFILER_PATH", @"C:\p.dll"));

        Assert.Equal(
            [
                new RuntimeVariable("CORECLR_ENABLE_PROFILING", RuntimeVariableKind.Profiler, LoadsCode: false),
                new RuntimeVariable("CORECLR_PROFILER_PATH", RuntimeVariableKind.Profiler, LoadsCode: false),
            ],
            found);
    }

    [Fact]
    public void A_profiler_path_without_a_switch_loads_nothing()
    {
        RuntimeVariable found = Assert.Single(Find(("CORECLR_PROFILER_PATH_ARM64", @"C:\p.dll")));

        Assert.Equal(new RuntimeVariable("CORECLR_PROFILER_PATH_ARM64", RuntimeVariableKind.Profiler, LoadsCode: false), found);
    }

    [Theory]
    [InlineData("CORECLR_ENABLE_PROFILING", "CORECLR_PROFILER_PATH")]
    [InlineData("CORECLR_ENABLE_NOTIFICATION_PROFILERS", "CORECLR_NOTIFICATION_PROFILERS")]
    public void Every_profiler_switch_counts(string profilerSwitch, string path)
    {
        IReadOnlyList<RuntimeVariable> found = Find((profilerSwitch, "1"), (path, @"C:\p.dll"));

        Assert.Equal(2, found.Count);
        Assert.All(found, v => Assert.True(v.LoadsCode, v.Name));
    }

    [Fact]
    public void The_profiler_variables_of_NET_Framework_are_reported_but_load_nothing()
    {
        // A profiler set up for .NET Framework programs: .NET reads only the CORECLR_ names, so it loads nothing.
        IReadOnlyList<RuntimeVariable> found = Find(
            ("COR_ENABLE_PROFILING", "1"),
            ("COR_PROFILER", "{11111111-2222-3333-4444-555555555555}"),
            ("COR_PROFILER_PATH", @"C:\Users\Public\profiler.dll"),
            ("COR_PROFILER_PATH_32", @"C:\Users\Public\profiler32.dll"),
            ("COR_PROFILER_PATH_64", @"C:\Users\Public\profiler64.dll"));

        Assert.Equal(
            [
                new RuntimeVariable("COR_ENABLE_PROFILING", RuntimeVariableKind.FrameworkProfiler, LoadsCode: false),
                new RuntimeVariable("COR_PROFILER", RuntimeVariableKind.FrameworkProfiler, LoadsCode: false),
                new RuntimeVariable("COR_PROFILER_PATH", RuntimeVariableKind.FrameworkProfiler, LoadsCode: false),
                new RuntimeVariable("COR_PROFILER_PATH_32", RuntimeVariableKind.FrameworkProfiler, LoadsCode: false),
                new RuntimeVariable("COR_PROFILER_PATH_64", RuntimeVariableKind.FrameworkProfiler, LoadsCode: false),
            ],
            found);
    }

    [Fact]
    public void COR_ENABLE_PROFILING_does_not_switch_a_profiler_of_NET_on()
    {
        IReadOnlyList<RuntimeVariable> found = Find(("COR_ENABLE_PROFILING", "1"), ("CORECLR_PROFILER_PATH", @"C:\p.dll"));

        Assert.Equal(
            [
                new RuntimeVariable("CORECLR_PROFILER_PATH", RuntimeVariableKind.Profiler, LoadsCode: false),
                new RuntimeVariable("COR_ENABLE_PROFILING", RuntimeVariableKind.FrameworkProfiler, LoadsCode: false),
            ],
            found);
    }

    [Fact]
    public void A_switched_on_profiler_of_NET_does_not_make_the_NET_Framework_variables_load_code()
    {
        IReadOnlyList<RuntimeVariable> found = Find(("CORECLR_ENABLE_PROFILING", "1"), ("COR_PROFILER_PATH", @"C:\p.dll"));

        Assert.Equal(
            [
                new RuntimeVariable("CORECLR_ENABLE_PROFILING", RuntimeVariableKind.Profiler, LoadsCode: true),
                new RuntimeVariable("COR_PROFILER_PATH", RuntimeVariableKind.FrameworkProfiler, LoadsCode: false),
            ],
            found);
    }

    [Theory]
    [InlineData("DOTNET_STARTUP_HOOKS", RuntimeVariableKind.StartupHook)]
    [InlineData("COMPlus_STARTUP_HOOKS", RuntimeVariableKind.StartupHook)]
    [InlineData("DOTNET_GCName", RuntimeVariableKind.GarbageCollector)]
    [InlineData("COMPlus_GCName", RuntimeVariableKind.GarbageCollector)]
    [InlineData("DOTNET_GCPath", RuntimeVariableKind.GarbageCollector)]
    [InlineData("COMPlus_GCPath", RuntimeVariableKind.GarbageCollector)]
    [InlineData("DOTNET_DiagnosticPorts", RuntimeVariableKind.DiagnosticPort)]
    [InlineData("COMPlus_DiagnosticPorts", RuntimeVariableKind.DiagnosticPort)]
    public void Start_up_hooks_garbage_collectors_and_diagnostic_ports_always_load_code(string name, RuntimeVariableKind kind)
    {
        RuntimeVariable found = Assert.Single(Find((name, @"C:\Users\Public\x.dll")));

        Assert.Equal(new RuntimeVariable(name, kind, LoadsCode: true), found);
    }

    [Theory]
    [InlineData("72.1.0.3")]
    [InlineData("myapp:72.1.0.3")]
    [InlineData("0")]
    [InlineData(@"..\..\Users\Public\x")]
    public void Another_ICU_library_always_loads_code_whatever_the_value(string value)
    {
        // The runtime makes the names of the ICU DLLs from the value and loads them, or ends the program when it cannot.
        RuntimeVariable found = Assert.Single(Find(("DOTNET_SYSTEM_GLOBALIZATION_APPLOCALICU", value)));

        Assert.Equal(new RuntimeVariable("DOTNET_SYSTEM_GLOBALIZATION_APPLOCALICU", RuntimeVariableKind.GlobalizationLibrary, LoadsCode: true), found);
    }

    [Fact]
    public void The_ICU_variable_is_found_whatever_the_case_of_its_name_and_has_no_COMPlus_spelling()
    {
        RuntimeVariable found = Assert.Single(Find(("dotnet_system_globalization_applocalicu", "72.1.0.3")));

        Assert.Equal(new RuntimeVariable("DOTNET_SYSTEM_GLOBALIZATION_APPLOCALICU", RuntimeVariableKind.GlobalizationLibrary, LoadsCode: true), found);
        Assert.Empty(Find(("COMPlus_SYSTEM_GLOBALIZATION_APPLOCALICU", "72.1.0.3")));
    }

    [Theory]
    [InlineData("DOTNET_DbgEnableMiniDump", RuntimeVariableKind.CrashDump)]
    [InlineData("COMPlus_DbgEnableMiniDump", RuntimeVariableKind.CrashDump)]
    [InlineData("DOTNET_DbgMiniDumpName", RuntimeVariableKind.CrashDump)]
    [InlineData("COMPlus_DbgMiniDumpName", RuntimeVariableKind.CrashDump)]
    [InlineData("DOTNET_EnableDiagnostics", RuntimeVariableKind.Diagnostics)]
    [InlineData("COMPlus_EnableDiagnostics", RuntimeVariableKind.Diagnostics)]
    public void Crash_dump_and_diagnostics_variables_are_reported_but_load_nothing(string name, RuntimeVariableKind kind)
    {
        RuntimeVariable found = Assert.Single(Find((name, "1")));

        Assert.Equal(new RuntimeVariable(name, kind, LoadsCode: false), found);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(null)]
    public void A_variable_without_a_value_counts_as_not_set(string? value)
    {
        Assert.Empty(Find(
            ("DOTNET_STARTUP_HOOKS", value),
            ("CORECLR_ENABLE_PROFILING", value),
            ("CORECLR_PROFILER_PATH", value),
            ("DOTNET_SYSTEM_GLOBALIZATION_APPLOCALICU", value),
            ("COR_PROFILER_PATH", value)));
    }

    [Fact]
    public void A_profiler_switch_without_a_value_does_not_switch_the_profiler_on()
    {
        RuntimeVariable found = Assert.Single(Find(("CORECLR_ENABLE_PROFILING", " "), ("CORECLR_PROFILER_PATH", @"C:\p.dll")));

        Assert.False(found.LoadsCode);
    }

    [Fact]
    public void Variables_are_reported_in_the_order_of_Names_whatever_the_order_of_the_environment()
    {
        IReadOnlyList<RuntimeVariable> found = Find(("DOTNET_EnableDiagnostics", "0"), ("DOTNET_GCName", "gc.dll"), ("CORECLR_PROFILER", "{x}"));

        Assert.Equal(["CORECLR_PROFILER", "DOTNET_GCName", "DOTNET_EnableDiagnostics"], found.Select(v => v.Name));
    }

    [Fact]
    public void Names_cover_every_variable_of_the_design_and_none_twice()
    {
        string[] required =
        [
            "CORECLR_ENABLE_PROFILING", "CORECLR_PROFILER", "CORECLR_PROFILER_PATH", "CORECLR_PROFILER_PATH_32", "CORECLR_PROFILER_PATH_64",
            "COR_ENABLE_PROFILING", "COR_PROFILER", "COR_PROFILER_PATH", "COR_PROFILER_PATH_32", "COR_PROFILER_PATH_64",
            "DOTNET_STARTUP_HOOKS", "DOTNET_GCName", "DOTNET_GCPath", "DOTNET_SYSTEM_GLOBALIZATION_APPLOCALICU",
            "DOTNET_DbgEnableMiniDump", "DOTNET_DbgMiniDumpName", "DOTNET_EnableDiagnostics", "COMPlus_GCName", "COMPlus_GCPath",
            "COMPlus_DbgEnableMiniDump", "COMPlus_DbgMiniDumpName", "COMPlus_EnableDiagnostics",
        ];

        Assert.Empty(required.Except(RuntimeVariables.Names, StringComparer.Ordinal));
        Assert.Equal(RuntimeVariables.Names.Count, RuntimeVariables.Names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    /// <summary>Looks the variables up the way Windows does: names without regard to case.</summary>
    private static IReadOnlyList<RuntimeVariable> Find(params (string Name, string? Value)[] environment)
    {
        var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach ((string name, string? value) in environment)
        {
            values[name] = value;
        }

        return RuntimeVariables.Find(name => values.GetValueOrDefault(name));
    }
}
