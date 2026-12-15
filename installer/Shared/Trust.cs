using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace OnScreenKeyboard.Setup;

/// <summary>
/// The release's own certificate. Windows lets the keyboard type into windows that run as administrator only
/// when its program file is signed by a certificate that chains to a root this PC trusts. Every signed setup
/// carries a certificate that was made for that one release. tools/ReleaseSigner signed the keyboard with it and
/// then deleted the private key, so the certificate cannot sign anything more: trusting it trusts these files,
/// and nothing else, unless something else was signed with the key in the seconds it existed (only a program
/// that already ran as the build user could have done that). Setup checks the certificate, adds exactly it to the
/// PC's trusted roots, checks the program files against it, and removes it again on update and removal.
/// </summary>
internal static class Trust
{
    /// <summary>The resource a signed setup carries the certificate in (DER); an unsigned test build has none.</summary>
    public const string CertificateResource = "certificate.cer";

    private const string CodeSigningOid = "1.3.6.1.5.5.7.3.3";

    /// <summary>True for a signed setup (it carries the release's certificate).</summary>
    public static bool HasCertificate => typeof(Trust).Assembly.GetManifestResourceInfo(CertificateResource) is not null;

    /// <summary>The release's certificate from setup's own resources; null for an unsigned test build.</summary>
    public static X509Certificate2? LoadCertificate()
    {
        using Stream? stream = typeof(Trust).Assembly.GetManifestResourceStream(CertificateResource);
        if (stream is null)
        {
            return null;
        }

        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        try
        {
            return new X509Certificate2(bytes.ToArray());
        }
        catch (CryptographicException ex)
        {
            throw Failed("the certificate it carries cannot be read", ex);
        }
    }

    /// <summary>
    /// Checks that the certificate is what tools/ReleaseSigner makes and nothing more: the keyboard's subject,
    /// self-signed, not a certificate authority (it cannot vouch for other certificates), and for code signing
    /// only. Throws (exit code 3) otherwise.
    /// </summary>
    public static void CheckCertificate(X509Certificate2 certificate)
    {
        if (!string.Equals(certificate.Subject, Product.CertificateSubject, StringComparison.Ordinal)
            || !string.Equals(certificate.Issuer, Product.CertificateSubject, StringComparison.Ordinal))
        {
            throw Failed($"the certificate it carries is not the keyboard's own ({certificate.Subject})");
        }

        if (!NativeMethods.IsSignedByItself(certificate))
        {
            throw Failed("the certificate it carries is not self-signed");
        }

        X509Extension[] basic = Extensions(certificate, "2.5.29.19");
        if (basic.Length != 1 || basic[0] is not X509BasicConstraintsExtension { CertificateAuthority: false })
        {
            throw Failed("the certificate it carries could vouch for other certificates");
        }

        X509Extension[] usage = Extensions(certificate, "2.5.29.37");
        if (usage.Length != 1 || usage[0] is not X509EnhancedKeyUsageExtension enhanced
            || enhanced.EnhancedKeyUsages.Count != 1 || enhanced.EnhancedKeyUsages[0].Value != CodeSigningOid)
        {
            throw Failed("the certificate it carries is not for code signing only");
        }

        X509Extension[] keyUsage = Extensions(certificate, "2.5.29.15");
        if (keyUsage.Length > 1 || (keyUsage.Length == 1 && (keyUsage[0] is not X509KeyUsageExtension key
            || (key.KeyUsages & X509KeyUsageFlags.DigitalSignature) == 0
            || (key.KeyUsages & (X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign)) != 0)))
        {
            throw Failed("the certificate it carries is not for signing files only");
        }
    }

    /// <summary>
    /// Checks a program file's signature: intact and trusted on this PC (which it is only after the release's
    /// certificate was added to the trusted roots), and made with the certificate with <paramref name="thumbprint"/>.
    /// Throws (exit code 3) otherwise.
    /// </summary>
    public static void CheckSignature(string file, string thumbprint)
    {
        int result = NativeMethods.VerifyFileSignature(file);
        if (result != 0)
        {
            throw Failed(result == NativeMethods.TrustNoSignature
                ? $"{Path.GetFileName(file)} is not signed"
                : $"the signature of {Path.GetFileName(file)} is not valid (error 0x{result:X8})");
        }

        string? signer = SignerThumbprint(file);
        if (!string.Equals(signer, thumbprint, StringComparison.OrdinalIgnoreCase))
        {
            throw Failed($"{Path.GetFileName(file)} is signed by another certificate ({signer ?? "unknown"})");
        }
    }

    /// <summary>The thumbprint of the certificate a file is signed with; null when it is not signed (or that cannot be read).</summary>
    public static string? SignerThumbprint(string file)
    {
        try
        {
            using var signer = new X509Certificate2(X509Certificate.CreateFromSignedFile(file));
            return signer.Thumbprint;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    /// <summary>True for a thumbprint as Windows writes it: 40 hexadecimal digits.</summary>
    public static bool IsThumbprint(string? text) =>
        text is { Length: 40 } && text.All(c => c is (>= '0' and <= '9') or (>= 'A' and <= 'F') or (>= 'a' and <= 'f'));

    private static X509Extension[] Extensions(X509Certificate2 certificate, string oid) =>
        certificate.Extensions.Cast<X509Extension>().Where(extension => extension.Oid?.Value == oid).ToArray();

    private static SetupException Failed(string reason, Exception? inner = null) =>
        new($"Setup did not install the keyboard: the check of its signature failed ({reason}). The setup file may be damaged; build or download it again.", ExitCodes.SignatureCheckFailed, inner);
}

/// <summary>
/// The PC's trusted root certificates (LocalMachine\Root), where setup adds the release's certificate. In a test
/// run nothing is trusted for real: the steps are only written down in machine.txt.
/// </summary>
internal abstract class TrustStore
{
    /// <summary>The pretend store of a test run: a key of machine.txt (the name of the store in PowerShell).</summary>
    private const string RecordedKey = @"Cert:\LocalMachine\Root";

    /// <summary>The store setup uses; <paramref name="machine"/> holds the test run's records.</summary>
    public static TrustStore Open(SettingsStore machine) => Product.TestRoot is null ? new MachineRoot() : new Recorded(machine);

    public abstract bool Contains(string thumbprint);

    public abstract void Add(X509Certificate2 certificate);

    /// <summary>
    /// Removes the certificate with this thumbprint, but only one with the keyboard's own subject: setup never
    /// takes away a root it did not add. Never throws; what happened goes to the log.
    /// </summary>
    /// <returns>
    /// False only when the removal failed, so it is worth trying again later (<see cref="CertificateJournal"/>);
    /// true when the certificate is gone now, was not there, or is not the keyboard's (left alone for good).
    /// </returns>
    public bool Remove(string thumbprint)
    {
        if (!Trust.IsThumbprint(thumbprint))
        {
            Log.Write($"Not removing a trusted certificate: \"{thumbprint}\" is not a thumbprint.");
            return true;
        }

        try
        {
            switch (RemoveOwn(thumbprint))
            {
                case true:
                    Log.Write($"Removed the certificate {thumbprint} from the trusted roots.");
                    break;
                case false:
                    Log.Write($"Left the trusted certificate {thumbprint} alone: it is not the keyboard's.");
                    break;
                default:
                    Log.Write($"The certificate {thumbprint} is not among the trusted roots (any more).");
                    break;
            }

            return true;
        }
        catch (Exception ex) when (ex is CryptographicException or UnauthorizedAccessException or IOException)
        {
            Log.Write($"Could not remove the certificate {thumbprint} from the trusted roots: {ex.Message}");
            return false;
        }
    }

    /// <summary>True when removed, false when there but not ours, null when not there.</summary>
    protected abstract bool? RemoveOwn(string thumbprint);

    private sealed class MachineRoot : TrustStore
    {
        public override bool Contains(string thumbprint)
        {
            using var store = new X509Store(StoreName.Root, StoreLocation.LocalMachine);
            store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
            X509Certificate2Collection found = store.Certificates.Find(X509FindType.FindByThumbprint, thumbprint, validOnly: false);
            bool contains = found.Count > 0;
            Dispose(found);
            return contains;
        }

        public override void Add(X509Certificate2 certificate)
        {
            using var store = new X509Store(StoreName.Root, StoreLocation.LocalMachine);
            store.Open(OpenFlags.ReadWrite | OpenFlags.OpenExistingOnly);
            store.Add(certificate);
        }

        protected override bool? RemoveOwn(string thumbprint)
        {
            using var store = new X509Store(StoreName.Root, StoreLocation.LocalMachine);
            store.Open(OpenFlags.ReadWrite | OpenFlags.OpenExistingOnly);
            X509Certificate2Collection found = store.Certificates.Find(X509FindType.FindByThumbprint, thumbprint, validOnly: false);
            try
            {
                bool? removed = null;
                foreach (X509Certificate2 certificate in found)
                {
                    if (!string.Equals(certificate.Subject, Product.CertificateSubject, StringComparison.Ordinal))
                    {
                        removed ??= false;
                        continue;
                    }

                    store.Remove(certificate);
                    removed = true;
                }

                return removed;
            }
            finally
            {
                Dispose(found);
            }
        }

        private static void Dispose(X509Certificate2Collection certificates)
        {
            foreach (X509Certificate2 certificate in certificates)
            {
                certificate.Dispose();
            }
        }
    }

    /// <summary>A test run's pretend store: one line per certificate in machine.txt (thumbprint and subject).</summary>
    private sealed class Recorded(SettingsStore machine) : TrustStore
    {
        public override bool Contains(string thumbprint) => machine.GetString(RecordedKey, thumbprint.ToUpperInvariant()) is not null;

        public override void Add(X509Certificate2 certificate) => machine.SetString(RecordedKey, certificate.Thumbprint.ToUpperInvariant(), certificate.Subject);

        protected override bool? RemoveOwn(string thumbprint)
        {
            string? subject = machine.GetString(RecordedKey, thumbprint.ToUpperInvariant());
            if (subject is null)
            {
                return null;
            }

            if (!string.Equals(subject, Product.CertificateSubject, StringComparison.Ordinal))
            {
                return false;
            }

            machine.DeleteValue(RecordedKey, thumbprint.ToUpperInvariant());
            return true;
        }
    }
}

/// <summary>
/// The keyboard's certificates among the trusted roots that the entry in Settings &gt; Apps does not name: the
/// value PendingCertificateThumbprints of the entry's key (upper-case thumbprints separated by semicolons; in a
/// test run in machine.txt). Setup writes a certificate down here before it adds it to the trusted roots, and
/// crosses it off once the entry names it or once it is removed again; a certificate whose removal failed goes
/// on the list as well. Every administrator part starts by removing what is on the list (<see cref="CleanUp"/>),
/// so a run that ended half-way (a power cut, say) or a removal that failed leaves no trust behind for good.
/// </summary>
/// <remarks>
/// A key that holds only this value is no installation: it has no DisplayName (Settings &gt; Apps does not list
/// it), and setup and the uninstaller look at DisplayVersion and the program file, never at the key itself.
/// </remarks>
internal static class CertificateJournal
{
    public const string PendingValue = "PendingCertificateThumbprints";

    /// <summary>The thumbprints on the list (upper case, each once); anything that is not a thumbprint is dropped.</summary>
    public static List<string> Read(SettingsStore machine)
    {
        var thumbprints = new List<string>();
        foreach (string part in (machine.GetString(Product.UninstallKey, PendingValue) ?? "").Split(';'))
        {
            string thumbprint = part.Trim().ToUpperInvariant();
            if (Trust.IsThumbprint(thumbprint) && !thumbprints.Contains(thumbprint))
            {
                thumbprints.Add(thumbprint);
            }
        }

        return thumbprints;
    }

    /// <summary>Puts a certificate on the list and saves it at once. Throws when that fails: the certificate must then not be trusted.</summary>
    public static void Add(SettingsStore machine, string thumbprint)
    {
        List<string> thumbprints = Read(machine);
        string upper = thumbprint.ToUpperInvariant();
        if (!thumbprints.Contains(upper))
        {
            thumbprints.Add(upper);
            Write(machine, thumbprints);
        }
    }

    /// <summary>
    /// Puts a certificate on the list for the next run to remove; a failure is only logged (the trust then stays
    /// until a removal takes it away).
    /// </summary>
    public static void TryAdd(SettingsStore machine, string thumbprint)
    {
        try
        {
            Add(machine, thumbprint);
            Log.Write($"The certificate {thumbprint.ToUpperInvariant()} is written down for the next run of setup or of the uninstaller to remove.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            Log.Write($"Could not write down the certificate {thumbprint} for removal later: {ex.Message}");
        }
    }

    /// <summary>
    /// Crosses a certificate off the list (it is named by the entry now, or removed); a failure is only logged:
    /// the next run then finds it named by the entry (and keeps it) or gone.
    /// </summary>
    public static void TryRemove(SettingsStore machine, string thumbprint)
    {
        try
        {
            List<string> thumbprints = Read(machine);
            if (thumbprints.Remove(thumbprint.ToUpperInvariant()))
            {
                Write(machine, thumbprints);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            Log.Write($"Could not cross the certificate {thumbprint} off the list of certificates to remove: {ex.Message}");
        }
    }

    /// <summary>
    /// The first step of every administrator part: removes every certificate on the list from the trusted roots,
    /// except the one the entry names (the installed files are signed with it; it just leaves the list). What
    /// could not be removed stays on the list.
    /// </summary>
    public static void CleanUp(SettingsStore machine, TrustStore trust)
    {
        string? raw = machine.GetString(Product.UninstallKey, PendingValue);
        if (raw is null)
        {
            return;
        }

        string? recorded = machine.GetString(Product.UninstallKey, Product.CertificateValue);
        var left = new List<string>();
        foreach (string thumbprint in Read(machine))
        {
            if (string.Equals(thumbprint, recorded, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            Log.Write($"Removing the certificate {thumbprint} that an earlier run of setup or of the uninstaller left among the trusted roots.");
            if (!trust.Remove(thumbprint))
            {
                left.Add(thumbprint);
            }
        }

        Write(machine, left);
        if (left.Count > 0)
        {
            Log.Write($"Still on the list of certificates to remove: {string.Join(", ", left)}.");
        }
    }

    /// <summary>
    /// Writes the list and saves it: an empty list deletes the value, and then the key too when nothing else is in
    /// it (a first install that was rolled back leaves no key behind).
    /// </summary>
    public static void Write(SettingsStore machine, List<string> thumbprints)
    {
        string key = Product.UninstallKey;
        if (thumbprints.Count > 0)
        {
            machine.SetString(key, PendingValue, string.Join(";", thumbprints));
        }
        else
        {
            machine.DeleteValue(key, PendingValue);
            if (machine.IsEmpty(key))
            {
                machine.DeleteKey(key);
            }
        }

        machine.Save();
    }
}
