namespace OpenWorld.Shared;

public static class Compass
{
    private static readonly string[] DirectionNames =
        ["north", "northeast", "east", "southeast", "south", "southwest", "west", "northwest"];

    public static string Direction(double heading)
    {
        double normalized = double.IsFinite(heading) ? ((heading % 360) + 360) % 360 : 0;
        return DirectionNames[(int)Math.Floor((normalized + 22.5) / 45) % DirectionNames.Length];
    }
}
