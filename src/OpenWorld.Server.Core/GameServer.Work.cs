using System.Globalization;
using System.Text.Json;
using OpenWorld.Shared;

namespace OpenWorld.Server;

internal sealed record WorkPlace(string Label, int X, int Y, int Z, string Approach);
internal sealed record WorkStep(WorkPlace At, string Action, string Result, string Supply = "", double Kg = 0,
    WorkPlace? Pickup = null, string Actor = "", string[]? Options = null, int Correct = 0, string Retry = "");
internal sealed record WorkOrder(string Id, string Name, string Summary, string Kind, int Pay, int Experience,
    WorkPlace Start, WorkPlace Finish, List<WorkStep> Steps, bool Training = false);
internal sealed record WorkJournal(string Active = "", int Step = 0, bool HoldingSupply = false, long Revision = 0,
    int Deliveries = 0, int Shifts = 0, long Earned = 0, bool Trained = false, bool BookBorrowed = false, int PagesRead = 0,
    int ExamQuestion = 0, bool ExamPassed = false, bool DiplomaHeld = false, bool Credentialed = false, int DoctorCases = 0);

public sealed partial class GameServer
{
    private readonly Dictionary<string, WorkOrder> _work = new(StringComparer.Ordinal);
    private const int WorkReach = 3;
    private const int WorkLimit = 32;
    private sealed record WorkEntry(string Label, string Op, string Id = "", string Choice = "");

    private void LoadWork()
    {
        _work.Clear();
        string path = Path.Combine(_serverDir, "data", "work.json");
        if (!File.Exists(path)) return; // older/custom worlds can keep just the original gathering jobs
        try
        {
            var orders = JsonSerializer.Deserialize<List<WorkOrder>>(File.ReadAllText(path), new JsonSerializerOptions
            { PropertyNameCaseInsensitive = true }) ?? new();
            foreach (WorkOrder order in orders.Take(WorkLimit))
            {
                if (!ValidOrder(order) || !_work.TryAdd(order.Id, order))
                    Log.Add("work: skipped an invalid or duplicate order: " + order?.Id);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { Log.Add("work: could not load work.json: " + ex.Message); }
    }

    private static bool WorkText(string? s, int limit) => !string.IsNullOrWhiteSpace(s) && s.Length <= limit && !s.Any(char.IsControl);

    private bool ValidWorkPlace(WorkPlace? at) => at is not null && WorkText(at.Label, 70) && WorkText(at.Approach, 230) &&
        World.Passable(at.X, at.Y, at.Z) && World.FloorUnder(at.X, at.Y, at.Z) == at.Z;

    private bool ValidOrder(WorkOrder? order)
    {
        if (order is null || !WorkText(order.Id, 40) || !WorkText(order.Name, 55) || !WorkText(order.Summary, 200) ||
            order.Pay is < 1 or > 500 || order.Experience is < 0 or > 1000 ||
            order.Kind is not ("courier" or "care" or "doctor") || !ValidWorkPlace(order.Start) || !ValidWorkPlace(order.Finish) ||
            order.Steps is not { Count: >= 1 and <= 20 }) return false;
        bool courier = order.Kind == "courier";
        if (order.Training && (order.Kind != "care" || order.Experience != 0)) return false;
        return order.Steps.All(s => s is not null && ValidWorkPlace(s.At) && WorkText(s.Action, 105) && WorkText(s.Result, 180) &&
            s.Supply is not null && s.Actor is not null && (s.Actor.Length == 0 || Npcs.All.Any(n => n.Id == s.Actor && n.Animal is null)) &&
            (s.Options is null || order.Kind == "doctor" && s.Options.Length is >= 2 and <= 5 && s.Pickup is null &&
                s.Options.All(a => WorkText(a, 105)) && s.Correct >= 0 && s.Correct < s.Options.Length && WorkText(s.Retry, 180)) &&
            (courier ? s.Supply.Length == 0 && s.Pickup is null && s.Kg is > 0 and <= 10 : s.Kg == 0 &&
            (s.Supply.Length == 0 ? s.Pickup is null : Items.KindOf(s.Supply) is not null && ValidWorkPlace(s.Pickup))));
    }

    private static string WriteWork(WorkJournal journal) => journal == new WorkJournal() ? "" :
        Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(journal));

    private static WorkJournal ReadWork(string value)
    {
        if (value.Length == 0) return new();
        try
        {
            var j = JsonSerializer.Deserialize<WorkJournal>(Convert.FromBase64String(value));
            if (j is not null && j.Active is not null && j.Active.Length <= 40 && j.Revision is >= 0 and < long.MaxValue &&
                j.Step is >= 0 and <= 20 && j.Deliveries >= 0 && j.Shifts >= 0 && j.Earned >= 0 && j.PagesRead is >= 0 and <= 12 && j.ExamQuestion is >= 0 and <= 20 && j.DoctorCases >= 0) return j;
        }
        catch (Exception ex) when (ex is FormatException or JsonException) { }
        return new();
    }

    private double ParcelKg(ConnectedPlayer p) => _work.TryGetValue(p.Work.Active, out var work) && work.Kind == "courier"
        ? work.Steps.Skip(p.Work.Step).Sum(s => s.Kg) : 0;

    private bool NearWork(ConnectedPlayer p, WorkPlace at) => p.Z == at.Z && p.Within(at.X, at.Y, WorkReach) &&
        World.Passable(at.X, at.Y, at.Z) && World.BlockageBetween(p.X, p.Y, p.Z, at.X, at.Y, at.Z) < 0.001;

    private bool CanDoWork(ConnectedPlayer p, WorkPlace at)
    {
        if (p.Airborne || p.Sitting || p.RidingKind.Length > 0 || p.CarryingPatient.Length > 0 || p.DraggingId != 0 ||
            p.BalanceUntil > 0 || p.BalanceDownUntil > 0)
        { Notice(p, "Stand on the ground and free yourself from what you are doing first."); return false; }
        if (!NearWork(p, at)) { Notice(p, $"Get beside {at.Label}, with nothing in the way."); return false; }
        return true;
    }

    private static WorkPlace WorkTarget(WorkOrder w, WorkJournal j) => j.Step >= w.Steps.Count ? w.Finish :
        !j.HoldingSupply && w.Steps[j.Step].Pickup is { } source ? source : w.Steps[j.Step].At;

    private ItemKind? HeldWorkSupply(ConnectedPlayer p) => p.Work.DiplomaHeld ? Items.KindOf(DiplomaKind) :
        p.Work.HoldingSupply && _work.TryGetValue(p.Work.Active, out var work) &&
        p.Work.Step < work.Steps.Count ? Items.KindOf(work.Steps[p.Work.Step].Supply) : null;

    private bool TryUseWorkSupply(ConnectedPlayer p)
    {
        if (p.Work.DiplomaHeld)
        {
            if (!FeatureOn("study")) return false;
            if (_degree is not { } c || !NearWork(p, c.Hospital)) return false;
            FileDiploma(p, c);
            return true;
        }
        if (HeldWorkSupply(p) is null || !_work.TryGetValue(p.Work.Active, out var work) ||
            !FeatureOn("study") && work.Kind == "doctor" || !NearWork(p, WorkTarget(work, p.Work))) return false;
        CompleteWorkStep(p, work, p.Work, "");
        return true;
    }

    private string WorkStatus(WorkOrder work, WorkJournal j)
    {
        if (j.Step >= work.Steps.Count) return "Checklist complete. Return to sign off and collect your pay.";
        WorkStep step = work.Steps[j.Step];
        string cargo = work.Kind == "courier" ? $" {work.Steps.Count - j.Step} still in your custody." : "";
        string fetch = step.Pickup is null ? "" : j.HoldingSupply
            ? $" Holding {Items.DisplayOf(step.Supply)} in your right hand."
            : $" First collect {Items.DisplayOf(step.Supply)} from {step.Pickup.Label}.";
        return $"Task {j.Step + 1} of {work.Steps.Count}. {step.Action}.{fetch}{cargo}";
    }

    private static bool Qualified(WorkOrder w, WorkJournal j) => w.Kind switch
    {
        "courier" => j.Deliveries >= w.Experience,
        "doctor" => j.Credentialed && j.DoctorCases >= w.Experience,
        _ => w.Training ? !j.Trained : j.Trained && j.Shifts >= w.Experience
    };

    private static string WorkRequirement(WorkOrder w, WorkJournal j) => Qualified(w, j) ? "" : w.Training ? "Training is already signed off." :
        w.Kind == "doctor" && !j.Credentialed ? "Earn and file the university diploma first." :
        w.Kind == "care" && !j.Trained ? "Complete the mannequin practice first." :
        $"Complete {w.Experience} assignments on this board to unlock it.";

    private void WorkMenu(ConnectedPlayer p, string page)
    {
        var entries = new List<WorkEntry>();
        var j = p.Work;
        string title = "Work journal";
        switch (page)
        {
            case "courier":
            case "care":
            case "doctor":
                title = page switch { "courier" => "Courier dispatch", "doctor" => "Eastgate General doctor cases", _ => "Eastgate General shift board" };
                foreach (var offer in _work.Values.Where(w => w.Kind == page).OrderByDescending(w => w.Training).ThenBy(w => w.Experience).ThenBy(w => w.Name))
                {
                    string requirement = WorkRequirement(offer, j);
                    string access = requirement.Length == 0 ? "" : $". {requirement}";
                    entries.Add(new($"{offer.Name}, {offer.Pay} coins{access}", "offer", offer.Id));
                }
                if (entries.Count == 0) entries.Add(new("No postings in this world", "menu"));
                break;
            case "ledger":
                title = $"Work record. Helper training: {(j.Trained ? "complete" : "not complete")}. Courier runs completed: {j.Deliveries}. Hospital shifts completed: {j.Shifts}. Doctor cases completed: {j.DoctorCases}. Lifetime wages: {j.Earned} coins.";
                break;
            default:
                if (j.Active.Length > 0)
                {
                    if (_work.TryGetValue(j.Active, out WorkOrder? current) && j.Step <= current.Steps.Count)
                    {
                        title = $"{current.Name}. {WorkStatus(current, j)}";
                        if (NearWork(p, WorkTarget(current, j)))
                        {
                            if (j.Step < current.Steps.Count && current.Steps[j.Step].Pickup is not null && !j.HoldingSupply)
                                entries.Add(new($"Pick up {Items.DisplayOf(current.Steps[j.Step].Supply)}", "pickup", current.Id));
                            else if (j.Step == current.Steps.Count)
                                entries.Add(new($"Sign off and collect {current.Pay} coins", "finish", current.Id));
                            else if (current.Steps[j.Step].Options is not null)
                                entries.Add(new(current.Steps[j.Step].Action, "case_options", current.Id));
                            else
                                entries.Add(new(current.Steps[j.Step].Action, "step", current.Id));
                        }
                        entries.Add(new("Hear the next destination and approach", "guide", current.Id));
                    }
                    else title = "Your old assignment is no longer on this world's board.";
                    entries.Add(new("Abandon assignment (no pay)", "cancel", j.Active));
                }
                else
                {
                    entries.Add(new("Browse package delivery routes", "courier"));
                    entries.Add(new("Browse hospital care shifts", "care"));
                    if (_degree is not null) entries.Add(new("Browse hospital doctor cases", "doctor"));
                }
                if (_degree is not null) entries.Add(new("University and doctor qualification", "study"));
                entries.Add(new("Hear your work record", "ledger"));
                entries.Add(new("Ask a nearby person about gathering work", "legacy"));
                break;
        }
        if (page is "courier" or "care" or "doctor" or "ledger") entries.Add(new("Return to work journal", "menu"));
        SendWorkMenu(p, title, entries);
    }

    private void SendWorkMenu(ConnectedPlayer p, string title, List<WorkEntry> entries) =>
        Send(p.PeerId, Packet(Protocol.WorkMenu, ("title", title), ("revision", WorkRevision(p)),
            ("entries", JsonSerializer.SerializeToElement(entries))), Protocol.ChannelEvent);

    private static string WorkRevision(ConnectedPlayer p) => p.Work.Revision.ToString(CultureInfo.InvariantCulture);

    private void WorkGuide(ConnectedPlayer p, WorkPlace at) =>
        Send(p.PeerId, Packet(Protocol.WorkGuide, ("name", at.Label), ("approach", at.Approach), ("dx", at.X - p.X),
            ("dy", at.Y - p.Y), ("dz", at.Z - p.Z), ("facing", p.FacingDouble)), Protocol.ChannelEvent);

    private bool ApplyWork(ConnectedPlayer p, WorkJournal next, int pay = 0)
    {
        if ((long)p.Money + pay > int.MaxValue)
        { Notice(p, "Your coin balance is full. Spend some coins before collecting this pay."); return false; }
        var previous = p.Work;
        int money = p.Money;
        p.Work = next with { Revision = previous.Revision + 1 };
        p.Money += pay;
        if (Persist(p)) return true;
        p.Work = previous;
        p.Money = money;
        Notice(p, "Your work could not be saved. Nothing changed. Try again.");
        return false;
    }

    private void DoWork(ConnectedPlayer p, JsonElement root)
    {
        string op = Str(root, "op"), id = Str(root, "id");
        if (op.Length == 0 || op == "legacy") { DoJobContract(p); return; }
        if (op == "study" || op.StartsWith("study_", StringComparison.Ordinal))
        { DoStudy(p, op, id, Str(root, "revision")); return; }
        if (op is "menu" or "care" or "courier" or "doctor" or "ledger") { WorkMenu(p, op); return; }
        var j = p.Work;
        _work.TryGetValue(id, out WorkOrder? offer);
        if (!FeatureOn("study") && offer?.Kind == "doctor") { Notice(p, "Doctor cases are paused."); return; }
        if (op == "offer" && offer is not null)
        {
            var choices = new List<WorkEntry> { new($"Directions to {offer.Start.Label}", "start_guide", id) };
            if (j.Active.Length == 0 && Qualified(offer, j) && NearWork(p, offer.Start))
                choices.Insert(0, new("Accept this assignment", "accept", id));
            choices.Add(new("Return to the board", offer.Kind));
            string locked = WorkRequirement(offer, j);
            SendWorkMenu(p, $"{offer.Name}. {offer.Summary} {offer.Pay} coins. {locked}", choices);
            return;
        }
        if (op == "start_guide" && offer is not null) { WorkGuide(p, offer.Start); return; }
        if (op is "accept" or "cancel" or "pickup" or "step" or "case_choice" or "finish")
        {
            if (Str(root, "revision") != WorkRevision(p)) { Notice(p, "Your journal changed. Press J to reopen it."); return; }
        }
        if (op == "accept" && offer is not null && j.Active.Length == 0)
        {
            if (!Qualified(offer, j)) { Notice(p, WorkRequirement(offer, j)); return; }
            if (j.DiplomaHeld) { Notice(p, "Hand in the diploma before starting another assignment."); return; }
            if (!CanDoWork(p, offer.Start) || !ApplyWork(p, j with { Active = id, Step = 0, HoldingSupply = false })) return;
            Notice(p, $"Assignment accepted. {WorkStatus(offer, p.Work)} Press J for directions.");
            return;
        }
        if (id.Length == 0 || id != j.Active) return;
        if (op == "cancel")
        {
            if (ApplyWork(p, j with { Active = "", Step = 0, HoldingSupply = false }))
            {
                SendHands(p);
                Notice(p, "Assignment closed without pay. Remaining work cargo and supplies were checked back in.");
            }
            return;
        }
        if (offer is null || j.Step > offer.Steps.Count) return;
        WorkPlace next = WorkTarget(offer, j);
        if (op == "guide") { WorkGuide(p, next); return; }
        if (op == "pickup" && j.Step < offer.Steps.Count && offer.Steps[j.Step].Pickup is not null && !j.HoldingSupply)
        {
            if (!CanDoWork(p, next)) return;
            if (p.RightHand.Length != 0 || HeldWorkSupply(p) is not null) { Notice(p, "Clear your right hand before picking up the supply."); return; }
            var step = offer.Steps[j.Step];
            if (ApplyWork(p, j with { HoldingSupply = true }))
            {
                SendHands(p);
                Notice(p, $"You pick up {Items.DisplayOf(step.Supply)} in your right hand. Bring it to {step.At.Label}. Press J for directions.");
            }
        }
        else if (op == "case_options" && j.Step < offer.Steps.Count && offer.Steps[j.Step].Options is { } options && CanDoWork(p, next))
            SendWorkMenu(p, offer.Steps[j.Step].Action, options.Select((a, i) => new WorkEntry(a, "case_choice", offer.Id,
                i.ToString(CultureInfo.InvariantCulture))).Append(new("Return to work journal", "menu")).ToList());
        else if (op is "step" or "case_choice" && j.Step < offer.Steps.Count)
            CompleteWorkStep(p, offer, j, op == "case_choice" ? Str(root, "choice") : "");
        else if (op == "finish" && j.Step == offer.Steps.Count && CanDoWork(p, next))
        {
            int Increment(int n) => n < int.MaxValue ? n + 1 : n;
            var completed = j with { Active = "", Step = 0, HoldingSupply = false,
                Deliveries = offer.Kind == "courier" ? Increment(j.Deliveries) : j.Deliveries,
                Shifts = offer.Kind == "care" && !offer.Training ? Increment(j.Shifts) : j.Shifts,
                Trained = j.Trained || offer.Training,
                DoctorCases = offer.Kind == "doctor" ? Increment(j.DoctorCases) : j.DoctorCases,
                Earned = j.Earned > long.MaxValue - offer.Pay ? long.MaxValue : j.Earned + offer.Pay };
            if (!ApplyWork(p, completed, offer.Pay)) return;
            CarePaymentNotice(p, $"{offer.Name} complete. You earned {offer.Pay} coins. Your balance is {p.Money} coins.");
            Log.Add($"WORK {p.Account.Name} completed {offer.Id} for {offer.Pay}");
        }
    }
    private void CompleteWorkStep(ConnectedPlayer p, WorkOrder work, WorkJournal j, string choice)
    {
        WorkStep step = work.Steps[j.Step];
        if (step.Pickup is not null && !j.HoldingSupply) { Notice(p, "Pick up the requested supply first. Press J for directions."); return; }
        if (!CanDoWork(p, step.At)) return;
        Npc? actor = Npcs.All.FirstOrDefault(n => n.Id == step.Actor && !n.CareHidden && !_patients.ContainsKey(n.Id) &&
            n.Z == step.At.Z && n.Within(p.X, p.Y, WorkReach) && n.Within(step.At.X, step.At.Y, WorkReach) &&
            World.BlockageBetween(p.X, p.Y, p.Z, n.X, n.Y, n.Z) < 0.001);
        if (step.Actor.Length > 0 && actor is null) { Notice(p, "The person you need is away from this station right now."); return; }
        if (step.Options is not null && (!int.TryParse(choice, out int chosen) || chosen != step.Correct))
        { Notice(p, step.Retry); return; }
        if (!ApplyWork(p, j with { Step = j.Step + 1, HoldingSupply = false })) return;
        if (j.HoldingSupply) SendHands(p);
        string status = $"{WorkStatus(work, p.Work)} Press J for directions.";
        if (j.Step == 0 && StartInductionEscort(p, work, status)) return;
        if (actor is not null && step.Result.StartsWith(actor.DisplayName + " says: ", StringComparison.Ordinal))
            SpeakToPlayer(p, actor, step.Result[(actor.DisplayName.Length + 7)..] + " " + status);
        else Notice(p, $"{step.Result} {status}");
    }

}
