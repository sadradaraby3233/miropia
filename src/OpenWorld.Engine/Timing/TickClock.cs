namespace OpenWorld.Engine.Timing;

/// <summary>
/// Fixed 60 Hz timestep. (provenance: MIGRATION.md).
/// Derives the tick target from absolute elapsed time
/// (target = elapsed * Rate / second) instead of subtracting a rounded
/// per-tick interval, so it cannot drift: 1_000_000 / 60 is not an integer,
/// and accumulating that rounding ran the old millisecond version at 62.5 Hz.
/// </summary>
public sealed class TickClock
{
    public const int TickRate = 60;
    public const double TickSeconds = 1.0 / TickRate;
    public const int MaxCatchUp = 5;
    private const long MicrosPerSecond = 1_000_000;

    private readonly Func<long> _elapsedMicros;
    private long _ticks;

    /// <param name="elapsedMicros">Monotonic microsecond source. Injected so
    /// tests drive the clock deterministically; production passes a Stopwatch.</param>
    public TickClock(Func<long> elapsedMicros) =>
        _elapsedMicros = elapsedMicros ?? throw new ArgumentNullException(nameof(elapsedMicros));

    public static TickClock FromStopwatch()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        return new TickClock(() => ToMicroseconds(sw.ElapsedTicks, System.Diagnostics.Stopwatch.Frequency));
    }

    // Widen before multiplying: on a 1 GHz stopwatch, a long product
    // overflows a little over two and a half hours into a session.
    internal static long ToMicroseconds(long ticks, long frequency) =>
        (long)((Int128)ticks * MicrosPerSecond / frequency);

    public long TickCount => _ticks;

    /// <summary>True when the last Advance() discarded a stalled backlog.</summary>
    public bool Stalled { get; private set; }

    /// <summary>How many ticks to simulate right now. Call once per loop
    /// iteration; input must be polled every iteration regardless of the
    /// result, because a dropped tick must never drop a key press.</summary>
    public int Advance()
    {
        Stalled = false;
        long target = (long)((Int128)_elapsedMicros() * TickRate / MicrosPerSecond);
        if (target <= _ticks) return 0;
        long todo = target - _ticks;
        if (todo > MaxCatchUp)
        {
            // Skip the backlog rather than spiralling: catching up hundreds
            // of ticks would stall the loop that is already behind.
            _ticks = target;
            Stalled = true;
            return MaxCatchUp;
        }
        _ticks += todo;
        return (int)todo;
    }
}
