namespace OpenWorld.Engine.World;

/// <summary>
/// Making other people move smoothly from 20 Hz snapshots. Each remote
/// entity keeps a short buffer of timestamped positions; rendering
/// samples it slightly in the past (the interpolation delay), so motion
/// is interpolated between two real snapshots instead of extrapolating
/// guesses — the standard fix for network judder, and the reason a
/// walker crosses a street smoothly instead of teleporting in steps.
/// Positions are continuous metres here; the integer world grid exists
/// only in the simulation, never in the rendering of other people.
/// </summary>
public sealed class RemoteInterpolator
{
    private readonly List<(long Tick, double X, double Y, double Z)> _snapshots = new();

    /// <summary>How far behind the newest snapshot rendering sits.
    /// 6 ticks at 60 Hz = 100 ms: two snapshot intervals of slack.</summary>
    public int DelayTicks { get; set; } = 6;
    public int MaxSnapshots { get; set; } = 12;

    public void AddSnapshot(long tick, double x, double y, double z)
    {
        if (_snapshots.Count > 0 && tick <= _snapshots[^1].Tick) return; // out-of-order or duplicate
        _snapshots.Add((tick, x, y, z));
        if (_snapshots.Count > MaxSnapshots) _snapshots.RemoveAt(0);
    }

    public void Clear() => _snapshots.Clear();
    public int Count => _snapshots.Count;

    /// <summary>Position at the given render tick (already delayed by
    /// the caller, or the delay is applied here when applyDelay is set).</summary>
    public bool TrySample(long renderTick, out double x, out double y, out double z, bool applyDelay = true)
    {
        x = y = z = 0;
        if (_snapshots.Count == 0) return false;
        long t = applyDelay ? renderTick - DelayTicks : renderTick;
        if (t <= _snapshots[0].Tick || _snapshots.Count == 1)
        {
            var s = _snapshots[0];
            // Before the buffer: hold the earliest known position.
            if (t > _snapshots[0].Tick && _snapshots.Count == 1) { x = s.X; y = s.Y; z = s.Z; return true; }
            x = s.X; y = s.Y; z = s.Z; return true;
        }
        for (int i = 1; i < _snapshots.Count; i++)
        {
            var b = _snapshots[i];
            if (t > b.Tick) continue;
            var a = _snapshots[i - 1];
            double span = Math.Max(1, b.Tick - a.Tick);
            double f = Math.Clamp((t - a.Tick) / span, 0, 1);
            x = a.X + (b.X - a.X) * f; y = a.Y + (b.Y - a.Y) * f; z = a.Z + (b.Z - a.Z) * f;
            return true;
        }
        var last = _snapshots[^1]; // past the end: hold, never extrapolate into walls
        x = last.X; y = last.Y; z = last.Z;
        return true;
    }
}
