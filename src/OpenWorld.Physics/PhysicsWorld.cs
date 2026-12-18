using System.Numerics;
using JoltPhysicsSharp;

namespace OpenWorld.Physics;

/// <summary>One static collider box, in whole 50 cm game units, tile
/// spans inclusive: x covers [MinX, MaxX], z is up. Material and Name
/// are the game's own, carried so impact reports can name what was hit.</summary>
public readonly record struct StaticBox(int MinX, int MaxX, int MinY, int MaxY, int MinZ, int MaxZ,
                                        string Name, string Material, string Surface = "");

/// <summary>Everything Jolt needs to know about the world's fixed
/// geometry. Bounds are the game's InsideBounds values (0 = unbounded).</summary>
public sealed record StaticSnapshot(int BoundX, int BoundY, int BoundZ, IReadOnlyList<StaticBox> Boxes,
                                    string GeneralSurface = "concrete");

/// <summary>One audible impact during a throw, in game units. Speed is
/// the body's speed just before the contact step, in m/s. Material is
/// the struck static collider's game material ("" for plain ground).</summary>
/// <summary>One audible/physical contact. Speed is the moving body's speed
/// just before the contact step, in m/s; the normal (game axes: X east,
/// Y north, Z up) points away from the struck surface, so the closing
/// severity is the velocity component along it.</summary>
public readonly record struct Impact(double X, double Y, double Z, double Speed, double TimeSeconds, string Name, string Material,
                                     double NX = 0, double NY = 0, double NZ = 1, string NpcId = "", double ClosingSpeed = 0);

public readonly record struct ThrowOutcome(int X, int Y, int Z, double PeakZ, double FlightSeconds,
                                           bool Settled, IReadOnlyList<Impact> Impacts);

/// <summary>A ridden body's live state, game axes (X east, Y north,
/// Z up, metres/second). Z is the body's underside — feet height.</summary>
public readonly record struct VehicleState(double X, double Y, double Z,
                                           double VX, double VY, double VZ, bool OnGround);

/// <summary>Where an airborne body first meets the ground, and how
/// long the fall took. A fall ends at first ground contact: people do
/// not bounce or slide to a stop.</summary>
public readonly record struct FallOutcome(int X, int Y, int Z, double FlightSeconds, double LandingSpeed);

/// <summary>A contact a walking character made this tick, in game
/// axes. Name/Material/TopZ describe the struck thing; the normal
/// points from it toward the walker.</summary>
public readonly record struct CharacterContact(string Name, string Material, int TopZ,
                                               double NX, double NY, double NZ, ulong LooseId = 0);

public readonly record struct CharacterState(double X, double Y, double Z, bool Grounded,
                                             IReadOnlyList<CharacterContact> Contacts, double VZ = 0);

/// <summary>Everything one 60 Hz tick of the persistent world
/// produced: vehicle contacts keyed by vehicle handle (speed on each
/// impact is the body's speed before the step), and character states
/// keyed by character handle, with the tick's contacts resolved to
/// the world's own names and materials.</summary>
public readonly record struct StepResult(List<(int Handle, Impact Impact)> VehicleHits,
                                         Dictionary<int, CharacterState> Characters);

/// <summary>
/// The Jolt-backed physics world. Game coordinates are whole 50 cm units
/// with Z up; Jolt works in metres with Y up, so every crossing converts
/// (game x -> jolt x, game y -> jolt z, game z -> jolt y, x 0.5). The
/// game keeps its tile authority: simulation is continuous inside, and
/// answers come back as whole tiles.
///
/// Determinism: one worker thread and Jolt's deterministic-simulation
/// flag, so the same throw from the same snapshot lands the same way.
/// </summary>
public sealed partial class PhysicsWorld : IDisposable
{
    public const double UnitMetres = 0.5;
    private const float Dt = 1.0f / 60.0f;
    private const int MaxFlightSteps = 60 * 30;

    private static int s_initCount;
    private static readonly object s_initLock = new();

    private static readonly ObjectLayer LayerStatic = new(0);
    private static readonly ObjectLayer LayerMoving = new(1);
    private static readonly ObjectLayer LayerPerson = new(2);
    private static readonly ObjectLayer LayerWalker = new(3);
    private static readonly ObjectLayer LayerNpc = new(4);
    private static readonly ObjectLayer LayerVehicle = new(5);
    private static readonly ObjectLayer LayerLoose = new(6);

    private readonly PhysicsSystem _system;
    private readonly JobSystemThreadPool _jobs;
    private readonly List<(BodyID Id, string Name, string Material)> _statics = new();
    private readonly Dictionary<BodyID, (string Name, string Material, string Surface, int TopZ)> _staticById = new();
    private readonly Dictionary<BodyID, string> _npcIds = new();
    private readonly List<PendingContact> _contacts = new();
    private bool _disposed;

    private readonly record struct PendingContact(BodyID Moving, BodyID Other, double GX, double GY, double GZ,
                                                  double NX, double NY, double NZ);

    public PhysicsWorld()
    {
        lock (s_initLock)
        {
            if (s_initCount++ == 0 && !Foundation.Init(doublePrecision: false))
                throw new InvalidOperationException("Jolt Foundation.Init failed");
        }

        const int layerCount = 7;
        var pairFilter = new ObjectLayerPairFilterTable(layerCount);
        pairFilter.EnableCollision(LayerStatic, LayerMoving);
        pairFilter.EnableCollision(LayerMoving, LayerMoving);
        pairFilter.EnableCollision(LayerWalker, LayerStatic);
        pairFilter.EnableCollision(LayerWalker, LayerMoving);
        pairFilter.EnableCollision(LayerWalker, LayerPerson);
        pairFilter.EnableCollision(LayerWalker, LayerNpc);
        pairFilter.EnableCollision(LayerWalker, LayerVehicle);
        pairFilter.EnableCollision(LayerVehicle, LayerStatic);
        pairFilter.EnableCollision(LayerVehicle, LayerVehicle);
        pairFilter.EnableCollision(LayerVehicle, LayerNpc);
        pairFilter.EnableCollision(LayerLoose, LayerStatic);
        pairFilter.EnableCollision(LayerLoose, LayerVehicle);
        pairFilter.EnableCollision(LayerLoose, LayerWalker);
        pairFilter.EnableCollision(LayerLoose, LayerNpc);
        pairFilter.EnableCollision(LayerLoose, LayerPerson);
        pairFilter.EnableCollision(LayerLoose, LayerLoose);
        var bpInterface = new BroadPhaseLayerInterfaceTable(layerCount, layerCount);
        bpInterface.MapObjectToBroadPhaseLayer(LayerStatic, new BroadPhaseLayer(0));
        bpInterface.MapObjectToBroadPhaseLayer(LayerMoving, new BroadPhaseLayer(1));
        bpInterface.MapObjectToBroadPhaseLayer(LayerPerson, new BroadPhaseLayer(2));
        bpInterface.MapObjectToBroadPhaseLayer(LayerWalker, new BroadPhaseLayer(3));
        bpInterface.MapObjectToBroadPhaseLayer(LayerNpc, new BroadPhaseLayer(4));
        bpInterface.MapObjectToBroadPhaseLayer(LayerVehicle, new BroadPhaseLayer(5));
        bpInterface.MapObjectToBroadPhaseLayer(LayerLoose, new BroadPhaseLayer(6));
        var bpFilter = new ObjectVsBroadPhaseLayerFilterTable(bpInterface, layerCount, pairFilter, layerCount);

        _system = new PhysicsSystem(new PhysicsSystemSettings
        {
            MaxBodies = 8192,
            MaxBodyPairs = 8192,
            MaxContactConstraints = 4096,
            NumBodyMutexes = 0,
            ObjectLayerPairFilter = pairFilter,
            BroadPhaseLayerInterface = bpInterface,
            ObjectVsBroadPhaseLayerFilter = bpFilter,
        });
        _system.Gravity = new Vector3(0, -9.81f, 0);
        PhysicsSettings physicsSettings = _system.Settings;
        physicsSettings.DeterministicSimulation = true;
        _system.Settings = physicsSettings;
        _system.OnContactAdded += ContactAdded;
        _system.OnContactPersisted += ContactPersisted;

        var config = new JobSystemThreadPoolConfig
        {
            maxJobs = Foundation.MaxPhysicsJobs,
            maxBarriers = Foundation.MaxPhysicsBarriers,
            numThreads = 1,
        };
        _jobs = new JobSystemThreadPool(config);
    }

    // Impact positions arrive on the physics thread during Update; the
    // throw loop drains them after each step.
    private void ContactAdded(PhysicsSystem system, in Body body1, in Body body2,
                              in ContactManifold manifold, ref ContactSettings settings)
    {
        BodyID moving = default; BodyID other = default; bool found = false;
        if (_staticById.ContainsKey(body2.ID)) { moving = body1.ID; other = body2.ID; found = true; }
        else if (_staticById.ContainsKey(body1.ID)) { moving = body2.ID; other = body1.ID; found = true; }
        if (!found || manifold.PointCount == 0) return;
        if (_staticById.TryGetValue(other, out var struck))
        {
            (double restitutionScale, double frictionScale) = SurfaceResponse(struck.Surface);
            settings.CombinedRestitution *= (float)restitutionScale;
            settings.CombinedFriction *= (float)frictionScale;
        }
        Vector3 pt = manifold.GetWorldSpaceContactPointOn1(0);
        Vector3 n = manifold.WorldSpaceNormal;
        // Flip so the normal points from the static surface toward the mover.
        if (body2.ID == other && moving == body1.ID) { n = -n; }
        RecordContact(moving, other,
            pt.X / UnitMetres, pt.Z / UnitMetres, pt.Y / UnitMetres,
            n.X, n.Z, n.Y);
    }

    private void RecordContact(BodyID moving, BodyID other, double gx, double gy, double gz,
                               double nx, double ny, double nz)
    {
        lock (_contacts)
            _contacts.Add(new PendingContact(moving, other, gx, gy, gz, nx, ny, nz));
    }

    // Persisted contacts are not impacts (grinding along a wall is not a
    // new crash), but they say who is standing on what.
    private readonly List<PendingContact> _persisted = new();

    private void ContactPersisted(PhysicsSystem system, in Body body1, in Body body2,
                                  in ContactManifold manifold, ref ContactSettings settings)
    {
        BodyID moving, other;
        if (_staticById.ContainsKey(body2.ID)) { moving = body1.ID; other = body2.ID; }
        else if (_staticById.ContainsKey(body1.ID)) { moving = body2.ID; other = body1.ID; }
        else return;
        Vector3 n = manifold.WorldSpaceNormal;
        if (body2.ID == other) n = -n;
        lock (_persisted)
            _persisted.Add(new PendingContact(moving, other, 0, 0, 0, n.X, n.Z, n.Y));
    }

    /// <summary>Rebuilds the fixed geometry. Cheap enough to call before
    /// every simulation, so doors, picked-up items and fresh building are
    /// never stale: the snapshot is the truth, not a diff.</summary>
    public void SetWorld(StaticSnapshot snapshot)
    {
        ClearPersons();
        BodyInterface bi = _system.BodyInterface;
        foreach ((BodyID id, _, _) in _statics)
        {
            BodyID rid = id;
            bi.RemoveAndDestroyBody(rid);
            _staticById.Remove(id);
        }
        _statics.Clear();

        // Ground: bare earth is tile z = 0; feet on tile z rest at (z + 1)
        // half-metres, so the ground collider's top sits at 0.5 m.
        double groundHalf = (Math.Max(Math.Max(snapshot.BoundX, snapshot.BoundY), 1000) + 40) * UnitMetres;
        AddStaticBox(new Vector3(0, -0.5f, 0), new Vector3((float)groundHalf, 1.0f, (float)groundHalf),
                     "the ground", "", snapshot.GeneralSurface);

        foreach (StaticBox b in snapshot.Boxes)
        {
            var center = new Vector3(
                (float)((b.MinX + b.MaxX + 1) * 0.5 * UnitMetres),
                (float)((b.MinZ + b.MaxZ + 1) * 0.5 * UnitMetres),
                (float)((b.MinY + b.MaxY + 1) * 0.5 * UnitMetres));
            var half = new Vector3(
                (float)((b.MaxX - b.MinX + 1) * 0.5 * UnitMetres),
                (float)((b.MaxZ - b.MinZ + 1) * 0.5 * UnitMetres),
                (float)((b.MaxY - b.MinY + 1) * 0.5 * UnitMetres));
            AddStaticBox(center, half, b.Name, b.Material, b.Surface, b.MaxZ);
        }

        // World-edge walls so nothing leaves the map the game says is final.
        double wallTop = (snapshot.BoundZ > 0 ? snapshot.BoundZ + 2 : 40) * UnitMetres;
        if (snapshot.BoundX > 0)
        {
            double edge = (snapshot.BoundX + 1) * UnitMetres;
            double span = (snapshot.BoundY > 0 ? snapshot.BoundY + 2 : 1000) * UnitMetres;
            AddStaticBox(new Vector3((float)(edge + 0.25), (float)wallTop / 2, 0),
                         new Vector3(0.25f, (float)wallTop / 2, (float)(span + 0.5)), "the edge of the world", "standard");
            AddStaticBox(new Vector3((float)(-edge - 0.25), (float)wallTop / 2, 0),
                         new Vector3(0.25f, (float)wallTop / 2, (float)(span + 0.5)), "the edge of the world", "standard");
        }
        if (snapshot.BoundY > 0)
        {
            double edge = (snapshot.BoundY + 1) * UnitMetres;
            double span = (snapshot.BoundX > 0 ? snapshot.BoundX + 2 : 1000) * UnitMetres;
            AddStaticBox(new Vector3(0, (float)wallTop / 2, (float)(edge + 0.25)),
                         new Vector3((float)(span + 0.5), (float)wallTop / 2, 0.25f), "the edge of the world", "standard");
            AddStaticBox(new Vector3(0, (float)wallTop / 2, (float)(-edge - 0.25)),
                         new Vector3((float)(span + 0.5), (float)wallTop / 2, 0.25f), "the edge of the world", "standard");
        }

        _system.OptimizeBroadPhase();
    }

    // What the ground does to bounce and roll, by surface name. First
    // pass, tuned by ear through the tests: soft ground kills rebound
    // and grabs; hard floors keep both.
    private static readonly (double Restitution, double Friction) SurfaceDefault = (1.0, 1.0);
    // Rolling drag per second while running along that surface: rolling
    // barely spends friction, so grass vs concrete is stated directly.
    private static double SurfaceRollDrag(string surface) =>
        surface.ToLowerInvariant() switch
        {
            "grass" or "lawn" or "shortgrass" or "weed" or "leaves" or "thickforrest" => 1.6,
            "dirt" or "soil" or "mud" or "clay" => 1.3,
            "sand" or "deepsand" => 2.0,
            "carpet" or "cloth" => 1.2,
            "gravel" => 0.8,
            "wood" or "plank" or "deck" or "unstableplank" => 0.45,
            _ => 0.35,
        };
    private static (double Restitution, double Friction) SurfaceResponse(string surface) =>
        surface.ToLowerInvariant() switch
        {
            "grass" or "lawn" or "shortgrass" or "weed" or "leaves" or "thickforrest" => (0.35, 1.6),
            "dirt" or "soil" or "mud" or "clay" => (0.4, 1.5),
            "sand" or "deepsand" => (0.3, 1.8),
            "carpet" or "cloth" => (0.5, 1.4),
            "wood" or "plank" or "deck" or "unstableplank" => (0.85, 1.1),
            "gravel" => (0.6, 1.3),
            _ => SurfaceDefault, // concrete, stone, marble, metal, linoleum, glass
        };

    private void AddStaticBox(Vector3 center, Vector3 half, string name, string material, string surface = "", int topZ = 0)
    {
        var shape = new BoxShape(half, Foundation.DefaultConvexRadius);
        using var settings = new BodyCreationSettings(shape, center, Quaternion.Identity, MotionType.Static, LayerStatic);
        BodyID id = _system.BodyInterface.CreateAndAddBody(settings, Activation.DontActivate);
        _statics.Add((id, name, material));
        _staticById[id] = (name, material, surface, topZ);
    }

    /// <summary>
    /// Simulates one thrown item and returns where it comes to rest, as a
    /// game tile. Start is the thrower's tile; the item leaves a hand held
    /// 1.5 m above the feet, at (vx, up, vz) m/s in game axes. Radius in
    /// metres. Impacts above MinImpactSpeed are reported for audio.
    /// </summary>
    public ThrowOutcome Throw(int startX, int startY, int startZ,
                              double vx, double vy, double vz,
                              double massKg, double radiusM,
                              double restitution = 0.25, double friction = 0.7,
                              double minImpactSpeed = 1.0, double launchHeightM = 1.5)
    {
        // Tile centre horizontally; a throw leaves the hand 1.5 m above
        // the feet (whose height is (z + 1) half-metres), a kick leaves
        // the ground at ball height.
        var start = new Vector3((float)((startX + 0.5) * UnitMetres),
                                (float)((startZ + 1) * UnitMetres + launchHeightM),
                                (float)((startY + 0.5) * UnitMetres));

        var shape = new SphereShape((float)Math.Clamp(radiusM, 0.05, 0.45));
        using var settings = new BodyCreationSettings(shape, start, Quaternion.Identity, MotionType.Dynamic, LayerMoving)
        {
            Friction = (float)friction,
            Restitution = (float)restitution,
            LinearDamping = 0.1f,
            // Rigid bodies have no rolling resistance: a bare sphere would
            // roll to the edge of the world. Angular damping stands in for
            // the grass, carpet and give that real ground has.
            AngularDamping = 3.0f,
            // Real mass, shape-computed inertia: a heavy thing flies and
            // turns like a heavy thing, not like a rescaled light one.
            OverrideMassProperties = OverrideMassProperties.CalculateInertia,
        };
        var mass = new MassProperties { Mass = (float)Math.Max(0.05, massKg) };
        settings.MassPropertiesOverride = mass;
        settings.LinearVelocity = new Vector3((float)vx, (float)vy, (float)vz);

        BodyID id = _system.BodyInterface.CreateAndAddBody(settings, Activation.Activate);
        SuspendVehicles(); // the private flight loop must not advance ridden bodies
        SuspendLooseBodies();
        var impacts = new List<Impact>();
        double peakZ = start.Y / UnitMetres;
        double speedBefore = Math.Sqrt(vx * vx + vy * vy + vz * vz);
        int steps = 0; bool settled = false; int stillSteps = 0;

        try
        {
            for (steps = 0; steps < MaxFlightSteps; steps++)
            {
                lock (_contacts) _contacts.Clear();
                lock (_persisted) _persisted.Clear();
                Vector3 vel = _system.BodyInterface.GetLinearVelocity(id);
                speedBefore = vel.Length();
                // Come to rest: truly still for half a second, even if the
                // sleeper has not claimed the body yet.
                stillSteps = speedBefore < 0.12f ? stillSteps + 1 : 0;
                if (stillSteps >= 30) { settled = true; break; }
                PhysicsUpdateError err = _system.Update(Dt, 1, _jobs);
                if (err != PhysicsUpdateError.None) break;

                List<PendingContact> mine;
                lock (_contacts) { mine = new List<PendingContact>(_contacts); }
                foreach (PendingContact c in mine)
                {
                    if (c.Moving != id || speedBefore < minImpactSpeed) continue;
                    (string name, string material) = _staticById.TryGetValue(c.Other, out var s) ? (s.Name, s.Material) : ("", "");
                    double closing = Math.Max(0.0, -(vel.X * c.NX + vel.Z * c.NY + vel.Y * c.NZ));
                    impacts.Add(new Impact(c.GX, c.GY, c.GZ, speedBefore, steps / 60.0, name, material, c.NX, c.NY, c.NZ,
                        _npcIds.GetValueOrDefault(c.Other, ""), closing));
                }

                Vector3 pos = _system.BodyInterface.GetPosition(id);
                peakZ = Math.Max(peakZ, pos.Y / UnitMetres);
                // Rolling drag: what the ground under the body takes back.
                List<PendingContact> stayed;
                lock (_persisted) { stayed = new List<PendingContact>(_persisted); }
                double rollDrag = 0;
                foreach (PendingContact c in stayed)
                {
                    if (c.Moving != id || c.NZ <= 0.7) continue;
                    string surf = _staticById.TryGetValue(c.Other, out var s2) ? s2.Surface : "";
                    rollDrag = Math.Max(rollDrag, SurfaceRollDrag(surf));
                }
                if (rollDrag > 0)
                {
                    Vector3 v2 = _system.BodyInterface.GetLinearVelocity(id);
                    float keep = (float)Math.Max(0.0, 1.0 - rollDrag / 60.0);
                    _system.BodyInterface.SetLinearVelocity(id, new Vector3(v2.X * keep, v2.Y, v2.Z * keep));
                }
                if (!_system.BodyInterface.IsActive(id)) { settled = true; break; }
            }
        }
        finally
        {
            Vector3 end = _system.BodyInterface.GetPosition(id);
            BodyID rid = id;
            _system.BodyInterface.RemoveAndDestroyBody(rid);
            ResumeVehicles();
            ResumeLooseBodies();
            double bottom = end.Y - shape.Radius;
            int tz = (int)Math.Round(bottom / UnitMetres) - 1;
            int tx = (int)Math.Floor(end.X / UnitMetres);
            int ty = (int)Math.Floor(end.Z / UnitMetres);
            _last = new ThrowOutcome(tx, ty, Math.Max(0, tz), peakZ, steps / 60.0, settled, impacts);
        }
        return _last;
    }

    private sealed class PassAllBodyFilter : BodyFilter
    {
        protected override bool ShouldCollide(BodyID bodyID) => true;
        protected override bool ShouldCollideLocked(Body body) => true;
    }
    private sealed class ExceptOneBodyFilter : BodyFilter
    {
        public BodyID Excluded = new();
        protected override bool ShouldCollide(BodyID bodyID) => bodyID != Excluded;
        protected override bool ShouldCollideLocked(Body body) => !EqualityComparer<BodyID>.Default.Equals(body.ID, Excluded);
    }
    private sealed class PassAllShapeFilter : ShapeFilter { }

    /// <summary>Design probe for the character question: walks a person-
    /// sized capsule from a tile centre in a cardinal direction for a
    /// number of tiles and reports where it stopped, in game units. This
    /// is how we learn where a continuous body would disagree with the
    /// tile world (door widths, corners) before any movement changes.</summary>
    public (double X, double Y, double Z, bool Grounded) ProbeWalk(int tileX, int tileY, int tileZ,
        double dirX, double dirY, int tiles)
    {
        var shape = new CapsuleShape(0.6f, 0.24f);
        var settings = new CharacterVirtualSettings
        {
            Shape = shape,
            Mass = 70f,
            MaxSlopeAngle = MathF.PI / 4,
            MaxStrength = 100f,
            CharacterPadding = 0.01f,
            PenetrationRecoverySpeed = 1.0f,
            PredictiveContactDistance = 0.05f,
            SupportingVolume = new Plane(Vector3.UnitY, -0.24f),
        };
        var start = new Vector3((float)((tileX + 0.5) * UnitMetres),
                                (float)((tileZ + 1) * UnitMetres + 0.85),
                                (float)((tileY + 0.5) * UnitMetres));
        var character = new CharacterVirtual(settings, start, Quaternion.Identity, 0, _system);
        var layer = LayerMoving;
        var bodyFilter = new PassAllBodyFilter();
        var shapeFilter = new PassAllShapeFilter();
        var vel = new Vector3((float)(dirX * 2.0), -0.5f, (float)(dirY * 2.0));
        int steps = Math.Max(1, (int)(tiles * UnitMetres / 2.0 * 60));
        for (int i = 0; i < steps; i++)
        {
            character.LinearVelocity = vel;
            character.Update(Dt, layer, _system, bodyFilter, shapeFilter);
        }
        Vector3 pos = character.Position;
        bool grounded = false;
        foreach (var contact in character.GetActiveContacts())
            if (contact.SurfaceNormal.Y > 0.7f) { grounded = true; break; }
        ((IDisposable)character).Dispose();
        return (pos.X / UnitMetres, pos.Z / UnitMetres, (pos.Y - 0.85) / UnitMetres, grounded);
    }

    // ---------- persistent characters (continuous walking) ----------

    private const float CharacterRadius = 0.24f; // fits a one-tile doorway
    private const float CharacterHalfHeight = 0.6f; // capsule cylinder half-height; ~1.7 m overall
    private const float CharacterCentreAboveFeet = CharacterHalfHeight + CharacterRadius;
    private readonly Dictionary<int, CharacterVirtual> _characters = new();
    private int _nextCharacter = 1;

    public bool CharacterExists(int handle) => _characters.ContainsKey(handle);

    /// <summary>Adds a walker standing on the given tile. Continuous
    /// inside; the game still reads tiles off the position.</summary>
    public int AddCharacter(int tileX, int tileY, int tileZ)
    {
        var shape = new CapsuleShape(CharacterHalfHeight, CharacterRadius);
        var settings = new CharacterVirtualSettings
        {
            Shape = shape,
            Mass = 70f,
            MaxSlopeAngle = MathF.PI / 4,
            MaxStrength = 100f,
            CharacterPadding = 0.01f,
            PenetrationRecoverySpeed = 1.0f,
            PredictiveContactDistance = 0.05f,
            SupportingVolume = new Plane(Vector3.UnitY, -CharacterRadius),
        };
        var start = new Vector3((float)((tileX + 0.5) * UnitMetres),
                                (float)((tileZ + 1) * UnitMetres + CharacterCentreAboveFeet),
                                (float)((tileY + 0.5) * UnitMetres));
        var character = new CharacterVirtual(settings, start, Quaternion.Identity, 0, _system);
        int handle = _nextCharacter++;
        _characters[handle] = character;
        return handle;
    }

    public void RemoveCharacter(int handle)
    {
        if (!_characters.Remove(handle, out CharacterVirtual? ch)) return;
        _characterIgnore.Remove(handle);
        _characterDrive.Remove(handle);
        _characterFallSpeed.Remove(handle);
        _jumpingCharacters.Remove(handle);
        ((IDisposable)ch).Dispose();
    }

    private readonly Dictionary<int, (float VX, float VY)> _characterDrive = new();
    private readonly Dictionary<int, float> _characterFallSpeed = new();
    private readonly HashSet<int> _jumpingCharacters = new();
    private static readonly ExtendedUpdateSettings JumpUpdateSettings = new();

    public void LaunchCharacter(int handle, float up)
    {
        if (!_characters.ContainsKey(handle)) return;
        _jumpingCharacters.Add(handle);
        _characterFallSpeed[handle] = up;
    }

    public void EndCharacterJump(int handle) => _jumpingCharacters.Remove(handle);

    private static readonly ExtendedUpdateSettings CharacterUpdateSettings = new()
    {
        // Half-metre steps and platforms are ordinary ground in this world.
        StickToFloorStepDown = new Vector3(0, -0.55f, 0),
        WalkStairsStepUp = new Vector3(0, 0.55f, 0),
    };

    /// <summary>Where the walker should head this tick, m/s in game axes.
    /// The vertical is the simulation's: gravity, floors, steps.</summary>
    public void DriveCharacter(int handle, double vx, double vy)
    {
        if (_characters.ContainsKey(handle)) _characterDrive[handle] = ((float)vx, (float)vy);
    }

    private CharacterState ReadCharacter(CharacterVirtual ch, IReadOnlyList<CharacterContact> contacts)
    {
        Vector3 pos = ch.Position;
        bool grounded = false;
        foreach (var c in ch.GetActiveContacts())
            if (c.SurfaceNormal.Y > 0.7f) { grounded = true; break; }
        return new CharacterState(pos.X / UnitMetres, pos.Z / UnitMetres,
            (pos.Y - CharacterCentreAboveFeet) / UnitMetres, grounded, contacts);
    }

    // ---------- temporary person colliders (for flight sims) ----------

    private readonly List<BodyID> _persons = new();

    /// <summary>Adds a person as an upright capsule for the next flight
    /// simulations, so a thrown or kicked thing bounces off people instead
    /// of passing through. Reported in impacts with Material "person" and
    /// the given name. Remove all with ClearPersons.</summary>
    public void AddPersonCollider(int tileX, int tileY, int tileZ, string name, double heightM = 1.7, double radiusM = 0.25, string npcId = "")
    {
        float r = (float)radiusM;
        float feet = (float)((tileZ + 1) * UnitMetres);
        float half = (float)Math.Max(0.05, heightM / 2 - radiusM);
        var shape = new CapsuleShape(half, r);
        var center = new Vector3((float)((tileX + 0.5) * UnitMetres), feet + half + r, (float)((tileY + 0.5) * UnitMetres));
        using var settings = new BodyCreationSettings(shape, center, Quaternion.Identity, MotionType.Static, LayerStatic);
        BodyID id = _system.BodyInterface.CreateAndAddBody(settings, Activation.DontActivate);
        _persons.Add(id);
        if (npcId.Length > 0) _npcIds[id] = npcId;
        _staticById[id] = (name, "person", "", tileZ + 4);
    }

    public void ClearPersons()
    {
        foreach (BodyID id in _persons)
        {
            BodyID rid = id;
            _system.BodyInterface.RemoveAndDestroyBody(rid);
            _staticById.Remove(id);
            _npcIds.Remove(id);
        }
        _persons.Clear();
    }

    // ---------- persistent person proxies (people are solid to walkers) ----------

    private readonly Dictionary<string, (BodyID Id, Vector3 Centre)> _personProxies = new();
    private readonly Dictionary<int, BodyID> _characterIgnore = new();

    /// <summary>A person standing in the walking world as a capsule that
    /// walkers collide with: created on first sight, moved when their tile
    /// changes, reported in contacts with Material "person" and their name.
    /// TopZ sits well above any step so nobody trips over a person.</summary>
    public void SetPersonProxy(string key, int tileX, int tileY, int tileZ, string name, int characterHandle = -1, string npcId = "", double heightM = 1.7, double radiusM = 0.25)
    {
        float r = (float)radiusM;
        float half = (float)Math.Max(0.05, heightM / 2 - radiusM);
        Vector3 centre = _characters.TryGetValue(characterHandle, out var walker)
            ? walker.Position + new Vector3(0, 0.85f - CharacterCentreAboveFeet, 0)
            : new Vector3((float)((tileX + 0.5) * UnitMetres), (float)((tileZ + 1) * UnitMetres) + half + r, (float)((tileY + 0.5) * UnitMetres));
        if (_personProxies.TryGetValue(key, out var cur))
        {
            if (cur.Centre != centre)
                _system.BodyInterface.SetPosition(cur.Id, centre, Activation.DontActivate);
            _personProxies[key] = (cur.Id, centre);
            _staticById[cur.Id] = (name, "person", "", tileZ + 4);
            return;
        }
        var shape = new CapsuleShape(half, r);
        using var settings = new BodyCreationSettings(shape, centre, Quaternion.Identity, MotionType.Static, npcId.Length == 0 ? LayerPerson : LayerNpc);
        BodyID id = _system.BodyInterface.CreateAndAddBody(settings, Activation.DontActivate);
        _personProxies[key] = (id, centre);
        if (npcId.Length > 0) _npcIds[id] = npcId;
        _staticById[id] = (name, "person", "", tileZ + 4);
    }

    public void RemovePersonProxy(string key)
    {
        if (!_personProxies.Remove(key, out var cur)) return;
        BodyID rid = cur.Id;
        _system.BodyInterface.RemoveAndDestroyBody(rid);
        _staticById.Remove(cur.Id);
        _npcIds.Remove(cur.Id);
    }

    public BodyID? PersonProxyId(string key) => _personProxies.TryGetValue(key, out var cur) ? cur.Id : null;

    /// <summary>One body a walker ignores: their own proxy, so other people
    /// bump into them without the proxy blocking the walker themselves.</summary>
    public void SetCharacterIgnoreBody(int handle, BodyID? id)
    {
        if (id is null) _characterIgnore.Remove(handle);
        else _characterIgnore[handle] = id.Value;
    }

    private ThrowOutcome _last;

    /// <summary>Simulates a body that jumps or falls, with real horizontal
    /// momentum, and returns the tile of first ground contact. Falls
    /// straight down when given no horizontal speed; a wall met mid-flight
    /// ends the travel where the body actually comes down.</summary>
    public FallOutcome SimulateFall(int startX, int startY, int startZ,
                                    double vx, double vy, double vz, double radiusM = 0.24)
    {
        var start = new Vector3((float)((startX + 0.5) * UnitMetres),
                                (float)((startZ + 1) * UnitMetres + radiusM),
                                (float)((startY + 0.5) * UnitMetres));
        var shape = new SphereShape((float)radiusM);
        using var settings = new BodyCreationSettings(shape, start, Quaternion.Identity, MotionType.Dynamic, LayerMoving)
        {
            Friction = 1.0f,
            Restitution = 0.0f,
            LinearDamping = 0.05f,
            AngularDamping = 1.0f,
            AllowedDOFs = AllowedDOFs.TranslationX | AllowedDOFs.TranslationY | AllowedDOFs.TranslationZ,
        };
        settings.LinearVelocity = new Vector3((float)vx, (float)vz, (float)vy); // jolt y is up

        BodyID id = _system.BodyInterface.CreateAndAddBody(settings, Activation.Activate);
        SuspendVehicles();
        SuspendLooseBodies();
        try
        {
            double speedBefore = settings.LinearVelocity.Length();
            for (int steps = 0; steps < MaxFlightSteps; steps++)
            {
                lock (_contacts) _contacts.Clear();
                Vector3 vel = _system.BodyInterface.GetLinearVelocity(id);
                speedBefore = vel.Length();
                if (_system.Update(Dt, 1, _jobs) != PhysicsUpdateError.None) break;
                List<PendingContact> mine;
                lock (_contacts) { mine = new List<PendingContact>(_contacts); }
                foreach (PendingContact c in mine)
                {
                    if (c.Moving != id || c.NZ <= 0.7) continue; // ground contact only
                    // A jump starts standing on the ground: contact while
                    // still ascending is the floor it just left, not a landing.
                    if (vel.Y > 0.01f) continue;
                    return new FallOutcome((int)Math.Floor(c.GX), (int)Math.Floor(c.GY),
                        Math.Max(0, (int)Math.Round(c.GZ) - 1), steps / 60.0, speedBefore);
                }
            }
            Vector3 end = _system.BodyInterface.GetPosition(id);
            double bottom = end.Y - shape.Radius;
            return new FallOutcome((int)Math.Floor(end.X / UnitMetres), (int)Math.Floor(end.Z / UnitMetres),
                Math.Max(0, (int)Math.Round(bottom / UnitMetres) - 1), MaxFlightSteps / 60.0, speedBefore);
        }
        finally
        {
            BodyID rid = id;
            _system.BodyInterface.RemoveAndDestroyBody(rid);
            ResumeVehicles();
            ResumeLooseBodies();
        }
    }

    // ---------- persistent moving bodies (ridden vehicles) ----------

    private const float VehicleRadius = 0.24f; // must still fit a one-tile doorway
    private readonly Dictionary<int, BodyID> _vehicles = new();
    private readonly HashSet<int> _groundedThisStep = new();
    private int _nextVehicle = 1;

    public bool VehicleExists(int handle) => _vehicles.ContainsKey(handle);

    /// <summary>Adds the ridden body at a tile. A sphere small enough for
    /// one-tile doorways, with real gravity: it stands on floors, cannot
    /// climb a half-metre step, and falls off ledges.</summary>
    public int AddVehicle(int tileX, int tileY, int tileZ)
    {
        var start = new Vector3((float)((tileX + 0.5) * UnitMetres),
                                (float)((tileZ + 1) * UnitMetres + VehicleRadius),
                                (float)((tileY + 0.5) * UnitMetres));
        var shape = new SphereShape(VehicleRadius);
        using var settings = new BodyCreationSettings(shape, start, Quaternion.Identity, MotionType.Dynamic, LayerVehicle)
        {
            Friction = 0.9f,
            Restitution = 0.3f,
            LinearDamping = 0.05f,
            AngularDamping = 1.0f,
            AllowedDOFs = AllowedDOFs.TranslationX | AllowedDOFs.TranslationY | AllowedDOFs.TranslationZ,
        };
        BodyID id = _system.BodyInterface.CreateAndAddBody(settings, Activation.Activate);
        int handle = _nextVehicle++;
        _vehicles[handle] = id;
        return handle;
    }

    public void RemoveVehicle(int handle)
    {
        if (!_vehicles.Remove(handle, out BodyID id)) return;
        _system.BodyInterface.RemoveAndDestroyBody(id);
        _groundedThisStep.Remove(handle);
    }

    /// <summary>Sets horizontal drive velocity; vertical velocity is the
    /// simulation's own, so gravity and bounces are never overwritten.</summary>
    public void SetVehicleVelocity(int handle, double vx, double vy)
    {
        if (!_vehicles.TryGetValue(handle, out BodyID id)) return;
        Vector3 v = _system.BodyInterface.GetLinearVelocity(id);
        var nv = new Vector3((float)vx, v.Y, (float)vy);
        _system.BodyInterface.SetLinearVelocity(id, nv);
        _system.BodyInterface.ActivateBody(id);
    }

    public VehicleState GetVehicle(int handle)
    {
        BodyID id = _vehicles[handle];
        Vector3 pos = _system.BodyInterface.GetPosition(id);
        Vector3 vel = _system.BodyInterface.GetLinearVelocity(id);
        return new VehicleState(pos.X / UnitMetres, pos.Z / UnitMetres, (pos.Y - VehicleRadius) / UnitMetres,
                                vel.X, vel.Z, vel.Y, _groundedThisStep.Contains(handle));
    }

    private void SuspendVehicles()
    {
        foreach (BodyID id in _vehicles.Values)
            _system.BodyInterface.RemoveBody(id); // kept alive, just out of the sim
    }

    private void ResumeVehicles()
    {
        foreach (BodyID id in _vehicles.Values)
            _system.BodyInterface.AddBody(id, Activation.Activate);
    }

    public StepResult Step()
    {
        var speeds = new Dictionary<BodyID, float>();
        foreach ((int handle, BodyID id) in _vehicles)
        {
            if (!_system.BodyInterface.IsAdded(id)) continue;
            speeds[id] = _system.BodyInterface.GetLinearVelocity(id).Length();
        }
        lock (_contacts) _contacts.Clear();
        lock (_persisted) _persisted.Clear();
        _groundedThisStep.Clear();

        var layer = LayerWalker;
        var passBody = new PassAllBodyFilter();
        var passShape = new PassAllShapeFilter();
        var exceptBody = new ExceptOneBodyFilter();
        foreach ((int handle, CharacterVirtual ch) in _characters)
        {
            // Gravity is ours to apply: grounded walkers press the floor a
            // little, airborne ones accelerate down until they land.
            bool grounded = false;
            foreach (var c in ch.GetActiveContacts())
                if (c.SurfaceNormal.Y > 0.7f) { grounded = true; break; }
            bool jumping = _jumpingCharacters.Contains(handle);
            float previousFall = _characterFallSpeed.GetValueOrDefault(handle, 0f);
            if (jumping && previousFall > 0 && ch.GetActiveContacts().Any(c => c.SurfaceNormal.Y < -0.7f))
                previousFall = 0;
            float fall = grounded && !jumping ? -0.5f : previousFall - 9.81f * Dt;
            _characterFallSpeed[handle] = fall;
            (float dvx, float dvy) = _characterDrive.GetValueOrDefault(handle, (0f, 0f));
            ch.LinearVelocity = new Vector3(dvx, fall, dvy);
            BodyFilter bodies = passBody;
            if (_characterIgnore.TryGetValue(handle, out BodyID ignored)) { exceptBody.Excluded = ignored; bodies = exceptBody; }
            ch.ExtendedUpdate(Dt, jumping ? JumpUpdateSettings : CharacterUpdateSettings, layer, _system, bodies, passShape);
        }
        _system.Update(Dt, 1, _jobs);

        var hits = new List<(int, Impact)>();
        List<PendingContact> fresh, stayed;
        lock (_contacts) { fresh = new List<PendingContact>(_contacts); }
        lock (_persisted) { stayed = new List<PendingContact>(_persisted); }
        foreach (PendingContact c in stayed)
            foreach ((int h, BodyID id) in _vehicles)
                if (id == c.Moving && c.NZ > 0.7) { _groundedThisStep.Add(h); break; }
        foreach (PendingContact c in fresh)
        {
            int handle = -1;
            foreach ((int h, BodyID id) in _vehicles)
                if (id == c.Moving) { handle = h; break; }
            if (handle < 0) continue;
            (string name, string material) = _staticById.TryGetValue(c.Other, out var s) ? (s.Name, s.Material) : ("", "");
            if (c.NZ > 0.7) _groundedThisStep.Add(handle);
            float speed = speeds.TryGetValue(c.Moving, out float sp) ? sp : 0;
            hits.Add((handle, new Impact(c.GX, c.GY, c.GZ, speed, 0, name, material, c.NX, c.NY, c.NZ, _npcIds.GetValueOrDefault(c.Other, ""))));
        }

        var characterStates = new Dictionary<int, CharacterState>();
        foreach ((int handle, CharacterVirtual ch) in _characters)
        {
            var contacts = new List<CharacterContact>();
            foreach (var c in ch.GetActiveContacts())
            {
                (string name, string material, int topZ) = _staticById.TryGetValue(c.BodyB, out var s)
                    ? (s.Name, s.Material, s.TopZ) : ("", "", 0);
                Vector3 n = c.SurfaceNormal;
                ulong looseId = _looseIds.GetValueOrDefault(c.BodyB);
                if (looseId != 0)
                {
                    var prop = _looseBodies[looseId];
                    name = prop.Name; material = prop.Material;
                }
                contacts.Add(new CharacterContact(name, material, topZ, n.X, n.Z, n.Y, looseId));
            }
            characterStates[handle] = ReadCharacter(ch, contacts) with { VZ = _characterFallSpeed.GetValueOrDefault(handle) };
        }
        return new StepResult(hits, characterStates);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _system.OnContactAdded -= ContactAdded;
        foreach (int handle in _characters.Keys.ToArray()) RemoveCharacter(handle);
        foreach (int handle in _vehicles.Keys.ToArray()) RemoveVehicle(handle);
        BodyInterface bi = _system.BodyInterface;
        foreach ((BodyID id, _, _) in _statics)
        { BodyID rid = id; bi.RemoveAndDestroyBody(rid); }
        _statics.Clear();
        foreach ((BodyID id, _) in _personProxies.Values)
        { BodyID rid = id; bi.RemoveAndDestroyBody(rid); }
        _personProxies.Clear();
        foreach (ulong id in _looseBodies.Keys.ToArray()) RemoveLooseBody(id);
        _staticById.Clear();
        _system.Dispose();
        _jobs.Dispose();
        lock (s_initLock)
            if (--s_initCount == 0) Foundation.Shutdown();
    }
}
