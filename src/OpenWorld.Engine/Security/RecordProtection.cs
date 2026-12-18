namespace OpenWorld.Engine.Security;

/// <summary>A scoped protector for saved records. Implementations keep their
/// key material private and return an empty string if a record cannot be used.</summary>
public interface IRecordProtection
{
    string Encode(string plaintext);
    string Decode(string stored);
}

/// <summary>The existing desktop/server password-based envelope.</summary>
public sealed class PassphraseRecordProtection(string passphrase) : IRecordProtection
{
    public string Encode(string plaintext) => SecureStore.Encode(plaintext, passphrase);
    public string Decode(string stored) => SecureStore.Decode(stored, passphrase);
}
