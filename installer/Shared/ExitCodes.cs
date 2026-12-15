using System;

namespace OnScreenKeyboard.Setup;

/// <summary>
/// The exit codes of setup and the uninstaller. Setup uses the codes of Windows Installer that deployment tools
/// know (0, 1602, 1603, 1618); its administrator part has two more, which setup turns into 1603 with a message.
/// </summary>
internal static class ExitCodes
{
    /// <summary>Installed, updated or removed.</summary>
    public const int Success = 0;

    /// <summary>Administrator part only: the keyboard, or another program from its folder, still runs (the message names it).</summary>
    public const int StillRunning = 2;

    /// <summary>Administrator part only: the release's certificate or the signature of the program files did not check out.</summary>
    public const int SignatureCheckFailed = 3;

    /// <summary>The user said no to the administrator prompt, or closed setup without installing (ERROR_INSTALL_USEREXIT).</summary>
    public const int Cancelled = 1602;

    /// <summary>Anything else went wrong (ERROR_INSTALL_FAILURE); also an invalid command line.</summary>
    public const int Failure = 1603;

    /// <summary>
    /// Setup or the uninstaller already runs for this user, or its machine-wide steps run for another user of this
    /// PC (ERROR_INSTALL_ALREADY_RUNNING). The administrator part ends with it too, and setup passes it on.
    /// </summary>
    public const int AlreadyRunning = 1618;
}

/// <summary>A failure whose message is written for the user, with the exit code it ends setup with.</summary>
internal sealed class SetupException(string message, int exitCode = ExitCodes.Failure, Exception? inner = null) : Exception(message, inner)
{
    public int ExitCode { get; } = exitCode;
}
