using System.Text.Json;
using OpenWorld.Shared;

namespace OpenWorld.Server;

internal sealed record SavedLandmark(string Name, int X, int Y, int Z);

public sealed partial class GameServer
{
    private const int LandmarkLimit = 24;

    private static string WriteLandmarks(ConnectedPlayer p) => p.Landmarks.Count == 0 ? "" :
        Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(p.Landmarks));

    private static List<SavedLandmark> ReadLandmarks(string data)
    {
        if (data.Length == 0) return new();
        try
        {
            return JsonSerializer.Deserialize<List<SavedLandmark>>(Convert.FromBase64String(data))?
                .Where(p => p is not null && ValidLandmarkName(p.Name)).Take(LandmarkLimit).ToList() ?? new();
        }
        catch (Exception ex) when (ex is FormatException or JsonException) { return new(); }
    }

    private static bool ValidLandmarkName(string? name) => !string.IsNullOrWhiteSpace(name) && name.Length <= 40 &&
        !name.Any(char.IsControl);

    private void DoLandmark(ConnectedPlayer p, JsonElement packet)
    {
        string verb = Str(packet, "op");
        if (verb == "list")
        {
            var names = p.Landmarks.Select(m => m.Name).Order(StringComparer.OrdinalIgnoreCase).ToArray();
            Send(p.PeerId, Packet(Protocol.LandmarkList, ("names", JsonSerializer.SerializeToElement(names))), Protocol.ChannelEvent);
            return;
        }
        string name = Str(packet, "name").Trim();
        if (!ValidLandmarkName(name)) { Notice(p, "Use a landmark name between 1 and 40 characters."); return; }
        int index = p.Landmarks.FindIndex(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));
        if (verb == "save")
        {
            if (index >= 0) { Notice(p, "A landmark with that name already exists. Choose another name or remove the old one first."); return; }
            if (p.Landmarks.Count >= LandmarkLimit) { Notice(p, $"You can save up to {LandmarkLimit} landmarks. Remove one first."); return; }
            if (p.Airborne || p.RideSpeed > 0.15 || !World.Passable(p.X, p.Y, p.Z))
            { Notice(p, "Stop on clear ground before saving this location."); return; }
            p.Landmarks.Add(new(name, p.X, p.Y, p.Z));
            if (!Persist(p)) { p.Landmarks.RemoveAt(p.Landmarks.Count - 1); Notice(p, "That landmark could not be saved. Try again."); return; }
            Notice(p, $"Saved landmark: {name}.");
            return;
        }
        if (index < 0) { Notice(p, "You have no landmark by that name."); return; }
        SavedLandmark waypoint = p.Landmarks[index];
        if (verb == "remove")
        {
            p.Landmarks.RemoveAt(index);
            if (!Persist(p)) { p.Landmarks.Insert(index, waypoint); Notice(p, "That landmark could not be removed. Try again."); return; }
            Notice(p, $"Removed landmark: {waypoint.Name}.");
            return;
        }
        if (verb != "guide") return;
        if (!World.InsideBounds(waypoint.X, waypoint.Y, waypoint.Z))
        { Notice(p, $"{waypoint.Name} is outside the current map."); return; }
        int dx = waypoint.X - p.X, dy = waypoint.Y - p.Y, dz = waypoint.Z - p.Z;
        // Send authoritative offsets, not cached client position. Use the
        // same relative cue words as ordinary following without changing it.
        Send(p.PeerId, Packet(Protocol.Tracked, ("relative", true), ("mode", "landmark"), ("tracking", true),
            ("name", waypoint.Name), ("dx", dx), ("dy", dy), ("dz", dz), ("facing", p.FacingDouble)), Protocol.ChannelEvent);
    }
}
