using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Windows.Security.Credentials;

namespace FluentInk.UI.Services;

/// <summary>
/// Securely stores BYOK AI provider API keys using Windows Credential Locker (PasswordVault),
/// with automatic Windows DPAPI (CurrentUser scope) fallback in %LocalAppData%\FluentInk\vault\
/// when PasswordVault is unavailable in unpackaged development environments.
/// Keys are NEVER written to .fink files, settings.json, ai-config.json, or crash.log.
/// </summary>
public sealed class AiKeyVault
{
    public const string VaultResource = "FluentInk.AI.ApiKey";

    private static readonly byte[] DpapiEntropy = Encoding.UTF8.GetBytes("FluentInk.AI.ApiKey.DPAPI.v1");
    private readonly string _fallbackDirectory;
    private readonly bool _preferFallbackOnly;

    public bool IsUsingFallbackVault { get; private set; }

    public AiKeyVault(string? fallbackDirectory = null, bool preferFallbackOnly = false)
    {
        _fallbackDirectory = string.IsNullOrWhiteSpace(fallbackDirectory)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FluentInk",
                "vault"
            )
            : fallbackDirectory;
        _preferFallbackOnly = preferFallbackOnly;
    }

    public void SaveKey(string profileId, string secret)
    {
        var keyId = NormalizeProfileId(profileId);
        var trimmed = secret?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmed))
        {
            DeleteKey(keyId);
            return;
        }

        if (!_preferFallbackOnly && TrySaveToPasswordVault(keyId, trimmed))
        {
            IsUsingFallbackVault = false;
            DeleteFallbackFile(keyId);
            return;
        }

        IsUsingFallbackVault = true;
        SaveToDpapiFallback(keyId, trimmed);
    }

    public string? GetKey(string profileId)
    {
        var keyId = NormalizeProfileId(profileId);
        if (!_preferFallbackOnly && TryGetFromPasswordVault(keyId, out var vaultSecret))
        {
            IsUsingFallbackVault = false;
            return vaultSecret;
        }

        var fallback = TryGetFromDpapiFallback(keyId);
        if (!string.IsNullOrEmpty(fallback))
        {
            IsUsingFallbackVault = true;
            return fallback;
        }
        return null;
    }

    public bool HasKey(string profileId) => !string.IsNullOrEmpty(GetKey(profileId));

    public void DeleteKey(string profileId)
    {
        var keyId = NormalizeProfileId(profileId);
        if (!_preferFallbackOnly)
            TryDeleteFromPasswordVault(keyId);
        DeleteFallbackFile(keyId);
    }

    private static string NormalizeProfileId(string profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId))
            throw new ArgumentException("Profile ID cannot be empty.", nameof(profileId));
        return profileId.Trim();
    }

    private static bool TrySaveToPasswordVault(string keyId, string secret)
    {
        try
        {
            var vault = new PasswordVault();
            try
            {
                var existing = vault.Retrieve(VaultResource, keyId);
                if (existing != null)
                    vault.Remove(existing);
            }
            catch
            {
            }
            vault.Add(new PasswordCredential(VaultResource, keyId, secret));
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryGetFromPasswordVault(string keyId, out string? secret)
    {
        try
        {
            var vault = new PasswordVault();
            var cred = vault.Retrieve(VaultResource, keyId);
            cred.RetrievePassword();
            if (!string.IsNullOrEmpty(cred.Password))
            {
                secret = cred.Password;
                return true;
            }
        }
        catch
        {
        }
        secret = null;
        return false;
    }

    private static void TryDeleteFromPasswordVault(string keyId)
    {
        try
        {
            var vault = new PasswordVault();
            var existing = vault.Retrieve(VaultResource, keyId);
            if (existing != null)
                vault.Remove(existing);
        }
        catch
        {
        }
    }

    private string FallbackFilePath(string keyId)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(keyId))).ToLowerInvariant();
        return Path.Combine(_fallbackDirectory, hash + ".dpapi");
    }

    private void SaveToDpapiFallback(string keyId, string secret)
    {
        Directory.CreateDirectory(_fallbackDirectory);
        var path = FallbackFilePath(keyId);
        byte[] plain = Encoding.UTF8.GetBytes(secret);
        try
        {
            byte[] encrypted = ProtectCurrentUser(plain, DpapiEntropy);
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    fs.Write(encrypted, 0, encrypted.Length);
                    fs.Flush(true);
                }
                File.Move(temp, path, overwrite: true);
            }
            finally
            {
                if (File.Exists(temp))
                    File.Delete(temp);
            }
        }
        finally
        {
            Array.Clear(plain, 0, plain.Length);
        }
    }

    private string? TryGetFromDpapiFallback(string keyId)
    {
        var path = FallbackFilePath(keyId);
        if (!File.Exists(path))
            return null;
        try
        {
            byte[] encrypted = File.ReadAllBytes(path);
            if (encrypted.Length == 0)
                return null;
            byte[] plain = UnprotectCurrentUser(encrypted, DpapiEntropy);
            try
            {
                return Encoding.UTF8.GetString(plain);
            }
            finally
            {
                Array.Clear(plain, 0, plain.Length);
            }
        }
        catch
        {
            return null;
        }
    }

    private void DeleteFallbackFile(string keyId)
    {
        try
        {
            var path = FallbackFilePath(keyId);
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
        }
    }

    // Native Windows DPAPI (CurrentUser scope, zero extra NuGet packages)
    private const int CryptProtectUiForbidden = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int CbData;
        public nint PbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref DataBlob pDataIn,
        string? szDataDescr,
        ref DataBlob pOptionalEntropy,
        nint pvReserved,
        nint pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut
    );

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DataBlob pDataIn,
        nint ppszDataDescr,
        ref DataBlob pOptionalEntropy,
        nint pvReserved,
        nint pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut
    );

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint LocalFree(nint hMem);

    private static byte[] ProtectCurrentUser(byte[] plainBytes, byte[] entropyBytes)
    {
        var inHandle = GCHandle.Alloc(plainBytes, GCHandleType.Pinned);
        var entHandle = GCHandle.Alloc(entropyBytes, GCHandleType.Pinned);
        DataBlob outBlob = default;
        try
        {
            var inBlob = new DataBlob { CbData = plainBytes.Length, PbData = inHandle.AddrOfPinnedObject() };
            var entBlob = new DataBlob { CbData = entropyBytes.Length, PbData = entHandle.AddrOfPinnedObject() };
            if (!CryptProtectData(ref inBlob, VaultResource, ref entBlob, nint.Zero, nint.Zero, CryptProtectUiForbidden, out outBlob))
                throw new CryptographicException(Marshal.GetLastWin32Error());
            var output = new byte[outBlob.CbData];
            Marshal.Copy(outBlob.PbData, output, 0, outBlob.CbData);
            return output;
        }
        finally
        {
            if (outBlob.PbData != nint.Zero)
                LocalFree(outBlob.PbData);
            entHandle.Free();
            inHandle.Free();
        }
    }

    private static byte[] UnprotectCurrentUser(byte[] encryptedBytes, byte[] entropyBytes)
    {
        var inHandle = GCHandle.Alloc(encryptedBytes, GCHandleType.Pinned);
        var entHandle = GCHandle.Alloc(entropyBytes, GCHandleType.Pinned);
        DataBlob outBlob = default;
        try
        {
            var inBlob = new DataBlob { CbData = encryptedBytes.Length, PbData = inHandle.AddrOfPinnedObject() };
            var entBlob = new DataBlob { CbData = entropyBytes.Length, PbData = entHandle.AddrOfPinnedObject() };
            if (!CryptUnprotectData(ref inBlob, nint.Zero, ref entBlob, nint.Zero, nint.Zero, CryptProtectUiForbidden, out outBlob))
                throw new CryptographicException(Marshal.GetLastWin32Error());
            var output = new byte[outBlob.CbData];
            Marshal.Copy(outBlob.PbData, output, 0, outBlob.CbData);
            return output;
        }
        finally
        {
            if (outBlob.PbData != nint.Zero)
                LocalFree(outBlob.PbData);
            entHandle.Free();
            inHandle.Free();
        }
    }
}
