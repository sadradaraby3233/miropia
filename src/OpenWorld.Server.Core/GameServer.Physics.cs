using OpenWorld.Physics;

namespace OpenWorld.Server;

/// <summary>
/// The Jolt physics bridge. The tile world stays the authority; Jolt
/// simulates the continuous things (thrown items now, falls and vehicles
/// next) against a collider set rebuilt from the live areas, so a door
/// that opened this tick is already true for the next throw.
/// </summary>
public sealed partial class GameServer : IDisposable
{
    private PhysicsWorld? _physics;
    private int _physicsVersion = -1;
    private bool _disposed;

    /// <summary>The server's one physics world, made on first use.</summary>
    public PhysicsWorld Physics
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _physics ??= new PhysicsWorld();
        }
    }

    // Finish pending player saves before tearing down native objects. The
    // dedicated host and the Android offline session each own their server.
    public void Dispose()
    {
        if (_disposed) return;
        try
        {
            foreach (ulong peer in _peers.Keys.ToArray()) OnDisconnect(peer);
        }
        finally
        {
            _disposed = true;
            _physics?.Dispose();
            _physics = null;
        }
    }

    /// <summary>People become colliders for the duration of a flight
    /// simulation, so a thrown or kicked thing bounces off them. The
    /// thrower is excluded: the ball starts in their hand.</summary>
    private void AddPersonColliders(ConnectedPlayer except)
    {
        Physics.ClearPersons();
        foreach (ConnectedPlayer q in _peers.Values)
            if (q.Playing && q != except) Physics.AddPersonCollider(q.X, q.Y, q.Z, q.Name);
        foreach (Npc n in Npcs.All)
            if (!n.CareHidden) Physics.AddPersonCollider(n.X, n.Y, n.Z, n.DisplayName, n.Animal?.Height ?? 1.7, n.Animal?.Radius ?? 0.25, n.Id);
    }

    private readonly HashSet<string> _personProxyKeys = new();

    /// <summary>People are solid to walkers: every playing player and
    /// every NPC keeps a capsule in the walking world, so a walker glances
    /// off or stops against them exactly like against walls. A walker's
    /// own proxy is ignored by their character in DriveCharacters; riders
    /// are left out because the bike is already their body.</summary>
    private void SyncPersonProxies()
    {
        var seen = new HashSet<string>();
        foreach (ConnectedPlayer q in _peers.Values)
        {
            if (!q.Playing || q.RidingKind.Length > 0) continue;
            string key = "p:" + q.PeerId;
            seen.Add(key);
            Physics.SetPersonProxy(key, q.X, q.Y, q.Z, q.Name, q.CharacterHandle);
        }
        foreach (Npc n in Npcs.All)
        {
            if (n.CareHidden) continue;
            string key = "n:" + n.Id;
            seen.Add(key);
            Physics.SetPersonProxy(key, n.X, n.Y, n.Z, n.DisplayName, npcId: n.Id, heightM: n.Animal?.Height ?? 1.7, radiusM: n.Animal?.Radius ?? 0.25);
        }
        foreach (string old in _personProxyKeys)
            if (!seen.Contains(old)) Physics.RemovePersonProxy(old);
        _personProxyKeys.Clear();
        _personProxyKeys.UnionWith(seen);
    }

    /// <summary>Rebuilds the collider world only when the structure
    /// version moved (doors, item solids, building), never per query.</summary>
    internal void EnsurePhysicsWorld()
    {
        if (World.StructureVersion == _physicsVersion) return;
        Physics.SetWorld(PhysicsSnapshotOf(World));
        _physicsVersion = World.StructureVersion;
    }

    /// <summary>Everything Jolt needs to know about the fixed world right
    /// now: active solid areas and platforms as boxes, plus the bounds.
    /// Occlusion-only data (surfaces, zones) is the tile world's own and
    /// does not cross over.</summary>
    public static StaticSnapshot PhysicsSnapshotOf(World world)
    {
        var boxes = new List<StaticBox>();
        foreach (WorldArea a in world.Areas)
        {
            if (!a.Active) continue;
            if (!a.Has(AreaFlags.Solid) && !a.Has(AreaFlags.Platform)) continue;
            boxes.Add(new StaticBox(a.MinX, a.MaxX, a.MinY, a.MaxY, a.MinZ, a.MaxZ, a.Name, a.Material, a.Surface));
        }
        return new StaticSnapshot(world.BoundX, world.BoundY, world.BoundZ, boxes, world.GeneralSurface);
    }
}
