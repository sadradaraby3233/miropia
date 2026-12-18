using System.Globalization;

namespace OpenWorld.Server;

public sealed class Door
{
    public int Index;
    public required string Name;
    public required string Material;
    public int MinX, MaxX, MinY, MaxY, MinZ, MaxZ;
    public bool IsOpen;
    public required WorldArea Area;
    public WorldArea? Doorway;
    public int Cx => (MinX + MaxX) / 2;
    public int Cy => (MinY + MaxY) / 2;
    public int Cz => (MinZ + MaxZ) / 2;
    public bool ThroughY => (MaxY - MinY) < (MaxX - MinX);
    public const int DoorReach = 2;

    public void Apply() => Area.Active = !IsOpen;

    public bool WithinReach(int x, int y, int z)
    {
        int dx = x < MinX ? MinX - x : x > MaxX ? x - MaxX : 0;
        int dy = y < MinY ? MinY - y : y > MaxY ? y - MaxY : 0;
        int dz = z < MinZ ? MinZ - z : z > MaxZ ? z - MaxZ : 0;
        return dx * dx + dy * dy + dz * dz <= DoorReach * DoorReach;
    }

    public bool Covers(int x, int y, int z) =>
        x >= MinX && x <= MaxX && y >= MinY && y <= MaxY && z >= MinZ && z <= MaxZ;
}

public sealed class Sign
{
    public int Index;
    public required string Text;
    public int MinX, MaxX, MinY, MaxY, MinZ, MaxZ;
    public bool Contains(int x, int y, int z) =>
        x >= MinX && x <= MaxX && y >= MinY && y <= MaxY && z >= MinZ && z <= MaxZ;
}

public sealed record AmbienceDecl(int MinX, int MaxX, int MinY, int MaxY, int MinZ, int MaxZ, string Logical, double Volume);
public sealed record MusicDecl(int MinX, int MaxX, int MinY, int MaxY, int MinZ, int MaxZ, string Logical, double Volume, double Pitch);
public sealed record ItemDecl(string Kind, int X, int Y, int Z);

public sealed class MapLoadResult
{
    public bool Ok = true;
    public int LinesRead, Statements;
    public List<string> Problems = new();
    public int SpawnX = 4, SpawnY = 2, SpawnZ = 0, SpawnFacing = 0;
}

/// <summary>Reading a map from text: one statement per line, verb first,
/// two opposite corners then height, every number a whole count of 50 cm
/// units. Malformed lines are reported and skipped — one bad line costs
/// that line, not the world. The data format is unchanged, so every
/// existing map loads as-is.</summary>
public sealed class MapLoader
{
    private World _world = null!;
    private int _tileOrder, _zoneOrder;
    public List<Door> Doors { get; } = new();
    public List<Sign> Signs { get; } = new();
    public List<AmbienceDecl> Ambiences { get; } = new();
    public List<MusicDecl> MusicZones { get; } = new();
    public List<ItemDecl> ItemPlacements { get; } = new();
    private readonly List<(string Name, int MinX, int MaxX, int MinY, int MaxY, int MinZ, int MaxZ)> _rooms = new();
    public string DefaultMusic = "";
    public double DefaultMusicVolume, DefaultMusicPitch = 100.0;

    public string SerialiseAmbiences() => string.Join(";", Ambiences.Select(a =>
        $"{a.MinX},{a.MaxX},{a.MinY},{a.MaxY},{a.MinZ},{a.MaxZ},{a.Logical},{a.Volume.ToString(CultureInfo.InvariantCulture)}"));
    public string SerialiseMusicZones() => string.Join(";", MusicZones.Select(m =>
        $"{m.MinX},{m.MaxX},{m.MinY},{m.MaxY},{m.MinZ},{m.MaxZ},{m.Logical},{m.Volume.ToString(CultureInfo.InvariantCulture)},{m.Pitch.ToString(CultureInfo.InvariantCulture)}"));
    public string SerialiseDefaultMusic() => DefaultMusic.Length == 0 ? "" :
        $"{DefaultMusic},{DefaultMusicVolume.ToString(CultureInfo.InvariantCulture)},{DefaultMusicPitch.ToString(CultureInfo.InvariantCulture)}";
    public string SerialiseDoorStates() => string.Join(";", Doors.Select(d => $"{d.Index},{(d.IsOpen ? "1" : "0")}"));
    public string SerialiseDoorPositions() => string.Join(";", Doors.Select(d => $"{d.Index},{d.Name},{d.Material},{d.Cx},{d.Cy},{d.Cz}"));

    public Door? ReachableDoor(int x, int y, int z)
    {
        Door? best = null; int bestDist = int.MaxValue;
        foreach (Door d in Doors)
        {
            if (!d.WithinReach(x, y, z)) continue;
            int dist = (d.Cx - x) * (d.Cx - x) + (d.Cy - y) * (d.Cy - y);
            if (dist < bestDist) { bestDist = dist; best = d; }
        }
        return best;
    }

    public Sign? SignHere(int x, int y, int z)
    {
        Sign? best = null; double bestArea = 0;
        foreach (Sign s in Signs)
        {
            if (!s.Contains(x, y, z)) continue;
            double area = (s.MaxX - s.MinX) * (double)(s.MaxY - s.MinY);
            if (best is null || area < bestArea) { bestArea = area; best = s; }
        }
        return best;
    }

    public void Reset()
    {
        _tileOrder = 0; _zoneOrder = 0;
        Doors.Clear(); Signs.Clear(); Ambiences.Clear(); MusicZones.Clear(); ItemPlacements.Clear(); _rooms.Clear();
        DefaultMusic = ""; DefaultMusicVolume = 0; DefaultMusicPitch = 100.0;
    }

    /// <summary>Apply one statement at run time (the builder's path): the
    /// same parser the file goes through, never a second definition.</summary>
    public string AddStatement(string line)
    {
        string[] words = SplitStatement(line);
        if (words.Length == 0) return "that is not a statement";
        string result = Apply(words);
        if (result.Length == 0 && words[0].Equals("door", StringComparison.OrdinalIgnoreCase)) MakeDoorways();
        return result;
    }

    public string CheckStatement(string line)
    {
        var scratch = new MapLoader { _world = new World() };
        return scratch.AddStatement(line);
    }

    public MapLoadResult Load(World world, string path)
    {
        _world = world;
        var result = new MapLoadResult();
        if (!File.Exists(path))
        {
            result.Ok = false;
            result.Problems.Add("could not open " + path);
            return result;
        }
        string[] lines = File.ReadAllText(path).Split('\n');
        for (int n = 0; n < lines.Length; n++)
        {
            result.LinesRead++;
            string[] words = SplitStatement(lines[n]);
            if (words.Length == 0) continue;
            string problem = Apply(words);
            if (problem.Length == 0)
            {
                result.Statements++;
                if (words[0].Equals("spawn", StringComparison.OrdinalIgnoreCase) && words.Length >= 4)
                {
                    result.SpawnX = ParseInt(words[1]); result.SpawnY = ParseInt(words[2]); result.SpawnZ = ParseInt(words[3]);
                    result.SpawnFacing = words.Length > 4 ? ParseInt(words[4]) : 0;
                }
            }
            else result.Problems.Add($"line {n + 1}: {problem}");
        }
        CheckWalkable(result);
        MakeDoorways();
        result.Ok = result.Problems.Count == 0;
        return result;
    }

    private void CheckWalkable(MapLoadResult result)
    {
        foreach (var room in _rooms)
        {
            int standing = 0;
            for (int x = room.MinX; x <= room.MaxX; x++)
            for (int y = room.MinY; y <= room.MaxY; y++)
                if (_world.Passable(x, y, room.MinZ)) standing++;
            if (standing == 0) result.Problems.Add($"there is nowhere to stand in {room.Name}: every tile in it is blocked");
        }
        foreach (Door d in Doors)
        {
            bool wasOpen = d.IsOpen; d.IsOpen = true; d.Apply();
            int open = 0, total = 0;
            for (int x = d.MinX; x <= d.MaxX; x++)
            for (int y = d.MinY; y <= d.MaxY; y++)
            { total++; if (_world.Passable(x, y, d.MinZ)) open++; }
            d.IsOpen = wasOpen; d.Apply();
            if (open == 0) result.Problems.Add($"nobody can walk through {d.Name} even when it is open: something is standing in it");
            else if (open < total) result.Problems.Add($"{d.Name} says it is {total} tiles wide but only {open} of them can be walked through: something is in the way");
        }
    }

    private void MakeDoorways()
    {
        foreach (Door d in Doors)
        {
            if (d.Doorway is not null) continue;
            if (_world.DoorwayAt(d.Cx, d.Cy, d.Cz) is not null) continue;
            d.Doorway = _world.AddDoorway(DoorwayName(d), d.MinX, d.MaxX, d.MinY, d.MaxY, d.MinZ, d.MaxZ);
        }
    }

    private string DoorwayName(Door d)
    {
        int ax = d.Cx, ay = d.Cy, bx = d.Cx, by = d.Cy;
        if (d.ThroughY) { ay = d.MinY - 1; by = d.MaxY + 1; }
        else { ax = d.MinX - 1; bx = d.MaxX + 1; }
        string here = _world.ZoneAt(ax, ay, d.MinZ), there = _world.ZoneAt(bx, by, d.MinZ);
        bool hereNamed = here != _world.GeneralZone, thereNamed = there != _world.GeneralZone;
        if (hereNamed && thereNamed && here != there) return $"the doorway between {here} and {there}";
        if (hereNamed) return "the doorway of " + here;
        if (thereNamed) return "the doorway of " + there;
        return "the doorway of " + _world.GeneralZone;
    }

    private int NextPriority(int basePriority) => basePriority == 0 ? basePriority + _tileOrder++ : basePriority + _zoneOrder++;
    private static int ParseInt(string s) => double.TryParse(s, CultureInfo.InvariantCulture, out double v) ? (int)v : 0;
    private static double ParseDouble(string s) => double.TryParse(s, CultureInfo.InvariantCulture, out double v) ? v : 0.0;

    public static string[] SplitStatement(string line)
    {
        var words = new List<string>();
        var word = new System.Text.StringBuilder();
        foreach (char c in line)
        {
            if (c == '#') break;
            if (c <= ' ')
            {
                if (word.Length > 0) { words.Add(word.ToString()); word.Clear(); }
                continue;
            }
            word.Append(c);
        }
        if (word.Length > 0) words.Add(word.ToString());
        return words.ToArray();
    }

    private static string Rest(string[] words, int from) => from >= words.Length ? "" : string.Join(" ", words[from..]);

    private readonly record struct Box(int MinX, int MaxX, int MinY, int MaxY, int MinZ, int MaxZ)
    {
        public static Box Read(string[] w) => new(
            Math.Min(ParseInt(w[1]), ParseInt(w[3])), Math.Max(ParseInt(w[1]), ParseInt(w[3])),
            Math.Min(ParseInt(w[2]), ParseInt(w[4])), Math.Max(ParseInt(w[2]), ParseInt(w[4])),
            Math.Min(ParseInt(w[5]), ParseInt(w[6])), Math.Max(ParseInt(w[5]), ParseInt(w[6])));
    }

    private string Apply(string[] words)
    {
        string verb = words[0].ToLowerInvariant();
        switch (verb)
        {
            case "general":
                if (words.Length < 3) return "general needs a surface and a name: general carpet your bedroom";
                _world.GeneralSurface = words[1];
                _world.GeneralZone = Rest(words, 2);
                return "";
            case "bounds":
                if (words.Length < 4) return "bounds needs maxx maxy maxz";
                _world.BoundX = ParseInt(words[1]); _world.BoundY = ParseInt(words[2]); _world.BoundZ = ParseInt(words[3]);
                return "";
            case "spawn":
                return words.Length < 4 ? "spawn needs x y z" : "";
            case "item":
                if (words.Length < 5) return "item needs a kind and x y z";
                ItemPlacements.Add(new ItemDecl(words[1].ToLowerInvariant(), ParseInt(words[2]), ParseInt(words[3]), ParseInt(words[4])));
                return "";
            case "music":
                if (words.Length < 2) return "music needs a track";
                DefaultMusic = words[1];
                DefaultMusicVolume = words.Length > 2 ? ParseDouble(words[2]) : 0.0;
                DefaultMusicPitch = words.Length > 3 ? ParseDouble(words[3]) : 100.0;
                return "";
        }

        if (words.Length < 7) return verb + " needs two corners: x1 y1 x2 y2 z1 z2";
        Box box = Box.Read(words);
        switch (verb)
        {
            case "tile":
                if (words.Length < 8) return "tile needs a surface after the corners";
                _world.Add(words.Length > 8 ? Rest(words, 8) : _world.GeneralZone, box.MinX, box.MaxX, box.MinY, box.MaxY, box.MinZ, box.MaxZ,
                           NextPriority(0), AreaFlags.Zone, "standard", words[7]);
                return "";
            case "zone":
                if (words.Length < 9) return "zone needs a surface and a name after the corners";
                string zoneName = Rest(words, 8);
                _world.Add(zoneName.Length == 0 ? _world.GeneralZone : zoneName, box.MinX, box.MaxX, box.MinY, box.MaxY, box.MinZ, box.MaxZ,
                           NextPriority(50), AreaFlags.Zone, "standard", words[7]);
                _rooms.Add((zoneName, box.MinX, box.MaxX, box.MinY, box.MaxY, box.MinZ, box.MaxZ));
                return "";
            case "wall":
                if (words.Length < 8) return "wall needs a material after the corners";
                _world.Add(words.Length > 8 ? Rest(words, 8) : "a wall", box.MinX, box.MaxX, box.MinY, box.MaxY, box.MinZ, box.MaxZ,
                           10, AreaFlags.Solid, words[7], _world.GeneralSurface);
                return "";
            case "door":
            {
                if (words.Length < 9) return "door needs a material and a name after the corners";
                var area = _world.AddSolidRef(Rest(words, 8), box.MinX, box.MaxX, box.MinY, box.MaxY, box.MinZ, box.MaxZ, words[7]);
                Doors.Add(new Door { Index = Doors.Count, Name = Rest(words, 8), Material = words[7],
                    MinX = box.MinX, MaxX = box.MaxX, MinY = box.MinY, MaxY = box.MaxY, MinZ = box.MinZ, MaxZ = box.MaxZ, Area = area });
                return "";
            }
            case "doorway":
                if (words.Length < 8) return "doorway needs a name after the corners";
                _world.AddDoorway(Rest(words, 7), box.MinX, box.MaxX, box.MinY, box.MaxY, box.MinZ, box.MaxZ);
                return "";
            case "heat":
                if (words.Length < 8) return "heat needs a name after the corners";
                _world.Add(Rest(words, 7), box.MinX, box.MaxX, box.MinY, box.MaxY, box.MinZ, box.MaxZ,
                           NextPriority(50), AreaFlags.Heat, "standard", _world.GeneralSurface);
                return "";
            case "platform":
                if (words.Length < 9) return "platform needs a surface and a name after the corners";
                _world.AddPlatform(Rest(words, 8), box.MinX, box.MaxX, box.MinY, box.MaxY, box.MinZ, box.MaxZ, words[7]);
                return "";
            case "shower":
                if (words.Length < 8) return "shower needs a name after the corners";
                _world.AddShower(Rest(words, 7), box.MinX, box.MaxX, box.MinY, box.MaxY, box.MinZ, box.MaxZ);
                return "";
            case "sign":
                if (words.Length < 8) return "sign needs some text after the corners";
                Signs.Add(new Sign { Index = Signs.Count, Text = Rest(words, 7),
                    MinX = box.MinX, MaxX = box.MaxX, MinY = box.MinY, MaxY = box.MaxY, MinZ = box.MinZ, MaxZ = box.MaxZ });
                return "";
            case "ambience":
                if (words.Length < 8) return "ambience needs a sound after the corners";
                Ambiences.Add(new AmbienceDecl(box.MinX, box.MaxX, box.MinY, box.MaxY, box.MinZ, box.MaxZ, words[7],
                    words.Length > 8 ? ParseDouble(words[8]) : 0.0));
                return "";
            case "music_zone":
                if (words.Length < 8) return "music_zone needs a track after the corners";
                MusicZones.Add(new MusicDecl(box.MinX, box.MaxX, box.MinY, box.MaxY, box.MinZ, box.MaxZ, words[7],
                    words.Length > 8 ? ParseDouble(words[8]) : 0.0, words.Length > 9 ? ParseDouble(words[9]) : 100.0));
                return "";
            default:
                return "unknown statement " + words[0];
        }
    }
}
