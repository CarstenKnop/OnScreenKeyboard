namespace OnScreenKeyboard.LayoutGen;

/// <summary>
/// A failure the user can act on (an unknown keyboard layout, a file that cannot be written).
/// The message is printed as it is and the tool exits with code 1.
/// </summary>
internal sealed class LayoutGenException : Exception
{
    /// <summary>Creates the exception with the text shown to the user.</summary>
    public LayoutGenException(string message)
        : base(message)
    {
    }
}

/// <summary>
/// The command line could not be understood. The tool prints the message and exits with code 2.
/// </summary>
internal sealed class UsageException : Exception
{
    /// <summary>Creates the exception with the text shown to the user.</summary>
    public UsageException(string message)
        : base(message)
    {
    }
}
