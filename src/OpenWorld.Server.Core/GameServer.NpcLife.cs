using System.Text.Json;
using OpenWorld.Physics;
using OpenWorld.Shared;

namespace OpenWorld.Server;

internal sealed record StrollPoint(int X, int Y);
internal sealed record StrollLine(int Speaker, string Text);
internal sealed record StrollPlan(string Leader, string Partner, StrollPoint[] Stops, StrollLine[][] Conversations);

public sealed partial class GameServer
{
    private sealed class Stroll(Npc leader, Npc partner, StrollPlan plan)
    {
        public readonly Npc Leader = leader, Partner = partner;
        public readonly StrollPlan Plan = plan;
        public int Stop, Script, Line, Chunk;
        public long NextLine;
        public (int X, int Y) Follow = (leader.X, leader.Y);
    }

    private readonly List<Stroll> _strolls = new();
    private readonly HashSet<Npc> _pairedNpcs = new();
    private long _nextNpcVoice;
    private const int NpcSpeechRadius = 22;
    private const int NpcGreetingRadius = 3;

    private void LoadNpcLife()
    {
        _strolls.Clear(); _pairedNpcs.Clear();
        string path = Path.Combine(_serverDir, "data", "strolls.json");
        if (!File.Exists(path)) return;
        try
        {
            var plans = JsonSerializer.Deserialize<StrollPlan[]>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];
            foreach (var plan in plans.Take(24))
            {
                Npc? lead = plan is null ? null : Npcs.All.FirstOrDefault(n => n.Id == plan.Leader && n.Animal is null);
                Npc? mate = plan is null ? null : Npcs.All.FirstOrDefault(n => n.Id == plan.Partner && n.Animal is null);
                if (lead is null || mate is null || lead == mate || lead.Z != mate.Z || _pairedNpcs.Contains(lead) || _pairedNpcs.Contains(mate) ||
                    plan!.Stops is not { Length: >= 2 and <= 36 } || !plan.Stops.All(s => s is not null && World.Passable(s.X, s.Y, lead.Z)) ||
                    plan.Conversations is not { Length: >= 1 and <= 16 } || !plan.Conversations.All(script => script is { Length: >= 2 and <= 16 } &&
                        script.All(l => l is not null && l.Speaker is 0 or 1 && WorkText(l.Text, 220))))
                { Log.Add("npc life: skipped invalid stroll for " + plan?.Leader); continue; }
                _pairedNpcs.Add(lead); _pairedNpcs.Add(mate);
                _strolls.Add(new(lead, mate, plan) { NextLine = _tick + 175 + (_strolls.Count * 97) });
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { Log.Add("npc life: could not load strolls.json: " + ex.Message); }
    }

    private bool CanNpcSpeak(Npc n) => n.Animal is null && !n.CareHidden && !_patients.ContainsKey(n.Id);

    private bool NpcAudible(ConnectedPlayer p, Npc n, int radius)
    {
        if (!CanNpcSpeak(n) || Math.Abs(n.Z - p.Z) > 1 || !n.Within(p.X, p.Y, radius)) return false;
        double blockage = World.BlockageBetween(n.X, n.Y, n.Z, p.X, p.Y, p.Z);
        return blockage < 0.14;
    }

    private static string NpcDistance(ConnectedPlayer p, Npc n) =>
        n.Within(p.X, p.Y, 6) ? "nearby" : n.Within(p.X, p.Y, 14) ? "a little way away" : "from a long way away";

    private void SpeakToPlayer(ConnectedPlayer p, Npc n, string text)
    {
        StopNpcVoice(p);
        p.NextNpcVoice = _tick + 180;
        Send(p.PeerId, Packet(Protocol.Spoke, ("who", n.DisplayName), ("distance", NpcDistance(p, n)), ("text", text)), Protocol.ChannelEvent);
    }

    private void StopNpcVoice(ConnectedPlayer p)
    {
        if (p.NpcVoiceId == 0) return;
        Send(p.PeerId, Packet(Protocol.NpcAmbient, ("mode", "stop"), ("voice", p.NpcVoiceId)), Protocol.ChannelEvent);
        p.NpcVoiceId = 0; p.NpcVoiceSource = null;
    }

    private void EmitNpcVoice(ConnectedPlayer p, Npc n, string text, string mode, int radius)
    {
        if (!NpcAudible(p, n, radius)) return;
        long voice = mode != "warning" && p.NpcVoiceId != 0 ? p.NpcVoiceId : ++_nextNpcVoice;
        Send(p.PeerId, Packet(Protocol.NpcAmbient, ("mode", mode), ("voice", voice), ("who", n.DisplayName),
            ("distance", NpcDistance(p, n)), ("text", text), ("x", n.X), ("y", n.Y), ("z", n.Z)), Protocol.ChannelEvent);
        if (mode != "warning")
        {
            p.NpcVoiceId = voice; p.NpcVoiceSource = n;
            p.NpcVoiceUntil = _tick + Math.Max(230, text.Length * 5);
            p.NpcVoiceRadius = radius;
        }
    }

    private void StepNpcLife()
    {
        if (_tick % Movement.WalkStepTicks == 0)
        {
            foreach (var walk in _strolls)
            {
                if (!CanNpcSpeak(walk.Leader) || !CanNpcSpeak(walk.Partner)) continue;
                if ((walk.Partner.X, walk.Partner.Y) != walk.Follow)
                    StepStrollActor(walk.Partner, walk.Follow);
                if (!walk.Partner.Within(walk.Leader.X, walk.Leader.Y, 3)) continue;
                var target = walk.Plan.Stops[walk.Stop];
                if ((walk.Leader.X, walk.Leader.Y) == (target.X, target.Y))
                { walk.Stop = (walk.Stop + 1) % walk.Plan.Stops.Length; target = walk.Plan.Stops[walk.Stop]; }
                var before = (walk.Leader.X, walk.Leader.Y);
                StepStrollActor(walk.Leader, (target.X, target.Y));
                if ((walk.Leader.X, walk.Leader.Y) != before) walk.Follow = before;
                else if ((walk.Leader.X, walk.Leader.Y) == walk.Follow)
                {
                    // A skipped leader step must not force its companion
                    // onto the occupied square on the next tick.
                    walk.Follow = (walk.Partner.X, walk.Partner.Y);
                }
            }
        }
        if (_tick % 6 != 0) return;
        foreach (ConnectedPlayer p in AllPlayers())
        {
            if (p.NpcVoiceSource is { } source && (!NpcAudible(p, source, p.NpcVoiceRadius) || _tick >= p.NpcVoiceUntil)) StopNpcVoice(p);
            StepNpcGreeting(p);
        }
        foreach (Stroll walk in _strolls)
        {
            if (_tick < walk.NextLine || !CanNpcSpeak(walk.Leader) || !CanNpcSpeak(walk.Partner) ||
                !walk.Leader.Within(walk.Partner.X, walk.Partner.Y, 4)) continue;
            var script = walk.Plan.Conversations[walk.Script];
            StrollLine line = script[walk.Line];
            Npc speaker = line.Speaker == 0 ? walk.Leader : walk.Partner;
            // Short clauses, never individual letters: the screen reader
            // keeps natural pronunciation while a listener can walk away.
            string[] chunks = NpcSpeechChunks(line.Text);
            string text = chunks[walk.Chunk];
            foreach (var p in AllPlayers())
            {
                if (_tick < p.NextNpcVoice || p.NpcVoiceSource is not null && p.NpcVoiceSource != speaker &&
                    p.NpcVoiceSource != walk.Leader && p.NpcVoiceSource != walk.Partner) continue;
                EmitNpcVoice(p, speaker, text, "chatter", NpcSpeechRadius);
            }
            walk.NextLine = _tick + Math.Clamp(70 + text.Length * 4, 110, 430);
            if (++walk.Chunk < chunks.Length) continue;
            walk.Chunk = 0;
            if (++walk.Line < script.Length) continue;
            walk.Line = 0;
            walk.Script = (walk.Script + 1) % walk.Plan.Conversations.Length;
            walk.NextLine += 400;
        }
    }

    private static string[] NpcSpeechChunks(string text)
    {
        if (text.Length <= 70) return [text];
        var chunks = new List<string>();
        while (text.Length > 70)
        {
            int cut = 0;
            for (int i = 34; i <= 69; i++)
                if (text[i] is ',' or ';' or '.' or '!' or '?' && text[i + 1] == ' ') cut = i + 1;
            if (cut == 0) cut = text.LastIndexOf(' ', 69);
            if (cut < 20) break; // do not split a word or grapheme
            chunks.Add(text[..cut].Trim()); text = text[cut..].TrimStart();
        }
        chunks.Add(text);
        return chunks.ToArray();
    }

    private void StepStrollActor(Npc npc, (int X, int Y) goal)
    {
        if ((npc.X, npc.Y) == goal) return;
        if (npc.RouteTarget != goal) { npc.WalkRoute.Clear(); npc.RouteTarget = goal; }
        if (npc.WalkRoute.TryDequeue(out var next))
        { FinishNpcStep(npc, World.TryMove(npc.X, npc.Y, npc.Z, next.X - npc.X, next.Y - npc.Y)); return; }
        int heading = Movement.HeadingTowards(goal.X - npc.X, goal.Y - npc.Y);
        var straight = World.TryMove(npc.X, npc.Y, npc.Z, Movement.HeadingDx(heading), Movement.HeadingDy(heading));
        if (straight.Moved && (straight.X, straight.Y) != (npc.X, npc.Y)) { FinishNpcStep(npc, straight); return; }
        if (_tick < npc.NextRouteSearch) return;
        npc.NextRouteSearch = _tick + 90;
        foreach (var s in NpcRoutes.Find(World, (npc.X, npc.Y, npc.Z), goal)) npc.WalkRoute.Enqueue(s);
    }

    private void StepNpcGreeting(ConnectedPlayer p)
    {
        p.NpcGreetingContacts.RemoveWhere(n => !n.Within(p.X, p.Y, NpcGreetingRadius + 2) || n.Z != p.Z);
        if (_tick < p.NextNpcGreeting || p.Airborne || p.RidingKind.Length > 0 || p.CarryingPatient.Length > 0 || p.NpcVoiceSource is not null) return;
        var npc = Npcs.All.Where(n => n.Z == p.Z && !p.NpcGreetingContacts.Contains(n) && NpcAudible(p, n, NpcGreetingRadius) &&
            (n.X == p.X && n.Y == p.Y || Math.Abs(OpenWorld.Engine.World.WorldMath.AngleDifference(p.FacingDouble,
                Movement.HeadingTowards(n.X - p.X, n.Y - p.Y))) <= 46))
            .OrderBy(n => n.DistanceTo(p.X, p.Y)).FirstOrDefault();
        if (npc is null) return;
        p.NpcGreetingContacts.Add(npc);
        p.NextNpcGreeting = _tick + 540;
        p.NextNpcVoice = _tick + 145;
        EmitNpcVoice(p, npc, npc.LineFor("greet", "Hey, did you need something?"), "greeting", NpcGreetingRadius + 1);
    }

    private void WarnOfBike(ConnectedPlayer p, VehicleState centre, double vx, double vy)
    {
        double speed = Math.Sqrt(vx * vx + vy * vy);
        if (!FeatureOn("npcs") || !FeatureOn("npc_life") || speed < 1.8 || _tick < p.NextNpcBikeWarning || Math.Abs(centre.Z - (p.Z + 1)) > 1.25) return;
        double dirX = vx / speed, dirY = vy / speed;
        Npc? closest = null;
        double nearest = double.MaxValue;
        foreach (Npc n in Npcs.All)
        {
            if (n.Z != p.Z || !NpcAudible(p, n, NpcSpeechRadius)) continue;
            double dx = (n.X + 0.5 - centre.X) * 0.5, dy = (n.Y + 0.5 - centre.Y) * 0.5;
            double ahead = dx * dirX + dy * dirY;
            if (ahead < 0.39 || ahead > 0.6 + speed * 0.8 || ahead >= nearest || Math.Abs(dx * dirY - dy * dirX) > 0.52) continue;
            nearest = ahead; closest = n;
        }
        if (closest is null) return;
        p.NextNpcBikeWarning = _tick + 240;
        p.NextNpcVoice = _tick + 110;
        StopNpcVoice(p);
        EmitNpcVoice(p, closest, closest.LineFor("bike_warning", "Watch out!"), "warning", NpcSpeechRadius);
        foreach (var listener in AllPlayers())
        {
            if (!NpcAudible(listener, closest, NpcSpeechRadius)) continue;
            double blockage = World.BlockageBetween(listener.X, listener.Y, listener.Z, closest.X, closest.Y, closest.Z);
            Send(listener.PeerId, Packet(Protocol.Heard, ("sound", "player/bikewarning"), ("x", closest.X), ("y", closest.Y),
                ("z", closest.Z), ("blocked", blockage)), Protocol.ChannelEvent);
        }
    }
}
