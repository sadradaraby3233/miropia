using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using OpenWorld.Engine.Storage;
using OpenWorld.Shared;

namespace OpenWorld.Server;

public sealed partial class GameServer
{
    private sealed record LiveDraft(string Token, long Version, long Until, string Summary, Func<bool> Apply);
    private readonly Dictionary<ulong, LiveDraft> _liveDrafts = new();
    private long _liveEditVersion;
    private static readonly JsonSerializerOptions BuildJson = new() { WriteIndented = true };

    private void SendBuildEditor(ConnectedPlayer p, string kind, string title, params (string, object?)[] values)
    {
        var fields = new List<(string, object?)> { ("kind", kind), ("title", title) };
        fields.AddRange(values);
        Send(p.PeerId, Packet(Protocol.BuilderEditor, fields.ToArray()), Protocol.ChannelEvent);
    }

    private static bool BuildNumber(JsonElement p, string field, double lo, double hi, out double value)
    {
        value = 0;
        return p.TryGetProperty(field, out var n) && n.ValueKind == JsonValueKind.Number && n.TryGetDouble(out value) &&
            double.IsFinite(value) && value >= lo && value <= hi;
    }

    private void DoLiveBuilder(ConnectedPlayer p, JsonElement packet)
    {
        if (!CanEditWorld(p)) { Notice(p, "Live editing requires Worldwright or Keystone rank."); return; }
        string op = Str(packet, "op"), kind = Str(packet, "kind"), id = Str(packet, "id").Trim().ToLowerInvariant();
        if (op == "discard") { _liveDrafts.Remove(p.PeerId); Notice(p, "Preview discarded. Nothing changed."); return; }
        if (op == "apply")
        {
            if (!_liveDrafts.Remove(p.PeerId, out var draft) || Str(packet, "token") != draft.Token || _tick >= draft.Until ||
                draft.Version != _liveEditVersion)
            { Notice(p, "That preview expired or the world changed. Make a new preview first."); return; }
            try
            {
                if (!draft.Apply()) { Notice(p, "The edit did not apply. The live data changed or the save failed. Preview again."); return; }
                _liveEditVersion++;
                Log.Add($"LIVE BUILD {p.Account.Name} {draft.Summary}");
                Notice(p, "Applied live and saved. " + draft.Summary);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
            { Log.Add("LIVE BUILD apply failed: " + ex.Message); Notice(p, "The edit could not be applied. Preview it again."); }
            return;
        }
        try
        {
            if (op == "open") { OpenLiveEditor(p, kind, id); return; }
            if (op != "preview") return;
            _liveDrafts.Remove(p.PeerId);
            var (summary, action) = BuildDraft(kind, id, packet);
            if (action is null) { Notice(p, summary); return; }
            string token = Guid.NewGuid().ToString("N");
            _liveDrafts[p.PeerId] = new(token, _liveEditVersion, _tick + 5 * 60 * 60, summary, action);
            SendBuildEditor(p, "confirm", summary + " This affects the running world and is saved for next time.", ("token", token));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        { Log.Add("LIVE BUILD read failed: " + ex.Message); Notice(p, "The current content could not be opened for editing."); }
    }

    private void OpenLiveEditor(ConnectedPlayer p, string kind, string id)
    {
        if (kind == "rules")
        {
            SendBuildEditor(p, kind, "Current survival rules", ("thirst", ThirstPerMinute), ("hunger", HungerPerMinute));
            return;
        }
        if (kind == "map") { SendBuildEditor(p, kind, "Preview a map addition"); return; }
        if (!SafeContentId(id)) { Notice(p, "Enter the exact content ID using letters, numbers, hyphen or underscore."); return; }
        if (kind == "item" && Items.KindOf(id) is { } item && File.Exists(Path.Combine(_itemsDir, id + ".json")))
            SendBuildEditor(p, kind, $"Edit item {id}", ("id", id), ("display", item.DisplayName), ("description", item.Description), ("weight", item.Weight));
        else if (kind == "npc" && Npcs.All.FirstOrDefault(n => n.Id == id && n.Animal is null) is { } npc && File.Exists(Path.Combine(_npcsDir, id + ".json")))
            SendBuildEditor(p, kind, $"Edit dialogue for {npc.DisplayName}", ("id", id), ("line", npc.LineFor("default", "")), ("greeting", npc.LineFor("greet", "")));
        else if (kind == "recipe" && _recipes.TryGetValue(id, out var recipe) && File.Exists(Path.Combine(_recipesDir, id + ".json")))
            SendBuildEditor(p, kind, $"Edit recipe {id}", ("id", id), ("needs", string.Join(", ", recipe.Requires.Select(r => $"{r.Key}:{r.Value}"))), ("makes", recipe.Makes));
        else Notice(p, "No editable file with that ID. Check the name and try again.");
    }

    private static bool TryBuildNeeds(string text, out Dictionary<string, int> needs)
    {
        needs = new(StringComparer.Ordinal);
        foreach (string part in text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            string[] f = part.Split(':', StringSplitOptions.TrimEntries);
            if (f.Length != 2 || !SafeContentId(f[0]) || !int.TryParse(f[1], NumberStyles.None, CultureInfo.InvariantCulture, out int count) ||
                count is < 1 or > 100 || !needs.TryAdd(f[0], count) || needs.Count > 12) return false;
        }
        return needs.Count > 0;
    }

    private (string Summary, Func<bool>? Action) BuildDraft(string kind, string id, JsonElement data)
    {
        if (kind == "map") return PrepareMapAddition(Str(data, "statement"));
        if (kind == "rules")
        {
            if (!BuildNumber(data, "thirst", 0, 120, out double t) || !BuildNumber(data, "hunger", 0, 120, out double h))
                return ("Use numbers from 0 to 120 for thirst and hunger per minute.", null);
            string? before = File.Exists(RulesPath) ? File.ReadAllText(RulesPath) : null;
            string text = JsonSerializer.Serialize(new { thirst_per_minute = t, hunger_per_minute = h }, BuildJson);
            return ($"Thirst per minute {t:0.##}, hunger per minute {h:0.##}.", () =>
            {
                if (!CommitBuiltFile(RulesPath, before, text)) return false;
                ThirstPerMinute = t; HungerPerMinute = h;
                return true;
            });
        }
        if (!SafeContentId(id)) return ("Use a simple content ID.", null);
        string dir = kind switch { "item" => _itemsDir, "npc" => _npcsDir, "recipe" => _recipesDir, _ => "" };
        if (dir.Length == 0 || !File.Exists(Path.Combine(dir, id + ".json"))) return ("No existing file for that ID.", null);
        string file = Path.Combine(dir, id + ".json");
        string original = File.ReadAllText(file);
        if (JsonNode.Parse(original) is not JsonObject record) return ("The content file is not an editable object.", null);
        string summary;
        Func<bool> refresh;
        switch (kind)
        {
            case "item" when Items.KindOf(id) is not null && string.Equals(record["name"]?.GetValue<string>() ?? id, id, StringComparison.Ordinal):
            {
                string display = Str(data, "display").Trim(), description = Str(data, "description").Trim();
                if (!WorkText(display, 70) || !WorkText(description, 300) || !BuildNumber(data, "weight", 0, 200, out double weight))
                    return ("Give the item a display name, description and a weight from 0 to 200 kilograms.", null);
                record["display"] = display; record["description"] = description; record["weight"] = weight;
                summary = $"{id}: display name {display}, weight {weight:0.##} kilograms. Description: {description}";
                refresh = () => Items.LoadFile(file);
                break;
            }
            case "npc" when Npcs.All.FirstOrDefault(n => n.Id == id && n.Animal is null) is { } npc:
            {
                string line = Str(data, "line").Trim(), greeting = Str(data, "greeting").Trim();
                if (!WorkText(line, 220) || greeting.Length > 0 && !WorkText(greeting, 120))
                    return ("Write the dialogue in up to 220 characters, and the optional greeting in up to 120.", null);
                if (record["says"] is not JsonObject says) { says = new JsonObject(); record["says"] = says; }
                says["default"] = line;
                if (greeting.Length == 0) says.Remove("greet"); else says["greet"] = greeting;
                summary = $"{npc.DisplayName} says: {line}" + (greeting.Length > 0 ? $" Greeting: {greeting}" : " Default greeting.");
                refresh = () =>
                {
                    npc.Says["default"] = line;
                    if (greeting.Length == 0) npc.Says.Remove("greet"); else npc.Says["greet"] = greeting;
                    return true;
                };
                break;
            }
            case "recipe" when _recipes.ContainsKey(id):
            {
                if (!TryBuildNeeds(Str(data, "needs"), out var needs) || needs.Keys.Any(n => Items.KindOf(n) is null) ||
                    !BuildNumber(data, "makes", 1, 100, out double makes) || makes != Math.Truncate(makes))
                    return ("Use existing item IDs, whole ingredient counts from 1 to 100 and a whole output count.", null);
                record["requires"] = JsonSerializer.SerializeToNode(needs); record["makes"] = (int)makes;
                summary = $"{id}: makes {makes}. Needs " + string.Join(", ", needs.Select(n => $"{n.Value} {Items.DisplayOf(n.Key)}")) + ".";
                refresh = () => { LoadRecipeFile(file); return true; };
                break;
            }
            default: return ("This content is not editable through that tool.", null);
        }
        string revised = record.ToJsonString(BuildJson);
        return (summary, () => CommitBuiltFile(file, original, revised) && refresh());
    }

    private static bool CommitBuiltFile(string file, string? before, string revised)
    {
        string? current = File.Exists(file) ? File.ReadAllText(file) : null;
        if (!string.Equals(current, before, StringComparison.Ordinal)) return false;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        return AtomicTextFile.TryWrite(file, revised + "\n");
    }

    private (string Summary, Func<bool>? Action) PrepareMapAddition(string statement)
    {
        statement = statement.Trim();
        if (!WorkText(statement, 240) || statement.Contains('#') || statement.Contains(';') || statement.Contains(','))
            return ("Enter one map line, without a comment or separators.", null);
        string[] words = MapLoader.SplitStatement(statement);
        if (words.Length < 5 || words[0] is not ("tile" or "zone" or "wall" or "door" or "platform" or "heat" or "shower" or "sign" or "item"))
            return ("Use tile, zone, wall, door, platform, heat, shower, sign or item. Global map directives cannot be changed live.", null);
        bool placeItem = words[0] == "item";
        var coords = new int[6];
        if (!placeItem && words.Length < 7) return ("Enter whole coordinates for both corners and the floor and ceiling.", null);
        for (int i = 0; i < (placeItem ? 3 : 6); i++)
            if (!int.TryParse(words[i + (placeItem ? 2 : 1)], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out coords[i]) || Math.Abs((long)coords[i]) > 100_000)
                return ("Map coordinates must be whole numbers within the current world.", null);
        if (placeItem)
        {
            if (Items.KindOf(words[1]) is null || !World.Passable(coords[0], coords[1], coords[2])) return ("Use an existing item and a clear tile.", null);
        }
        else if (!World.InsideBounds(coords[0], coords[1], coords[4]) || !World.InsideBounds(coords[2], coords[3], coords[5]) ||
            Math.Abs(coords[0] - coords[2]) > 64 || Math.Abs(coords[1] - coords[3]) > 64 || Math.Abs(coords[4] - coords[5]) > 20)
            return ("Keep a single addition within 65 by 65 map tiles and inside the world bounds.", null);
        if (Loader.CheckStatement(statement) is { Length: > 0 } problem) return ("Map preview: " + problem, null);
        bool obstructs = words[0] is "wall" or "door" or "platform" || placeItem && Items.KindOf(words[1])?.SizeHeight > 0;
        bool Contains(int x, int y, int z) => placeItem ? (x, y, z) == (coords[0], coords[1], coords[2]) :
            x >= Math.Min(coords[0], coords[2]) && x <= Math.Max(coords[0], coords[2]) && y >= Math.Min(coords[1], coords[3]) &&
            y <= Math.Max(coords[1], coords[3]) && z >= Math.Min(coords[4], coords[5]) && z <= Math.Max(coords[4], coords[5]);
        bool Occupied() => obstructs && (AllPlayers().Any(q => Contains(q.X, q.Y, q.Z) || Contains(q.X, q.Y, q.Z + 1) || Contains(q.X, q.Y, q.Z + 2)) ||
            Npcs.All.Any(q => !q.CareHidden && (Contains(q.X, q.Y, q.Z) || Contains(q.X, q.Y, q.Z + 1))) || Contains(_spawnX, _spawnY, _spawnZ) ||
            Loader.Doors.Any(d => Contains(d.Cx, d.Cy, d.MinZ)) || ProtectedActivityTile(Contains) || _work.Values.Any(w =>
                Contains(w.Start.X, w.Start.Y, w.Start.Z) || Contains(w.Finish.X, w.Finish.Y, w.Finish.Z) ||
                w.Steps.Any(s => Contains(s.At.X, s.At.Y, s.At.Z) || s.Pickup is { } site && Contains(site.X, site.Y, site.Z))));
        if (Occupied()) return ("That addition would obstruct a player, character, doorway or work station.", null);
        string prior = File.ReadAllText(_mapPath);
        return ($"Add to the map: {statement}.", () =>
        {
            if (Occupied() || placeItem && !World.Passable(coords[0], coords[1], coords[2]) ||
                !CommitBuiltFile(_mapPath, prior, prior.TrimEnd('\r', '\n') + "\n" + statement)) return false;
            if (Loader.AddStatement(statement).Length > 0) return false;
            if (placeItem) Items.Place(words[1], coords[0], coords[1], coords[2]);
            if (words[0] == "door") BroadcastWorldGeometry();
            return true;
        });
    }

    private void BroadcastWorldGeometry() => Broadcast(Packet(Protocol.World, ("doors", Loader.SerialiseDoorPositions()),
        ("states", Loader.SerialiseDoorStates()), ("ambiences", Loader.SerialiseAmbiences()), ("music", Loader.SerialiseDefaultMusic()),
        ("music_zones", Loader.SerialiseMusicZones()), ("geometry_only", true)), Protocol.ChannelEvent);
}
