using System.Runtime.InteropServices;

// Every DLL called here is a Windows system DLL: never look for one anywhere else, such as the current folder.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace ReleaseSigner;

/// <summary>
/// Win32 declarations, as in WinTrust.h, wincrypt.h and ncrypt.h of the Windows SDK 10.0.26100: WinVerifyTrust, which
/// checks an Authenticode signature the way Windows does before it starts a program; the key provider information of
/// a stored certificate and the deletion of CryptoAPI key containers, for the leftovers of crashed runs; and the CNG
/// key enumeration that finds keys of crashed runs without a certificate.
/// </summary>
internal static unsafe partial class NativeMethods
{
    internal const uint WTD_UI_NONE = 2;
    internal const uint WTD_REVOKE_NONE = 0;
    internal const uint WTD_CHOICE_FILE = 1;
    internal const uint WTD_STATEACTION_VERIFY = 1;
    internal const uint WTD_STATEACTION_CLOSE = 2;
    internal const uint WTD_REVOCATION_CHECK_NONE = 0x00000010;
    internal const uint WTD_CACHE_ONLY_URL_RETRIEVAL = 0x00001000;

    /// <summary>A certificate chain processed, but terminated in a root certificate which is not trusted by the trust provider.</summary>
    internal const int CERT_E_UNTRUSTEDROOT = unchecked((int)0x800B0109);

    internal const uint NCRYPT_SILENT_FLAG = 0x00000040;
    internal const int NTE_NO_MORE_ITEMS = unchecked((int)0x8009002A);

    internal const uint CERT_KEY_PROV_INFO_PROP_ID = 2;
    internal const uint CRYPT_DELETEKEYSET = 0x00000010;
    internal const uint CRYPT_MACHINE_KEYSET = 0x00000020;
    internal const uint CRYPT_SILENT = 0x00000040;

    /// <summary>The certificate has no such property (here: it points to no private key).</summary>
    internal const int CRYPT_E_NOT_FOUND = unchecked((int)0x80092004);

    /// <summary>The CryptoAPI key container does not exist.</summary>
    internal const int NTE_BAD_KEYSET = unchecked((int)0x80090016);

    /// <summary>WINTRUST_ACTION_GENERIC_VERIFY_V2: the Authenticode policy, the one "signtool verify /pa" applies.</summary>
    internal static readonly Guid WINTRUST_ACTION_GENERIC_VERIFY_V2 = new(0x00AAC56B, 0xCD44, 0x11D0, 0x8C, 0xC2, 0x00, 0xC0, 0x4F, 0xC2, 0x95, 0xEE);

    /// <summary>INVALID_HANDLE_VALUE as the window for WinVerifyTrust: there is no interactive user, so nothing may be shown.</summary>
    internal static readonly nint NoInteractiveUser = -1;

    [StructLayout(LayoutKind.Sequential)]
    internal struct WINTRUST_FILE_INFO
    {
        public uint cbStruct;
        public char* pcwszFilePath;
        public nint hFile;
        public Guid* pgKnownSubject;
    }

    /// <summary>WINTRUST_DATA with the members of Windows 8 and later (pSignatureSettings).</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct WINTRUST_DATA
    {
        public uint cbStruct;
        public nint pPolicyCallbackData;
        public nint pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public WINTRUST_FILE_INFO* pFile;
        public uint dwStateAction;
        public nint hWVTStateData;
        public char* pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public nint pSignatureSettings;
    }

    /// <summary>The first two members of CRYPT_PROVIDER_CERT; it is only ever read through a pointer that WinTrust returns.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct CRYPT_PROVIDER_CERT
    {
        public uint cbStruct;
        public nint pCert;
    }

    /// <summary>Where a stored certificate's private key is: a CNG key (dwProvType 0) or a CryptoAPI key container.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct CRYPT_KEY_PROV_INFO
    {
        public char* pwszContainerName;
        public char* pwszProvName;
        public uint dwProvType;
        public uint dwFlags;
        public uint cProvParam;
        public nint rgProvParam;
        public uint dwKeySpec;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct NCryptKeyName
    {
        public char* pszName;
        public char* pszAlgid;
        public uint dwLegacyKeySpec;
        public uint dwFlags;
    }

    [LibraryImport("wintrust.dll")]
    internal static partial int WinVerifyTrust(nint hwnd, Guid* pgActionID, WINTRUST_DATA* pWVTData);

    [LibraryImport("wintrust.dll")]
    internal static partial nint WTHelperProvDataFromStateData(nint hStateData);

    [LibraryImport("wintrust.dll")]
    internal static partial nint WTHelperGetProvSignerFromChain(nint pProvData, uint idxSigner, [MarshalAs(UnmanagedType.Bool)] bool fCounterSigner, uint idxCounterSigner);

    [LibraryImport("wintrust.dll")]
    internal static partial CRYPT_PROVIDER_CERT* WTHelperGetProvCertFromChain(nint pSgnr, uint idxCert);

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CertGetCertificateContextProperty(nint pCertContext, uint dwPropId, void* pvData, ref uint pcbData);

    [LibraryImport("advapi32.dll", EntryPoint = "CryptAcquireContextW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CryptAcquireContext(out nint phProv, string szContainer, string szProvider, uint dwProvType, uint dwFlags);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CryptReleaseContext(nint hProv, uint dwFlags);

    [LibraryImport("ncrypt.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int NCryptOpenStorageProvider(out nint phProvider, string pszProviderName, uint dwFlags);

    [LibraryImport("ncrypt.dll")]
    internal static partial int NCryptEnumKeys(nint hProvider, char* pszScope, NCryptKeyName** ppKeyName, void** ppEnumState, uint dwFlags);

    [LibraryImport("ncrypt.dll")]
    internal static partial int NCryptFreeBuffer(void* pvInput);

    [LibraryImport("ncrypt.dll")]
    internal static partial int NCryptFreeObject(nint hObject);

    /// <summary>The names of the current user's keys (not the machine's) in a CNG key storage provider.</summary>
    /// <exception cref="SigningException">The provider could not be opened or enumerated.</exception>
    internal static List<string> UserKeyNames(string provider)
    {
        int status = NCryptOpenStorageProvider(out nint handle, provider, 0);
        if (status != 0)
        {
            throw new SigningException($"the key storage provider \"{provider}\" could not be opened: {DescribeError(status)}");
        }

        List<string> names = [];
        void* state = null;
        try
        {
            while (true)
            {
                NCryptKeyName* key = null;
                status = NCryptEnumKeys(handle, null, &key, &state, NCRYPT_SILENT_FLAG);
                if (status == NTE_NO_MORE_ITEMS)
                {
                    return names;
                }

                if (status != 0)
                {
                    throw new SigningException($"the keys of \"{provider}\" could not be listed: {DescribeError(status)}");
                }

                try
                {
                    names.Add(new string(key->pszName));
                }
                finally
                {
                    _ = NCryptFreeBuffer(key);
                }
            }
        }
        finally
        {
            if (state != null)
            {
                _ = NCryptFreeBuffer(state);
            }

            _ = NCryptFreeObject(handle);
        }
    }

    /// <summary>
    /// Where the private key of a certificate is stored (its CERT_KEY_PROV_INFO_PROP_ID), or null when the certificate
    /// points to no stored key.
    /// </summary>
    /// <param name="certificateContext">The certificate's CERT_CONTEXT (X509Certificate2.Handle), valid during the call.</param>
    /// <exception cref="SigningException">The property could not be read.</exception>
    internal static KeyLocation? GetKeyLocation(nint certificateContext)
    {
        uint size = 0;
        if (!CertGetCertificateContextProperty(certificateContext, CERT_KEY_PROV_INFO_PROP_ID, null, ref size))
        {
            int error = Marshal.GetLastPInvokeError();
            return error == CRYPT_E_NOT_FOUND
                ? null
                : throw new SigningException($"the key provider information of a certificate could not be read: {DescribeError(error)}");
        }

        // A byte array is aligned for the pointers in the structure; the strings they point to follow it in the same buffer.
        byte[] buffer = new byte[size];
        fixed (byte* data = buffer)
        {
            if (!CertGetCertificateContextProperty(certificateContext, CERT_KEY_PROV_INFO_PROP_ID, data, ref size))
            {
                throw new SigningException($"the key provider information of a certificate could not be read: {DescribeError(Marshal.GetLastPInvokeError())}");
            }

            CRYPT_KEY_PROV_INFO* info = (CRYPT_KEY_PROV_INFO*)data;
            return new KeyLocation(
                info->pwszContainerName != null ? new string(info->pwszContainerName) : "",
                info->pwszProvName != null ? new string(info->pwszProvName) : "",
                info->dwProvType,
                (info->dwFlags & CRYPT_MACHINE_KEYSET) != 0);
        }
    }

    /// <summary>True when the current user's CryptoAPI key container exists.</summary>
    /// <exception cref="SigningException">The container could not be checked.</exception>
    internal static bool CapiKeyContainerExists(string container, string provider, uint providerType)
    {
        if (CryptAcquireContext(out nint handle, container, provider, providerType, CRYPT_SILENT))
        {
            _ = CryptReleaseContext(handle, 0);
            return true;
        }

        int error = Marshal.GetLastPInvokeError();
        return error == NTE_BAD_KEYSET
            ? false
            : throw new SigningException($"the CryptoAPI key container \"{container}\" could not be checked: {DescribeError(error)}");
    }

    /// <summary>Deletes the current user's CryptoAPI key container when it exists, and checks that it is gone.</summary>
    /// <exception cref="SigningException">The container could not be deleted.</exception>
    internal static void DeleteCapiKeyContainer(string container, string provider, uint providerType)
    {
        if (!CapiKeyContainerExists(container, provider, providerType))
        {
            return;
        }

        // With CRYPT_DELETEKEYSET nothing is opened: the handle it returns is undefined and must not be released.
        if (!CryptAcquireContext(out _, container, provider, providerType, CRYPT_DELETEKEYSET | CRYPT_SILENT))
        {
            throw new SigningException($"the CryptoAPI key container \"{container}\" could not be deleted: {DescribeError(Marshal.GetLastPInvokeError())}");
        }

        if (CapiKeyContainerExists(container, provider, providerType))
        {
            throw new SigningException($"the CryptoAPI key container \"{container}\" still exists after it was deleted");
        }
    }

    /// <summary>An HRESULT or Win32 error code with the system's text for it, for example "0x800B0109 (A certificate chain ...)".</summary>
    internal static string DescribeError(int code) => $"0x{code:X8} ({Marshal.GetPInvokeErrorMessage(code)})";

    /// <summary>Where a certificate's private key is stored, as its CRYPT_KEY_PROV_INFO says.</summary>
    /// <param name="Name">The CNG key name or the CryptoAPI key container name.</param>
    /// <param name="Provider">The CNG key storage provider or the CryptoAPI provider.</param>
    /// <param name="ProviderType">0 for a CNG key, otherwise the CryptoAPI provider type (such as 24, PROV_RSA_AES).</param>
    /// <param name="IsMachineKey">True for a key of the PC instead of the user (CRYPT_MACHINE_KEYSET).</param>
    internal sealed record KeyLocation(string Name, string Provider, uint ProviderType, bool IsMachineKey)
    {
        /// <summary>True for a CNG key, false for a CryptoAPI key container.</summary>
        public bool IsCng => ProviderType == 0;
    }
}
