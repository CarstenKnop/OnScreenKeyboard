namespace OnScreenKeyboard.Core.Startup;

/// <summary>How a process runs under User Account Control: Windows' TOKEN_ELEVATION_TYPE, with the same values.</summary>
public enum ElevationType
{
    /// <summary>Not known: the token could not be read.</summary>
    Unknown = 0,

    /// <summary>
    /// A token that is not split: User Account Control is off, or the account is a standard user (or the built-in
    /// Administrator).
    /// </summary>
    Default = 1,

    /// <summary>
    /// The elevated half of an administrator's token: the program was started "as administrator", or by a program
    /// that runs so.
    /// </summary>
    Full = 2,

    /// <summary>The filtered half of an administrator's token, which Explorer and the programs it starts run with.</summary>
    Limited = 3,
}

/// <summary>What the signed copy does with a start (see <see cref="StartupPolicy.Decide"/>).</summary>
public enum StartupVerdict
{
    /// <summary>It starts.</summary>
    Start,

    /// <summary>
    /// It runs as a service account (SYSTEM, LocalService, NetworkService), or as an account that could not be
    /// read: it ends at once and leaves no trace. A keyboard with UI access only ever works for the signed-in user.
    /// </summary>
    EndAccount,

    /// <summary>
    /// It runs somewhere else than on the signed-in user's own desktop (WinSta0\Default in a user's session), or
    /// that could not be read: it ends at once.
    /// </summary>
    EndDesktop,

    /// <summary>A runtime variable made .NET load other code into it: it tells the user why, and ends.</summary>
    EndRuntimeVariable,

    /// <summary>
    /// It runs elevated (a program that runs as administrator started it): it asks Explorer to start it again,
    /// unelevated, and ends.
    /// </summary>
    RestartUnelevated,

    /// <summary>
    /// It runs elevated, or that could not be read, and Explorer cannot start it unelevated (Explorer is not
    /// running, or runs elevated itself): it ends.
    /// </summary>
    EndElevated,
}

/// <summary>
/// What the program found out at start about how it runs: the facts <see cref="StartupPolicy.Decide"/> goes by and
/// the start-up log records (<see cref="StartupLog.Line"/>). A value that could not be read is null, or
/// <see cref="ElevationType.Unknown"/>.
/// </summary>
public sealed record StartupFacts
{
    /// <summary>The program's version, for example "0.2.0".</summary>
    public string Version { get; init; } = "";

    /// <summary>True for the signed copy, built with UI access (MSBuild property UiAccess=true).</summary>
    public bool SignedBuild { get; init; }

    /// <summary>The id of the process.</summary>
    public int ProcessId { get; init; }

    /// <summary>The program file.</summary>
    public string? ExePath { get; init; }

    /// <summary>The account the process runs as, as a SID string ("S-1-5-21-...").</summary>
    public string? UserSid { get; init; }

    /// <summary>The Windows session. Session 0 belongs to the services: no user sees a window there.</summary>
    public int? SessionId { get; init; }

    /// <summary>
    /// The window station and desktop of the program's main thread: "WinSta0\Default" is the signed-in user's own
    /// desktop. Windows shows the sign-in and lock screens and the UAC prompts on other desktops.
    /// </summary>
    public string? Desktop { get; init; }

    /// <summary>True when Windows gave the process UI access (TokenUIAccess).</summary>
    public bool? UiAccess { get; init; }

    /// <summary>The mandatory integrity level: 0x2000 medium, 0x2010 medium with UI access, 0x3000 high.</summary>
    public int? IntegrityLevel { get; init; }

    /// <summary>How the process runs under User Account Control.</summary>
    public ElevationType Elevation { get; init; }

    /// <summary>
    /// How Explorer, the shell, runs: it is what would start the program again unelevated. Only looked at while the
    /// program runs elevated (<see cref="ElevationType.Full"/>); otherwise <see cref="ElevationType.Unknown"/>.
    /// </summary>
    public ElevationType ShellElevation { get; init; }

    /// <summary>The runtime variables that are set (see <see cref="RuntimeVariables.Find"/>).</summary>
    public IReadOnlyList<RuntimeVariable> Variables { get; init; } = [];

    /// <summary>The command-line arguments the program did not act on (the signed copy acts on --hidden only).</summary>
    public IReadOnlyList<string> IgnoredArguments { get; init; } = [];
}

/// <summary>
/// The start-up rules of the signed copy, the one built with UI access. Windows lets that copy type into windows
/// that run as administrator, so it only starts as what it is meant to be: the signed-in user's keyboard, on the
/// user's own desktop, unelevated, running nothing but its own code. The development build only writes what the
/// rules say into the start-up log.
/// </summary>
/// <remarks>
/// The rules, in this order: a service account (or an account that cannot be read) ends the start; then a place
/// that is not the user's own desktop; then a runtime variable that loads other code; then elevation, which
/// becomes a start through Explorer when Explorer runs unelevated. Whatever cannot be read counts against the
/// start: the program asks Windows about itself only, which always answers.
/// </remarks>
public static class StartupPolicy
{
    /// <summary>The interactive window station and the desktop the signed-in user works on.</summary>
    public const string UserDesktop = @"WinSta0\Default";

    /// <summary>LocalSystem, LocalService and NetworkService.</summary>
    private static readonly string[] ServiceAccounts = ["S-1-5-18", "S-1-5-19", "S-1-5-20"];

    /// <summary>What the signed copy does with a start that found <paramref name="facts"/>.</summary>
    public static StartupVerdict Decide(StartupFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);

        if (facts.UserSid is null || ServiceAccounts.Contains(facts.UserSid, StringComparer.OrdinalIgnoreCase))
        {
            return StartupVerdict.EndAccount;
        }

        // Window station and desktop names are case-insensitive in Windows.
        if (facts.SessionId is null or 0 || !string.Equals(facts.Desktop, UserDesktop, StringComparison.OrdinalIgnoreCase))
        {
            return StartupVerdict.EndDesktop;
        }

        // Too late to undo (the runtime loaded that code before Main), so the program can only refuse to go on.
        if (facts.Variables.Any(v => v.LoadsCode))
        {
            return StartupVerdict.EndRuntimeVariable;
        }

        return facts.Elevation switch
        {
            ElevationType.Default or ElevationType.Limited => StartupVerdict.Start,

            // Explorer starts the program with its own token: unelevated only when Explorer itself is.
            ElevationType.Full when facts.ShellElevation is ElevationType.Default or ElevationType.Limited => StartupVerdict.RestartUnelevated,
            _ => StartupVerdict.EndElevated,
        };
    }
}
