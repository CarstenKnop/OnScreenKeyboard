namespace OnScreenKeyboard.Core.Startup;

/// <summary>The arguments of a command line split into the ones the program acts on and the ones it ignores.</summary>
/// <param name="Honoured">The arguments that count, in their order.</param>
/// <param name="Ignored">Every other argument, in its order (for the start-up log).</param>
public sealed record FilteredArguments(IReadOnlyList<string> Honoured, IReadOnlyList<string> Ignored);

/// <summary>
/// The command line of the signed per-machine copy (built with UiAccess=true). Any program can start that
/// copy with any arguments, and the copy can type into windows that run as administrator, so it takes no
/// orders from its command line: only <see cref="Hidden"/> counts (start in the notification area, as the
/// Run key does at sign-in). The test and diagnostic options would let a caller place the window, write
/// files or decide what the keyboard shows; that build does not even contain them.
/// </summary>
public static class SignedBuildCommandLine
{
    /// <summary>Start hidden in the notification area. Like every option, matched without regard to case.</summary>
    public const string Hidden = "--hidden";

    /// <summary>Keeps every <see cref="Hidden"/> and sets everything else aside.</summary>
    public static FilteredArguments Filter(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);

        var honoured = new List<string>();
        var ignored = new List<string>();
        foreach (string arg in args)
        {
            (string.Equals(arg, Hidden, StringComparison.OrdinalIgnoreCase) ? honoured : ignored).Add(arg);
        }

        return new FilteredArguments(honoured, ignored);
    }
}
