using System.Security.Cryptography.X509Certificates;
using static ReleaseSigner.NativeMethods;

namespace ReleaseSigner;

/// <summary>
/// Checks a signed file the way Windows checks a program before it starts it (WinVerifyTrust with the Authenticode
/// policy), and that the signature is the one-time certificate's.
/// </summary>
internal static class SignatureCheck
{
    /// <summary>
    /// Passes when <paramref name="file"/> is signed by the certificate with <paramref name="thumbprint"/> and
    /// WinVerifyTrust returns either 0 or CERT_E_UNTRUSTEDROOT; returns how the check came out, for the log.
    /// </summary>
    /// <remarks>
    /// CERT_E_UNTRUSTEDROOT is the expected result on the PC that builds setup: the one-time certificate is in no
    /// trusted root store there (setup adds it on the PCs it installs on). WinVerifyTrust gets to the root only after
    /// the file's hash and the signature itself checked out, so the file is intact and was signed with that
    /// certificate's key. Every other result (a changed file, a missing or broken signature, a wrong key usage) fails.
    /// </remarks>
    /// <exception cref="SigningException">The file does not pass.</exception>
    public static string Verify(string file, string thumbprint)
    {
        (int result, string? signer) = Check(file);
        if (result != 0 && result != CERT_E_UNTRUSTEDROOT)
        {
            throw new SigningException($"{file}: the signature check failed: {DescribeError(result)}");
        }

        if (signer == null)
        {
            throw new SigningException($"{file}: the signature check found no signer certificate");
        }

        if (!string.Equals(signer, thumbprint, StringComparison.OrdinalIgnoreCase))
        {
            throw new SigningException($"{file}: signed by the certificate {signer}, not by the one-time certificate {thumbprint}");
        }

        return result == 0
            ? "signed by the one-time certificate, file and signature intact, trusted on this PC"
            : "signed by the one-time certificate, file and signature intact; its root is not trusted on this PC, as expected";
    }

    /// <summary>
    /// The WinVerifyTrust result for <paramref name="file"/> (0, or an HRESULT such as CERT_E_UNTRUSTEDROOT) and the
    /// SHA-1 thumbprint of the certificate that signed it, or null when it has no signer.
    /// </summary>
    internal static unsafe (int Result, string? SignerThumbprint) Check(string file)
    {
        fixed (char* path = file)
        {
            WINTRUST_FILE_INFO fileInfo = new()
            {
                cbStruct = (uint)sizeof(WINTRUST_FILE_INFO),
                pcwszFilePath = path,
            };
            WINTRUST_DATA data = new()
            {
                cbStruct = (uint)sizeof(WINTRUST_DATA),
                dwUIChoice = WTD_UI_NONE,
                fdwRevocationChecks = WTD_REVOKE_NONE,
                dwUnionChoice = WTD_CHOICE_FILE,
                pFile = &fileInfo,
                // Keep the state after the check: the signer certificate is read from it below.
                dwStateAction = WTD_STATEACTION_VERIFY,
                // No revocation check and nothing fetched from the network: a self-signed certificate has nothing to
                // fetch, and the build stays offline.
                dwProvFlags = WTD_REVOCATION_CHECK_NONE | WTD_CACHE_ONLY_URL_RETRIEVAL,
            };
            Guid action = WINTRUST_ACTION_GENERIC_VERIFY_V2;
            int result = WinVerifyTrust(NoInteractiveUser, &action, &data);
            try
            {
                return (result, SignerThumbprint(data.hWVTStateData));
            }
            finally
            {
                data.dwStateAction = WTD_STATEACTION_CLOSE;
                _ = WinVerifyTrust(NoInteractiveUser, &action, &data);
            }
        }
    }

    /// <summary>The thumbprint of the first signer's own certificate in a WinVerifyTrust state, or null.</summary>
    private static unsafe string? SignerThumbprint(nint state)
    {
        nint provider = state != 0 ? WTHelperProvDataFromStateData(state) : 0;
        nint signer = provider != 0 ? WTHelperGetProvSignerFromChain(provider, 0, false, 0) : 0;
        CRYPT_PROVIDER_CERT* certificate = signer != 0 ? WTHelperGetProvCertFromChain(signer, 0) : null;
        if (certificate == null || certificate->pCert == 0)
        {
            return null;
        }

        // A copy of the certificate context, so it stays valid after the state is closed.
        using X509Certificate2 copy = new(certificate->pCert);
        return copy.Thumbprint;
    }
}
