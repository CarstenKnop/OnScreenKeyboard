using System.ComponentModel;
using System.Security.Cryptography;

namespace ReleaseSigner;

/// <summary>
/// Entry point: signs the files of a release with a one-time certificate (see <see cref="OneTimeCertificate"/>) and
/// deletes the certificate and its private key again before the program ends, also when a step fails or Ctrl+C is
/// pressed. A run that is ended at once (a second Ctrl+C, a killed process, a power cut), or whose delete fails (it
/// then says so), leaves them behind; the next run deletes them.
/// </summary>
internal static class Program
{
    /// <summary>A step failed; the reason is on stderr.</summary>
    private const int FailureExitCode = 1;

    /// <summary>The command line is invalid; nothing was done.</summary>
    private const int UsageExitCode = 2;

    /// <summary>Set by the first Ctrl+C while the one-time key exists: the run stops before its next step.</summary>
    private static volatile bool stopRequested;

    /// <summary>How often Ctrl+C was pressed while the one-time key exists.</summary>
    private static int interrupts;

    private static int Main(string[] args)
    {
        Options? options = Options.Parse(args, out string? error);
        if (options == null)
        {
            Console.Error.WriteLine($"ReleaseSigner: error: {error}");
            Console.Error.WriteLine();
            Console.Error.WriteLine(Options.Usage);
            return UsageExitCode;
        }

        if (options.Help)
        {
            Console.WriteLine(Options.Usage);
            return 0;
        }

        return Sign(options);
    }

    /// <summary>The sign command; returns the exit code.</summary>
    private static int Sign(Options options)
    {
        try
        {
            // First everything that needs no certificate, so that a run that cannot succeed makes none.
            string signTool = SignTool.Locate(options.SignToolPath);
            Console.WriteLine($"signtool: {signTool}");
            CheckPaths(options);

            using RunLock runLock = RunLock.Acquire(Console.Out);
            OneTimeCertificate.RemoveLeftovers(Console.Out);
            return SignWithOneTimeCertificate(signTool, options) ? 0 : FailureExitCode;
        }
        catch (Exception ex)
        {
            // Caught on purpose, whatever it is: an exception that nothing catches ends the process without running the
            // finally blocks on its way, and one of them deletes the one-time key.
            Console.Error.WriteLine($"ReleaseSigner: error: {Describe(ex)}");
            return FailureExitCode;
        }
    }

    /// <summary>Checks that every file to sign exists and that --cert-out does not name a folder.</summary>
    /// <exception cref="SigningException">A path is not usable.</exception>
    private static void CheckPaths(Options options)
    {
        foreach (string file in options.Files)
        {
            if (!File.Exists(file))
            {
                throw new SigningException($"file not found: {file} (nothing was signed)");
            }
        }

        if (Directory.Exists(options.CertOut))
        {
            throw new SigningException($"--cert-out names a folder, not a file: {options.CertOut}");
        }
    }

    /// <summary>
    /// Makes the one-time certificate, signs and checks the files and writes the .cer file; then, also when a step
    /// failed, deletes the certificate and its private key and checks that both are gone. Prints the thumbprint and
    /// "private key deleted" (once that is true) and, on failure, the reason. True when everything succeeded.
    /// </summary>
    private static bool SignWithOneTimeCertificate(string signTool, Options options)
    {
        using OneTimeCertificate certificate = new();
        string? failure = null;
        bool signingStarted = false;
        bool removed;
        Console.CancelKeyPress += OnCancelKeyPress;
        try
        {
            string thumbprint = certificate.Create(Console.Out);
            ThrowIfStopped();

            // From here on the files change, so a .cer file of an earlier run would no longer belong to them.
            DeleteOldCertificateFile(options.CertOut);
            signingStarted = true;
            SignTool.Sign(signTool, thumbprint, options.Description, options.Files, Console.Out);
            ThrowIfStopped();

            foreach (string file in options.Files)
            {
                Console.WriteLine($"{file}: {SignatureCheck.Verify(file, thumbprint)}");
            }

            ThrowIfStopped();
            certificate.ExportPublicCertificate(options.CertOut);
            Console.WriteLine($"public certificate written to {options.CertOut}");
        }
        catch (Exception ex)
        {
            // Caught on purpose, whatever it is: the clean-up below must run, and the reason is reported after it.
            failure = Describe(ex);
        }
        finally
        {
            removed = certificate.Remove(Console.Out, Console.Error);
            // Only now: until the key is gone, Ctrl+C must not end the program.
            Console.CancelKeyPress -= OnCancelKeyPress;
            if (certificate.Thumbprint != null)
            {
                Console.WriteLine($"Thumbprint: {certificate.Thumbprint}");
            }

            if (removed && certificate.KeyCreated)
            {
                Console.WriteLine("private key deleted");
            }
        }

        if (stopRequested)
        {
            // Also when a step failed because of it: signtool gets the Ctrl+C too.
            failure = "stopped by Ctrl+C";
        }

        if (!removed)
        {
            failure = (failure != null ? failure + "; " : "") + "the one-time certificate or its private key could not be deleted (see above)";
        }

        if (failure == null)
        {
            return true;
        }

        if (signingStarted)
        {
            // A failed run leaves no .cer file, which would look like a usable result.
            TryDeleteFile(options.CertOut);
        }

        Console.Error.WriteLine($"ReleaseSigner: error: {failure}");
        return false;
    }

    /// <summary>Deletes the file at --cert-out when there is one.</summary>
    /// <exception cref="SigningException">It could not be deleted.</exception>
    private static void DeleteOldCertificateFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
                Console.WriteLine($"deleted the certificate file of an earlier run: {path}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new SigningException($"{path}: the existing certificate file could not be deleted: {ex.Message}", ex);
        }
    }

    /// <summary>Deletes the file at --cert-out after a failure, when there is one; a problem is only reported.</summary>
    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
                Console.WriteLine($"deleted the certificate file of this failed run: {path}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"ReleaseSigner: error: {path}: the certificate file of this failed run could not be deleted: {ex.Message}");
        }
    }

    private static void ThrowIfStopped()
    {
        if (stopRequested)
        {
            throw new SigningException("stopped by Ctrl+C");
        }
    }

    /// <summary>
    /// Ctrl+C while the one-time key exists. The first one lets the current step finish (signtool, which shares the
    /// console, stops on its own); then the certificate and its key are deleted and the run stops. A second one ends
    /// the program at once, and the next run deletes what it left.
    /// </summary>
    private static void OnCancelKeyPress(object? sender, ConsoleCancelEventArgs e)
    {
        if (Interlocked.Increment(ref interrupts) == 1)
        {
            e.Cancel = true;
            stopRequested = true;
            Console.Error.WriteLine("Ctrl+C: the run stops after the current step, once the one-time certificate and its key are deleted (Ctrl+C again ends it at once).");
            return;
        }

        Console.Error.WriteLine("Ctrl+C again: ending at once; the next run deletes the one-time certificate and its key.");
    }

    /// <summary>The text for a failure: the message for the kinds that are expected, everything for any other.</summary>
    private static string Describe(Exception ex) =>
        ex is SigningException or CryptographicException or IOException or UnauthorizedAccessException or Win32Exception
            ? ex.Message
            : ex.ToString();
}
