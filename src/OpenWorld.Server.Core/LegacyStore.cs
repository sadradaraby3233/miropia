using System.Security.Cryptography;
using System.Text;

namespace OpenWorld.Server;

/// <summary>
/// One-time import of the old on-disk format (Phase 5 cut-over): the
/// previous engine's secure_store — AES-CBC, base64, reversed, with
/// "69" sprinkled every 7 characters. Steps 2–4 were always
/// obfuscation; only the AES did work. This decoder exists so an old
/// .plinfo opens ONCE in the new server and is immediately rewritten
/// in AES-256-GCM; nothing new is ever written in this format.
///
/// Honest limit: the inner AES framing (IV placement, key stretching)
/// belonged to the old runtime and is not documented in this repo, so
/// this tries the standard framings (SHA-256 key, IV prefix; raw key
/// bytes, zero IV) and reports failure rather than guessing silently.
/// If it cannot read a file, the account is untouched on disk.
/// </summary>
public static class LegacySecureStore
{
    private static string SprinkleOut(string text)
    {
        var result = new StringBuilder(text.Length);
        int i = 0, kept = 0;
        while (i < text.Length)
        {
            result.Append(text[i]);
            i++; kept++;
            if (kept % 7 == 0) i += 2; // positional skip, never pattern-matched
        }
        return result.ToString();
    }

    public static string Decode(string stored, string key)
    {
        if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(stored)) return "";
        try
        {
            string reversed = SprinkleOut(stored.Trim());
            char[] chars = reversed.ToCharArray();
            Array.Reverse(chars);
            byte[] cipher = Convert.FromBase64String(new string(chars));
            foreach (byte[] plain in TryDecrypts(cipher, key))
            {
                string text = Encoding.UTF8.GetString(plain);
                if (text.Contains('|')) return text; // account records are pipe-joined
            }
        }
        catch (Exception) { }
        return "";
    }

    private static IEnumerable<byte[]> TryDecrypts(byte[] cipher, string key)
    {
        var attempts = new List<(byte[] Key, byte[] Iv, byte[] Data)>();
        byte[] shaKey = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        if (cipher.Length > 16) attempts.Add((shaKey, cipher[..16], cipher[16..]));
        attempts.Add((shaKey, new byte[16], cipher));
        byte[] raw = Encoding.UTF8.GetBytes(key);
        if (raw.Length is 16 or 24 or 32)
        {
            if (cipher.Length > 16) attempts.Add((raw, cipher[..16], cipher[16..]));
            attempts.Add((raw, new byte[16], cipher));
        }
        foreach (var (k, iv, data) in attempts)
        {
            if (data.Length == 0 || data.Length % 16 != 0) continue;
            byte[]? plain = TryCbc(k, iv, data);
            if (plain is not null) yield return plain;
        }
    }

    private static byte[]? TryCbc(byte[] key, byte[] iv, byte[] data)
    {
        try
        {
            using var aes = Aes.Create();
            aes.Key = key; aes.IV = iv; aes.Mode = CipherMode.CBC; aes.Padding = PaddingMode.PKCS7;
            using var decryptor = aes.CreateDecryptor();
            return decryptor.TransformFinalBlock(data, 0, data.Length);
        }
        catch (CryptographicException) { return null; }
    }
}
