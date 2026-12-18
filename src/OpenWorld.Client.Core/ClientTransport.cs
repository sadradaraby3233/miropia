using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LiteNetLib;
using OpenWorld.Server;
using OpenWorld.Shared;

namespace OpenWorld.Client;

/// <summary>One link to a world, however it is reached. The session code
/// above this interface does not know or care whether the server is
/// across the internet or in this process — that is the point: playing
/// alone is the same server, hosted locally, never a second game.</summary>
public interface IGameLink
{
    bool Ready { get; }
    void SendPacket(string json, byte channel = Protocol.ChannelControl);
    List<string> DrainIncoming();
    /// <summary>Advance the world/transport. Called every iteration,
    /// including while menus and forms are open.</summary>
    void Pump(int ticks);
    void Close();
}

public static class Packets
{
    public static string Make(string action, params (string Key, object? Value)[] fields)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("action", action);
            foreach (var (key, value) in fields)
            {
                switch (value)
                {
                    case null: writer.WriteNull(key); break;
                    case string s: writer.WriteString(key, s); break;
                    case bool b: writer.WriteBoolean(key, b); break;
                    case int i: writer.WriteNumber(key, i); break;
                    case double d: writer.WriteNumber(key, d); break;
                    default: writer.WriteString(key, value.ToString()); break;
                }
            }
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    public static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    public static double Num(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
    public static bool Has(JsonElement e, string name) => e.TryGetProperty(name, out _);
    public static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.True;
}

/// <summary>Client password maths. The password itself never leaves the
/// machine: registration sends a salt and sha256(salt|password); sign-in
/// proves knowledge of that hash against the server's nonce.</summary>
public static class ClientPasswords
{
    public static string Hash(string salt, string password) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(salt + password))).ToLowerInvariant();
    public static string Proof(string hash, string nonce) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(hash + "|" + nonce))).ToLowerInvariant();
    public static string NewSalt() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
}

/// <summary>The encrypted UDP link (LiteNetLib + the shared ECDH /
/// AES-256-GCM session). Handshake first, then hello: even the account
/// name crosses only inside the encrypted channel.</summary>
public sealed class NetGameLink : IGameLink, IDisposable
{
    private readonly NetManager _client;
    private readonly EventBasedNetListener _listener = new();
    private readonly SessionCrypto _crypto = new();
    private readonly Queue<string> _incoming = new();
    private NetPeer? _peer;
    private bool _established;

    public bool Ready => _established && _peer is { ConnectionState: ConnectionState.Connected };
    public string? Failure { get; private set; }

    public NetGameLink(string host, ushort port, string connectionKey = "openworld")
    {
        _client = new NetManager(_listener);
        _listener.PeerConnectedEvent += peer =>
        {
            _peer = peer;
            byte[] salt = RandomNumberGenerator.GetBytes(16);
            string hello = $"{{\"pub\":\"{Convert.ToBase64String(_crypto.PublicKeySpki)}\",\"salt\":\"{Convert.ToBase64String(salt)}\"}}";
            _pendingSalt = salt;
            peer.Send(new byte[] { 0 }.Concat(Encoding.UTF8.GetBytes(hello)).ToArray(), DeliveryMethod.ReliableOrdered);
        };
        _listener.PeerDisconnectedEvent += (_, info) => { Failure = "Disconnected: " + info.Reason; };
        _listener.NetworkReceiveEvent += (peer, reader, _, _) =>
        {
            byte[] data = reader.GetRemainingBytes();
            reader.Recycle();
            if (data.Length > 1 && data[0] == 0 && !_established)
            {
                try
                {
                    using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(data.AsSpan(1)));
                    byte[] serverKey = Convert.FromBase64String(doc.RootElement.GetProperty("pub").GetString() ?? "");
                    _crypto.Establish(serverKey, _pendingSalt!, isServer: false);
                    _established = true;
                }
                catch (Exception) { Failure = "The server's handshake could not be read."; }
                return;
            }
            byte[]? plain = _crypto.Decrypt(data);
            if (plain is not null) _incoming.Enqueue(Encoding.UTF8.GetString(plain));
        };
        _client.Start();
        _client.Connect(host, port, connectionKey);
    }

    private byte[]? _pendingSalt;

    public void SendPacket(string json, byte channel = Protocol.ChannelControl)
    {
        if (_peer is null || !_established) return;
        byte[]? sealedPacket = _crypto.Encrypt(Encoding.UTF8.GetBytes(json));
        if (sealedPacket is null) return;
        DeliveryMethod method = channel is Protocol.ChannelIntent or Protocol.ChannelSnapshot
            ? DeliveryMethod.Unreliable : DeliveryMethod.ReliableOrdered;
        _peer.Send(sealedPacket, method);
    }

    public List<string> DrainIncoming()
    {
        var list = new List<string>();
        while (_incoming.Count > 0) list.Add(_incoming.Dequeue());
        return list;
    }

    public void Pump(int ticks) => _client.PollEvents();
    public void Close() { _client.Stop(); _crypto.Dispose(); }
    public void Dispose() => Close();
}

/// <summary>Playing alone: the real GameServer, in this process, driven
/// directly. Identical rules, identical saves shape — no offline fork.</summary>
public sealed class LoopbackLink : IGameLink
{
    private readonly GameServer _game;
    private readonly Queue<string> _incoming = new();
    private readonly ulong Peer;

    public LoopbackLink(GameServer game, ulong peer = 1)
    {
        _game = game;
        Peer = peer;
        _game.OnConnect(Peer, isLocalConnection: true);
    }

    public bool Ready => true;

    public void SendPacket(string json, byte channel = Protocol.ChannelControl)
    {
        _game.Receive(Peer, json);
        Collect();
    }

    private void Collect()
    {
        foreach (var (_, json) in _game.Drain(Peer)) _incoming.Enqueue(json);
    }

    public List<string> DrainIncoming()
    {
        var list = new List<string>();
        while (_incoming.Count > 0) list.Add(_incoming.Dequeue());
        return list;
    }

    public void Pump(int ticks)
    {
        if (ticks > 0) _game.Poll(ticks);
        Collect();
    }

    public void Close() => _game.OnDisconnect(Peer);
}
