using System.Globalization;
using System.Text.Json;
using OpenWorld.Engine.Storage;
using OpenWorld.Shared;

namespace OpenWorld.Server;

internal sealed record DeveloperPolicy(string[] DisabledSystems, string[] DisabledKeys);

public sealed partial class GameServer
{
    private static readonly (string Id, string Label)[] GameplaySystems =
    [
        ("animals", "Animals, including adopted dogs"), ("npcs", "People and NPC routines"), ("npc_life", "NPC chatter and greetings"),
        ("pets", "Adopted dogs, care and whistle response"), ("weather", "Weather and seasons"), ("work", "Courier and hospital assignments"),
        ("study", "University and doctor cases"), ("activities", "Activity board"), ("tickets", "Help desk"), ("trade", "Trade and gifts"),
        ("craft", "Crafting and recipe book"), ("cooking", "Cooking"), ("fire", "Fires"), ("survival", "Hunger, thirst, wetness and dirt"),
        ("injuries", "New fractures and NPC injury cases"), ("riding", "Bicycles"), ("tracking", "Tracking, locator and landmarks"),
        ("bag", "Inventory actions"), ("chat", "Chat and private messages"), ("balance", "Balancing on loose items"),
        ("jump", "Jumping and climbing")
    ];
    private static readonly string[] GameplayKeys =
    ["Up", "Down", "Left", "Right", "A", "D", "Q", "B", "C", "E", "G", "H", "I", "J", "K", "L", "M", "N", "P", "R", "S", "T", "U", "V", "W", "X", "Y", "Z",
     "Enter", "Space", "PageUp", "PageDown", "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F10", "F11", "F12", "Shift+A", "Shift+R", "Ctrl+Space", "Alt+P", "Slash"];
    private readonly HashSet<string> _disabledSystems = new(StringComparer.Ordinal);
    private readonly HashSet<string> _disabledKeys = new(StringComparer.OrdinalIgnoreCase);
    private long _policyRevision;
    private string _developerPolicy = "";

    private bool FeatureOn(string id) => !_disabledSystems.Contains(id);
    private bool KeyOn(string id) => !_disabledKeys.Contains(id);
    private bool AnyKey(params string[] ids) => ids.Any(KeyOn);
    private bool CanControlWorld(ConnectedPlayer p) => p.Account.IsAdmin || p.DevAdmin;

    private void LoadDeveloperPolicy(string playersDirectory)
    {
        _developerPolicy = Path.Combine(playersDirectory, "developer-policy.json");
        _disabledSystems.Clear(); _disabledKeys.Clear(); _policyRevision = 0;
        try
        {
            if (File.Exists(_developerPolicy) && JsonSerializer.Deserialize<DeveloperPolicy>(File.ReadAllText(_developerPolicy)) is { } policy)
            {
                _disabledSystems.UnionWith((policy.DisabledSystems ?? []).Where(k => GameplaySystems.Any(e => e.Id == k)));
                _disabledKeys.UnionWith((policy.DisabledKeys ?? []).Where(k => GameplayKeys.Contains(k, StringComparer.OrdinalIgnoreCase)));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { Log.Add("DEVELOPER policy could not be loaded; core and default systems remain available"); }
        RefreshFeatureEntities();
    }

    private void SendControlFlags(ConnectedPlayer p) => Send(p.PeerId, Packet(Protocol.DeveloperFlags,
        ("control", CanControlWorld(p)), ("keys", JsonSerializer.SerializeToElement(_disabledKeys.Order().ToArray()))), Protocol.ChannelEvent);

    private bool DeveloperActionEnabled(string action, JsonElement packet)
    {
        string op = Str(packet, "op");
        bool feature = action switch
        {
            Protocol.Animal => FeatureOn("animals") && (op is not ("track" or "track_list" or "survey") || FeatureOn("tracking")),
            Protocol.Pet => FeatureOn("animals") && FeatureOn("pets"),
            Protocol.Job => FeatureOn("work") && (!(op == "study" || op.StartsWith("study_", StringComparison.Ordinal) || op == "doctor") || FeatureOn("study")),
            Protocol.Activity => op.StartsWith("staff_", StringComparison.Ordinal) || FeatureOn("activities"),
            Protocol.Ticket => op == "set_rank" || FeatureOn("tickets"),
            Protocol.WeatherAsk => FeatureOn("weather"),
            Protocol.Buy or Protocol.Sell or Protocol.Trade or Protocol.Give or Protocol.GiveNpc or Protocol.Barter => FeatureOn("trade"),
            Protocol.Craft => FeatureOn("craft"),
            Protocol.Mount or Protocol.Ride => FeatureOn("riding"),
            Protocol.Track or Protocol.Landmark => FeatureOn("tracking"),
            Protocol.Inventory or Protocol.Drop or Protocol.Pickup or Protocol.Hand or Protocol.TakeOut or Protocol.Throw or Protocol.Gather => FeatureOn("bag"),
            Protocol.Chat or Protocol.Channel or Protocol.Private or Protocol.Social => FeatureOn("chat"),
            Protocol.Jump or Protocol.Climb => FeatureOn("jump"),
            _ => true
        };
        if (!feature) return false;
        return action switch
        {
            Protocol.Move => (Num(packet, "forward") == 0 || KeyOn(Num(packet, "forward") > 0 ? "Up" : "Down")) &&
                (Num(packet, "strafe") == 0 || (Num(packet, "strafe") > 0 ? KeyOn("D") : KeyOn("Q"))),
            Protocol.Turn => Num(packet, "degrees") == 0 || KeyOn(Num(packet, "degrees") > 0 ? "Right" : "Left"),
            Protocol.Ride => (Num(packet, "drive") <= 0 || KeyOn("Up")) && (Num(packet, "brake") <= 0 || KeyOn("Down")) &&
                (Num(packet, "steer") == 0 || KeyOn(Num(packet, "steer") > 0 ? "Right" : "Left")),
            Protocol.Use or Protocol.Space => KeyOn("Space"), Protocol.Talk => KeyOn("Enter"), Protocol.Look => KeyOn("L"),
            Protocol.Job => KeyOn("J"), Protocol.Craft => KeyOn("E"), Protocol.Trade or Protocol.Buy or Protocol.Sell or Protocol.Barter or Protocol.GiveNpc => KeyOn("X"),
            Protocol.Health => KeyOn("H"), Protocol.Jump => KeyOn("Ctrl+Space"), Protocol.Sit => KeyOn("R"),
            Protocol.Climb => KeyOn(Bool(packet, "up") ? "PageUp" : "PageDown"),
            Protocol.Nearby => KeyOn("P"),
            Protocol.Pet => KeyOn("Alt+P"), Protocol.Animal => op == "survey" ? KeyOn("A") : op is "track" or "track_list" ? KeyOn("Shift+A") : KeyOn("F7"),
            Protocol.WeatherAsk => KeyOn("F10"), Protocol.Ticket => op == "set_rank" || KeyOn("F11"),
            Protocol.Activity => op.StartsWith("staff_", StringComparison.Ordinal) || KeyOn("F12"),
            Protocol.Online => KeyOn("F1"), Protocol.Stats => KeyOn("F2"), Protocol.Ping => KeyOn("F3"), Protocol.Channel => KeyOn("F5"),
            Protocol.Landmark => KeyOn("F6"), Protocol.Mount or Protocol.Dismount => KeyOn("B"), Protocol.Time => KeyOn("C"),
            Protocol.Chat => KeyOn("Slash"), Protocol.Spire => KeyOn("Shift+R"), Protocol.Thirst => AnyKey("S", "V"), Protocol.Hunger => KeyOn("U"),
            Protocol.Dirty => KeyOn("W"), Protocol.Gather or Protocol.Pickup => KeyOn("G"), Protocol.Interact => KeyOn("T"),
            Protocol.Track => Str(packet, "mode") switch { "items" => KeyOn("M"), "places" => KeyOn("K"), "npcs" => KeyOn("Y"),
                "start" => Str(packet, "kind") switch { "item" => KeyOn("M"), "place" => KeyOn("K"), "person" => KeyOn("Y"), _ => true }, _ => KeyOn("N") },
            _ => true
        };
    }

    private void DoDeveloper(ConnectedPlayer p, JsonElement request)
    {
        if (!CanControlWorld(p)) { Notice(p, "The control desk requires Developer or Keystone rank."); return; }
        string op = Str(request, "op"), kind = Str(request, "kind"), id = Str(request, "id");
        if (op.StartsWith("file_", StringComparison.Ordinal)) { DoContentDesk(p, op, request); return; }
        if (op == "list")
        {
            bool keys = kind == "keys";
            var rows = keys ? GameplayKeys.Select(k => new { Id = k, Label = k, Enabled = KeyOn(k) }) :
                GameplaySystems.Select(s => new { s.Id, s.Label, Enabled = FeatureOn(s.Id) });
            Send(p.PeerId, Packet(Protocol.DeveloperControls, ("kind", keys ? "keys" : "systems"),
                ("revision", _policyRevision.ToString(CultureInfo.InvariantCulture)), ("entries", JsonSerializer.SerializeToElement(rows))), Protocol.ChannelEvent);
            return;
        }
        if (op != "set" || kind is not ("keys" or "systems") ||
            Str(request, "revision") != _policyRevision.ToString(CultureInfo.InvariantCulture) ||
            !request.TryGetProperty("enabled", out var flag) || flag.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        { Notice(p, "Reopen the control list before changing a setting."); return; }
        bool key = kind == "keys", enabled = flag.GetBoolean();
        if (key ? !GameplayKeys.Contains(id, StringComparer.OrdinalIgnoreCase) : !GameplaySystems.Any(s => s.Id == id))
        { Notice(p, "That switch isn't available. Alt+D and session recovery cannot be disabled."); return; }
        var systems = new HashSet<string>(_disabledSystems, StringComparer.Ordinal);
        var keysNext = new HashSet<string>(_disabledKeys, StringComparer.OrdinalIgnoreCase);
        var list = key ? keysNext : systems;
        if (enabled ? !list.Remove(id) : !list.Add(id)) { Notice(p, "That setting is already in effect."); return; }
        if (!AtomicTextFile.TryWrite(_developerPolicy, JsonSerializer.Serialize(new DeveloperPolicy(systems.Order().ToArray(), keysNext.Order().ToArray()), BuildJson)))
        { Notice(p, "The policy could not be saved. Nothing changed."); return; }
        _disabledSystems.Clear(); _disabledSystems.UnionWith(systems);
        _disabledKeys.Clear(); _disabledKeys.UnionWith(keysNext); _policyRevision++;
        ApplyPolicySwitch(key, id, enabled);
        Log.Add($"DEVELOPER {p.Account.Name} {(enabled ? "enabled" : "disabled")} {kind}:{id}");
        Notice(p, $"{id}: {(enabled ? "enabled" : "disabled")} in the running world.");
    }

    private void RefreshFeatureEntities()
    {
        foreach (var n in Npcs.All)
        {
            bool hide = n.Animal is null ? !FeatureOn("npcs") : !FeatureOn("animals") || _pets.ContainsKey(n.Id) && !FeatureOn("pets");
            if (hide == n.SystemHidden) continue;
            n.SystemHidden = hide; n.WalkRoute.Clear();
            if (n.Animal is { } animal) { animal.CalledBy = null; animal.AngryAt = null; }
        }
    }

    private void ApplyPolicySwitch(bool key, string id, bool enabled)
    {
        if (!key && id is "npcs" or "animals" or "pets") RefreshFeatureEntities();
        foreach (var p in AllPlayers().ToArray())
        {
            if (key)
            {
                if (!enabled && id.ToLowerInvariant() is "up" or "down" or "a" or "q" or "d" or "left" or "right")
                { p.MoveSpeed = 0; p.MoveIntentUntil = 0; p.TapActive = false; }
                SendControlFlags(p);
                continue;
            }
            if (!enabled && id is "npcs" or "npc_life") StopNpcVoice(p);
            if (!enabled && id == "npcs") ReleaseCarriedPatient(p);
            if (!enabled && id == "riding" && p.RidingKind.Length > 0) { p.RideSpeed = 0; DoDismount(p); }
            if (!enabled && id == "tracking") { p.TrackKind = ""; SendTracked(p, "stop", false); }
            if (!enabled && id == "balance") FinishBallBalance(p, "canceled");
            if (id == "weather")
            {
                p.LastWeather = "";
                if (enabled) PublishWeather(p);
                else Send(p.PeerId, Packet(Protocol.WeatherState, ("kind", "clear"), ("roof", "")), Protocol.ChannelEvent);
            }
            if (id == "fire")
            {
                p.LastFireSnapshot = "";
                if (enabled) SendFires(p);
                else Send(p.PeerId, Packet(Protocol.Fires, ("list", "")), Protocol.ChannelEvent);
            }
        }
    }
}
