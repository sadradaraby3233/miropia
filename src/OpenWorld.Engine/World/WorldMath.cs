namespace OpenWorld.Engine.World;

/// <summary>Angle, rounding and world-unit helpers (see MIGRATION.md for provenance).
/// World rule, unchanged from the original design: every coordinate is a
/// whole number of 50 cm units. Metres exist only at the audio boundary.</summary>
public static class WorldMath
{
    public const int UnitCm = 50;
    public const double UnitM = 0.5;

    public static double ToRadians(double degrees) => degrees * Math.PI / 180.0;

    /// <summary>Nearest multiple of <paramref name="step"/> (97, 45 -> 90).</summary>
    public static double NearestMultiple(double value, double step) =>
        Math.Floor(value / step + 0.5) * step;

    /// <summary>Signed shortest angular distance, in (-180, 180].</summary>
    public static double AngleDifference(double from, double to)
    {
        double diff = (to - from + 180.0) % 360.0;
        if (diff < 0.0) diff += 360.0;
        return diff - 180.0;
    }

    public static double NormaliseAngle(double degrees)
    {
        double a = degrees % 360.0;
        return a < 0.0 ? a + 360.0 : a;
    }

    public static double ToMetres(int units) => units * UnitM;

    public static int ToUnits(double metres)
    {
        double u = metres / UnitM;
        return (int)(u >= 0.0 ? Math.Floor(u + 0.5) : -Math.Floor(-u + 0.5));
    }

    public static int DistanceSquared(int ax, int ay, int bx, int by)
    {
        int dx = bx - ax, dy = by - ay;
        return dx * dx + dy * dy;
    }

    public static int DistanceSquared3d(int ax, int ay, int az, int bx, int by, int bz)
    {
        int dz = bz - az;
        return DistanceSquared(ax, ay, bx, by) + dz * dz;
    }

    public static int DistanceBetween(int ax, int ay, int bx, int by) =>
        (int)Math.Floor(Math.Sqrt(DistanceSquared(ax, ay, bx, by)) + 0.5);
}

/// <summary>Anything that has a place in the world..</summary>
public class Entity
{
    public string Kind { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public int X { get; set; }
    public int Y { get; set; }
    public int Z { get; set; }

    public int DistanceTo(int ox, int oy) => WorldMath.DistanceBetween(X, Y, ox, oy);

    // Squared on purpose: no square root for a question asked per entity per snapshot.
    public bool Within(int ox, int oy, int range) =>
        WorldMath.DistanceSquared(X, Y, ox, oy) <= range * range;

    public bool Within3d(int ox, int oy, int oz, int range) =>
        WorldMath.DistanceSquared3d(X, Y, Z, ox, oy, oz) <= range * range;

    public bool AtTile(int ox, int oy) => X == ox && Y == oy;

    public string Describe() => DisplayName.Length > 0 ? DisplayName : Kind;
}
