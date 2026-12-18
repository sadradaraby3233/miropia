using System.Text.Json;
using OpenWorld.Physics;
using OpenWorld.Shared;

namespace OpenWorld.Server;

internal sealed record NpcCareLocation(string Id, int X, int Y, int Z);
internal sealed record NpcCareSave(List<NpcCareLocation> Pending, int UnpaidCoins);

public sealed partial class GameServer
{
    private const string CareReception = "hospital reception and waiting room";
    private const int CareFee = 12;
    private readonly Dictionary<string, string> _patients = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _recoveringPatients = new(StringComparer.OrdinalIgnoreCase);
    private bool _careAvailable;

    private static string WriteCareData(ConnectedPlayer p) => p.NpcCarePending.Count == 0 && p.UnpaidNpcCare == 0 ? "" :
        Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(new NpcCareSave(p.NpcCarePending, p.UnpaidNpcCare)));

    private static (List<NpcCareLocation>, int) ReadCareData(string encoded)
    {
        if (encoded.Length == 0) return (new(), 0);
        try
        {
            NpcCareSave? saved = JsonSerializer.Deserialize<NpcCareSave>(Convert.FromBase64String(encoded));
            return (saved?.Pending ?? new(), Math.Max(0, saved?.UnpaidCoins ?? 0));
        }
        catch (Exception ex) when (ex is FormatException or JsonException) { return (new(), 0); }
    }

    private void RestoreWorldCare()
    {
        _patients.Clear();
        _recoveringPatients.Clear();
        _careAvailable = World.Areas.Any(a => a.Has(AreaFlags.Zone) && a.Name == CareReception);
        if (!_careAvailable) return;
        foreach (StoredAccount account in Accounts.LoadCareAccounts())
        {
            var (pending, _) = ReadCareData(account.NpcCareData);
            foreach (NpcCareLocation location in pending)
            {
                if (Npcs.All.FirstOrDefault(n => n.Id == location.Id && n.Animal is null) is not { } npc || !_patients.TryAdd(npc.Id, account.Name)) continue;
                if (World.Passable(location.X, location.Y, location.Z))
                    (npc.X, npc.Y, npc.Z) = (location.X, location.Y, location.Z);
            }
        }
    }

    private void CheckThrownNpcInjuries(ConnectedPlayer p, ThrowOutcome flight, double mass)
    {
        foreach (var collisions in flight.Impacts.Where(hit => !string.IsNullOrEmpty(hit.NpcId) && hit.ClosingSpeed > 1.5)
                     .GroupBy(hit => hit.NpcId, StringComparer.Ordinal))
        {
            double speed = collisions.Max(hit => hit.ClosingSpeed);
            double energy = 0.5 * mass * speed * speed;
            if (energy >= 3.0) RegisterCreatureImpact(p, collisions.Key, energy * 0.7);
        }
    }

    private void RegisterNpcInjury(ConnectedPlayer p, string npcId)
    {
        if (!_careAvailable || Npcs.All.FirstOrDefault(n => n.Id == npcId && n.Animal is null && !n.CareHidden) is not { } npc ||
            !_patients.TryAdd(npcId, p.Account.Name)) return;
        p.NpcCarePending.Add(new(npc.Id, npc.X, npc.Y, npc.Z));
        p.NeedsSave = true;
        npc.WalkRoute.Clear();
        Notice(p, $"{npc.DisplayName} is injured. Dismount if needed, free both hands and press Enter beside them to carry them to Eastgate General reception. Their care costs {CareFee} coins.");
        Log.Add($"NPC CARE {p.Account.Name} injured {npc.Id}");
    }

    private static string DescribeCare(ConnectedPlayer p)
    {
        string notice = p.CarryingPatient.Length > 0 ? " You are carrying a patient; bring them to Eastgate General reception." : "";
        int count = p.NpcCarePending.Count;
        if (count > 0) notice += $" You have {count} {(count == 1 ? "patient" : "patients")} to bring to Eastgate General.";
        if (p.UnpaidNpcCare > 0) notice += $" You owe {p.UnpaidNpcCare} coins for care. Press Enter in hospital reception to pay.";
        return notice;
    }

    private bool TryCareTalk(ConnectedPlayer p)
    {
        bool reception = p.Z == 0 && World.ZoneAt(p.X, p.Y, p.Z) == CareReception;
        if (p.CarryingPatient.Length > 0)
        {
            if (reception && !p.Airborne) AdmitCarriedPatient(p);
            else if (ReleaseCarriedPatient(p, mustRelease: false)) Notice(p, "You set the patient down. They still need hospital care.");
            else Notice(p, "There isn't room here to set the patient down.");
            return true;
        }
        var injured = Npcs.All.Where(n => !n.CareHidden && n.Z == p.Z && n.Within(p.X, p.Y, 3) &&
            _patients.ContainsKey(n.Id) && World.BlockageBetween(p.X, p.Y, p.Z, n.X, n.Y, n.Z) < 0.001)
            .OrderByDescending(n => _patients[n.Id] == p.Account.Name).ThenBy(n => n.DistanceTo(p.X, p.Y)).FirstOrDefault();
        if (injured is not null && _patients[injured.Id] == p.Account.Name)
        {
            if (p.LeftHand.Length > 0 || p.RightHand.Length > 0 || HeldWorkSupply(p) is not null || p.RidingKind.Length > 0 || p.Airborne || p.Sitting || p.DraggingId != 0)
            { Notice(p, "Stand, free both hands and stop riding or dragging before carrying the patient."); return true; }
            p.CarryingPatient = injured.Id;
            injured.CareHidden = true;
            Notice(p, $"You pick up {injured.DisplayName}. Walk to Eastgate General reception and press Enter there. Outside reception, Enter sets them down.");
            return true;
        }
        if (reception && p.UnpaidNpcCare > 0) { PayNpcCare(p); return true; }
        if (injured is null) return false;
        Notice(p, $"{injured.DisplayName} is waiting for the player responsible to bring them to hospital.");
        return true;
    }

    private bool SquareFree(Npc npc, int x, int y, int z) => World.Passable(x, y, z) &&
        World.FloorUnder(x, y, z) == z && !_peers.Values.Any(p => p.Playing && (p.X, p.Y, p.Z) == (x, y, z)) &&
        !Npcs.All.Any(n => n != npc && !n.CareHidden && (n.X, n.Y, n.Z) == (x, y, z));

    private bool ReleaseCarriedPatient(ConnectedPlayer p, bool mustRelease = true)
    {
        if (p.CarryingPatient.Length == 0) return false;
        int index = p.NpcCarePending.FindIndex(c => c.Id == p.CarryingPatient);
        if (index < 0 || Npcs.All.FirstOrDefault(n => n.Id == p.CarryingPatient) is not { } npc)
        { p.CarryingPatient = ""; return false; }
        var last = p.NpcCarePending[index];
        foreach (var (dx, dy) in new[] { (0, -1), (1, 0), (0, 1), (-1, 0) })
            if (SquareFree(npc, p.X + dx, p.Y + dy, p.Z))
            { last = new(npc.Id, p.X + dx, p.Y + dy, p.Z); goto released; }
        if (!mustRelease) return false;
    released:
        (npc.X, npc.Y, npc.Z) = (last.X, last.Y, last.Z);
        npc.CareHidden = false;
        p.NpcCarePending[index] = last;
        p.CarryingPatient = "";
        p.NeedsSave = true;
        return true;
    }

    private void AdmitCarriedPatient(ConnectedPlayer p)
    {
        int index = p.NpcCarePending.FindIndex(c => c.Id == p.CarryingPatient);
        if (index < 0 || Npcs.All.FirstOrDefault(n => n.Id == p.CarryingPatient) is not { } npc) return;
        NpcCareLocation before = p.NpcCarePending[index];
        int money = p.Money, bills = p.UnpaidNpcCare;
        bool paid = money >= CareFee;
        if (paid) p.Money -= CareFee;
        else p.UnpaidNpcCare += CareFee;
        p.NpcCarePending.RemoveAt(index);
        p.NeedsSave = true;
        if (!Persist(p))
        {
            p.Money = money; p.UnpaidNpcCare = bills; p.NpcCarePending.Insert(index, before);
            Notice(p, "Reception couldn't record the admission. You are still carrying the patient. Try again.");
            return;
        }
        p.CarryingPatient = "";
        _patients.Remove(npc.Id);
        _recoveringPatients[npc.Id] = _tick + 30 * 60;
        CarePaymentNotice(p, paid ? $"Reception takes {npc.DisplayName} into care. You paid {CareFee} coins. You have {p.Money} left."
            : $"Reception takes {npc.DisplayName} into care. You owe {p.UnpaidNpcCare} coins. Return here to pay when you have enough.");
        Log.Add($"NPC CARE {p.Account.Name} admitted {npc.Id} ({(paid ? "paid" : "unpaid")})");
    }

    private void PayNpcCare(ConnectedPlayer p)
    {
        int payment = Math.Min(CareFee, p.UnpaidNpcCare);
        if (p.Money < payment) { Notice(p, $"You owe {p.UnpaidNpcCare} coins. You need {payment} coins to pay the next bill."); return; }
        p.Money -= payment; p.UnpaidNpcCare -= payment; p.NeedsSave = true;
        if (!Persist(p))
        {
            p.Money += payment; p.UnpaidNpcCare += payment;
            Notice(p, "Reception couldn't record the payment. You weren't charged. Try again.");
            return;
        }
        CarePaymentNotice(p, $"You paid {payment} coins for hospital care. Remaining bills: {p.UnpaidNpcCare} coins. You have {p.Money} coins left.");
    }

    private void CarePaymentNotice(ConnectedPlayer p, string message) =>
        Send(p.PeerId, Packet(Protocol.Notice, ("text", message), ("money", p.Money)), Protocol.ChannelEvent);

    private bool AdvanceNpcCare(Npc npc)
    {
        if (_patients.ContainsKey(npc.Id)) return true;
        if (!_recoveringPatients.TryGetValue(npc.Id, out long until)) return false;
        if (_tick < until) return true;
        // The recovered NPC goes back to their ordinary schedule, or to
        // the last recorded place if they did not have a route.
        var (x, y) = npc.TargetForHour(GameHour);
        if (!SquareFree(npc, x, y, npc.Z)) return true;
        (npc.X, npc.Y) = (x, y);
        npc.CareHidden = false;
        _recoveringPatients.Remove(npc.Id);
        return true;
    }
}
