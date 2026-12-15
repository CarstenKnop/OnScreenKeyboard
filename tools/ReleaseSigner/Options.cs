namespace ReleaseSigner;

/// <summary>The command line.</summary>
internal sealed class Options
{
    /// <summary>The usage text.</summary>
    public const string Usage = """
        ReleaseSigner - signs files with a one-time certificate: a new self-signed code-signing certificate whose
        private key is deleted as soon as the files are signed, so that the certificate cannot sign anything more.
        Trusting it trusts these files, and nothing else unless something else was signed with the key in the seconds
        it existed. Only a program that already runs as this user could do that, so sign releases on a PC you trust.

        Usage:
          ReleaseSigner sign --cert-out <file.cer> [--signtool <path>] [--description <text>] <file>...
          ReleaseSigner --help

        What sign does:
          1. Finds signtool and checks that every <file> exists (nothing is made when one is missing).
          2. Removes one-time certificates and keys that a crashed earlier run left in the user's store.
          3. Makes a 3072-bit RSA key in the user's CNG key store that can only sign and that the key store does not
             export (while it exists, the user's other programs can still sign with it or copy its key file), and for
             it a self-signed code-signing certificate "CN=On-Screen Keyboard (self-signed on this PC)", valid for
             100 years, in Cert:\CurrentUser\My.
          4. Signs every <file> with signtool: SHA-256, certificate picked by its thumbprint, no timestamp (nothing
             goes over the network).
          5. Checks every <file> with WinVerifyTrust: signed by that certificate, file and signature intact. The
             certificate's root is not trusted on this PC, which is expected (setup trusts it where it installs).
          6. Writes the public certificate (DER) to <file.cer>.
          7. Removes the certificate from the store and deletes its private key, also when a step failed or Ctrl+C
             was pressed, and checks that both are gone.

        Options:
          --cert-out <file.cer>  where the public certificate goes; an existing file there is deleted before the files
                                 are signed, and the new one is written only when every file checked out
          --signtool <path>      the signtool.exe to use (default: the newest one of the Windows SDK for this PC's
                                 processor, <Program Files (x86)>\Windows Kits\10\bin\<version>\<x64|arm64>\signtool.exe)
          --description <text>   the description stored in the signatures (signtool /d); Windows shows it, for
                                 example, in administrator prompts. Default: none
          --                     everything after it is a file to sign, even when it starts with a dash

        Output: "Thumbprint: <40 hex digits>" (the certificate's SHA-1 thumbprint, upper case) and, once the
        certificate and its key are gone again, "private key deleted". Runs of the same user take turns.

        Exit code: 0 every file signed and checked, the certificate file written, the private key deleted;
        1 a step failed (the reason is on stderr; once signing has begun no file is left at <file.cer>; the certificate
        and its key are deleted then too, and when that fails, stderr says so and the next run deletes them);
        2 invalid command line (nothing was done).
        """;

    private Options(string certOut, IReadOnlyList<string> files)
    {
        CertOut = certOut;
        Files = files;
    }

    /// <summary>--cert-out: the .cer file to write (full path).</summary>
    public string CertOut { get; }

    /// <summary>The files to sign (full paths), in command-line order.</summary>
    public IReadOnlyList<string> Files { get; }

    /// <summary>--signtool (full path), or null to look for the Windows SDK's.</summary>
    public string? SignToolPath { get; private init; }

    /// <summary>--description, or null for none.</summary>
    public string? Description { get; private init; }

    /// <summary>--help.</summary>
    public bool Help { get; private init; }

    /// <summary>Parses the command line; returns null and an error message when it is invalid.</summary>
    public static Options? Parse(string[] args, out string? error)
    {
        error = null;
        if (args.Length == 0)
        {
            error = "no command given";
            return null;
        }

        if (IsHelp(args[0]))
        {
            return new Options("", []) { Help = true };
        }

        if (!string.Equals(args[0], "sign", StringComparison.OrdinalIgnoreCase))
        {
            error = $"unknown command \"{args[0]}\" (the only command is sign)";
            return null;
        }

        string? certOut = null;
        string? signTool = null;
        string? description = null;
        List<string> files = [];
        bool onlyFiles = false;
        bool help = false;
        string? failure = null;

        for (int i = 1; i < args.Length && failure == null; i++)
        {
            string name = args[i];
            if (onlyFiles || !name.StartsWith('-'))
            {
                files.Add(name);
                continue;
            }

            string? Value(string? current)
            {
                if (current != null)
                {
                    failure = $"{name} is given twice";
                    return current;
                }

                if (i + 1 < args.Length && args[i + 1].Length > 0)
                {
                    return args[++i];
                }

                failure = $"{name} needs a value";
                return null;
            }

            switch (name.ToLowerInvariant())
            {
                case "--":
                    onlyFiles = true;
                    break;
                case "--cert-out":
                    certOut = Value(certOut);
                    break;
                case "--signtool":
                    signTool = Value(signTool);
                    break;
                case "--description":
                    description = Value(description);
                    break;
                case var other when IsHelp(other):
                    help = true;
                    break;
                default:
                    failure = $"unknown option \"{name}\"";
                    break;
            }
        }

        if (help && failure == null)
        {
            return new Options("", []) { Help = true };
        }

        if (failure == null && certOut == null)
        {
            failure = "--cert-out <file.cer> is missing";
        }

        if (failure == null && files.Count == 0)
        {
            failure = "no files to sign";
        }

        List<string> fullFiles = [.. files.Select(file => FullPath(file, ref failure))];
        string fullCertOut = FullPath(certOut ?? "", ref failure);
        string? fullSignTool = signTool != null ? FullPath(signTool, ref failure) : null;
        if (failure == null && fullFiles.Contains(fullCertOut, StringComparer.OrdinalIgnoreCase))
        {
            failure = "--cert-out names one of the files to sign";
        }

        if (failure == null)
        {
            // signtool would sign such a file twice; a typo in a build script is the likelier cause.
            string? repeated = fullFiles.GroupBy(file => file, StringComparer.OrdinalIgnoreCase).FirstOrDefault(group => group.Count() > 1)?.Key;
            if (repeated != null)
            {
                failure = $"the file {repeated} is given twice";
            }
        }

        error = failure;
        if (error != null)
        {
            return null;
        }

        return new Options(fullCertOut, fullFiles)
        {
            SignToolPath = fullSignTool,
            Description = description,
        };
    }

    private static bool IsHelp(string argument) => argument.ToLowerInvariant() is "--help" or "-h" or "-?" or "/?" or "help";

    /// <summary>The full path of <paramref name="path"/>, which keeps its meaning whatever the current folder becomes; on an invalid path the first error is kept.</summary>
    private static string FullPath(string path, ref string? error)
    {
        if (error != null)
        {
            return path;
        }

        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            error = $"\"{path}\" is not a valid path: {ex.Message}";
            return path;
        }
    }
}
