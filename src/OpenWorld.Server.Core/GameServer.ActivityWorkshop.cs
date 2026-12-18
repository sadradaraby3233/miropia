using System.Globalization;
using System.Text.Json;
using OpenWorld.Engine.Storage;
using OpenWorld.Shared;

namespace OpenWorld.Server;

public sealed partial class GameServer
{
    private sealed record WorkshopDraft(ActivityDefinition Definition, long BaseRevision, bool New, string Token = "");
    private readonly Dictionary<ulong, WorkshopDraft> _workshop = new();

    private void WorkshopForm(ConnectedPlayer p, string form, string title, params (string, object?)[] values)
    {
        var parts = new List<(string, object?)> { ("form", form), ("title", title) };
        parts.AddRange(values);
        Send(p.PeerId, Packet(Protocol.ActivityEditor, parts.ToArray()), Protocol.ChannelEvent);
    }

    private string DescribeStation(WorkPlace at) => $"{at.Label}, east-west {at.X}, north-south {at.Y}, floor {at.Z}";

    private void OpenDraft(ConnectedPlayer p, WorkshopDraft draft)
    {
        var d = draft.Definition;
        var menu = new List<ActivityEntry> { new("Edit name, instructions, payout and cooldown", "staff_details_form"),
            new("Move the start to your current location", "staff_start_form"), new("Add an objective at your current location", "staff_step_form") };
        menu.AddRange(d.Steps.Select(s => new ActivityEntry($"Edit objective: {s.Action}", "staff_step_form", s.Id)));
        menu.Add(new("Preview and publish", "staff_preview"));
        menu.Add(new("Discard this draft", "staff_discard"));
        menu.Add(new("Back to the workshop", "staff_menu"));
        ActivityMenu(p, $"Draft for {d.Title}. {d.Steps.Length} objectives. Starts at {DescribeStation(d.Start)}. {d.Pay} coins.", menu);
    }

    private void DoActivityWorkshop(ConnectedPlayer p, string op, string id, JsonElement root)
    {
        if (!CanEditWorld(p)) { Notice(p, "The activity workshop requires Worldwright or Keystone rank."); return; }
        if (op == "staff_menu")
        {
            var list = new List<ActivityEntry> { new("Make an activity here", "staff_new_form") };
            if (_workshop.ContainsKey(p.PeerId)) list.Add(new("Continue editing your draft", "staff_draft"));
            list.AddRange(_activities.Values.OrderBy(a => a.Title).Select(a => new ActivityEntry($"Edit {a.Title}", "staff_edit", a.Id)));
            list.Add(new("Back to activities", "menu"));
            ActivityMenu(p, $"Activity workshop. Running catalog revision {_catalogRevision}.", list); return;
        }
        if (op == "staff_new_form") { WorkshopForm(p, "new", "New activity, starting where you stand", ("label", World.Describe(p.X, p.Y, p.Z))); return; }
        if (op == "staff_new")
        {
            string key = id.Trim().ToLowerInvariant();
            if (!SafeContentId(key) || _activities.ContainsKey(key) || _activities.Count >= ActivityLimit ||
                !TryActivityDetails(root, out string title, out string summary, out int pay, out int wait) ||
                !TryStationHere(p, Str(root, "label"), Str(root, "approach"), out WorkPlace? start))
            { Notice(p, "Use an unused activity ID, title, summary, payout and cooldown. Stand on clear ground and name the start."); return; }
            var created = new WorkshopDraft(new(key, title, summary, pay, wait, start!, []), _catalogRevision, true);
            _workshop[p.PeerId] = created;
            OpenDraft(p, created); return;
        }
        if (op == "staff_edit" && _activities.TryGetValue(id, out var existing))
        {
            var started = new WorkshopDraft(existing, _catalogRevision, false);
            _workshop[p.PeerId] = started;
            OpenDraft(p, started); return;
        }
        if (!_workshop.TryGetValue(p.PeerId, out WorkshopDraft? draft)) { Notice(p, "Open an activity draft first."); return; }
        if (op == "staff_draft") { OpenDraft(p, draft); return; }
        if (op == "staff_discard") { _workshop.Remove(p.PeerId); Notice(p, "Draft discarded. Live activities did not change."); return; }
        var definition = draft.Definition;
        switch (op)
        {
            case "staff_details_form":
                WorkshopForm(p, "details", $"Edit {definition.Title}", ("title_value", definition.Title), ("summary", definition.Summary),
                    ("pay", definition.Pay), ("cooldown", definition.CooldownSeconds)); return;
            case "staff_details":
                if (!TryActivityDetails(root, out string title, out string summary, out int pay, out int wait))
                { Notice(p, "Use a title, a summary, a payout from 0 to 50 coins and at least 45 seconds cooldown for a paid activity."); return; }
                definition = definition with { Title = title, Summary = summary, Pay = pay, CooldownSeconds = wait };
                break;
            case "staff_start_form":
                WorkshopForm(p, "start", "Move the start to where you stand", ("label", World.Describe(p.X, p.Y, p.Z)), ("approach", definition.Start.Approach)); return;
            case "staff_start":
                if (!TryStationHere(p, Str(root, "label"), Str(root, "approach"), out WorkPlace? start))
                { Notice(p, "Stand on clear ground and give this start a name and approach."); return; }
                definition = definition with { Start = start! }; break;
            case "staff_step_form":
                var step = definition.Steps.FirstOrDefault(s => s.Id == id);
                if (id.Length > 0 && step is null) return;
                WorkshopForm(p, "step", step is null ? "Add an objective at your current location" : "Edit " + step.Action,
                    ("id", id), ("label", step?.At.Label ?? World.Describe(p.X, p.Y, p.Z)), ("approach", step?.At.Approach ?? ""),
                    ("action_text", step?.Action ?? ""), ("result", step?.Result ?? ""), ("item", step?.Item ?? ""),
                    ("branches", step?.Choices is not null), ("choice_a", step?.Choices?.ElementAtOrDefault(0)?.Label ?? ""),
                    ("choice_b", step?.Choices?.ElementAtOrDefault(1)?.Label ?? "")); return;
            case "staff_step":
            {
                int existingIndex = Array.FindIndex(definition.Steps, s => s.Id == id);
                if (id.Length > 0 && existingIndex < 0 || id.Length == 0 && definition.Steps.Length >= ActivitySteps)
                { Notice(p, "That objective does not exist, or the draft already has twelve objectives."); return; }
                var before = existingIndex >= 0 ? definition.Steps[existingIndex] : null;
                WorkPlace? at = before?.At;
                string label = Str(root, "label").Trim(), approach = Str(root, "approach").Trim();
                if (at is null || Bool(root, "move"))
                {
                    if (!TryStationHere(p, label, approach, out at)) { Notice(p, "Stand on clear ground and name the objective location."); return; }
                }
                else if (WorkText(label, 70) && WorkText(approach, 230)) at = at with { Label = label, Approach = approach };
                string action = Str(root, "action_text").Trim(), result = Str(root, "result").Trim(), item = Str(root, "item").Trim().ToLowerInvariant();
                string choiceA = Str(root, "choice_a").Trim(), choiceB = Str(root, "choice_b").Trim();
                if (!WorkText(action, 125) || !WorkText(result, 190) || item.Length > 0 && (!SafeContentId(item) || Items.KindOf(item) is null || before?.Choices is not null))
                { Notice(p, "Give the objective clear text and result. A delivery uses an existing item ID."); return; }
                ActivityOption[]? choices = before?.Choices;
                if (choices is null && (choiceA.Length > 0 || choiceB.Length > 0))
                {
                    if (!WorkText(choiceA, 125) || !WorkText(choiceB, 125) || choiceA.Equals(choiceB, StringComparison.OrdinalIgnoreCase) || item.Length > 0)
                    { Notice(p, "A choice needs two different labels and cannot also consume an item."); return; }
                    // An authored choice can end the activity early or continue.
                    choices = [new(choiceA, "", result), new(choiceB, ActivityExit, "You chose to stop here.")];
                }
                else if (choices is { Length: >= 2 } && WorkText(choiceA, 125) && WorkText(choiceB, 125) &&
                    !choiceA.Equals(choiceB, StringComparison.OrdinalIgnoreCase))
                {
                    choices = choices.ToArray();
                    choices[0] = choices[0] with { Label = choiceA };
                    choices[1] = choices[1] with { Label = choiceB };
                }
                WorkPlace position = at!;
                var newStep = new ActivityStep(before?.Id ?? "step_" + (definition.Steps.Length + 1).ToString(CultureInfo.InvariantCulture),
                    position, action, result, item, before?.Next ?? "", choices);
                ActivityStep[] choicesUpdated = existingIndex >= 0 ? definition.Steps.ToArray() : [.. definition.Steps, newStep];
                if (existingIndex >= 0) choicesUpdated[existingIndex] = newStep;
                definition = definition with { Steps = choicesUpdated }; break;
            }
            case "staff_preview":
            {
                if (draft.BaseRevision != _catalogRevision) { Notice(p, "Someone changed the running catalog. Start a new draft from the latest version."); return; }
                if (!ValidActivity(definition)) { Notice(p, "The draft is not ready. It needs at least one valid objective and all branches must lead forward."); return; }
                string token = Guid.NewGuid().ToString("N");
                _workshop[p.PeerId] = draft with { Token = token };
                string route = string.Join(" ", definition.Steps.Select(s => s.Action + " at " + s.At.Label + "."));
                WorkshopForm(p, "confirm", $"Publish {definition.Title}? {definition.Pay} coins. Start at {definition.Start.Label}. " + route +
                    " Players on the changed activity return to where they started, are told to retry, and receive half the old payout.", ("token", token));
                return;
            }
            case "staff_publish":
                PublishActivityDraft(p, draft, Str(root, "token")); return;
            default: return;
        }
        var updated = draft with { Definition = definition, Token = "" };
        _workshop[p.PeerId] = updated;
        OpenDraft(p, updated);
    }

    private bool TryStationHere(ConnectedPlayer p, string label, string approach, out WorkPlace? place)
    {
        place = new(label.Trim(), p.X, p.Y, p.Z, approach.Trim());
        if (p.Airborne || p.RidingKind.Length > 0 || p.Sitting || !ValidWorkPlace(place)) { place = null; return false; }
        return true;
    }

    private static bool TryActivityDetails(JsonElement data, out string name, out string summary, out int pay, out int cooldown)
    {
        name = Str(data, "title_value").Trim(); summary = Str(data, "summary").Trim(); pay = cooldown = 0;
        if (!WorkText(name, 70) || !WorkText(summary, 190) || !BuildNumber(data, "pay", 0, 50, out double wage) || wage != Math.Truncate(wage) ||
            !BuildNumber(data, "cooldown", 0, 7200, out double wait) || wait != Math.Truncate(wait) || wage > 0 && wait < 45) return false;
        pay = (int)wage; cooldown = (int)wait; return true;
    }

    private void PublishActivityDraft(ConnectedPlayer p, WorkshopDraft draft, string token)
    {
        if (token.Length == 0 || token != draft.Token || draft.BaseRevision != _catalogRevision || ContentStamp(_activityFile) != _checkedCatalog ||
            !ValidActivity(draft.Definition) || draft.New == _activities.ContainsKey(draft.Definition.Id))
        { Notice(p, "The activity preview is stale. Open a new draft before publishing."); return; }
        var next = _activities.Values.Where(a => a.Id != draft.Definition.Id).Append(draft.Definition).OrderBy(a => a.Id).ToArray();
        if (next.Length > ActivityLimit) { Notice(p, "The catalog has reached its limit."); return; }
        string saved = JsonSerializer.Serialize(next, ActivityJson);
        if (System.Text.Encoding.UTF8.GetByteCount(saved) > ActivityFileLimit) { Notice(p, "The catalog is too large."); return; }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_activityFile)!);
            if (!AtomicTextFile.TryWrite(_activityFile, saved)) { Notice(p, "The catalog could not be saved. The live version is unchanged."); return; }
            SetActivityCatalog(next);
            _checkedCatalog = ContentStamp(_activityFile);
            if (!AtomicTextFile.TryWrite(_activityBackup, saved)) Log.Add("ACTIVITIES last-good backup could not be updated");
            _workshop.Remove(p.PeerId);
            Log.Add($"ACTIVITIES {p.Account.Name} published {draft.Definition.Id} in revision {_catalogRevision}");
            Notice(p, $"Published {draft.Definition.Title} to the running world. No restart needed. Only runs on the changed activity were reset.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Notice(p, "The activity write could not be verified. Check the board before trying again."); }
    }
}
