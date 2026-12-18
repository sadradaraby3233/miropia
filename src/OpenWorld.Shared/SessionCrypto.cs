using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace OpenWorld.Shared;

/// <summary>
/// Encrypted session over the UDP transport.
///
/// Handshake: both sides generate an ephemeral P-256 ECDH key pair. The
/// client sends its public key and a random salt; the server answers with
/// its public key. HKDF-SHA256 (salt from the client, info string binding
/// this protocol version) derives separate AES-256 keys and nonce
/// prefixes per direction — a key used to encrypt is never used to
/// decrypt, and the keys die with the connection. Nothing long-term is
/// ever on the wire: account authentication remains the challenge-
/// response inside the encrypted channel, so a captured session yields
/// neither the password, nor the stored hash, nor a reusable proof.
///
/// Every packet after the handshake is AES-256-GCM with a nonce of
/// (4-byte direction prefix | 8-byte sequence), the sequence also sent
/// in the clear as the packet header so the receiver can build the
/// nonce and reject replays: a sliding 64-packet window, because
/// unreliable channels legitimately reorder and a strict counter would
/// drop honest snapshots. GCM's tag makes tampering a dropped packet,
/// never a decrypted one.
///
/// Why not DTLS: .NET has no DTLS stack in the box, and pulling one in
/// for a game protocol whose packets we already frame would replace
/// this small, auditable construction with a large unaudited one. This
/// is deliberately boring cryptography: ECDH + HKDF + AES-GCM, no
/// invented primitives.
/// </summary>
public sealed class SessionCrypto : IDisposable
{
    private readonly ECDiffieHellman _ecdh;
    private byte[] _sendKey = Array.Empty<byte>(), _receiveKey = Array.Empty<byte>();
    private byte[] _sendPrefix = Array.Empty<byte>(), _receivePrefix = Array.Empty<byte>();
    private long _sendSequence;
    private readonly ReplayWindow _replay = new();

    public SessionCrypto() => _ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);

    public byte[] PublicKeySpki => _ecdh.PublicKey.ExportSubjectPublicKeyInfo();

    public bool Established { get; private set; }

    /// <param name="isServer">Servers encrypt with the server-to-client
    /// key; the two sides must disagree about direction or both would
    /// encrypt with the same key and nonce space.</param>
    public void Establish(byte[] peerPublicKeySpki, byte[] salt, bool isServer)
    {
        using var peer = ECDiffieHellman.Create();
        peer.ImportSubjectPublicKeyInfo(peerPublicKeySpki, out _);
        byte[] secret = _ecdh.DeriveKeyMaterial(peer.PublicKey);
        byte[] material = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 72, salt,
                                         Encoding.UTF8.GetBytes("openworld-session-v1"));
        byte[] clientKey = material[..32], serverKey = material[32..64];
        byte[] clientPrefix = material[64..68], serverPrefix = material[68..72];
        (_sendKey, _receiveKey, _sendPrefix, _receivePrefix) = isServer
            ? (serverKey, clientKey, serverPrefix, clientPrefix)
            : (clientKey, serverKey, clientPrefix, serverPrefix);
        CryptographicOperations.ZeroMemory(secret);
        CryptographicOperations.ZeroMemory(material);
        Established = true;
    }

    /// <summary>sequence(8, clear) | nonce-tag-ciphertext. Null if the
    /// session is not established.</summary>
    public byte[]? Encrypt(ReadOnlySpan<byte> plain)
    {
        if (!Established) return null;
        long sequence = Interlocked.Increment(ref _sendSequence);
        Span<byte> nonce = stackalloc byte[12];
        _sendPrefix.CopyTo(nonce);
        BinaryPrimitives.WriteInt64LittleEndian(nonce[4..], sequence);
        byte[] cipher = new byte[plain.Length];
        byte[] tag = new byte[16];
        using (var gcm = new AesGcm(_sendKey, 16)) gcm.Encrypt(nonce, plain, cipher, tag);
        byte[] packet = new byte[8 + 16 + cipher.Length];
        BinaryPrimitives.WriteInt64LittleEndian(packet.AsSpan(0, 8), sequence);
        tag.CopyTo(packet, 8);
        cipher.CopyTo(packet, 24);
        return packet;
    }

    /// <summary>Plaintext, or null for a replay, a forgery, or garbage.</summary>
    public byte[]? Decrypt(ReadOnlySpan<byte> packet)
    {
        if (!Established || packet.Length < 24) return null;
        long sequence = BinaryPrimitives.ReadInt64LittleEndian(packet[..8]);
        if (!_replay.Accept(sequence)) return null;
        Span<byte> nonce = stackalloc byte[12];
        _receivePrefix.CopyTo(nonce);
        BinaryPrimitives.WriteInt64LittleEndian(nonce[4..], sequence);
        byte[] plain = new byte[packet.Length - 24];
        try
        {
            using var gcm = new AesGcm(_receiveKey, 16);
            gcm.Decrypt(nonce, packet[24..], packet.Slice(8, 16), plain);
            return plain;
        }
        catch (CryptographicException) { return null; }
    }

    public void Dispose()
    {
        _ecdh.Dispose();
        CryptographicOperations.ZeroMemory(_sendKey);
        CryptographicOperations.ZeroMemory(_receiveKey);
    }
}

/// <summary>Sliding replay window: the highest sequence seen and a
/// 64-bit map of the ones before it. Unreliable delivery reorders;
/// anything inside the window that arrives twice, and anything older
/// than the window, is a replay.</summary>
public sealed class ReplayWindow
{
    private long _highest;
    private ulong _seen;

    public bool Accept(long sequence)
    {
        if (sequence <= 0) return false;
        lock (this)
        {
            if (sequence > _highest)
            {
                long shift = sequence - _highest;
                _seen = shift >= 64 ? 0UL : _seen << (int)shift;
                _highest = sequence;
                _seen |= 1UL;
                return true;
            }
            long offset = _highest - sequence;
            if (offset >= 64) return false;
            ulong bit = 1UL << (int)offset;
            if ((_seen & bit) != 0) return false;
            _seen |= bit;
            return true;
        }
    }
}

