namespace OpenWorld.Server;

public sealed partial class GameServer
{
    private void StepNpcRoutines()
    {
        if (_tick % Movement.WalkStepTicks != 0) return;
        foreach (Npc npc in Npcs.All)
        {
            if (npc.Animal is not null || AdvanceNpcCare(npc) || _pairedNpcs.Contains(npc)) continue;
            var destination = npc.TargetForHour(GameHour);
            if ((npc.X, npc.Y) == destination)
            {
                npc.WalkRoute.Clear();
                continue;
            }
            if (npc.RouteTarget != destination)
            {
                npc.RouteTarget = destination;
                npc.WalkRoute.Clear();
                npc.NextRouteSearch = 0;
            }

            if (npc.WalkRoute.TryPeek(out var next))
            {
                MoveResult cached = World.TryMove(npc.X, npc.Y, npc.Z, next.X - npc.X, next.Y - npc.Y);
                if (cached.Moved && cached.Z == next.Z)
                {
                    npc.WalkRoute.Dequeue();
                    FinishNpcStep(npc, cached);
                    continue;
                }
                // A door or another map change can invalidate a cached route.
                npc.WalkRoute.Clear();
            }

            int heading = Movement.HeadingTowards(destination.X - npc.X, destination.Y - npc.Y);
            MoveResult direct = World.TryMove(npc.X, npc.Y, npc.Z, Movement.HeadingDx(heading), Movement.HeadingDy(heading));
            if (direct.Moved)
            {
                FinishNpcStep(npc, direct);
                continue;
            }
            if (_tick < npc.NextRouteSearch) continue;
            npc.NextRouteSearch = _tick + 120;
            foreach (var step in NpcRoutes.Find(World, (npc.X, npc.Y, npc.Z), destination))
                npc.WalkRoute.Enqueue(step);
            if (npc.WalkRoute.TryDequeue(out var first))
                FinishNpcStep(npc, World.TryMove(npc.X, npc.Y, npc.Z, first.X - npc.X, first.Y - npc.Y));
        }
    }

    private void FinishNpcStep(Npc npc, MoveResult move)
    {
        if (!move.Moved) return;
        // The schedule remains tile-based, but an NPC must not step into
        // a person and shove them with the next tick's collider update.
        if (_peers.Values.Any(p => p.Playing && (p.X, p.Y, p.Z) == (move.X, move.Y, move.Z)) ||
            Npcs.All.Any(other => other != npc && !other.CareHidden && (other.X, other.Y, other.Z) == (move.X, move.Y, move.Z)))
        {
            npc.WalkRoute.Clear();
            return;
        }
        (npc.X, npc.Y, npc.Z) = (move.X, move.Y, move.Z);
        HeardAt("tiles/" + WeatherSurface(npc.X, npc.Y, npc.Z), npc.X, npc.Y, npc.Z);
    }
}

/// <summary>Find a short detour with the same passability rules as a normal
/// step. Bounded so a bad schedule or closed building cannot stall the world.</summary>
internal static class NpcRoutes
{
    private const int MaxSearchTiles = 512;
    private static readonly (int Dx, int Dy)[] Steps =
        { (0, 1), (1, 0), (0, -1), (-1, 0), (1, 1), (1, -1), (-1, -1), (-1, 1) };

    internal static List<(int X, int Y, int Z)> Find(World world, (int X, int Y, int Z) start, (int X, int Y) goal,
        Func<(int X, int Y, int Z), bool>? canStep = null)
    {
        long Distance((int X, int Y, int Z) p) => Math.Max(Math.Abs((long)p.X - goal.X), Math.Abs((long)p.Y - goal.Y));
        var open = new PriorityQueue<((int X, int Y, int Z) Position, int Cost), (long Total, long Remaining, int Order)>();
        var best = new Dictionary<(int, int, int), (int Cost, (int X, int Y, int Z) Previous)> { [start] = (0, start) };
        int visited = 0, order = 0;
        open.Enqueue((start, 0), (Distance(start), Distance(start), order++));
        while (visited < MaxSearchTiles && open.TryDequeue(out var entry, out _))
        {
            var (p, cost) = entry;
            if (best[p].Cost != cost) continue;
            visited++;
            if ((p.X, p.Y) == goal)
            {
                var path = new List<(int X, int Y, int Z)>();
                while (p != start)
                {
                    path.Add(p);
                    p = best[p].Previous;
                }
                path.Reverse();
                return path;
            }
            foreach (var (dx, dy) in Steps)
            {
                MoveResult move = world.TryMove(p.X, p.Y, p.Z, dx, dy);
                if (!move.Moved) continue;
                if (canStep is not null && dx != 0 && dy != 0 &&
                    (!world.TryMove(p.X, p.Y, p.Z, dx, 0).Moved || !world.TryMove(p.X, p.Y, p.Z, 0, dy).Moved)) continue;
                var next = (move.X, move.Y, move.Z);
                if (canStep is not null && !canStep(next)) continue;
                if (best.TryGetValue(next, out var prior) && prior.Cost <= cost + 1) continue;
                best[next] = (cost + 1, p);
                long remaining = Distance(next);
                open.Enqueue((next, cost + 1), (cost + 1 + remaining, remaining, order++));
            }
        }
        return new();
    }
}
