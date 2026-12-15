using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ReleaseSigner;

/// <summary>Finds and runs signtool.exe of the Windows SDK.</summary>
internal static class SignTool
{
    /// <summary>The longest one signtool run may take before it is stopped; it normally needs a second or two.</summary>
    private static readonly TimeSpan MaxRunTime = TimeSpan.FromMinutes(10);

    /// <summary>
    /// The signtool to use: <paramref name="path"/> when it is given, otherwise the newest one of the Windows SDK for
    /// this PC's processor, <c>&lt;Program Files (x86)&gt;\Windows Kits\10\bin\&lt;version&gt;\&lt;x64|arm64&gt;\signtool.exe</c>.
    /// </summary>
    /// <exception cref="SigningException">There is no such signtool.</exception>
    public static string Locate(string? path)
    {
        if (path != null)
        {
            return File.Exists(path) ? path : throw new SigningException($"signtool.exe not found: {path}");
        }

        // On 64-bit Windows the SDK always installs under Program Files (x86), which only administrators can change.
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string? processor = RuntimeInformation.OSArchitecture switch
        {
            Architecture.X64 => "x64",
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "x86",
            _ => null,
        };
        string bin = Path.Combine(programFiles, "Windows Kits", "10", "bin");
        if (programFiles.Length > 0 && processor != null && Directory.Exists(bin))
        {
            // Every SDK version has its own folder, named after the version (10.0.26100.0); the newest wins.
            string? newest = Directory.EnumerateDirectories(bin)
                .Select(folder => (Folder: folder, Version: Version.TryParse(Path.GetFileName(folder), out Version? version) ? version : null))
                .Where(candidate => candidate.Version != null)
                .OrderByDescending(candidate => candidate.Version)
                .Select(candidate => Path.Combine(candidate.Folder, processor, "signtool.exe"))
                .FirstOrDefault(File.Exists);
            if (newest != null)
            {
                return newest;
            }
        }

        throw new SigningException("signtool.exe (Windows SDK) not found; pass --signtool");
    }

    /// <summary>
    /// Signs <paramref name="files"/> with the certificate that has <paramref name="thumbprint"/> in
    /// Cert:\CurrentUser\My, in one signtool run. signtool's own messages go straight to this program's output.
    /// </summary>
    /// <exception cref="SigningException">signtool could not be started, failed, or did not finish in time.</exception>
    public static void Sign(string signTool, string thumbprint, string? description, IReadOnlyList<string> files, TextWriter log)
    {
        ProcessStartInfo start = new(signTool)
        {
            UseShellExecute = false,
            // Not the folder of the files being signed, which is full of the app's DLLs: signtool must load none of them.
            WorkingDirectory = Environment.SystemDirectory,
        };

        // /sha1 with /s My picks exactly this certificate from the user's own store (never /a, which would pick "the
        // best" of all code-signing certificates there). /fd SHA256 is the file digest. No /t or /tr: no timestamp,
        // so nothing goes over the network, and the signature stays valid as long as the certificate does.
        string[] arguments = ["sign", "/v", "/fd", "SHA256", "/sha1", thumbprint, "/s", "My"];
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        if (description != null)
        {
            start.ArgumentList.Add("/d");
            start.ArgumentList.Add(description);
        }

        foreach (string file in files)
        {
            start.ArgumentList.Add(file);
        }

        log.WriteLine($"running: {Quote(signTool)} {string.Join(' ', start.ArgumentList.Select(Quote))}");
        Process process;
        try
        {
            process = Process.Start(start) ?? throw new SigningException($"signtool could not be started: {signTool}");
        }
        catch (Win32Exception ex)
        {
            throw new SigningException($"signtool could not be started: {signTool}: {ex.Message}", ex);
        }

        using (process)
        {
            if (!process.WaitForExit(MaxRunTime))
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit();
                throw new SigningException($"signtool did not finish within {MaxRunTime.TotalMinutes:0} minutes and was stopped");
            }

            if (process.ExitCode != 0)
            {
                throw new SigningException($"signtool failed with exit code {process.ExitCode}; its messages are above");
            }
        }
    }

    /// <summary>An argument as it would be typed (in quotes when it is empty or contains a space); for the log only.</summary>
    private static string Quote(string argument) => argument.Length == 0 || argument.Contains(' ') ? $"\"{argument}\"" : argument;
}
