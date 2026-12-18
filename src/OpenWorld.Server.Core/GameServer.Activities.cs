using System.Globalization;
using System.Text.Json;
using OpenWorld.Engine.Storage;
using OpenWorld.Shared;

namespace OpenWorld.Server;

internal sealed record ActivityOption(string Label, string Next, string Result);
internal sealed record ActivityStep(string Id, WorkPlace At, string Action, string Result, string Item = "", string Next = "", ActivityOption[]? Choices = null);
internal sealed record ActivityDefinition(string Id, string Title, string Summary, int Pay, int CooldownSeconds, WorkPlace Start, ActivityStep[] Steps);
internal sealed record ActivityOrigin(int X, int Y, int Z, double Facing);
internal sealed record ActivityProgress(ActivityDefinition? Run = null, string Step = "", long Revision = 0,
    int RunsCompleted = 0, long CoinsEarned = 0, long EligibleAt = 0, ActivityOrigin? Origin = null, string[]? Spent = null);

public sealed partial class GameServer
{
    private const int ActivityLimit = 24, ActivitySteps = 12, ActivityFileLimit = 420_000;
    private const string ActivityEnd = "finish", ActivityExit = "leave";
    private static readonly JsonSerializerOptions ActivityJson = new() { PropertyNameCaseInsensitive = true, WriteIndented = true };
    private readonly Dictionary<string, ActivityDefinition> _activities = new(StringComparer.Ordinal);
    private string _activityFile = "", _activityBackup = "";
    private (long Length, DateTime Written)? _checkedCatalog;
    private long _catalogRevision;

    private sealed record ActivityEntry(string Label, string Op, string Id = "", string Choice = "");

    private void LoadActivities(string playersDirectory)
    {
        _activities.Clear(); _checkedCatalog = null; _workshop.Clear(); _catalogRevision = 0;
        _activityFile = Path.Combine(_serverDir, "data", "activities.json");
        _activityBackup = Path.Combine(playersDirectory, "activities-last-good.json");
        if (ReloadActivities()) return;
        if (!File.Exists(_activityBackup)) return;
        try
        {
            if (new FileInfo(_activityBackup).Length <= ActivityFileLimit && ParseActivities(File.ReadAllText(_activityBackup)) is { } good)
            { SetActivityCatalog(good); Log.Add("ACTIVITIES restored last valid catalog"); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { Log.Add("ACTIVITIES could not restore saved catalog"); }
    }

    private static (long Length, DateTime Written)? ContentStamp(string file)
    {
        var info = new FileInfo(file);
        return info.Exists ? (info.Length, info.LastWriteTimeUtc) : null;
    }

    private bool ReloadActivities()
    {
        try
        {
            var stamp = ContentStamp(_activityFile);
            if (stamp is null || stamp == _checkedCatalog) return false;
            _checkedCatalog = stamp;
            if (stamp.Value.Length > ActivityFileLimit) { Log.Add("ACTIVITIES rejected oversized catalog; previous version kept"); return false; }
            string text = File.ReadAllText(_activityFile);
            if (ParseActivities(text) is not { } definitions)
            { Log.Add("ACTIVITIES rejected invalid catalog; previous version kept"); return false; }
            SetActivityCatalog(definitions);
            if (!AtomicTextFile.TryWrite(_activityBackup, text)) Log.Add("ACTIVITIES last-good backup could not be updated");
            Log.Add($"ACTIVITIES catalog revision {_catalogRevision} loaded, {_activities.Count} definitions");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { Log.Add("ACTIVITIES invalid or unreadable update; previous version kept"); return false; }
    }

    private void StepActivities()
    {
        if (_tick % 180 != 0 || _activityFile.Length == 0) return;
        ReloadActivities();
        foreach (var p in AllPlayers()) ReconcileActivityUpdate(p);
    }

    private ActivityDefinition[]? ParseActivities(string text)
    {
        var definitions = JsonSerializer.Deserialize<ActivityDefinition[]>(text, ActivityJson);
        if (definitions is null || definitions.Length > ActivityLimit || !definitions.All(ValidActivity) ||
            definitions.Select(d => d.Id).Distinct(StringComparer.Ordinal).Count() != definitions.Length)
            return null;
        return definitions;
    }

    private void SetActivityCatalog(ActivityDefinition[] definitions)
    {
        _activities.Clear();
        foreach (var definition in definitions) _activities.Add(definition.Id, definition);
        _catalogRevision++;
        foreach (var player in AllPlayers()) ReconcileActivityUpdate(player);
    }

    private bool ValidActivity(ActivityDefinition? definition) => CheckActivity(definition, requireMap: true);

    private bool CheckActivity(ActivityDefinition? definition, bool requireMap)
    {
        bool Location(WorkPlace? place) => place is not null && WorkText(place.Label, 70) && WorkText(place.Approach, 230) &&
            (!requireMap || ValidWorkPlace(place));
        if (definition is null || definition.Id is null || !SafeContentId(definition.Id) || !WorkText(definition.Title, 70) ||
            !WorkText(definition.Summary, 190) || definition.Pay is < 0 or > 50 || definition.CooldownSeconds is < 0 or > 7200 ||
            definition.Pay > 0 && definition.CooldownSeconds < 45 || !Location(definition.Start) ||
            definition.Steps is not { Length: >= 1 and <= ActivitySteps }) return false;
        var stepIds = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < definition.Steps.Length; i++)
        {
            var step = definition.Steps[i];
            if (step is null || step.Id is null || !SafeContentId(step.Id) || step.Id is ActivityEnd or ActivityExit || !stepIds.TryAdd(step.Id, i) ||
                !Location(step.At) || !WorkText(step.Action, 125) || !WorkText(step.Result, 190) || step.Item is null || step.Next is null ||
                step.Item.Length > 0 && (!SafeContentId(step.Item) || Items.KindOf(step.Item) is null || step.Choices is not null)) return false;
        }
        for (int i = 0; i < definition.Steps.Length; i++)
        {
            var step = definition.Steps[i];
            bool Forward(string? next) => next is not null && (next.Length == 0 || next is ActivityEnd or ActivityExit || stepIds.TryGetValue(next, out int n) && n > i);
            if (!Forward(step.Next) || step.Choices is { } options && (options.Length is < 2 or > 5 ||
                options.Any(a => a is null || !WorkText(a.Label, 125) || !WorkText(a.Result, 190) || !Forward(a.Next)))) return false;
        }
        return true;
    }

    private ActivityProgress ReadActivityProgress(string raw)
    {
        if (raw.Length == 0) return new();
        try
        {
            var p = JsonSerializer.Deserialize<ActivityProgress>(Convert.FromBase64String(raw), ActivityJson);
            if (p is null || p.Step is null || p.Revision is < 0 or >= long.MaxValue || p.RunsCompleted < 0 || p.CoinsEarned < 0 || p.EligibleAt < 0)
                return new();
            if (p.Spent is { } spent && (spent.Length > ActivitySteps || spent.Any(s => s is null || !SafeContentId(s)))) return new();
            if (p.Run is { } saved && (!CheckActivity(saved, requireMap: false) || !saved.Steps.Any(s => s.Id == p.Step))) return p with { Run = null, Step = "", Origin = null, Spent = null };
            return p;
        }
        catch (Exception ex) when (ex is FormatException or JsonException) { return new(); }
    }

    private static string WriteActivityProgress(ActivityProgress p) => p == new ActivityProgress() ? "" :
        Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(p));

    private void ActivityMenu(ConnectedPlayer p, string title, IEnumerable<ActivityEntry> entries) =>
        Send(p.PeerId, Packet(Protocol.ActivityMenu, ("title", title), ("revision", ActivityRevision(p)),
            ("entries", JsonSerializer.SerializeToElement(entries))), Protocol.ChannelEvent);

    private static string ActivityRevision(ConnectedPlayer p) => p.Activity.Revision.ToString(CultureInfo.InvariantCulture);

    private void OpenActivities(ConnectedPlayer p)
    {
        var profile = p.Activity;
        var entries = new List<ActivityEntry>();
        string title = "Eastgate activity board";
        if (profile.Run is { } run && run.Steps.FirstOrDefault(s => s.Id == profile.Step) is { } step)
        {
            title = $"{run.Title}. Current objective: {step.Action}." + (step.Item.Length == 0 ? "" : $" Requires {Items.DisplayOf(step.Item)} from your bag.");
            if (NearWork(p, step.At)) entries.Add(new(step.Action, step.Choices is null ? "do" : "choices", run.Id));
            entries.Add(new("Directions to the current objective", "guide_step", run.Id));
            entries.Add(new("Leave activity without pay", "leave", run.Id));
        }
        else
        {
            entries.AddRange(_activities.Values.OrderBy(a => a.Title, StringComparer.OrdinalIgnoreCase).Select(a => new ActivityEntry(a.Title +
                (a.Pay > 0 ? $", {a.Pay} coins" : ""), "details", a.Id)));
            if (entries.Count == 0) title += ". No activities published yet.";
        }
        entries.Add(new("Hear your activity record", "record"));
        if (CanEditWorld(p)) entries.Add(new("Open the activity workshop", "staff_menu"));
        ActivityMenu(p, title, entries);
    }

    private void DoActivity(ConnectedPlayer p, JsonElement root)
    {
        string op = Str(root, "op"), id = Str(root, "id");
        if (op.StartsWith("staff_", StringComparison.Ordinal)) { DoActivityWorkshop(p, op, id, root); return; }
        if (!ReconcileActivityUpdate(p)) return;
        var progress = p.Activity;
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (op == "menu") { OpenActivities(p); return; }
        if (op == "record") { Notice(p, $"Activities completed: {progress.RunsCompleted}. Coins earned: {progress.CoinsEarned}."); return; }
        if (op is "details" or "guide_start" && _activities.TryGetValue(id, out ActivityDefinition? card))
        {
            if (op == "guide_start") { WorkGuide(p, card.Start); return; }
            var items = new List<ActivityEntry> { new("Directions to the start", "guide_start", id), new("Back to activity board", "menu") };
            if (progress.Run is null && NearWork(p, card.Start) && now >= progress.EligibleAt)
                items.Insert(0, new("Start activity", "start", id, _catalogRevision.ToString(CultureInfo.InvariantCulture)));
            string wait = now < progress.EligibleAt ? $" Wait {progress.EligibleAt - now} seconds before your next activity." : "";
            ActivityMenu(p, $"{card.Title}. {card.Summary}{wait}", items); return;
        }
        if (op == "start")
        {
            if (Str(root, "revision") != ActivityRevision(p) || Str(root, "choice") != _catalogRevision.ToString(CultureInfo.InvariantCulture))
            { Notice(p, "That activity changed. Reopen it before starting."); return; }
            if (progress.Run is not null || !_activities.TryGetValue(id, out var start)) return;
            if (now < progress.EligibleAt) { Notice(p, "Wait before starting another activity."); return; }
            if (CanDoWork(p, start.Start) && SaveActivity(p, progress with { Run = start, Step = start.Steps[0].Id, Origin = new(p.X, p.Y, p.Z, p.FacingDouble), Spent = null }))
                Notice(p, $"Started {start.Title}. F12 tells you the first objective and gives directions.");
            return;
        }
        if (progress.Run is not { } run || run.Id != id || run.Steps.FirstOrDefault(s => s.Id == progress.Step) is not { } step) return;
        if (op == "guide_step") { WorkGuide(p, step.At); return; }
        if (op == "choices" && step.Choices is { } available && CanDoWork(p, step.At))
        {
            ActivityMenu(p, step.Action, available.Select((c, i) => new ActivityEntry(c.Label, "choose", run.Id,
                i.ToString(CultureInfo.InvariantCulture))).Append(new("Back to activity board", "menu")));
            return;
        }
        if (Str(root, "revision") != ActivityRevision(p)) { Notice(p, "That activity changed. Open F12 again."); return; }
        if (op == "leave")
        {
            if (SaveActivity(p, progress with { Run = null, Step = "", Origin = null, Spent = null })) Notice(p, "You left the activity without pay.");
            return;
        }
        string next = step.Next, result = step.Result;
        if (step.Choices is { } options)
        {
            if (op != "choose" || !int.TryParse(Str(root, "choice"), out int selection) || selection < 0 || selection >= options.Length) return;
            if (!CanDoWork(p, step.At)) return;
            next = options[selection].Next; result = options[selection].Result;
        }
        else if (op != "do" || !CanDoWork(p, step.At)) return;
        if (next.Length == 0)
        {
            int current = Array.IndexOf(run.Steps, step);
            next = current + 1 < run.Steps.Length ? run.Steps[current + 1].Id : ActivityEnd;
        }
        bool finish = next == ActivityEnd, leave = next == ActivityExit;
        var updated = leave ? progress with { Run = null, Step = "", Origin = null, Spent = null } : finish ? progress with { Run = null, Step = "", Origin = null, Spent = null, EligibleAt = now + run.CooldownSeconds,
            RunsCompleted = Math.Min(int.MaxValue - 1, progress.RunsCompleted) + 1,
            CoinsEarned = progress.CoinsEarned > long.MaxValue - run.Pay ? long.MaxValue : progress.CoinsEarned + run.Pay } : progress with { Step = next,
                Spent = step.Item.Length > 0 ? [.. (progress.Spent ?? []), step.Item] : progress.Spent };
        if (!SaveActivity(p, updated, step.Item, finish ? run.Pay : 0)) return;
        if (step.Item.Length > 0) SendHands(p);
        if (finish) CarePaymentNotice(p, result + $" Activity complete. You earned {run.Pay} coins. Balance {p.Money} coins.");
        else Notice(p, result + (leave ? " You left the activity without pay." : " Press F12 for the next objective."));
    }

    private bool SaveActivity(ConnectedPlayer p, ActivityProgress next, string item = "", int pay = 0)
    {
        if ((long)p.Money + pay > int.MaxValue) { Notice(p, "Spend some coins before collecting this reward."); return false; }
        if (item.Length > 0 && !p.Carrying.Take(item)) { Notice(p, $"Bring {Items.DisplayOf(item)} in your bag first."); return false; }
        var before = p.Activity;
        p.Activity = next with { Revision = before.Revision + 1 };
        p.Money += pay;
        if (Persist(p)) return true;
        p.Activity = before; p.Money -= pay;
        if (item.Length > 0) p.Carrying.Add(item);
        Notice(p, "Your activity could not be saved. Nothing changed.");
        return false;
    }

    private bool ReconcileActivityUpdate(ConnectedPlayer p)
    {
        var stale = p.Activity;
        if (stale.Run is not { } old) return true;
        bool stillOnBoard = _activities.TryGetValue(old.Id, out var current);
        if (current is not null && (ReferenceEquals(old, current) || JsonSerializer.Serialize(old) == JsonSerializer.Serialize(current))) return true;
        if (_catalogRevision == 0) return false; // no validated catalog yet, do not cancel a durable run
        if (p.CarryingPatient.Length > 0) ReleaseCarriedPatient(p);
        if (p.RidingKind.Length > 0) { p.RideSpeed = 0; DoDismount(p); }
        var origin = stale.Origin ?? new ActivityOrigin(old.Start.X, old.Start.Y, old.Start.Z, p.FacingDouble);
        bool clear = World.Passable(origin.X, origin.Y, origin.Z) && World.FloorUnder(origin.X, origin.Y, origin.Z) == origin.Z;
        var destination = clear ? origin : new ActivityOrigin(_spawnX, _spawnY, _spawnZ, _spawnFacing);
        int pay = (int)Math.Min(old.Pay / 2L, Math.Max(0L, (long)int.MaxValue - p.Money));
        long earned = stale.CoinsEarned > long.MaxValue - pay ? long.MaxValue : stale.CoinsEarned + pay;
        var previousPosition = (p.X, p.Y, p.Z, p.FacingDouble);
        (p.X, p.Y, p.Z, p.FacingDouble) = (destination.X, destination.Y, destination.Z, destination.Facing);
        foreach (string item in stale.Spent ?? []) p.Carrying.Add(item);
        p.Activity = stale with { Run = null, Step = "", Origin = null, Spent = null, EligibleAt = 0, Revision = stale.Revision + 1, CoinsEarned = earned };
        p.Money += pay;
        if (!Persist(p))
        {
            (p.X, p.Y, p.Z, p.FacingDouble) = previousPosition;
            foreach (string item in stale.Spent ?? []) p.Carrying.Take(item);
            p.Activity = stale; p.Money -= pay;
            if (_tick >= p.NextActivitySaveNotice) { p.NextActivitySaveNotice = _tick + 900; Notice(p, "This route was updated. The server is waiting to save your return to the start."); }
            return false;
        }
        TeleportPlayer(p, destination.X, destination.Y, destination.Z);
        p.FacingDouble = destination.Facing;
        SendState(p);
        if (stale.Spent is { Length: > 0 }) SendHands(p);
        CarePaymentNotice(p, $"The route you were on, {old.Title}, was {(stillOnBoard ? "updated" : "removed")}. " +
            (clear ? "You were returned to where you started." : "Your old starting tile is blocked, so you were returned to the world start.") +
            $" You received {pay} coins in compensation." + (stale.Spent is { Length: > 0 } ? " Your handed-in items were returned." : "") +
            (stillOnBoard ? " Please attempt the updated route again. Press F12 to get the new directions." : " Press F12 to choose another activity."));
        Log.Add($"ACTIVITIES update reset {p.Account.Name}: {old.Id}, paid {pay}, catalog revision {_catalogRevision}");
        return true;
    }

    private bool ProtectedActivityTile(Func<int, int, int, bool> blocked) => _activities.Values
        .Concat(AllPlayers().Select(p => p.Activity.Run).OfType<ActivityDefinition>())
        .Any(a => blocked(a.Start.X, a.Start.Y, a.Start.Z) || a.Steps.Any(s => blocked(s.At.X, s.At.Y, s.At.Z)));
}
