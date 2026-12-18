using Android.Security.Keystore;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;
using OpenWorld.Engine.Security;
using CryptographicOperations = System.Security.Cryptography.CryptographicOperations;
using System.Text;

namespace OpenWorld.AndroidApp;

/// <summary>Android-local records use non-exportable AES keys. The Android
/// record format is explicitly versioned, and not a desktop passphrase file.</summary>
internal sealed class AndroidRecordProtection : IRecordProtection, IDisposable
{
    private const string Marker = "miropia-android-v1:";
    private const int NonceSize = 12, TagSize = 16;
    private readonly IKey _key;
    private readonly byte[] _aad;

    internal AndroidRecordProtection(string scope, bool hasRecords)
    {
        string alias = "game.miropia.client." + scope;
        _aad = Encoding.UTF8.GetBytes(Marker + scope);
        using var store = KeyStore.GetInstance("AndroidKeyStore")!;
        store.Load(null);
        if (store.ContainsAlias(alias))
        {
            _key = store.GetKey(alias, null) ?? throw new IOException("The Android save key could not be opened.");
            return;
        }
        if (hasRecords) throw new IOException("The Android save key is missing. Existing records were kept.");
        using var generator = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, "AndroidKeyStore")!;
        using var spec = new KeyGenParameterSpec.Builder(alias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt)
            .SetKeySize(256)!.SetBlockModes(KeyProperties.BlockModeGcm)!
            .SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)!.SetRandomizedEncryptionRequired(true)!.Build();
        generator.Init(spec);
        _key = generator.GenerateKey() ?? throw new IOException("Android could not create a protected save key.");
    }

    public string Encode(string plaintext)
    {
        byte[] content = Encoding.UTF8.GetBytes(plaintext);
        try
        {
            using var cipher = Cipher.GetInstance("AES/GCM/NoPadding")!;
            cipher.Init(CipherMode.EncryptMode, _key);
            cipher.UpdateAAD(_aad);
            byte[] ciphertext = cipher.DoFinal(content)!;
            byte[] nonce = cipher.GetIV()!;
            if (nonce.Length != NonceSize || ciphertext.Length != content.Length + TagSize) return "";
            var output = new byte[nonce.Length + ciphertext.Length];
            nonce.CopyTo(output, 0);
            ciphertext.CopyTo(output, nonce.Length);
            return Marker + Convert.ToBase64String(output);
        }
        catch (Exception ex) when (ex is GeneralSecurityException or Java.Security.ProviderException) { return ""; }
        finally { CryptographicOperations.ZeroMemory(content); }
    }

    public string Decode(string stored)
    {
        if (!stored.StartsWith(Marker, StringComparison.Ordinal)) return "";
        try
        {
            byte[] input = Convert.FromBase64String(stored[Marker.Length..]);
            if (input.Length < NonceSize + TagSize) return "";
            using var parameters = new GCMParameterSpec(TagSize * 8, input[..NonceSize]);
            using var cipher = Cipher.GetInstance("AES/GCM/NoPadding")!;
            cipher.Init(CipherMode.DecryptMode, _key, parameters);
            cipher.UpdateAAD(_aad);
            byte[] clear = cipher.DoFinal(input, NonceSize, input.Length - NonceSize)!;
            try { return Encoding.UTF8.GetString(clear); }
            finally { CryptographicOperations.ZeroMemory(clear); }
        }
        catch (Exception ex) when (ex is FormatException or GeneralSecurityException or Java.Security.ProviderException) { return ""; }
    }

    public void Dispose() => _key.Dispose();
}
