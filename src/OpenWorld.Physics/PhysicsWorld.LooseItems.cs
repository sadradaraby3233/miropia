using System.Numerics;
using JoltPhysicsSharp;

namespace OpenWorld.Physics;

public readonly record struct LooseBodyState(double X, double Y, double Z, double VX, double VY);

public sealed partial class PhysicsWorld
{
    private sealed record LooseBody(BodyID Body, float HalfHeight, string Name, string Material, bool Moves, float Mass);
    private readonly Dictionary<ulong, LooseBody> _looseBodies = new();
    private readonly Dictionary<BodyID, ulong> _looseIds = new();
    private readonly HashSet<BodyID> _suspendedAwake = new();

    public void AddLooseBody(ulong id, int x, int y, int z, double width, double height, double kg,
                             bool round, bool moves, string name, string material)
    {
        float mass = (float)Math.Clamp(kg, 0.05, 1000);
        float r = (float)(width / 2), halfHeight = round ? r : (float)(height / 2);
        Shape shape = round ? new SphereShape(r) : new BoxShape(new Vector3(r, halfHeight, r), Math.Min(0.01f, halfHeight / 2));
        Vector3 centre = new((float)((x + 0.5) * UnitMetres), (float)((z + 1) * UnitMetres + halfHeight), (float)((y + 0.5) * UnitMetres));
        using var settings = new BodyCreationSettings(shape, centre, Quaternion.Identity, moves ? MotionType.Dynamic : MotionType.Static, LayerLoose)
        {
            Friction = round ? 0.6f : 0.95f,
            Restitution = round ? 0.55f : 0.05f,
            LinearDamping = round ? 0.65f : 1.35f,
            AngularDamping = round ? 0.65f : 1.0f,
            AllowedDOFs = round ? AllowedDOFs.All : AllowedDOFs.TranslationX | AllowedDOFs.TranslationY | AllowedDOFs.TranslationZ,
        };
        if (moves)
        {
            settings.OverrideMassProperties = OverrideMassProperties.CalculateInertia;
            settings.MassPropertiesOverride = new MassProperties { Mass = mass };
        }
        BodyID body = _system.BodyInterface.CreateAndAddBody(settings, moves ? Activation.Activate : Activation.DontActivate);
        _looseBodies.Add(id, new(body, halfHeight, name, material, moves, mass));
        _looseIds.Add(body, id);
    }

    public void RemoveLooseBody(ulong id)
    {
        if (!_looseBodies.Remove(id, out var body)) return;
        _looseIds.Remove(body.Body);
        _system.BodyInterface.RemoveAndDestroyBody(body.Body);
    }

    public LooseBodyState GetLooseBody(ulong id)
    {
        var prop = _looseBodies[id];
        Vector3 p = _system.BodyInterface.GetPosition(prop.Body);
        Vector3 v = prop.Moves ? _system.BodyInterface.GetLinearVelocity(prop.Body) : Vector3.Zero;
        return new(p.X / UnitMetres, p.Z / UnitMetres, (p.Y - prop.HalfHeight) / UnitMetres, v.X, v.Z);
    }

    // The virtual walker may step up before it can transfer enough force
    // to a prop. Give the prop a small shove along the actual contact normal.
    public void PushLooseBody(ulong id, double nx, double ny, double closing)
    {
        if (!_looseBodies.TryGetValue(id, out var prop) || !prop.Moves) return;
        Vector3 direction = new((float)-nx, 0, (float)-ny);
        if (direction.LengthSquared() < 0.1f) return;
        direction = Vector3.Normalize(direction);
        Vector3 v = _system.BodyInterface.GetLinearVelocity(prop.Body);
        float target = (float)closing * (3f / (2f + prop.Mass));
        float adjust = Math.Clamp(target - Vector3.Dot(v, direction), 0f, 0.18f);
        if (adjust > 0) _system.BodyInterface.AddImpulse(prop.Body, direction * (adjust * prop.Mass));
    }

    private void SuspendLooseBodies()
    {
        _suspendedAwake.Clear();
        foreach (var prop in _looseBodies.Values)
        {
            if (prop.Moves && _system.BodyInterface.IsActive(prop.Body)) _suspendedAwake.Add(prop.Body);
            _system.BodyInterface.RemoveBody(prop.Body);
        }
    }

    private void ResumeLooseBodies()
    {
        foreach (var prop in _looseBodies.Values)
            _system.BodyInterface.AddBody(prop.Body, _suspendedAwake.Contains(prop.Body) ? Activation.Activate : Activation.DontActivate);
        _suspendedAwake.Clear();
    }
}
