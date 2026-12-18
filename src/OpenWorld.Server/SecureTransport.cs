using System.Buffers.Binary;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using LiteNetLib;
using OpenWorld.Shared;

namespace OpenWorld.Server;

/// <summary>The LiteNetLib host: UDP with reliable-ordered control/event
/// channels and unreliable intent/snapshot channels — snapshots must
/// never queue behind a retransmit, which is the whole reason this is
/// UDP and not TCP. Ping stays at the network's floor: tick processing
/// is allocation-light, snapshots are 20 Hz, and crypto is one AES-GCM
/// pass per packet (hardware-accelerated on every supported CPU).</summary>
public sealed class LiteNetSecureServer : IDisposable
{
    private readonly NetManager _server;
    private readonly EventBasedNetListener _listener = new();
    private readonly Dictionary<NetPeer, SessionCrypto> _sessions = new();
    private readonly GameServer _game;

    public LiteNetSecureServer(GameServer game, ushort port, string connectionKey = "openworld", bool loopbackOnly = false)
    {
        _game = game;
        _server = new NetManager(_listener) { UnsyncedEvents = false };
        _listener.ConnectionRequestEvent += request => request.AcceptIfKey(connectionKey);
        _listener.PeerConnectedEvent += peer =>
        {
            _sessions[peer] = new SessionCrypto();
            _game.OnConnect((ulong)peer.Id);
        };
        _listener.PeerDisconnectedEvent += (peer, _) =>
        {
            _game.OnDisconnect((ulong)peer.Id);
            if (_sessions.Remove(peer, out SessionCrypto? crypto)) crypto.Dispose();
        };
        _listener.NetworkReceiveEvent += (peer, reader, channel, _) =>
        {
            byte[] data = reader.GetRemainingBytes();
            Handle(peer, data);
            reader.Recycle();
        };
        bool listening = loopbackOnly
            ? _server.Start(IPAddress.Loopback, IPAddress.IPv6Loopback, port)
            : _server.Start(port);
        if (!listening) throw new IOException($"Could not bind the OpenWorld UDP server to port {port}.");
        Port = _server.LocalPort;
    }

    public int Port { get; }

    private void Handle(NetPeer peer, byte[] data)
    {
        if (!_sessions.TryGetValue(peer, out SessionCrypto? crypto)) return;
        // Only an unestablished session can receive a handshake. The first
        // byte of ordinary packet framing is not a type tag once connected.
        if (!crypto.Established && data.Length > 1 && data[0] == 0)
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(Encoding.UTF8.GetString(data.AsSpan(1)));
                var root = doc.RootElement;
                byte[] clientKey = Convert.FromBase64String(root.GetProperty("pub").GetString() ?? "");
                byte[] salt = Convert.FromBase64String(root.GetProperty("salt").GetString() ?? "");
                crypto.Establish(clientKey, salt, isServer: true);
                string reply = Convert.ToBase64String(crypto.PublicKeySpki);
                peer.Send(new byte[] { 0 }.Concat(Encoding.UTF8.GetBytes(
                    $"{{\"pub\":\"{reply}\"}}")).ToArray(), DeliveryMethod.ReliableOrdered);
            }
            catch (Exception) { peer.Disconnect(); }
            return;
        }
        if (!crypto.Established) { peer.Disconnect(); return; }
        byte[]? plain = crypto.Decrypt(data);
        if (plain is null) return;
        _game.Receive((ulong)peer.Id, Encoding.UTF8.GetString(plain));
        FlushPeer(peer, crypto);
    }

    /// <summary>Move a peer's outbox onto the wire with the channel's
    /// reliability class. Called after every receive and every tick.</summary>
    public void FlushPeer(NetPeer peer, SessionCrypto crypto)
    {
        foreach (var (channel, json) in _game.Drain((ulong)peer.Id))
        {
            byte[]? sealedPacket = crypto.Encrypt(Encoding.UTF8.GetBytes(json));
            if (sealedPacket is null) continue;
            DeliveryMethod method = channel switch
            {
                Protocol.ChannelIntent => DeliveryMethod.Unreliable,
                Protocol.ChannelSnapshot => DeliveryMethod.Unreliable,
                _ => DeliveryMethod.ReliableOrdered
            };
            peer.Send(sealedPacket, method);
        }
    }

    public void FlushAll()
    {
        foreach (var (peer, crypto) in _sessions) FlushPeer(peer, crypto);
    }

    public void PollEvents(int timeoutMs = 15) => _server.PollEvents();

    public void Dispose()
    {
        _server.Stop();
        foreach (SessionCrypto crypto in _sessions.Values) crypto.Dispose();
    }
}
