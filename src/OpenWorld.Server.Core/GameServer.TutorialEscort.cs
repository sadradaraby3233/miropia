using System.Text.Json;
using OpenWorld.Shared;

namespace OpenWorld.Server;

internal sealed record InductionEscortPlan(string Npc, string Assignment, StrollPoint[] Route);

public sealed partial class GameServer
{
    private InductionEscortPlan? _escortPlan;
    private Npc? _escortNpc;
    private ulong _escortPeer;
    private int _escortStop;
    private long _escortHold;

    private void LoadInductionEscort()
    {
        _escortNpc = null; _escortPlan = null; _escortPeer = 0; _escortStop = 0; _escortHold = 0;
        string path = Path.Combine(_serverDir, "data", "induction-escort.json");
        if (!File.Exists(path)) return;
        try
        {
            var plan = JsonSerializer.Deserialize<InductionEscortPlan>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (plan is null || plan.Assignment is null || !_work.TryGetValue(plan.Assignment, out var work) || !work.Training ||
                Npcs.All.FirstOrDefault(n => n.Id == plan.Npc && n.Animal is null) is not { } npc || _pairedNpcs.Contains(npc) ||
                plan.Route is not { Length: >= 2 and <= 24 } || plan.Route[0] is not { } start || (npc.X, npc.Y) != (start.X, start.Y) ||
                !plan.Route.All(s => s is not null && World.Passable(s.X, s.Y, npc.Z)))
            { Log.Add("work: invalid induction escort"); return; }
            _escortNpc = npc; _escortPlan = plan;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { Log.Add("work: could not load induction escort: " + ex.Message); }
    }

    private bool StartInductionEscort(ConnectedPlayer p, WorkOrder work, string next)
    {
        if (_escortPlan is not { } plan || plan.Assignment != work.Id || _escortNpc is not { } n || _escortPeer != 0 ||
            (n.X, n.Y) != (plan.Route[0].X, plan.Route[0].Y) || !CanNpcSpeak(n) || !n.Within(p.X, p.Y, 7) || World.BlockageBetween(p.X, p.Y, p.Z, n.X, n.Y, n.Z) >= 0.14) return false;
        _escortPeer = p.PeerId;
        _escortStop = 1;
        _escortHold = _tick + 25 * 60;
        SpeakToPlayer(p, n, "Follow my footsteps. I will walk slowly and open the doors. Nurse Roya is waiting in the practice bay. " + next);
        return true;
    }

    private void StepInductionEscort()
    {
        if (_tick % 18 != 0 || _escortPlan is not { } plan || _escortNpc is not { } n || !CanNpcSpeak(n)) return;
        if (_escortPeer != 0)
        {
            if (!_peers.TryGetValue(_escortPeer, out var p) || !p.Playing || p.Work.Active != plan.Assignment || p.Work.Step != 1 || _tick >= _escortHold)
            { _escortPeer = 0; _escortHold = _tick; }
            else
            {
                if (p.Z != n.Z || !n.Within(p.X, p.Y, 7)) return;
                _escortHold = _tick + 25 * 60;
                var goal = plan.Route[_escortStop];
                if ((n.X, n.Y) == (goal.X, goal.Y))
                {
                    if (++_escortStop >= plan.Route.Length)
                    {
                        SpeakToPlayer(p, n, "This is the practice bay. Nurse Roya and the mannequin are beside you. Press J for the next step.");
                        _escortPeer = 0;
                        _escortHold = _tick + 180;
                        return;
                    }
                    goal = plan.Route[_escortStop];
                }
                TakeEscortStep(n, goal);
                return;
            }
        }
        if (_tick < _escortHold) return;
        // Return along the same corridor. Leaving an interrupted escort
        // cannot strand the orderly in another room for the next learner.
        if (_escortStop >= plan.Route.Length) _escortStop = plan.Route.Length - 1;
        var homeward = plan.Route[_escortStop];
        if ((n.X, n.Y) == (homeward.X, homeward.Y))
        {
            if (_escortStop == 0) return;
            homeward = plan.Route[--_escortStop];
        }
        TakeEscortStep(n, homeward);
    }

    private void TakeEscortStep(Npc n, StrollPoint goal)
    {
        int heading = Movement.HeadingTowards(goal.X - n.X, goal.Y - n.Y);
        int dx = Movement.HeadingDx(heading), dy = Movement.HeadingDy(heading);
        var next = World.TryMove(n.X, n.Y, n.Z, dx, dy);
        if (!next.Moved && Loader.Doors.FirstOrDefault(d => !d.IsOpen && d.Covers(n.X + dx, n.Y + dy, n.Z)) is { } door)
        {
            OpenOrCloseDoor(door);
            next = World.TryMove(n.X, n.Y, n.Z, dx, dy);
        }
        FinishNpcStep(n, next);
    }
}
