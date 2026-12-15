using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace ReleaseSigner;

/// <summary>
/// The one-time signing certificate: a new self-signed code-signing certificate whose private key exists only for
/// the few seconds of one signing run.
/// </summary>
/// <remarks>
/// <para>
/// Why one-time: the keyboard's uiAccess build only starts when its signature chains to a certificate in the PC's
/// trusted roots. A key that lived on would make every PC that trusts it trust anything that key ever signs, so it
/// would have to be guarded for as long as any of those PCs exists. A key that is deleted right after it signed this
/// release's files has to be guarded only for the seconds it exists: once this program has finished, the key is
/// deleted, from the user's key store and from the disk, so the certificate cannot sign anything more, and trusting it
/// trusts these files, and nothing else unless something else was signed with the key in those seconds. Only a
/// program that already runs as the build user could do that (see below), so build releases on a PC you trust.
/// </para>
/// <para>
/// signtool runs as a process of its own and finds the certificate by its thumbprint in Cert:\CurrentUser\My, so the
/// key has to be stored for as long as the signing takes. It is made directly in the user's CNG key store (Microsoft
/// Software Key Storage Provider) as a key that can only sign and that the key store does not export, not even to
/// this program; it is never written to a PFX or to any other file of this program's. CNG keeps the private keys of
/// that store in Windows' key isolation service, so the key is not even in this process's memory. None of this shuts
/// out the build user's other programs while the key exists: they can sign with it through the key store too, and
/// could copy its key file from the user's profile, which the user's own DPAPI keys unlock (the export ban is a rule
/// of the key store, not of the file). <see cref="Remove"/> deletes the key, its file included, and the certificate
/// again, whatever happened.
/// </para>
/// <para>
/// While they exist, the certificate's friendly name and the key's name both start with
/// <see cref="FriendlyNamePrefix"/>, so that the next run can find and delete what a run that was killed (or lost
/// power) left behind; see <see cref="RemoveLeftovers"/>.
/// </para>
/// </remarks>
internal sealed class OneTimeCertificate : IDisposable
{
    /// <summary>The certificate's subject; setup checks it before it trusts a certificate.</summary>
    public const string Subject = "CN=On-Screen Keyboard (self-signed on this PC)";

    /// <summary>The start of the friendly name of the certificate and of the name of its key while they exist.</summary>
    public const string FriendlyNamePrefix = "OnScreenKeyboard one-time signing";

    private const string CommonName = "On-Screen Keyboard (self-signed on this PC)";
    private const string CodeSigningOid = "1.3.6.1.5.5.7.3.3";
    private const int KeySizeInBits = 3072;

    private static readonly CngProvider KeyStorageProvider = CngProvider.MicrosoftSoftwareKeyStorageProvider;

    private readonly string friendlyName;
    private readonly string keyName;
    private X509Certificate2? certificate;

    /// <summary>Picks the names; nothing is made until <see cref="Create"/>.</summary>
    public OneTimeCertificate()
    {
        // The friendly name follows the shared contract; the key name adds a random part, so that two runs within the
        // same second can never meet.
        string utcNow = DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        friendlyName = $"{FriendlyNamePrefix} {utcNow}";
        keyName = $"{friendlyName} {Convert.ToHexString(RandomNumberGenerator.GetBytes(8))}";
    }

    /// <summary>The certificate's SHA-1 thumbprint (upper-case hex), or null before it was made.</summary>
    public string? Thumbprint => certificate?.Thumbprint;

    /// <summary>True once the private key was made (it is on disk from then on until <see cref="Remove"/>).</summary>
    public bool KeyCreated { get; private set; }

    /// <summary>
    /// Makes the private key and the certificate and puts the certificate into Cert:\CurrentUser\My. Whatever this
    /// leaves behind when it throws is deleted by <see cref="Remove"/>.
    /// </summary>
    /// <returns>The certificate's thumbprint.</returns>
    /// <exception cref="SigningException">The key or the certificate could not be made or stored.</exception>
    public string Create(TextWriter log)
    {
        try
        {
            CngKeyCreationParameters parameters = new()
            {
                Provider = KeyStorageProvider,
                // The user's own key store, not the machine's. No UI protection, so no password prompt.
                KeyCreationOptions = CngKeyCreationOptions.None,
                // Never exportable (not even once for archiving), not even by this program, and good for nothing but signing.
                ExportPolicy = CngExportPolicies.None,
                KeyUsage = CngKeyUsages.Signing,
            };
            parameters.Parameters.Add(new CngProperty("Length", BitConverter.GetBytes(KeySizeInBits), CngPropertyOptions.None));

            using CngKey key = CngKey.Create(CngAlgorithm.Rsa, keyName, parameters);
            KeyCreated = true;
            if (key.ExportPolicy != CngExportPolicies.None || key.KeyUsage != CngKeyUsages.Signing)
            {
                throw new SigningException($"the key store made the private key with export policy {key.ExportPolicy} and usage {key.KeyUsage}, not as a signing-only key that cannot be exported");
            }

            using RSACng rsa = new(key);
            X500DistinguishedNameBuilder subjectBuilder = new();
            subjectBuilder.AddCommonName(CommonName);
            X500DistinguishedName subject = subjectBuilder.Build();

            CertificateRequest request = new(subject, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            // An end-entity certificate (CA=false): even where it is trusted as a root it cannot issue certificates, and
            // it is good for code signing only.
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(certificateAuthority: false, hasPathLengthConstraint: false, pathLengthConstraint: 0, critical: true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: true));
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid(CodeSigningOid) }, critical: false));
            request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, critical: false));

            // A day back for PCs whose clock is behind. 100 years ahead because the signatures carry no timestamp: they
            // stay valid as long as the certificate is (signtool refuses a NotAfter in the year 9999).
            DateTimeOffset now = DateTimeOffset.Now;
            using X509Certificate2 publicPart = request.Create(subject, X509SignatureGenerator.CreateForRSA(rsa, RSASignaturePadding.Pkcs1), now.AddDays(-1), now.AddYears(100), NewSerialNumber());

            // Linked to the stored key by its name (the key itself is not copied), so signtool finds it through the store.
            certificate = publicPart.CopyWithPrivateKey(rsa);
            if (!string.Equals(certificate.Subject, Subject, StringComparison.Ordinal))
            {
                throw new SigningException($"the certificate's subject came out as \"{certificate.Subject}\", not \"{Subject}\"");
            }

            certificate.FriendlyName = friendlyName;
            using (X509Store store = new(StoreName.My, StoreLocation.CurrentUser))
            {
                store.Open(OpenFlags.ReadWrite | OpenFlags.OpenExistingOnly);
                store.Add(certificate);
            }

            CheckStoredCopy(certificate.Thumbprint);
            string validity = string.Create(CultureInfo.InvariantCulture, $"{certificate.NotBefore:yyyy-MM-dd HH:mm} to {certificate.NotAfter:yyyy-MM-dd HH:mm}");
            log.WriteLine($"one-time certificate: {certificate.Subject}, serial {certificate.SerialNumber}, valid {validity} (local time), thumbprint {certificate.Thumbprint}, in Cert:\\CurrentUser\\My as \"{friendlyName}\"");
            log.WriteLine($"private key: RSA {KeySizeInBits} bits, user key \"{keyName}\" in the {KeyStorageProvider.Provider}, signing only, not exportable");
            return certificate.Thumbprint;
        }
        catch (CryptographicException ex)
        {
            throw new SigningException($"the one-time certificate could not be made: {ex.Message}", ex);
        }
    }

    /// <summary>Writes the public certificate (DER, no private part) to <paramref name="path"/> and reads it back to check it.</summary>
    /// <exception cref="SigningException">The file could not be written or does not read back as this certificate.</exception>
    public void ExportPublicCertificate(string path)
    {
        X509Certificate2 made = certificate ?? throw new InvalidOperationException("The certificate has not been made.");
        try
        {
            string? folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
            }

            File.WriteAllBytes(path, made.RawData);
            using X509Certificate2 written = X509CertificateLoader.LoadCertificateFromFile(path);
            if (!written.RawDataMemory.Span.SequenceEqual(made.RawDataMemory.Span) || written.HasPrivateKey)
            {
                throw new SigningException($"{path}: the written file does not read back as the one-time certificate");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            throw new SigningException($"{path}: the public certificate could not be written: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Removes the certificate from the user's store, deletes its private key and checks that both are gone. Never
    /// throws: every problem is written to <paramref name="errors"/>, and the result is then false.
    /// </summary>
    public bool Remove(TextWriter log, TextWriter errors)
    {
        string? thumbprint = Thumbprint;
        bool gone = true;
        if (thumbprint != null)
        {
            gone &= Attempt(errors, @"remove the certificate from Cert:\CurrentUser\My", () =>
            {
                if (RemoveFromStore(StoreName.My, thumbprint))
                {
                    log.WriteLine(@"certificate removed from Cert:\CurrentUser\My");
                }
            });

            // Windows does not copy a certificate that is added this way into the intermediate certification
            // authorities; this only makes sure that nothing of it stays behind there either.
            gone &= Attempt(errors, @"remove the certificate from Cert:\CurrentUser\CA", () =>
            {
                if (RemoveFromStore(StoreName.CertificateAuthority, thumbprint))
                {
                    log.WriteLine(@"certificate removed from Cert:\CurrentUser\CA");
                }
            });
        }

        gone &= Attempt(errors, $"delete the private key \"{keyName}\"", () => DeleteKey(keyName, KeyStorageProvider));
        gone &= Attempt(errors, "check that the certificate and its private key are gone", () =>
        {
            if (KeyExists(keyName, KeyStorageProvider))
            {
                throw new SigningException("the private key still exists");
            }

            if (thumbprint != null && (IsInStore(StoreName.My, thumbprint) || IsInStore(StoreName.CertificateAuthority, thumbprint)))
            {
                throw new SigningException("the certificate is still in the store");
            }
        });

        if (!gone)
        {
            errors.WriteLine(
                $"ReleaseSigner: error: remove them by hand: the certificate {thumbprint ?? "(none made)"} in certmgr.msc (Personal, Certificates), "
                + $"and the key with: certutil -user -csp \"{KeyStorageProvider.Provider}\" -delkey \"{keyName}\"");
        }

        return gone;
    }

    /// <summary>
    /// Removes what runs that were killed before they finished left behind: certificates in Cert:\CurrentUser\My with
    /// a one-time friendly name and subject, with their private keys, and one-time keys whose certificate is gone.
    /// </summary>
    /// <exception cref="SigningException">A leftover could not be removed.</exception>
    public static void RemoveLeftovers(TextWriter log)
    {
        try
        {
            using (X509Store store = new(StoreName.My, StoreLocation.CurrentUser))
            {
                store.Open(OpenFlags.ReadWrite | OpenFlags.OpenExistingOnly);
                foreach (X509Certificate2 leftover in Take(store, IsOneTimeCertificate))
                {
                    using (leftover)
                    {
                        string description = $"\"{leftover.FriendlyName}\", thumbprint {leftover.Thumbprint}";
                        string key = DeletePrivateKeyOf(leftover);
                        store.Remove(leftover);
                        log.WriteLine($"removed a one-time certificate left by an earlier run: {description}, {key}");
                    }
                }
            }

            // A run killed between making its key and storing its certificate leaves a key without a certificate.
            foreach (string name in NativeMethods.UserKeyNames(KeyStorageProvider.Provider))
            {
                if (name.StartsWith(FriendlyNamePrefix + " ", StringComparison.Ordinal))
                {
                    DeleteKey(name, KeyStorageProvider);
                    log.WriteLine($"deleted a one-time private key left by an earlier run: \"{name}\"");
                }
            }
        }
        catch (Exception ex) when (ex is SigningException or CryptographicException or IOException or UnauthorizedAccessException)
        {
            throw new SigningException(
                $"could not remove what an earlier run left in the user's certificate or key store: {ex.Message} "
                + $"(remove the certificates whose friendly name starts with \"{FriendlyNamePrefix}\" in certmgr.msc, Personal, Certificates, and run again)",
                ex);
        }
    }

    /// <summary>Releases the certificate object; <see cref="Remove"/> is what deletes the certificate and its key.</summary>
    public void Dispose() => certificate?.Dispose();

    /// <summary>
    /// A random positive 16-byte serial number. A DER integer is signed and has no leading zero byte, so the first byte
    /// is kept from 0x40 to 0x7F: positive, and all 16 bytes count.
    /// </summary>
    private static byte[] NewSerialNumber()
    {
        byte[] serial = RandomNumberGenerator.GetBytes(16);
        serial[0] = (byte)(0x40 | (serial[0] & 0x3F));
        return serial;
    }

    /// <summary>Checks that the copy in Cert:\CurrentUser\My is linked to the one-time key, which is the key signtool will use.</summary>
    private void CheckStoredCopy(string thumbprint)
    {
        List<X509Certificate2> stored = Find(StoreName.My, thumbprint);
        try
        {
            if (stored.Count != 1)
            {
                throw new SigningException($@"the certificate is in Cert:\CurrentUser\My {stored.Count} times instead of once");
            }

            using RSA? storedKey = stored[0].GetRSAPrivateKey();
            CngKey? linked = (storedKey as RSACng)?.Key;
            if (linked == null || !string.Equals(linked.KeyName, keyName, StringComparison.Ordinal) || linked.ExportPolicy != CngExportPolicies.None)
            {
                throw new SigningException(@"the certificate in Cert:\CurrentUser\My is not linked to the one-time key");
            }
        }
        finally
        {
            stored.ForEach(copy => copy.Dispose());
        }
    }

    private static bool IsOneTimeCertificate(X509Certificate2 candidate) =>
        candidate.FriendlyName.StartsWith(FriendlyNamePrefix, StringComparison.Ordinal)
        && string.Equals(candidate.Subject, Subject, StringComparison.Ordinal);

    /// <summary>
    /// Deletes the private key a stored certificate points to, checks that it is gone and returns what it did, for the
    /// log. The certificate's key provider information says where the key is: a CNG key is deleted as
    /// RSACng.Key.Delete would, a CryptoAPI key container (the fallback) with CRYPT_DELETEKEYSET. GetRSAPrivateKey would
    /// not do for the latter: .NET opens a CryptoAPI key through CNG, and deleting that CNG view of it leaves the
    /// container in place. A key of the PC instead of the user is never one of this program's and is left alone.
    /// </summary>
    private static string DeletePrivateKeyOf(X509Certificate2 stored)
    {
        NativeMethods.KeyLocation? location = NativeMethods.GetKeyLocation(stored.Handle);
        if (location == null)
        {
            return "it had no private key";
        }

        if (location.IsMachineKey)
        {
            return $"its private key \"{location.Name}\" belongs to the PC, which this program never uses, and was left alone";
        }

        if (location.IsCng)
        {
            DeleteKey(location.Name, new CngProvider(location.Provider));
            return $"with its private key (CNG key \"{location.Name}\")";
        }

        NativeMethods.DeleteCapiKeyContainer(location.Name, location.Provider, location.ProviderType);
        return $"with its private key (CryptoAPI key container \"{location.Name}\")";
    }

    /// <summary>Deletes the user's CNG key <paramref name="name"/> when it exists, and checks that it is gone.</summary>
    private static void DeleteKey(string name, CngProvider provider)
    {
        if (KeyExists(name, provider))
        {
            using CngKey key = CngKey.Open(name, provider, CngKeyOpenOptions.Silent);
            key.Delete();
        }

        if (KeyExists(name, provider))
        {
            throw new SigningException($"the private key \"{name}\" still exists after it was deleted");
        }
    }

    private static bool KeyExists(string name, CngProvider provider) => CngKey.Exists(name, provider, CngKeyOpenOptions.Silent);

    /// <summary>Removes the certificate from one of the user's stores; false when it was not there.</summary>
    private static bool RemoveFromStore(StoreName storeName, string thumbprint)
    {
        using X509Store store = new(storeName, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
        List<X509Certificate2> found = Take(store, candidate => HasThumbprint(candidate, thumbprint));
        try
        {
            if (found.Count == 0)
            {
                return false;
            }

            // Opened for writing only when there is something to remove.
            store.Close();
            store.Open(OpenFlags.ReadWrite | OpenFlags.OpenExistingOnly);
            found.ForEach(store.Remove);
            return true;
        }
        finally
        {
            found.ForEach(copy => copy.Dispose());
        }
    }

    private static bool IsInStore(StoreName storeName, string thumbprint)
    {
        List<X509Certificate2> found = Find(storeName, thumbprint);
        found.ForEach(copy => copy.Dispose());
        return found.Count > 0;
    }

    /// <summary>The copies of the certificate in one of the user's stores; the caller disposes them.</summary>
    private static List<X509Certificate2> Find(StoreName storeName, string thumbprint)
    {
        using X509Store store = new(storeName, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
        return Take(store, candidate => HasThumbprint(candidate, thumbprint));
    }

    private static bool HasThumbprint(X509Certificate2 candidate, string thumbprint) =>
        string.Equals(candidate.Thumbprint, thumbprint, StringComparison.OrdinalIgnoreCase);

    /// <summary>The certificates of an open store that match; the others are disposed at once, the caller disposes these.</summary>
    private static List<X509Certificate2> Take(X509Store store, Func<X509Certificate2, bool> match)
    {
        List<X509Certificate2> taken = [];
        foreach (X509Certificate2 candidate in store.Certificates)
        {
            if (match(candidate))
            {
                taken.Add(candidate);
            }
            else
            {
                candidate.Dispose();
            }
        }

        return taken;
    }

    /// <summary>Runs one clean-up step; a failure is reported and makes the result false, and the next step still runs.</summary>
    private static bool Attempt(TextWriter errors, string what, Action step)
    {
        try
        {
            step();
            return true;
        }
        catch (Exception ex)
        {
            // Caught on purpose: one failed step must not stop the others from deleting what they can.
            errors.WriteLine($"ReleaseSigner: error: could not {what}: {ex.Message}");
            return false;
        }
    }
}
