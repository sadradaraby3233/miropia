using System.Text.Json;
using OpenWorld.Shared;

namespace OpenWorld.Server;

/// <summary>
/// THE EQUALIZER PHASE, server half. Everything in here exists because
/// reading the old game's source line by line (docs/legacy-audit.md)
/// showed the port behaving differently, more weakly, or not at all.
/// Constants and rules are the originals', cited at each use.
/// </summary>
public sealed partial class GameServer
{
    /// <summary>Close enough to speak to: six units, three metres
    /// (gs_people TALK_RANGE). Trade, jobs and talk all begin here.</summary>
    private const int TalkRange = 6;

    private Npc? NearestPerson(ConnectedPlayer p) => ReachablePerson(p, TalkRange);

    private Npc? ReachablePerson(ConnectedPlayer p, int range) => Npcs.All.Where(n => !n.CareHidden && n.Animal is null && n.Z == p.Z &&
        n.Within(p.X, p.Y, range) && World.BlockageBetween(n.X, n.Y, n.Z, p.X, p.Y, p.Z) < 0.14)
        .OrderBy(n => n.DistanceTo(p.X, p.Y)).FirstOrDefault();

    // --- Chat: throttle and slash commands (gs_people) ---

    /// <summary>Chat is speech in other people's ears; an unthrottled
    /// client is a denial of service through the accessibility layer.
    /// 45 ticks ≈ 0.75 s between lines, PMs included (original rule).</summary>
    private const long ChatCooldownTicks = 45;

    private bool MaySpeak(ConnectedPlayer p) =>
        p.LastChatTick == 0 || _tick - p.LastChatTick >= ChatCooldownTicks;

    private void MarkSpoke(ConnectedPlayer p) =>
        p.LastChatTick = _tick == 0 ? 1 : _tick;

    /// <summary>Slash commands parsed from chat, exactly the original
    /// set: /pm, /r, /give, /heal, /bone, /promote (/premote), /demote.
    /// Staff verbs from non-staff are swallowed silently — answering
    /// would confirm the command exists — but logged. The configured
    /// bootstrap admin can never be demoted in-game.</summary>
    private bool HandleCommand(ConnectedPlayer p, string text, bool medicalOnly = false)
    {
        if (!text.StartsWith('/')) return false;
        string body = text[1..];
        int space = body.IndexOf(' ');
        string verb = (space < 0 ? body : body[..space]).ToLowerInvariant();
        string arg = space < 0 ? "" : body[(space + 1)..].Trim();
        if (medicalOnly && verb is not ("heal" or "bone")) return false;
        switch (verb)
        {
            case "pm":
            {
                int cut = arg.IndexOf(' ');
                if (cut < 1) { Notice(p, "Say who and what. For example, /pm someone hello."); return true; }
                string who = arg[..cut], msg = arg[(cut + 1)..].Trim();
                ConnectedPlayer? to = FindPlayer(who);
                if (to is null) { Notice(p, $"{who} is not online."); return true; }
                if (to.PeerId == p.PeerId) { Notice(p, "You cannot send yourself a private message."); return true; }
                if (!MaySpeak(p)) { Notice(p, "Wait a moment before sending something else."); return true; }
                MarkSpoke(p);
                SendPm(p, to, msg);
                return true;
            }
            case "r":
            {
                if (p.LastPmFrom.Length == 0) { Notice(p, "Nobody has sent you a private message."); return true; }
                ConnectedPlayer? to = FindPlayer(p.LastPmFrom);
                if (to is null) { Notice(p, $"{p.LastPmFrom} is no longer online."); return true; }
                if (arg.Length == 0) { Notice(p, "Say something to send."); return true; }
                if (!MaySpeak(p)) { Notice(p, "Wait a moment before sending something else."); return true; }
                MarkSpoke(p);
                SendPm(p, to, arg);
                return true;
            }
            case "heal" or "bone":
            {
                // A development session grant is not a saved admin rank.
                if (!p.Account.IsAdmin)
                {
                    Log.Add($"{p.Name} attempted /{verb} without rank");
                    return true;
                }
                return StaffCommand(p, verb, arg);
            }
            case "give":
                if (!p.Account.IsAdmin && !p.DevAdmin) { Log.Add($"{p.Name} attempted /give without rank"); return true; }
                return StaffCommand(p, verb, arg);
            case "promote" or "premote" or "demote":
                SetStaffRank(p, arg, verb == "demote" ? StaffRanks.Player : StaffRanks.Wayfinder);
                return true;
            default:
                Notice(p, $"There is no command called {verb}.");
                return true;
        }
    }

    private ConnectedPlayer? FindPlayer(string name) => _peers.Values.FirstOrDefault(o =>
        o.Playing && string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase));

    private void SendPm(ConnectedPlayer from, ConnectedPlayer to, string text)
    {
        to.LastPmFrom = from.Name;
        // Mute/block rules from the players form apply here too: the
        // form is one door into the same room.
        DeliverPm(from, to, text);
    }

    /// <summary>One delivery path for private messages, however they
    /// were sent (players form or /pm): blocked senders are told,
    /// muted senders are queued silently, everyone else arrives.</summary>
    private void DeliverPm(ConnectedPlayer from, ConnectedPlayer to, string text)
    {
        if (to.BlockedNames.Contains(from.Account.Name))
        { Notice(from, $"You have been blocked by {to.Name}."); return; }
        if (to.MutedNames.Contains(from.Account.Name))
        {
            to.PendingPms.Add((from.Name, text));
            Notice(from, "Message sent.");
            return;
        }
        Send(to.PeerId, Packet(Protocol.Private, ("who", from.Name), ("text", text)), Protocol.ChannelEvent);
        Notice(from, $"Message to {to.Name} sent.");
    }

    private bool StaffCommand(ConnectedPlayer p, string verb, string arg)
    {
        switch (verb)
        {
            case "give":
            {
                string[] parts = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) { Notice(p, "Say what to give. For example, /give bread."); return true; }
                ItemKind? kind = Items.KindOf(parts[0].ToLowerInvariant());
                if (kind is null) { Notice(p, $"There is no item called {parts[0]}."); return true; }
                ConnectedPlayer target = p;
                if (parts.Length > 1)
                {
                    ConnectedPlayer? found = FindPlayer(parts[1]);
                    if (found is null) { Notice(p, $"{parts[1]} is not online."); return true; }
                    target = found;
                }
                target.Carrying.Add(kind.Kind);
                target.NeedsSave = true;
                Send(target.PeerId, Packet(Protocol.Carrying, ("list", SerialiseBag(target))), Protocol.ChannelEvent);
                Notice(p, $"You give {kind.DisplayName} to {(target.PeerId == p.PeerId ? "yourself" : target.Name)}.");
                if (target.PeerId != p.PeerId) Notice(target, $"{p.Name} gives you {kind.DisplayName}.");
                Log.Add($"GIVE {p.Name} gave {kind.Kind} to {target.Name}");
                return true;
            }
            case "heal":
            {
                ConnectedPlayer target = p;
                if (arg.Length > 0) { target = FindPlayer(arg) ?? target; if (target == p && FindPlayer(arg) is null) { Notice(p, $"{arg} is not online."); return true; } }
                target.Health = HealthMax;
                target.NeedsSave = true;
                ClearFractures(target);
                Notice(p, $"You heal {(target.PeerId == p.PeerId ? "yourself" : target.Name)}.");
                if (target.PeerId != p.PeerId) Notice(target, "You are healed.");
                Log.Add($"HEAL {p.Name} healed {target.Name}");
                return true;
            }
            case "bone":
            {
                ConnectedPlayer target = p;
                if (arg.Length > 0) { ConnectedPlayer? found = FindPlayer(arg); if (found is null) { Notice(p, $"{arg} is not online."); return true; } target = found; }
                if (!target.legBroken && !target.skullBroken && !target.ArmFractured && !target.RibsFractured) { Notice(p, "No bones are broken."); return true; }
                ClearFractures(target);
                Notice(p, "Bones mended.");
                if (target.PeerId != p.PeerId) Notice(target, "Your bones are healed.");
                Log.Add($"BONE {p.Name} healed bones of {target.Name}");
                return true;
            }
            default: return false;
        }
    }

    // --- NPC economy: sells, buy, barter, give, job contracts ---

    private string ClosedShopText(Npc npc) => npc.ShopHours is { } hours && !hours.IsOpen(GameHour)
        ? $"{npc.DisplayName} is closed. Opens at {hours.Opens}:00."
        : "";

    private bool ShopIsOpen(ConnectedPlayer p, Npc npc)
    {
        string closed = ClosedShopText(npc);
        if (closed.Length == 0) return true;
        Notice(p, closed);
        return false;
    }

    private Npc? TradePartner(ConnectedPlayer p, JsonElement action, int legacyRange = TalkRange)
    {
        string id = Str(action, "npc");
        Npc? npc = id.Length == 0
            ? Npcs.NearestWithin(p.X, p.Y, legacyRange)
            : Npcs.All.FirstOrDefault(n => n.Animal is null && !n.CareHidden && n.Id == id && n.Within(p.X, p.Y, TalkRange));
        if (npc is null)
            Notice(p, id.Length == 0 ? "There is nobody here." : "That person is no longer close enough. Open the trade menu again.");
        else if (_patients.ContainsKey(npc.Id))
        { Notice(p, $"{npc.DisplayName} needs hospital care and cannot trade now."); return null; }
        return npc;
    }

    private void DoTradeOffer(ConnectedPlayer p)
    {
        Npc? npc = NearestPerson(p);
        if (npc is null) { Notice(p, "There is nobody here."); return; }
        if (_patients.ContainsKey(npc.Id)) { Notice(p, $"{npc.DisplayName} needs hospital care and cannot trade now."); return; }
        string closed = ClosedShopText(npc);
        string sells = closed.Length == 0 ? string.Join(";", npc.Sells.Select(kv => $"{kv.Key},{kv.Value}")) : "";
        string buys = closed.Length == 0 ? string.Join(";", npc.Buys.Select(kv => $"{kv.Key},{kv.Value}")) : "";
        Send(p.PeerId, Packet(Protocol.Offer,
            ("who", npc.DisplayName), ("npc", npc.Id), ("sells", sells), ("buys", buys), ("closed", closed)), Protocol.ChannelEvent);
    }

    private void DoBuy(ConnectedPlayer p, JsonElement root)
    {
        Npc? npc = TradePartner(p, root);
        string item = Str(root, "item").ToLowerInvariant();
        if (npc is null) return;
        if (!ShopIsOpen(p, npc)) return;
        if (!npc.Sells.TryGetValue(item, out int price)) { Notice(p, $"{npc.DisplayName} does not sell that."); return; }
        if (p.Money < price) { Notice(p, $"That costs {price} and you have {p.Money}."); return; }
        p.Money -= price;
        p.Carrying.Add(item);
        p.NeedsSave = true;
        Send(p.PeerId, Packet(Protocol.Notice, ("text", $"You buy {Items.DisplayOf(item)} for {price}. You have {p.Money} left."), ("money", p.Money)), Protocol.ChannelEvent);
        Send(p.PeerId, Packet(Protocol.Carrying, ("list", SerialiseBag(p))), Protocol.ChannelEvent);
        Log.Add($"TRADE {p.Name} bought {item} for {price}");
    }

    private void DoBarter(ConnectedPlayer p, JsonElement root)
    {
        Npc? npc = TradePartner(p, root);
        string item = Str(root, "item").ToLowerInvariant();
        if (npc is null) return;
        if (!ShopIsOpen(p, npc)) return;
        if (p.Carrying.CountOf(item) < 1) { Notice(p, "You are not carrying that."); return; }
        string said;
        if (!npc.Buys.TryGetValue(item, out int worth) || worth <= 0)
        {
            said = $"I do not need {Items.DisplayOf(item)}.";
        }
        else
        {
            string best = ""; int bestPrice = 0;
            foreach ((string stock, int sellPrice) in npc.Sells)
            {
                if (stock == item || sellPrice <= 0 || sellPrice > worth || sellPrice <= bestPrice) continue;
                best = stock; bestPrice = sellPrice;
            }
            if (best.Length == 0) said = $"I would take {Items.DisplayOf(item)}, but I have nothing worth it to give you.";
            else
            {
                p.Carrying.Take(item); p.Carrying.Add(best);
                p.NeedsSave = true;
                Send(p.PeerId, Packet(Protocol.Carrying, ("list", SerialiseBag(p))), Protocol.ChannelEvent);
                said = $"I can give you {Items.DisplayOf(best)} for that.";
                Log.Add($"BARTER {p.Name} swapped {item} for {best} with {npc.Id}");
            }
        }
        SpeakToPlayer(p, npc, said);
    }

    private void DoGiveNpc(ConnectedPlayer p, JsonElement root)
    {
        Npc? npc = TradePartner(p, root);
        string item = Str(root, "item").ToLowerInvariant();
        if (npc is null) return;
        if (!p.Carrying.Take(item)) { Notice(p, "You are not carrying that."); return; }
        p.NeedsSave = true;
        Send(p.PeerId, Packet(Protocol.Carrying, ("list", SerialiseBag(p))), Protocol.ChannelEvent);
        p.NpcMemories.Remember(npc, gift: true);
        string said = npc.LineFor("gift", "Thank you.");
        SpeakToPlayer(p, npc, said);
        Notice(p, $"You give {Items.DisplayOf(item)} to {npc.DisplayName}.");
        Log.Add($"GIVE {p.Name} gave {item} to {npc.Id}");
    }

    /// <summary>Jobs are contracts, as the original had them: one press
    /// takes the job, the state persists with the account, a later press
    /// reports progress or hands in and collects. Not instant pay.</summary>
    private void DoJobContract(ConnectedPlayer p)
    {
        Npc? npc = NearestPerson(p);
        if (npc is null) { Notice(p, "There is nobody here."); return; }
        if (p.JobNpc.Length == 0)
        {
            if (npc.JobResource.Length == 0) { Notice(p, $"{npc.DisplayName} has no work for you."); return; }
            p.JobNpc = npc.Id; p.JobResource = npc.JobResource;
            p.JobCount = npc.JobCount; p.JobPay = npc.JobPay;
            p.NeedsSave = true;
            SpeakToPlayer(p, npc, $"{npc.JobPitch} Bring me {p.JobCount} {Items.DisplayOf(p.JobResource)} and I will pay {p.JobPay}.");
            Log.Add($"JOB {p.Name} took {p.JobResource} x{p.JobCount} from {npc.Id}");
            return;
        }
        if (npc.Id != p.JobNpc)
        {
            Npc? boss = Npcs.All.FirstOrDefault(n => n.Id == p.JobNpc);
            Notice(p, $"You already have work for {boss?.DisplayName ?? p.JobNpc}.");
            return;
        }
        int have = p.Carrying.CountOf(p.JobResource);
        if (have < p.JobCount)
        { Notice(p, $"You have {have} of the {p.JobCount} {Items.DisplayOf(p.JobResource)} {npc.DisplayName} asked for."); return; }
        p.Carrying.Take(p.JobResource, p.JobCount);
        p.Money += p.JobPay;
        int paid = p.JobPay;
        p.JobNpc = ""; p.JobResource = ""; p.JobCount = 0; p.JobPay = 0;
        p.NeedsSave = true;
        Send(p.PeerId, Packet(Protocol.Notice, ("text", $"{npc.DisplayName} takes them and pays you {paid}. You have {p.Money}."), ("money", p.Money)), Protocol.ChannelEvent);
        Send(p.PeerId, Packet(Protocol.Carrying, ("list", SerialiseBag(p))), Protocol.ChannelEvent);
        Log.Add($"JOB {p.Name} completed work for {paid}");
    }

    // --- Tracking, the original design (gs_tracking) ---

    /// <summary>The server holds the tracked target and re-answers with
    /// where it is NOW, every 42 ticks (700 ms); arrival at 1.5 units
    /// ends the follow, and a target that stops existing says "lost".</summary>
    private const long TrackPingTicks = 42;
    private const int TrackRange = 120;          // 60 metres in units
    private const double TrackArrived = 1.5;

    private void SendTrackables(ConnectedPlayer p, string kind, string list) =>
        Send(p.PeerId, Packet(Protocol.Trackables, ("kind", kind), ("list", list)), Protocol.ChannelEvent);

    private void DoTrack2(ConnectedPlayer p, JsonElement root)
    {
        string mode = Str(root, "mode", "query");
        switch (mode)
        {
            case "items":
            {
                string list = string.Join(";", Items.Loose
                    .Where(i => i.Within(p.X, p.Y, TrackRange))
                    .OrderBy(i => (i.X - p.X) * (i.X - p.X) + (i.Y - p.Y) * (i.Y - p.Y))
                    .Select(i => $"{i.Id},item,{i.X},{i.Y},{i.Z},{i.Describe()}"));
                SendTrackables(p, "item", list);
                break;
            }
            case "npcs":
            {
                string list = string.Join(";", Npcs.All
                    .Where(n => !n.CareHidden && n.Within(p.X, p.Y, TrackRange))
                    .OrderBy(n => (n.X - p.X) * (n.X - p.X) + (n.Y - p.Y) * (n.Y - p.Y))
                    .Select(n => $"{n.Id},person,{n.X},{n.Y},{n.Z},{n.DisplayName}"));
                SendTrackables(p, "npc", list);
                break;
            }
            case "places":
            {
                string list = string.Join(";", World.Areas
                    .Where(a => a.Name.Length > 0)
                    .Select((a, i) => (a, i, cx: (a.MinX + a.MaxX) / 2, cy: (a.MinY + a.MaxY) / 2))
                    .Where(t => Math.Abs(t.cx - p.X) <= TrackRange && Math.Abs(t.cy - p.Y) <= TrackRange)
                    .Take(60)
                    .Select(t => $"{t.i},place,{t.cx},{t.cy},{p.Z},{t.a.Name}"));
                SendTrackables(p, "place", list);
                break;
            }
            case "start":
            {
                string kind = Str(root, "kind");
                p.TrackKind = kind;
                p.TrackItem = (ulong)Num(root, "id");
                p.TrackPerson = Str(root, "name");
                p.TrackX = (int)Num(root, "x"); p.TrackY = (int)Num(root, "y"); p.TrackZ = (int)Num(root, "z");
                p.LastTrackPing = 0;
                if (!TrackPosition(p, out string name, out int tx, out int ty, out int tz))
                { p.TrackKind = ""; SendTracked(p, "start", false); break; }
                // Places keep the chosen name (areas are not addressable).
                SendTracked(p, "start", true, p.TrackKind == "place" ? p.TrackPerson : name, tx, ty, tz);
                break;
            }
            case "stop":
                p.TrackKind = "";
                SendTracked(p, "stop", false);
                break;
            default:
                if (!TrackPosition(p, out string q, out int qx, out int qy, out int qz))
                { p.TrackKind = ""; SendTracked(p, "query", false); }
                else SendTracked(p, "query", true, q, qx, qy, qz);
                break;
        }
    }

    private bool TrackPosition(ConnectedPlayer p, out string name, out int x, out int y, out int z)
    {
        name = ""; x = y = z = 0;
        switch (p.TrackKind)
        {
            case "item":
                LooseItem? item = Items.ById(p.TrackItem);
                if (item is null) return false;
                name = item.Describe(); x = item.X; y = item.Y; z = item.Z; return true;
            case "animal" when !FeatureOn("animals") || !KeyOn("Shift+A"): return false;
            case "animal":
            case "person":
                Npc? npc = Npcs.All.FirstOrDefault(n => !n.CareHidden && n.Id == p.TrackPerson);
                if (npc is null) return false;
                name = npc.DisplayName; x = npc.X; y = npc.Y; z = npc.Z; return true;
            case "place":
                name = p.TrackPerson; x = p.TrackX; y = p.TrackY; z = p.TrackZ; return true;
            default: return false;
        }
    }

    private void SendTracked(ConnectedPlayer p, string mode, bool tracking, string name = "", int x = 0, int y = 0, int z = 0) =>
        Send(p.PeerId, Packet(Protocol.Tracked,
            ("mode", mode), ("tracking", tracking), ("name", name),
            ("kind", p.TrackKind), ("x", x), ("y", y), ("z", z), ("relative", true)), Protocol.ChannelEvent);

    private void StepTracking()
    {
        foreach (ConnectedPlayer p in _peers.Values)
        {
            if (!p.Playing || p.TrackKind.Length == 0) continue;
            if (_tick - p.LastTrackPing < TrackPingTicks) continue;
            p.LastTrackPing = _tick;
            if (!TrackPosition(p, out string name, out int tx, out int ty, out int tz))
            {
                p.TrackKind = "";
                SendTracked(p, "lost", false);
                continue;
            }
            double dx = tx - p.X, dy = ty - p.Y, dz = tz - p.Z;
            if (dx * dx + dy * dy + dz * dz <= TrackArrived * TrackArrived &&
                (p.TrackKind != "animal" || World.BlockageBetween(p.X, p.Y, p.Z, tx, ty, tz) < 0.001))
            {
                p.TrackKind = "";
                SendTracked(p, "arrived", false, name, tx, ty, tz);
                continue;
            }
            SendTracked(p, "ping", true, name, tx, ty, tz);
        }
    }

    // --- Underfoot: crushable things (gs_movement step_underfoot) ---

    /// <summary>Standing on a crushable thing breaks it after the
    /// thing's own crush ticks; stepping off resets the count
    /// (ITEM_TREAD_GAP in the original: a gap over one poll).</summary>
    private void StepUnderfoot()
    {
        foreach (ConnectedPlayer p in _peers.Values)
        {
            if (!p.Playing || p.Airborne || p.RidingKind.Length > 0) continue;
            foreach (LooseItem thing in Items.Loose)
            {
                ItemKind? kind = Items.KindOf(thing.ItemKind);
                if (kind is null || kind.CrushesInto.Length == 0) continue;
                if (thing.X != p.X || thing.Y != p.Y || thing.Z != p.Z) continue;
                if (thing.LastUnderfootTick == _tick) continue; // one pressure tick even with overlapping players
                if (_tick - thing.LastUnderfootTick > 2) thing.UnderfootTicks = 0;
                thing.LastUnderfootTick = _tick;
                if (++thing.UnderfootTicks < kind.CrushTicks) continue;
                string was = kind.DisplayName, sound = kind.BreakSound;
                thing.ItemKind = kind.CrushesInto;
                thing.DisplayName = Items.DisplayOf(thing.ItemKind);
                thing.UnderfootTicks = 0;
                Notice(p, $"You tread on {was}. It is {Items.DisplayOf(thing.ItemKind)} now.");
                HeardAt(sound, thing.X, thing.Y, thing.Z);
                Log.Add($"TREAD {p.Name} broke {was} into {thing.ItemKind}");
            }
        }
    }
}
