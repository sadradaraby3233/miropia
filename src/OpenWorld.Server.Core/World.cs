namespace OpenWorld.Server;

[Flags]
public enum AreaFlags : long
{
    None = 0, Solid = 1 << 0, Zone = 1 << 1, Interactive = 1 << 2, Heat = 1 << 3,
    Item = 1 << 4, Doorway = 1 << 5, Door = 1 << 6, Shower = 1 << 7, Platform = 1 << 8
}

/// <summary>One axis-aligned area of the world. Areas are objects, not
/// rows: a door holds its solid area and switches Active off to open —
/// the same mechanism loose items use when picked up. One definition of
/// solidity, answered from this list and nowhere else.</summary>
public sealed class WorldArea
{
    public required string Name;
    public string Material = "standard";
    public string Surface = "carpet";
    public int MinX, MaxX, MinY, MaxY, MinZ, MaxZ;
    public int Priority;
    public AreaFlags Flags;
    internal World? Owner;
    private bool _active = true;
    public bool Active
    {
        get => _active;
        set { if (_active != value) { _active = value; Owner?.Touch(); } }
    }
    public bool Contains(int x, int y, int z) =>
        Active && x >= MinX && x <= MaxX && y >= MinY && y <= MaxY && z >= MinZ && z <= MaxZ;
    public bool Has(AreaFlags flag) => (Flags & flag) != 0;
}

public sealed record MoveResult(bool Moved, int X, int Y, int Z, bool Blocked,
                                string BlockerName, string BlockerMaterial, int BlockerX, int BlockerY);

/// <summary>The authoritative world: zones, collision, occlusion. Every
/// coordinate is a whole 50 cm unit; a body occupies exactly one tile, so
/// a door three tiles wide is three tiles you can walk through.</summary>
public sealed class World
{
    public const int GroundZ = 0, PlatformCatch = 1, Reach = 1, OcclusionRange = 80;
    public const double OcclusionDefault = 0.275, FireBareGroundSeconds = 30.0;

    private readonly List<WorldArea> _areas = new();
    private readonly List<WorldArea> _platforms = new();
    public IReadOnlyList<WorldArea> Areas => _areas;

    /// <summary>Bumped whenever colliders change: areas added, doors
    /// opened or shut, item solids dropped. Physics rebuilds only on a
    /// new version instead of every query.</summary>
    public int StructureVersion { get; private set; }
    public void Touch() => StructureVersion++;

    public int BoundX, BoundY, BoundZ;
    public string GeneralZone = "somewhere";
    public string GeneralSurface = "concrete";

    public void Clear()
    {
        _areas.Clear(); _platforms.Clear();
        BoundX = BoundY = BoundZ = 0;
        GeneralZone = "somewhere"; GeneralSurface = "concrete";
    }

    public WorldArea Add(string name, int minx, int maxx, int miny, int maxy, int minz, int maxz,
                         int priority, AreaFlags flags, string material = "standard", string surface = "carpet")
    {
        var area = new WorldArea { Name = name, Material = material, Surface = surface,
            MinX = minx, MaxX = maxx, MinY = miny, MaxY = maxy, MinZ = minz, MaxZ = maxz,
            Priority = priority, Flags = flags };
        area.Owner = this;
        _areas.Add(area);
        if (area.Has(AreaFlags.Platform)) _platforms.Add(area);
        Touch();
        return area;
    }

    public WorldArea AddSolidRef(string name, int minx, int maxx, int miny, int maxy, int minz, int maxz, string material) =>
        Add(name, minx, maxx, miny, maxy, minz, maxz, 20, AreaFlags.Solid | AreaFlags.Door, material, GeneralSurface);

    public WorldArea AddItemSolid(string name, string material, int x, int y, int z) =>
        Add(name, x, x, y, y, z, z, 30, AreaFlags.Solid | AreaFlags.Item, material, GeneralSurface);

    public WorldArea AddDoorway(string name, int minx, int maxx, int miny, int maxy, int minz, int maxz) =>
        Add(name, minx, maxx, miny, maxy, minz, maxz, 900, AreaFlags.Doorway, "standard", GeneralSurface);

    public WorldArea AddPlatform(string name, int minx, int maxx, int miny, int maxy, int minz, int maxz, string surface) =>
        Add(name, minx, maxx, miny, maxy, minz, maxz, 45, AreaFlags.Platform, "standard", surface);

    public WorldArea AddShower(string name, int minx, int maxx, int miny, int maxy, int minz, int maxz) =>
        Add(name, minx, maxx, miny, maxy, minz, maxz, 55, AreaFlags.Shower, "standard", GeneralSurface);

    public WorldArea AddHeatRef(string name, int x, int y, int z) =>
        Add(name, x, x, y, y, z, z, 50, AreaFlags.Heat, "standard", GeneralSurface);

    /// <summary>Highest-priority area at a point carrying a flag. Later
    /// additions win ties, so a map reads broad-first, specific-on-top.</summary>
    public WorldArea? At(int x, int y, int z, AreaFlags need, AreaFlags exclude = AreaFlags.None)
    {
        WorldArea? best = null;
        foreach (WorldArea a in _areas)
        {
            if (!a.Contains(x, y, z)) continue;
            if (need != AreaFlags.None && !a.Has(need)) continue;
            if (exclude != AreaFlags.None && a.Has(exclude)) continue;
            if (best is null || a.Priority >= best.Priority) best = a;
        }
        return best;
    }

    public WorldArea? DoorwayAt(int x, int y, int z) => At(x, y, z, AreaFlags.Doorway);
    public WorldArea? SolidAt(int x, int y, int z) => At(x, y, z, AreaFlags.Solid);

    public bool InsideBounds(int x, int y, int z)
    {
        if (BoundX > 0 && (x < -BoundX || x > BoundX)) return false;
        if (BoundY > 0 && (y < -BoundY || y > BoundY)) return false;
        if (BoundZ > 0 && (z < 0 || z > BoundZ)) return false;
        return true;
    }

    public bool Passable(int x, int y, int z, AreaFlags passThrough = AreaFlags.None)
    {
        if (!InsideBounds(x, y, z)) return false;
        WorldArea? hit = SolidAt(x, y, z);
        if (hit is null) return true;
        return passThrough != AreaFlags.None && hit.Has(passThrough) && !hit.Has(AreaFlags.Door);
    }

    private static int StandHeight(WorldArea a, int z) => z > a.MaxZ ? a.MaxZ : z < a.MinZ ? a.MinZ : z;

    public WorldArea? PlatformUnder(int x, int y, int z)
    {
        WorldArea? best = null; int bestTop = GroundZ;
        foreach (WorldArea a in _platforms)
        {
            if (!a.Active || x < a.MinX || x > a.MaxX || y < a.MinY || y > a.MaxY) continue;
            int stand = StandHeight(a, z);
            if (stand > z + PlatformCatch) continue;
            if (best is not null && stand < bestTop) continue;
            bestTop = stand; best = a;
        }
        return best;
    }

    public int FloorUnder(int x, int y, int z)
    {
        WorldArea? p = PlatformUnder(x, y, z);
        return p is null ? GroundZ : StandHeight(p, z);
    }

    public WorldArea? ClimbUnder(int x, int y, int z)
    {
        WorldArea? p = PlatformUnder(x, y, z);
        return p is not null && p.MaxZ > p.MinZ ? p : null;
    }

    public string ZoneAt(int x, int y, int z) => At(x, y, z, AreaFlags.Zone)?.Name ?? GeneralZone;

    /// <summary>Where you are, in order of specificity: doorway, staircase,
    /// nearest solid within reach (never a door — standing in front of one
    /// is standing in the room), local zone, general zone.</summary>
    public string Describe(int x, int y, int z)
    {
        if (DoorwayAt(x, y, z) is { } way) return way.Name;
        if (ClimbUnder(x, y, z) is { } stair) return stair.Name;
        for (int dx = -Reach; dx <= Reach; dx++)
        for (int dy = -Reach; dy <= Reach; dy++)
        {
            WorldArea? near = SolidAt(x + dx, y + dy, z);
            if (near is not null && !near.Has(AreaFlags.Door) && Math.Abs(dx) + Math.Abs(dy) <= Reach + 1 && !(dx == 0 && dy == 0))
                return near.Name;
            if (dx == 0 && dy == 0 && near is not null && !near.Has(AreaFlags.Door)) return near.Name;
        }
        return ZoneAt(x, y, z);
    }

    public string SurfaceAt(int x, int y, int z)
    {
        if (PlatformUnder(x, y, z) is { } stood) return stood.Surface;
        return At(x, y, z, AreaFlags.Zone)?.Surface ?? GeneralSurface;
    }

    public string HeatAt(int x, int y, int z) => At(x, y, z, AreaFlags.Heat)?.Name ?? "";
    public WorldArea? PlatformAt(int x, int y, int z) => At(x, y, z, AreaFlags.Platform);
    public string ShowerAt(int x, int y, int z) => At(x, y, z, AreaFlags.Shower)?.Name ?? "";

    /// <summary>Distance to the first solid tile along the rider's heading, in world units, or -1.
    /// The ray crosses tile edges from the tile centre, so diagonal and non-cardinal angles retain real distance.</summary>
    public double ClearAhead(int x, int y, int z, double heading, double range = 24)
    {
        double angle = heading * Math.PI / 180.0;
        double vx = Math.Sin(angle), vy = Math.Cos(angle);
        double strideX = Math.Abs(vx) < 1e-8 ? double.PositiveInfinity : 1 / Math.Abs(vx);
        double strideY = Math.Abs(vy) < 1e-8 ? double.PositiveInfinity : 1 / Math.Abs(vy);
        double nextX = 0.5 * strideX, nextY = 0.5 * strideY;
        int stepX = Math.Sign(vx), stepY = Math.Sign(vy);
        while (Math.Min(nextX, nextY) <= range)
        {
            double travelled = Math.Min(nextX, nextY);
            if (nextX - travelled < 1e-8) { x += stepX; nextX += strideX; }
            if (nextY - travelled < 1e-8) { y += stepY; nextY += strideY; }
            if (!InsideBounds(x, y, z) || SolidAt(x, y, z) is not null) return travelled;
        }
        return -1;
    }

    private static readonly Dictionary<string, double> WallMass = new(StringComparer.OrdinalIgnoreCase)
    {
        ["stone"] = 0.475, ["concrete"] = 0.475, ["cement"] = 0.475, ["marble"] = 0.45, ["brick"] = 0.45,
        ["rocks"] = 0.45, ["metal"] = 0.4, ["standard"] = 0.275, ["wood"] = 0.225, ["plank"] = 0.225,
        ["deck"] = 0.225, ["door"] = 0.2, ["door1"] = 0.2, ["door2"] = 0.2, ["heavy"] = 0.3,
        ["interior"] = 0.15, ["glass"] = 0.175, ["broken_glass"] = 0.175, ["couch"] = 0.125,
        ["cloth"] = 0.06, ["fence"] = 0.06, ["tree"] = 0.15, ["thickforrest"] = 0.125, ["weed"] = 0.04
    };

    public static double WallMassOf(string material) =>
        WallMass.TryGetValue(material.ToLowerInvariant(), out double w) ? w : OcclusionDefault;

    /// <summary>How buried a sound at B is heard from A (0..1), marched a
    /// tile at a time through the one definition of solidity. Walls only:
    /// a dropped bicycle is solid to walk into but is not a panel.</summary>
    public double BlockageBetween(int ax, int ay, int az, int bx, int by, int bz)
    {
        int dx = bx - ax, dy = by - ay, dz = bz - az;
        int steps = Math.Max(Math.Abs(dx), Math.Max(Math.Abs(dy), Math.Abs(dz)));
        if (steps <= 1) return 0.0;
        steps = Math.Min(steps, OcclusionRange);
        double total = 0.0;
        for (int step = 1; step < steps; step++)
        {
            double t = (double)step / steps;
            int px = ax + (int)Math.Floor(dx * t + 0.5);
            int py = ay + (int)Math.Floor(dy * t + 0.5);
            int pz = az + (int)Math.Floor(dz * t + 0.5);
            WorldArea? hit = At(px, py, pz, AreaFlags.Solid, AreaFlags.Item);
            if (hit is null) continue;
            total += WallMassOf(hit.Material);
            if (total >= 1.0) return 1.0;
        }
        return total;
    }

    private static readonly Dictionary<string, string> Gatherables = new(StringComparer.OrdinalIgnoreCase)
    { ["dirt"] = "dirt", ["mud"] = "mud", ["sand"] = "sand", ["gravel"] = "stone" };
    private static readonly HashSet<string> WaterSources = new(StringComparer.OrdinalIgnoreCase)
    { "water", "shallow", "spring", "puddle" };
    private static readonly Dictionary<string, double> FireGround = new(StringComparer.OrdinalIgnoreCase)
    {
        ["wood"] = 500, ["plank"] = 400, ["unstableplank"] = 400, ["deck"] = 400, ["leaves"] = 400,
        ["thickforrest"] = 400, ["grass"] = 350, ["lawn"] = 350, ["shortgrass"] = 300, ["weed"] = 350,
        ["tree"] = 300, ["carpet"] = 200, ["cloth"] = 200, ["dirt"] = 50, ["soil"] = 50, ["clay"] = 40,
        ["gravel"] = 35, ["sand"] = 30, ["deepsand"] = 30, ["stone"] = 25, ["rocks"] = 25, ["mud"] = 20,
        ["concrete"] = 40, ["cement"] = 40, ["marble"] = 25, ["linoleum"] = 60, ["metal"] = 20, ["glass"] = 20
    };

    public bool IsWater(string surface) => WaterSources.Contains(surface);
    public string GatherableFrom(string surface) => Gatherables.TryGetValue(surface, out string? r) ? r : "";
    public double FireSecondsFrom(string surface)
    {
        if (IsWater(surface)) return 0.0;
        return FireGround.TryGetValue(surface, out double s) ? s : FireBareGroundSeconds;
    }

    /// <summary>Attempt a one-tile move. The server's answer is final:
    /// a tile is passable or it is not, and there is no radius.</summary>
    public MoveResult TryMove(int fromX, int fromY, int fromZ, int dx, int dy, AreaFlags passThrough = AreaFlags.None)
    {
        int nx = fromX + dx, ny = fromY + dy;
        if (!InsideBounds(nx, ny, fromZ))
            return new MoveResult(false, fromX, fromY, fromZ, true, "the edge of the world", "standard", nx, ny);
        WorldArea? hit = SolidAt(nx, ny, fromZ);
        if (hit is not null && !(passThrough != AreaFlags.None && hit.Has(passThrough) && !hit.Has(AreaFlags.Door)))
            return new MoveResult(false, fromX, fromY, fromZ, true, hit.Name, hit.Material, nx, ny);
        return new MoveResult(true, nx, ny, FloorUnder(nx, ny, fromZ), false, "", "", 0, 0);
    }
}

/// <summary>Step tables and cadence: one step is one unit, holding a key
/// repeats at walking cadence, a press is the player's to time (with a
/// 50 ms server floor no hand will ever feel and a modified client will).</summary>
public static class Movement
{
    public const int StepLength = 1, ClimbStep = 1;
    public const long WalkStepTicks = 15, RunStepTicks = 10, TapMinTicks = 3;
    public const double CarryFreeKg = 3.0, CarryTicksPerKg = 2.0, CarryMaxExtraTicks = 30.0;

    public static int HeadingDx(int heading) => Norm(heading) switch { 45 or 90 or 135 => 1, 225 or 270 or 315 => -1, _ => 0 };
    public static int HeadingDy(int heading) => Norm(heading) switch { 315 or 0 or 45 => 1, 135 or 180 or 225 => -1, _ => 0 };
    public static int Norm(int degrees) => ((degrees % 360) + 360) % 360;

    public static int HeadingTowards(int dx, int dy)
    {
        if (dx == 0 && dy == 0) return 0;
        int ax = Math.Abs(dx), ay = Math.Abs(dy);
        if (ax > 0 && ay > 0 && ax * 2 > ay && ay * 2 > ax)
            return dx > 0 ? (dy > 0 ? 45 : 135) : (dy > 0 ? 315 : 225);
        if (ax > ay) return dx > 0 ? 90 : 270;
        return dy > 0 ? 0 : 180;
    }

    public static int HeadingFrom(int facing, int forward, int strafe)
    {
        int offset;
        if (forward > 0) offset = strafe > 0 ? 45 : strafe < 0 ? 315 : 0;
        else if (forward < 0) offset = strafe > 0 ? 135 : strafe < 0 ? 225 : 180;
        else offset = strafe > 0 ? 90 : 270;
        return Norm(facing + offset);
    }

    public static long StepCadenceTicks(bool running) => running ? RunStepTicks : WalkStepTicks;

    public static long CarryExtraTicks(double kg)
    {
        if (kg <= CarryFreeKg) return 0;
        double extra = Math.Min((kg - CarryFreeKg) * CarryTicksPerKg, CarryMaxExtraTicks);
        return (long)Math.Floor(extra + 0.5);
    }
}
