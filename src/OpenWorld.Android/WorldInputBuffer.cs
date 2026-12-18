using OpenWorld.Client;
using OpenWorld.Engine.Input;

namespace OpenWorld.AndroidApp;

/// <summary>Bounded UI-to-game handoff. A suspend drops stale ordinary
/// events, but a duck the game already saw gets exactly one release.</summary>
internal sealed class WorldInputBuffer(int capacity = 24)
{
    [Flags]
    internal enum Pause { Accessibility = 1, Modal = 2, Background = 4 }

    private readonly object _gate = new();
    private readonly Queue<ClientInput> _events = new();
    private Pause _paused;
    private bool _duckRead, _duckQueued, _release;
    private int _epoch;

    internal int Epoch { get { lock (_gate) return _epoch; } }

    internal void SetPaused(Pause reason, bool paused)
    {
        lock (_gate)
        {
            if (!paused) { _paused &= ~reason; return; }
            if ((_paused & reason) != 0) return;
            _paused |= reason;
            _epoch++;
            _events.Clear();
            _release |= _duckRead;
            _duckQueued = false;
        }
    }

    internal void Add(ClientInput input)
    {
        lock (_gate)
        {
            if (_paused != 0) return;
            switch (input.WorldControl)
            {
                case WorldControl.DuckStart:
                    if (_duckQueued || _events.Count >= capacity) return;
                    _duckQueued = true;
                    break;
                case WorldControl.DuckEnd:
                    if (!_duckQueued) return;
                    _duckQueued = false;
                    break;
                default:
                    if (_events.Count >= capacity) return;
                    break;
            }
            _events.Enqueue(input);
        }
    }

    internal bool ReleaseInterruptedDuck()
    {
        lock (_gate) return TakeForcedRelease();
    }

    private bool TakeForcedRelease()
    {
        if (!_release) return false;
        _release = _duckRead = false;
        return true;
    }

    internal bool TryRead(out ClientInput input)
    {
        lock (_gate)
        {
            if (TakeForcedRelease())
            {
                input = new(GameKey.None, WorldControl: WorldControl.DuckEnd);
                return true;
            }
            if (!_events.TryDequeue(out input)) return false;
            if (input.WorldControl == WorldControl.DuckStart) _duckRead = true;
            else if (input.WorldControl == WorldControl.DuckEnd) _duckRead = false;
            return true;
        }
    }
}
