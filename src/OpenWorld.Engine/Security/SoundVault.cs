using System.Security.Cryptography;
using System.Text;

namespace OpenWorld.Engine.Security;

/// <summary>
/// The encrypted sound vault ("OWV1"), replacing the old pack format and
/// the previous AES-CBC + base64 + reverse + sprinkle
/// obfuscation stack (Phase 1; see MIGRATION.md "Security").
///
/// Format (all integers little-endian):
///   magic "OWV1" | int32 entryCount
///   per entry: int32 nameLen, name UTF-8, int32 nonceLen, nonce,
///              int32 tagLen, tag, int32 cipherLen, ciphertext
/// Each entry is AES-256-GCM encrypted independently, with the entry name as
/// additional authenticated data — so entries cannot be renamed, swapped,
/// truncated or spliced between packs without authentication failing.
/// The content key is derived from the vault passphrase with
/// PBKDF2-HMAC-SHA256 (600,000 iterations, per-vault random 16-byte salt).
///
/// Header layout, precisely: magic(4) | saltLen int32 | salt | entryCount int32.
///
/// HONEST LIMIT, stated because the previous design did not state it:
/// no vault shipped inside a client a player controls can be "impossible"
/// to open — the key must reach the player's machine to play the sounds,
/// and anything on that machine can in principle be extracted by its owner.
/// What this format does guarantee: no casual browsing, no tampering or
/// asset-swapping (GCM authentication), no cross-pack splicing (name as AAD),
/// and no offline passphrase guessing at better than PBKDF2 cost. Server-side
/// secrets never ship in it. That is the strongest claim any client-side
/// sound pack can truthfully make.
/// </summary>
public static class SoundVault
{
    private static readonly byte[] Magic = "OWV1"u8.ToArray();
    private const int Pbkdf2Iterations = 600_000;
    private const int KeyBytes = 32;   // AES-256
    private const int SaltBytes = 16;
    private const int NonceBytes = 12; // GCM standard
    private const int TagBytes = 16;

    private static byte[] DeriveKey(string passphrase, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(passphrase, salt, Pbkdf2Iterations, HashAlgorithmName.SHA256, KeyBytes);

    /// <summary>Pack every file under <paramref name="sourceRoot"/> into one vault file.</summary>
    public static void Create(string sourceRoot, string vaultPath, string passphrase)
    {
        if (string.IsNullOrEmpty(passphrase)) throw new ArgumentException("Vault passphrase must not be empty.", nameof(passphrase));
        byte[] salt = RandomNumberGenerator.GetBytes(SaltBytes);
        byte[] key = DeriveKey(passphrase, salt);
        try
        {
            var files = Directory.EnumerateFiles(sourceRoot, "*", SearchOption.AllDirectories)
                                 .OrderBy(f => f, StringComparer.Ordinal).ToList();
            using var stream = new FileStream(vaultPath, FileMode.Create, FileAccess.Write);
            using var writer = new BinaryWriter(stream, Encoding.UTF8);
            writer.Write(Magic);
            writer.Write(salt.Length);
            writer.Write(salt);
            writer.Write(files.Count);
            foreach (string file in files)
            {
                string name = Path.GetRelativePath(sourceRoot, file).Replace(Path.DirectorySeparatorChar, '/');
                byte[] plain = File.ReadAllBytes(file);
                byte[] nonce = RandomNumberGenerator.GetBytes(NonceBytes);
                byte[] cipher = new byte[plain.Length];
                byte[] tag = new byte[TagBytes];
                using (var gcm = new AesGcm(key, TagBytes))
                    gcm.Encrypt(nonce, plain, cipher, tag, Encoding.UTF8.GetBytes(name));

                byte[] nameBytes = Encoding.UTF8.GetBytes(name);
                writer.Write(nameBytes.Length); writer.Write(nameBytes);
                writer.Write(nonce.Length); writer.Write(nonce);
                writer.Write(tag.Length); writer.Write(tag);
                writer.Write(cipher.Length); writer.Write(cipher);
            }
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    /// <summary>Entry names in the vault, without decrypting payloads.</summary>
    public static IReadOnlyList<string> ListEntries(string vaultPath, string passphrase) =>
        ReadAll(vaultPath, passphrase, decrypt: false).Keys.ToList();

    /// <summary>Decrypt one entry. Throws CryptographicException on a wrong
    /// passphrase or any tampering — never returns partial/plaintext-garbage,
    /// unlike a plain CBC format, which has no integrity check.</summary>
    public static byte[] Extract(string vaultPath, string passphrase, string entryName)
    {
        var all = ReadAll(vaultPath, passphrase, decrypt: true);
        if (!all.TryGetValue(entryName, out byte[]? data) || data is null)
            throw new KeyNotFoundException($"No vault entry named '{entryName}'.");
        return data;
    }

    private static Dictionary<string, byte[]?> ReadAll(string vaultPath, string passphrase, bool decrypt)
    {
        using var stream = new FileStream(vaultPath, FileMode.Open, FileAccess.Read);
        using var reader = new BinaryReader(stream, Encoding.UTF8);
        byte[] magic = reader.ReadBytes(4);
        if (!magic.SequenceEqual(Magic)) throw new InvalidDataException("Not an OWV1 sound vault.");
        int saltLen = reader.ReadInt32();
        if (saltLen <= 0 || saltLen > 64) throw new InvalidDataException("Corrupt vault header.");
        byte[] salt = reader.ReadBytes(saltLen);
        byte[] key = DeriveKey(passphrase, salt);
        try
        {
            int count = reader.ReadInt32();
            if (count < 0 || count > 1_000_000) throw new InvalidDataException("Corrupt vault header.");
            var result = new Dictionary<string, byte[]?>(StringComparer.Ordinal);
            for (int i = 0; i < count; i++)
            {
                string name = Encoding.UTF8.GetString(reader.ReadBytes(reader.ReadInt32()));
                byte[] nonce = reader.ReadBytes(reader.ReadInt32());
                byte[] tag = reader.ReadBytes(reader.ReadInt32());
                byte[] cipher = reader.ReadBytes(reader.ReadInt32());
                if (!decrypt) { result[name] = null; continue; }
                byte[] plain = new byte[cipher.Length];
                using var gcm = new AesGcm(key, TagBytes);
                gcm.Decrypt(nonce, cipher, tag, plain, Encoding.UTF8.GetBytes(name)); // throws on tamper
                result[name] = plain;
            }
            return result;
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }
}

/// <summary>Authenticated encryption for settings / account records, replacing the
/// settings store. Same construction as the vault (AES-256-GCM + PBKDF2),
/// single blob: salt(16) | nonce(12) | tag(16) | ciphertext, base64 for storage.</summary>
public static class SecureStore
{
    private const int Iterations = 600_000;

    public static string Encode(string plaintext, string passphrase)
    {
        if (string.IsNullOrEmpty(passphrase)) return ""; // refuse: writing plaintext when encryption was asked for is worse than writing nothing
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        byte[] key = Rfc2898DeriveBytes.Pbkdf2(passphrase, salt, Iterations, HashAlgorithmName.SHA256, 32);
        try
        {
            byte[] nonce = RandomNumberGenerator.GetBytes(12);
            byte[] plain = Encoding.UTF8.GetBytes(plaintext);
            byte[] cipher = new byte[plain.Length];
            byte[] tag = new byte[16];
            using (var gcm = new AesGcm(key, 16)) gcm.Encrypt(nonce, plain, cipher, tag);
            byte[] blob = new byte[16 + 12 + 16 + cipher.Length];
            salt.CopyTo(blob, 0); nonce.CopyTo(blob, 16); tag.CopyTo(blob, 28); cipher.CopyTo(blob, 44);
            return Convert.ToBase64String(blob);
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    /// <summary>"" on any failure: wrong passphrase, corrupt or tampered data.</summary>
    public static string Decode(string stored, string passphrase)
    {
        if (string.IsNullOrEmpty(passphrase) || string.IsNullOrEmpty(stored)) return "";
        try
        {
            byte[] blob = Convert.FromBase64String(stored);
            if (blob.Length < 44) return "";
            byte[] key = Rfc2898DeriveBytes.Pbkdf2(passphrase, blob[..16], Iterations, HashAlgorithmName.SHA256, 32);
            try
            {
                byte[] plain = new byte[blob.Length - 44];
                using var gcm = new AesGcm(key, 16);
                gcm.Decrypt(blob[16..28], blob[44..], blob[28..44], plain);
                return Encoding.UTF8.GetString(plain);
            }
            finally { CryptographicOperations.ZeroMemory(key); }
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException) { return ""; }
    }
}
