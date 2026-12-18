using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using OpenWorld.Engine.Storage;
using OpenWorld.Shared;

namespace OpenWorld.Server;

public sealed partial class GameServer
{
    private static readonly string[] WorldDataFiles = ["rules", "activities", "work", "pets", "weather", "strolls", "induction-escort", "foundations-of-anatomy"];
    private const int MaxContentBytes = 450_000;

    private (string Path, string Kind)? AuthoredFile(string kind, string id)
    {
        if (!SafeContentId(id)) return null;
        return kind switch
        {
            "map" => (Path.Combine(Path.GetDirectoryName(_mapPath)!, id + ".map"), kind),
            "item" => (Path.Combine(_itemsDir, id + ".json"), kind),
            "npc" => (Path.Combine(_npcsDir, id + ".json"), kind),
            "recipe" => (Path.Combine(_recipesDir, id + ".json"), kind),
            "data" when WorldDataFiles.Contains(id, StringComparer.Ordinal) => (Path.Combine(_serverDir, "data", id + ".json"), kind),
            _ => null
        };
    }

    private void ContentEditorReply(ConnectedPlayer p, string kind, string id, int line, int count, string text) =>
        Send(p.PeerId, Packet(Protocol.ContentEditor, ("kind", kind), ("id", id), ("line", line), ("count", count), ("text", text)), Protocol.ChannelEvent);

    private void DoContentDesk(ConnectedPlayer p, string op, JsonElement request)
    {
        string kind = Str(request, "kind"), id = Str(request, "id").Trim().ToLowerInvariant();
        if (AuthoredFile(kind, id) is not { } f) { Notice(p, "Choose a supported content type and a file ID, not a path."); return; }
        try
        {
            string? before = null;
            if (File.Exists(f.Path))
            {
                if (new FileInfo(f.Path).Length > MaxContentBytes) { Notice(p, "That file is too large for the console editor."); return; }
                before = File.ReadAllText(f.Path);
            }
            if (op == "file_create_map")
            {
                if (kind != "map" || before is not null) { Notice(p, "Use a new map ID."); return; }
                string name = Str(request, "label").Trim();
                if (!WorkText(name, 70) || name.Contains('#') || !BuildNumber(request, "width", 10, 256, out double width) ||
                    !BuildNumber(request, "height", 10, 256, out double height) || width != Math.Truncate(width) || height != Math.Truncate(height))
                { Notice(p, "Name the map and give it whole bounds from 10 to 256."); return; }
                string text = $"general concrete {name}\nbounds {width.ToString(CultureInfo.InvariantCulture)} {height.ToString(CultureInfo.InvariantCulture)} 12\nspawn 0 0 0 0\n";
                OfferContentDraft(p, $"Create map {id}, named {name}, with bounds {width} by {height} and a clear origin spawn. The current map stays loaded.",
                    () => CommitBuiltFile(f.Path, null, text.TrimEnd()));
                return;
            }
            if (before is null) { Notice(p, "That authored file does not exist."); return; }
            var lines = before.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n').Split('\n').ToList();
            if (!BuildNumber(request, "line", 1, lines.Count + 1, out double rawLine) || rawLine != Math.Truncate(rawLine))
            { Notice(p, $"Choose a whole line number from 1 to {lines.Count + 1}."); return; }
            int line = (int)rawLine;
            if (op == "file_read")
            {
                string selected = line <= lines.Count ? lines[line - 1] : "";
                if (selected.Length > 2000) { Notice(p, "That line exceeds the editor limit. Use a text editor on the host."); return; }
                ContentEditorReply(p, kind, id, line, lines.Count, selected);
                return;
            }
            if (op != "file_preview") return;
            string replacement = Str(request, "text");
            if (replacement.Length > 2000 || replacement.Any(char.IsControl)) { Notice(p, "Enter one line of up to 2000 characters."); return; }
            string oldLine = line <= lines.Count ? lines[line - 1] : "";
            if (oldLine != Str(request, "old")) { Notice(p, "That line changed since you opened it. Read it again."); return; }
            if (line <= lines.Count) lines[line - 1] = replacement; else lines.Add(replacement);
            string draft = string.Join('\n', lines);
            if (!ValidateAuthoredFile(kind, id, draft)) { Notice(p, "The full file would be invalid with that line. No edit was staged."); return; }
            bool live = kind is "item" or "npc" or "recipe" || kind == "data" && id is "activities" or "rules";
            if (kind == "map" && line > lines.Count - 1 && string.Equals(f.Path, _mapPath, StringComparison.Ordinal) &&
                oldLine.Length == 0 && MapLoader.SplitStatement(replacement).FirstOrDefault() is "sign" or "zone" or "tile" or "door" or "wall" or "platform" or "heat" or "shower" or "item")
            {
                var (summary, action) = PrepareMapAddition(replacement);
                if (action is null) { Notice(p, summary); return; }
                OfferContentDraft(p, summary + " The addition can be applied in the current map.", action);
                return;
            }
            OfferContentDraft(p, $"{id}, line {line}. Replace {SpokenSource(oldLine)} with {SpokenSource(replacement)}. " +
                (live ? "Apply to the running world." : "Save for the next world load; the running map and systems stay where they are."),
                () => CommitBuiltFile(f.Path, before, draft) && (!live || ApplyAuthoredFile(kind, id, f.Path)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException)
        { Log.Add("DEVELOPER content editing: " + ex.GetType().Name); Notice(p, "That authored file could not be opened or checked."); }
    }

    private static string SpokenSource(string text) => text.Length == 0 ? "a blank line" : text.Length > 180 ? text[..180] + " (continued)" : text;
    private void OfferContentDraft(ConnectedPlayer p, string title, Func<bool> change)
    {
        string token = Guid.NewGuid().ToString("N");
        _liveDrafts[p.PeerId] = new(token, _liveEditVersion, _tick + 5 * 60 * 60, title, change);
        SendBuildEditor(p, "confirm", title, ("token", token));
    }

    private bool ValidateAuthoredFile(string kind, string id, string text)
    {
        if (System.Text.Encoding.UTF8.GetByteCount(text) > MaxContentBytes) return false;
        if (kind == "map")
        {
            if (!BoundedMapSource(text)) return false;
            string temp = Path.Combine(Path.GetTempPath(), "miropia-map-check-" + Guid.NewGuid().ToString("N") + ".map");
            try
            {
                File.WriteAllText(temp, text);
                var map = new World();
                var loaded = new MapLoader().Load(map, temp);
                return loaded.Ok && map.Passable(loaded.SpawnX, loaded.SpawnY, loaded.SpawnZ);
            }
            finally { try { File.Delete(temp); } catch (IOException) { } }
        }
        using var doc = JsonDocument.Parse(text);
        JsonElement root = doc.RootElement;
        if (kind is "item" or "npc" or "recipe")
        {
            if (root.ValueKind != JsonValueKind.Object) return false;
            string temp = Path.Combine(Path.GetTempPath(), "miropia-content-check-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                File.WriteAllText(temp, text);
                if (kind == "item")
                {
                    var items = new ItemCatalogue(new World());
                    return Str(root, "name") == id && BuildNumber(root, "weight", 0, 200, out _) && items.LoadFile(temp) && items.KindOf(id) is not null;
                }
                if (kind == "npc")
                {
                    var npcs = new NpcRegistry();
                    if (Str(root, "id") != id || !WorkText(Str(root, "name"), 70) || !npcs.LoadFile(temp) || npcs.All.Count != 1) return false;
                    var made = npcs.All[0];
                    var live = Npcs.All.FirstOrDefault(n => n.Id == id);
                    return World.Passable(made.X, made.Y, made.Z) && made.Schedule.All(s => s.Hour is >= 0 and <= 23 && World.Passable(s.X, s.Y, made.Z)) &&
                        live?.Animal?.Species == made.Animal?.Species;
                }
                return Str(root, "recipe") == id && BuildNumber(root, "makes", 1, 100, out double makes) && makes == Math.Truncate(makes) &&
                    root.TryGetProperty("requires", out var need) && need.ValueKind == JsonValueKind.Object && need.EnumerateObject().Any() &&
                    need.EnumerateObject().All(f => Items.KindOf(f.Name) is not null && f.Value.ValueKind == JsonValueKind.Number && f.Value.TryGetInt32(out int count) && count is >= 1 and <= 100);
            }
            finally { try { File.Delete(temp); } catch (IOException) { } }
        }
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        return id switch
        {
            "rules" => root.ValueKind == JsonValueKind.Object && BuildNumber(root, "thirst_per_minute", 0, 120, out _) && BuildNumber(root, "hunger_per_minute", 0, 120, out _),
            "activities" => ParseActivities(text) is not null,
            "work" => JsonSerializer.Deserialize<WorkOrder[]>(text, options) is { Length: <= WorkLimit } work && work.All(ValidOrder) && work.Select(w => w.Id).Distinct().Count() == work.Length,
            "pets" => JsonSerializer.Deserialize<PetConfig>(text, options) is { Adoptable.Length: > 0 } pets && ValidWorkPlace(pets.Home) &&
                pets.Adoptable.All(k => Npcs.All.Any(n => n.Id == k && n.Animal?.Species == AnimalSpecies.Dog)),
            "weather" => JsonSerializer.Deserialize<WeatherRules>(text, options) is { PhaseTicks: >= 120 and <= 86400, DaysPerSeason: >= 1 and <= 31,
                Seasons.Length: >= 2 and <= 8, Roofs: not null, LowSpots: not null } weather &&
                weather.Seasons.All(s => s is not null && WorkText(s.Name, 24) && s.Pattern is { Length: >= 2 } && s.Pattern.All(w => w is not null && WeatherKinds.Contains(w))),
            "strolls" => JsonSerializer.Deserialize<StrollPlan[]>(text, options) is { Length: <= 24 } walks && walks.All(w => w is not null &&
                w.Stops is { Length: >= 2 } && w.Stops.All(s => s is not null && World.Passable(s.X, s.Y, 0)) &&
                w.Conversations is { Length: > 0 } && w.Conversations.All(c => c is { Length: >= 2 } && c.All(l => l is not null && l.Speaker is 0 or 1 && WorkText(l.Text, 220))) &&
                w.Leader != w.Partner && Npcs.All.Any(n => n.Id == w.Leader) && Npcs.All.Any(n => n.Id == w.Partner)),
            "induction-escort" => JsonSerializer.Deserialize<InductionEscortPlan>(text, options) is { Route.Length: >= 2 } guide && guide.Assignment is not null &&
                _work.TryGetValue(guide.Assignment, out var job) && job.Training && Npcs.All.Any(n => n.Id == guide.Npc && n.Animal is null) &&
                guide.Route.All(s => s is not null && World.Passable(s.X, s.Y, 0)),
            "foundations-of-anatomy" => JsonSerializer.Deserialize<DegreeCourse>(text, options) is { Pages.Length: >= 2, Exam.Length: >= 3 } degree &&
                ValidWorkPlace(degree.Library) && ValidWorkPlace(degree.University) && ValidWorkPlace(degree.Hospital) &&
                degree.Pages.All(page => page is not null && WorkText(page.Title, 70) && WorkText(page.Body, 900)) &&
                degree.Exam.All(q => q is not null && WorkText(q.Prompt, 180) && q.Choices is { Length: >= 2 } && q.Correct >= 0 && q.Correct < q.Choices.Length),
            _ => false
        };
    }

    private static bool BoundedMapSource(string text)
    {
        var lines = text.Split('\n');
        if (lines.Length > 1400) return false;
        foreach (string line in lines)
        {
            var words = MapLoader.SplitStatement(line);
            if (words.Length == 0) continue;
            string verb = words[0].ToLowerInvariant();
            int count = verb is "bounds" or "spawn" or "item" ? 3 : verb is "general" or "music" ? 0 : 6;
            int offset = verb == "item" ? 2 : 1;
            if (words.Length < offset + count) return false;
            for (int i = 0; i < count; i++)
                if (!int.TryParse(words[offset + i], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value) || Math.Abs((long)value) > 768)
                    return false;
            if (verb is "zone" or "door" && count == 6 &&
                (Math.Abs(int.Parse(words[1]) - int.Parse(words[3])) > 256 || Math.Abs(int.Parse(words[2]) - int.Parse(words[4])) > 256)) return false;
        }
        return true;
    }

    private bool ApplyAuthoredFile(string kind, string id, string file)
    {
        switch (kind)
        {
            case "item": return Items.LoadFile(file);
            case "recipe": LoadRecipeFile(file); return true;
            case "npc":
                var copy = new NpcRegistry();
                if (!copy.LoadFile(file) || Npcs.All.FirstOrDefault(n => n.Id == id) is not { } live) return false;
                var edited = copy.All.Single();
                live.DisplayName = edited.DisplayName; live.Schedule = edited.Schedule; live.Says = edited.Says;
                live.Sells = edited.Sells; live.Buys = edited.Buys; live.ShopHours = edited.ShopHours;
                live.JobResource = edited.JobResource; live.JobCount = edited.JobCount; live.JobPay = edited.JobPay; live.JobPitch = edited.JobPitch;
                return true;
            case "data" when id == "activities": _checkedCatalog = null; return ReloadActivities();
            case "data" when id == "rules": LoadRules(); return true;
            default: return false;
        }
    }
}
