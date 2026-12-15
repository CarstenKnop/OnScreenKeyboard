namespace ReleaseSigner;

/// <summary>
/// A failure the person building setup can act on (signtool missing, a file that cannot be signed, a signature that
/// does not check out). The message is printed as it is and the tool exits with code 1.
/// </summary>
internal sealed class SigningException : Exception
{
    /// <summary>Creates the exception with the text shown to the user.</summary>
    public SigningException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with the text shown to the user and the error behind it.</summary>
    public SigningException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
