namespace OnScreenKeyboard.Core.Startup;

/// <summary>What a runtime environment variable can make .NET do inside the process.</summary>
public enum RuntimeVariableKind
{
    /// <summary>Switches a profiler on or names one: the runtime loads the profiler's DLL into the process at start.</summary>
    Profiler,

    /// <summary>Managed code that the runtime runs before Main (start-up hooks).</summary>
    StartupHook,

    /// <summary>A garbage collector DLL that the runtime loads instead of its own.</summary>
    GarbageCollector,

    /// <summary>A diagnostics tool the runtime connects to at start; the tool can then make it load a profiler.</summary>
    DiagnosticPort,

    /// <summary>Writes the memory of the process, and with it what was typed, to a file when the program crashes.</summary>
    CrashDump,

    /// <summary>Switches the runtime's own diagnostics (debugger, profiler attach, event tracing) on or off.</summary>
    Diagnostics,

    /// <summary>
    /// Switches on or names a profiler for .NET Framework programs (the COR_ names). .NET, which this program runs
    /// on, reads the CORECLR_ names instead, so these load nothing here; they are only reported.
    /// </summary>
    FrameworkProfiler,

    /// <summary>
    /// An ICU library (the rules for sorting, casing and formatting text) that the runtime loads instead of Windows'
    /// own. The value makes up the names of its DLLs; when they cannot be loaded, the program ends at once.
    /// </summary>
    GlobalizationLibrary,
}

/// <summary>A runtime environment variable that is set.</summary>
/// <param name="Name">Its name, spelled as in <see cref="RuntimeVariables.Names"/>.</param>
/// <param name="Kind">What it can do.</param>
/// <param name="LoadsCode">True when, as it is set, it makes the runtime load or run code other than the program's own.</param>
public readonly record struct RuntimeVariable(string Name, RuntimeVariableKind Kind, bool LoadsCode);

/// <summary>
/// The environment variables with which .NET loads other code into a program or writes its memory to a file:
/// profilers, start-up hooks, another garbage collector, another ICU library, a diagnostics port, crash dumps.
/// Code loaded that way runs with all the rights of the program; in the signed keyboard that includes UI access,
/// the right to type into windows that run as administrator. Only the names are of interest (the start-up log
/// never holds the values); a value decides only whether a profiler is switched on. The profiler variables of
/// .NET Framework (COR_...) are looked for too, but only to be reported: .NET does not read them.
/// </summary>
/// <remarks>
/// The runtime reads the variables it acts on before Main runs, and loads the ICU library the first time text has
/// to be sorted, cased or formatted, which can be before Main as well; so a program that finds one can only refuse
/// to go on: a profiler or another garbage collector is already loaded by then. Start-up hooks are switched off in
/// the keyboard itself (StartupHookSupport=false). Windows treats the names without regard to case, and so does
/// the lookup the caller passes in.
/// </remarks>
public static class RuntimeVariables
{
    /// <summary>
    /// A profiler is loaded only while one of these is set to something other than zero. COR_ENABLE_PROFILING is
    /// not one of them: only .NET Framework reads it.
    /// </summary>
    private static readonly string[] ProfilerSwitches =
    [
        "CORECLR_ENABLE_PROFILING",
        "CORECLR_ENABLE_NOTIFICATION_PROFILERS",
    ];

    private static readonly (string Name, RuntimeVariableKind Kind)[] Known =
    [
        ("CORECLR_ENABLE_PROFILING", RuntimeVariableKind.Profiler),
        ("CORECLR_PROFILER", RuntimeVariableKind.Profiler),
        ("CORECLR_PROFILER_PATH", RuntimeVariableKind.Profiler),
        ("CORECLR_PROFILER_PATH_32", RuntimeVariableKind.Profiler),
        ("CORECLR_PROFILER_PATH_64", RuntimeVariableKind.Profiler),
        ("CORECLR_PROFILER_PATH_ARM32", RuntimeVariableKind.Profiler),
        ("CORECLR_PROFILER_PATH_ARM64", RuntimeVariableKind.Profiler),
        ("CORECLR_ENABLE_NOTIFICATION_PROFILERS", RuntimeVariableKind.Profiler),
        ("CORECLR_NOTIFICATION_PROFILERS", RuntimeVariableKind.Profiler),
        ("CORECLR_NOTIFICATION_PROFILERS_32", RuntimeVariableKind.Profiler),
        ("CORECLR_NOTIFICATION_PROFILERS_64", RuntimeVariableKind.Profiler),
        ("CORECLR_NOTIFICATION_PROFILERS_ARM32", RuntimeVariableKind.Profiler),
        ("CORECLR_NOTIFICATION_PROFILERS_ARM64", RuntimeVariableKind.Profiler),

        // Only reported: a profiler set up for .NET Framework programs is worth a line in the log, but .NET does not
        // read these names.
        ("COR_ENABLE_PROFILING", RuntimeVariableKind.FrameworkProfiler),
        ("COR_PROFILER", RuntimeVariableKind.FrameworkProfiler),
        ("COR_PROFILER_PATH", RuntimeVariableKind.FrameworkProfiler),
        ("COR_PROFILER_PATH_32", RuntimeVariableKind.FrameworkProfiler),
        ("COR_PROFILER_PATH_64", RuntimeVariableKind.FrameworkProfiler),
        ("DOTNET_STARTUP_HOOKS", RuntimeVariableKind.StartupHook),
        ("COMPlus_STARTUP_HOOKS", RuntimeVariableKind.StartupHook),
        ("DOTNET_GCName", RuntimeVariableKind.GarbageCollector),
        ("COMPlus_GCName", RuntimeVariableKind.GarbageCollector),
        ("DOTNET_GCPath", RuntimeVariableKind.GarbageCollector),
        ("COMPlus_GCPath", RuntimeVariableKind.GarbageCollector),
        ("DOTNET_DiagnosticPorts", RuntimeVariableKind.DiagnosticPort),
        ("COMPlus_DiagnosticPorts", RuntimeVariableKind.DiagnosticPort),

        // Read by the runtime's globalization code under this one name only: there is no COMPlus_ spelling.
        ("DOTNET_SYSTEM_GLOBALIZATION_APPLOCALICU", RuntimeVariableKind.GlobalizationLibrary),
        ("DOTNET_DbgEnableMiniDump", RuntimeVariableKind.CrashDump),
        ("COMPlus_DbgEnableMiniDump", RuntimeVariableKind.CrashDump),
        ("DOTNET_DbgMiniDumpName", RuntimeVariableKind.CrashDump),
        ("COMPlus_DbgMiniDumpName", RuntimeVariableKind.CrashDump),
        ("DOTNET_EnableDiagnostics", RuntimeVariableKind.Diagnostics),
        ("COMPlus_EnableDiagnostics", RuntimeVariableKind.Diagnostics),
    ];

    /// <summary>Every variable looked for, in the order <see cref="Find"/> reports them.</summary>
    public static IReadOnlyList<string> Names { get; } = [.. Known.Select(k => k.Name)];

    /// <summary>
    /// The variables of <see cref="Names"/> that are set (to more than white space), with what each can do.
    /// A start-up hook, another garbage collector, another ICU library or a diagnostics port always loads code,
    /// whatever the value; every profiler variable of .NET does while a profiler switch is on (the profiler name
    /// and path alone load nothing). The profiler variables of .NET Framework, crash dump and diagnostics
    /// variables never load code.
    /// </summary>
    /// <param name="lookup">Returns the value of an environment variable, or null when it is not set.</param>
    public static IReadOnlyList<RuntimeVariable> Find(Func<string, string?> lookup)
    {
        ArgumentNullException.ThrowIfNull(lookup);

        bool profiling = ProfilerSwitches.Any(name => lookup(name) is { } value && !string.IsNullOrWhiteSpace(value) && IsSwitchedOn(value));
        var found = new List<RuntimeVariable>();
        foreach ((string name, RuntimeVariableKind kind) in Known)
        {
            if (string.IsNullOrWhiteSpace(lookup(name)))
            {
                continue;
            }

            bool loadsCode = kind switch
            {
                RuntimeVariableKind.Profiler => profiling,
                RuntimeVariableKind.StartupHook or RuntimeVariableKind.GarbageCollector or RuntimeVariableKind.GlobalizationLibrary
                    or RuntimeVariableKind.DiagnosticPort => true,

                // FrameworkProfiler, CrashDump, Diagnostics: reported only.
                _ => false,
            };

            found.Add(new RuntimeVariable(name, kind, loadsCode));
        }

        return found;
    }

    /// <summary>
    /// True unless the value is zero. The runtime reads its switches as hexadecimal numbers ("1", "0x1"); a value
    /// that is not plainly zero counts as on, so one the runtime might read differently errs on the safe side.
    /// </summary>
    private static bool IsSwitchedOn(string value)
    {
        ReadOnlySpan<char> digits = value.AsSpan().Trim();
        if (digits.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            digits = digits[2..];
        }

        return digits.IsEmpty || digits.ContainsAnyExcept('0');
    }
}
