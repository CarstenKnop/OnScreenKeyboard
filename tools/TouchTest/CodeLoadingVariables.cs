using System.Collections;
using static TouchTest.NativeMethods;

namespace TouchTest;

/// <summary>
/// The environment variables that are known to make the .NET host or runtime load other code into this program, or
/// write a file with its rights, as it starts (before Main runs), and the Program Files variables, from which the host
/// takes folders. The elevated admin check gets the environment of its account, HKCU\Environment included, which any
/// program of the user can change, so it stops when one of these variables is set, or when a Program Files variable
/// does not name the folder that Windows has for it. That is a notice, not a protection: the host and the runtime act on
/// these variables before Main, so whatever they name has been loaded or written by then. These are the variables known
/// to do this; .NET reads more variables than these.
/// </summary>
/// <remarks>
/// <para>
/// The host (TouchTest.exe, hostfxr.dll, hostpolicy.dll) reads:
/// <list type="bullet">
/// <item>DOTNET_ROOT, DOTNET_ROOT_X64 and the like: the folder hostfxr.dll is loaded from (a published TouchTest ignores
/// them, see TouchTest.csproj);</item>
/// <item>DOTNET_ADDITIONAL_DEPS and DOTNET_SHARED_STORE: more assemblies to load, and folders to load them from;</item>
/// <item>COREHOST_TRACE and DOTNET_HOST_TRACE with their TRACEFILE: a trace appended to any file;</item>
/// <item>ProgramFiles, ProgramFiles(x86) and ProgramW6432: folders to look for .NET in (a framework-dependent TouchTest
/// looks for .NET's own files in the coreservicing folder of ProgramFiles(x86) first, and loads them from there when
/// they are there; shown with host traces).</item>
/// </list>
/// The names that start with _DOTNET_TEST_ are not looked for: the host of a release ignores them (shown with host traces).
/// </para>
/// <para>
/// The runtime writes a trace of the whole run for DOTNET_EnableEventPipe (where DOTNET_EventPipeOutputPath says, with
/// what DOTNET_EventPipeConfig says), and the JIT's output to the file DOTNET_JitStdOutFile names; each of these is
/// also read with COMPlus_ in front. The keyboard does not look for these four. The other runtime variables are a copy
/// of the list in src/OnScreenKeyboard.Core/Startup/RuntimeVariables.cs, the keyboard's start-up check, with the same
/// rule for what loads code; keep the two in step. TouchTest cannot use that project.
/// </para>
/// </remarks>
internal static class CodeLoadingVariables
{
    /// <summary>Every variable whose name starts with one of these is a host variable.</summary>
    private static readonly string[] HostPrefixes = ["DOTNET_ROOT", "COREHOST_TRACE", "DOTNET_HOST_TRACE"];

    /// <summary>Host variables by their full name.</summary>
    private static readonly string[] HostNames = ["DOTNET_ADDITIONAL_DEPS", "DOTNET_SHARED_STORE"];

    /// <summary>Runtime variables with which .NET writes a file, wherever they say: they count whatever their value.</summary>
    private static readonly string[] FileNames =
    [
        "DOTNET_EnableEventPipe",
        "COMPlus_EnableEventPipe",
        "DOTNET_EventPipeOutputPath",
        "COMPlus_EventPipeOutputPath",
        "DOTNET_EventPipeConfig",
        "COMPlus_EventPipeConfig",
        "DOTNET_JitStdOutFile",
        "COMPlus_JitStdOutFile",
    ];

    /// <summary>The Program Files variables, each with the known folder that Windows has for it.</summary>
    private static readonly (string Name, Guid Folder)[] ProgramFilesVariables =
    [
        ("ProgramFiles", FolderIdProgramFiles),
        ("ProgramFiles(x86)", FolderIdProgramFilesX86),
        ("ProgramW6432", FolderIdProgramFilesX64),
    ];

    /// <summary>A profiler is loaded only while one of these is set to something other than zero.</summary>
    private static readonly string[] ProfilerSwitches =
    [
        "CORECLR_ENABLE_PROFILING",
        "CORECLR_ENABLE_NOTIFICATION_PROFILERS",
    ];

    // Copied from RuntimeVariables.Known in src/OnScreenKeyboard.Core/Startup/RuntimeVariables.cs.
    private static readonly (string Name, Kind Kind)[] Runtime =
    [
        ("CORECLR_ENABLE_PROFILING", Kind.Profiler),
        ("CORECLR_PROFILER", Kind.Profiler),
        ("CORECLR_PROFILER_PATH", Kind.Profiler),
        ("CORECLR_PROFILER_PATH_32", Kind.Profiler),
        ("CORECLR_PROFILER_PATH_64", Kind.Profiler),
        ("CORECLR_PROFILER_PATH_ARM32", Kind.Profiler),
        ("CORECLR_PROFILER_PATH_ARM64", Kind.Profiler),
        ("CORECLR_ENABLE_NOTIFICATION_PROFILERS", Kind.Profiler),
        ("CORECLR_NOTIFICATION_PROFILERS", Kind.Profiler),
        ("CORECLR_NOTIFICATION_PROFILERS_32", Kind.Profiler),
        ("CORECLR_NOTIFICATION_PROFILERS_64", Kind.Profiler),
        ("CORECLR_NOTIFICATION_PROFILERS_ARM32", Kind.Profiler),
        ("CORECLR_NOTIFICATION_PROFILERS_ARM64", Kind.Profiler),
        ("COR_ENABLE_PROFILING", Kind.FrameworkProfiler),
        ("COR_PROFILER", Kind.FrameworkProfiler),
        ("COR_PROFILER_PATH", Kind.FrameworkProfiler),
        ("COR_PROFILER_PATH_32", Kind.FrameworkProfiler),
        ("COR_PROFILER_PATH_64", Kind.FrameworkProfiler),
        ("DOTNET_STARTUP_HOOKS", Kind.StartupHook),
        ("COMPlus_STARTUP_HOOKS", Kind.StartupHook),
        ("DOTNET_GCName", Kind.GarbageCollector),
        ("COMPlus_GCName", Kind.GarbageCollector),
        ("DOTNET_GCPath", Kind.GarbageCollector),
        ("COMPlus_GCPath", Kind.GarbageCollector),
        ("DOTNET_DiagnosticPorts", Kind.DiagnosticPort),
        ("COMPlus_DiagnosticPorts", Kind.DiagnosticPort),
        ("DOTNET_SYSTEM_GLOBALIZATION_APPLOCALICU", Kind.GlobalizationLibrary),
        ("DOTNET_DbgEnableMiniDump", Kind.CrashDump),
        ("COMPlus_DbgEnableMiniDump", Kind.CrashDump),
        ("DOTNET_DbgMiniDumpName", Kind.CrashDump),
        ("COMPlus_DbgMiniDumpName", Kind.CrashDump),
        ("DOTNET_EnableDiagnostics", Kind.Diagnostics),
        ("COMPlus_EnableDiagnostics", Kind.Diagnostics),
    ];

    /// <summary>What a runtime variable can make .NET do (RuntimeVariableKind in the keyboard).</summary>
    private enum Kind
    {
        Profiler,
        FrameworkProfiler,
        StartupHook,
        GarbageCollector,
        DiagnosticPort,
        GlobalizationLibrary,
        CrashDump,
        Diagnostics,
    }

    /// <summary>The names this check looks for, for the report.</summary>
    public static string Checked =>
        "DOTNET_ROOT*, DOTNET_ADDITIONAL_DEPS, DOTNET_SHARED_STORE, COREHOST_TRACE*, DOTNET_HOST_TRACE*, the EventPipe and JitStdOutFile variables, " +
        "the runtime variables the keyboard refuses, and ProgramFiles, ProgramFiles(x86) and ProgramW6432 against the folders of Windows";

    /// <summary>The variables of this process that <see cref="Find"/> reports.</summary>
    public static IReadOnlyList<string> FindInProcess() => Find(CurrentEnvironment());

    /// <summary>The Program Files variables of this process that <see cref="FindChangedFolders"/> reports, against the known folders of Windows.</summary>
    public static IReadOnlyList<string> FindChangedFoldersInProcess() => FindChangedFolders(CurrentEnvironment(), KnownFolderOf);

    /// <summary>
    /// The names of the variables in <paramref name="environment"/> that are set (to more than white space) and make the
    /// host or the runtime load other code or write a file: every host variable, the EventPipe and JitStdOutFile
    /// variables, and the runtime variables that load code by the keyboard's rule (a profiler variable only while a
    /// profiler switch is on; start-up hooks too, although they are switched off in TouchTest). Names are compared without
    /// regard to case, as Windows does. The result is sorted and holds each name once. Values are never returned: they may
    /// hold paths with user names.
    /// </summary>
    public static IReadOnlyList<string> Find(IEnumerable<KeyValuePair<string, string?>> environment)
    {
        var set = environment.Where(variable => !string.IsNullOrWhiteSpace(variable.Value)).ToList();
        bool profiling = set.Any(variable => ProfilerSwitches.Any(name => Same(variable.Key, name)) && IsSwitchedOn(variable.Value!));
        return
        [
            .. set.Select(variable => variable.Key)
                .Where(name => IsHostVariable(name) || WritesFile(name) || LoadsCode(name, profiling))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Order(StringComparer.OrdinalIgnoreCase),
        ];
    }

    /// <summary>
    /// The names of the Program Files variables (ProgramFiles, ProgramFiles(x86), ProgramW6432) that are set in
    /// <paramref name="environment"/> (not empty) and do not name the folder that <paramref name="knownFolder"/> gives for
    /// that name, or for which it gives none. Folders are compared without regard to case or a separator at the end, and
    /// nothing else is forgiven. A variable that is not set is not reported: the host then takes no folder from it. The
    /// result is sorted and holds each name once, without values.
    /// </summary>
    public static IReadOnlyList<string> FindChangedFolders(IEnumerable<KeyValuePair<string, string?>> environment, Func<string, string?> knownFolder)
    {
        var set = environment.Where(variable => !string.IsNullOrEmpty(variable.Value)).ToList();
        return
        [
            .. ProgramFilesVariables
                .Select(variable => variable.Name)
                .Where(name => set.Any(variable => Same(variable.Key, name) && !IsFolder(variable.Value!, knownFolder(name))))
                .Order(StringComparer.OrdinalIgnoreCase),
        ];
    }

    /// <summary>
    /// The reason the admin check stops (or would stop) for the variables <paramref name="set"/> (from <see cref="Find"/>)
    /// and <paramref name="changed"/> (from <see cref="FindChangedFolders"/>), without values.
    /// </summary>
    public static string Problem(IReadOnlyList<string> set, IReadOnlyList<string> changed)
    {
        string setText = set.Count switch
        {
            0 => "",
            1 => $"the environment variable {set[0]} is set",
            _ => $"the environment variables {string.Join(", ", set)} are set",
        };
        string changedText = changed.Count switch
        {
            0 => "",
            1 => $"{(set.Count == 0 ? "the environment variable " : "")}{changed[0]} does not name the folder that Windows has for it",
            _ => $"{(set.Count == 0 ? "the environment variables " : "")}{string.Join(", ", changed)} do not name the folders that Windows has for them",
        };
        bool one = set.Count + changed.Count == 1;
        string them = one ? "it" : "them";
        string whatTheyName = one ? "what it names" : "what they name";
        string programFiles = changed.Count > 0 ? "; Windows sets the Program Files variables itself" : "";
        return (setText.Length > 0 && changedText.Length > 0 ? $"{setText}, and {changedText}" : setText + changedText) +
            (one ? ". It" : ". They") +
            " can make .NET load code from another folder, or write a file, with the rights of this elevated program." +
            $" This stop is only a notice: the .NET host and runtime read {them} before TouchTest starts, so {whatTheyName} has already been loaded or written." +
            $" Remove {them} (System Properties, Environment Variables{programFiles}), open a new console with \"Run as administrator\" and start again." +
            " Or check by hand: type a few letters into an administrator PowerShell with the keyboard";
    }

    private static IEnumerable<KeyValuePair<string, string?>> CurrentEnvironment() =>
        Environment.GetEnvironmentVariables().Cast<DictionaryEntry>().Select(entry => new KeyValuePair<string, string?>((string)entry.Key, entry.Value as string));

    /// <summary>The known folder that Windows has for a Program Files variable (it does not read the variables), or null.</summary>
    private static string? KnownFolderOf(string name) =>
        ProgramFilesVariables.Where(variable => Same(variable.Name, name)).Select(variable => KnownFolderPath(variable.Folder)).FirstOrDefault();

    /// <summary>True when <paramref name="value"/> names <paramref name="folder"/>: the same text but for case and separators at the end.</summary>
    private static bool IsFolder(string value, string? folder) =>
        folder != null && Same(value.TrimEnd('\\', '/'), folder.TrimEnd('\\', '/'));

    private static bool IsHostVariable(string name) =>
        HostNames.Any(host => Same(name, host)) || HostPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    private static bool WritesFile(string name) => FileNames.Any(file => Same(name, file));

    /// <summary>The keyboard's rule (RuntimeVariables.Find): what loads code, as it is set.</summary>
    private static bool LoadsCode(string name, bool profiling)
    {
        foreach ((string known, Kind kind) in Runtime)
        {
            if (Same(name, known))
            {
                return kind switch
                {
                    Kind.Profiler => profiling,
                    Kind.StartupHook or Kind.GarbageCollector or Kind.GlobalizationLibrary or Kind.DiagnosticPort => true,

                    // FrameworkProfiler, CrashDump, Diagnostics: the keyboard only reports them.
                    _ => false,
                };
            }
        }

        return false;
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// True unless the value is zero (the keyboard's RuntimeVariables.IsSwitchedOn). The runtime reads its switches as
    /// hexadecimal numbers ("1", "0x1"); a value that is not plainly zero counts as on.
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
