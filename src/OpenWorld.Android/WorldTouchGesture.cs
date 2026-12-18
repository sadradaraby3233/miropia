namespace OpenWorld.AndroidApp;

internal enum WorldTouchAction { None, Forward, Back, StepLeft, StepRight, TurnLeft, TurnRight, Tap, Actions, Inventory, Jump, DuckStart, DuckEnd }

/// <summary>One world gesture per contact sequence. Menus have their own volume gestures.</summary>
internal sealed class WorldTouchGesture(float swipe, float slop, long longPress)
{
    private enum State { Idle, Single, Pair, PairReleased }
    private State _state;
    private float _x, _y, _ax, _ay, _bx, _by, _remainingX, _remainingY;
    private long _start;
    private WorldTouchAction _pairAction;
    private bool _ducking, _pairMoved, _singleMoved;
    internal bool TrackingPair => _state == State.Pair;

    internal void Begin(float x, float y, long time)
    {
        _state = State.Single;
        (_x, _y, _start) = (x, y, time);
        _pairAction = WorldTouchAction.None;
        _pairMoved = _singleMoved = false;
    }

    internal bool AddFinger(int count, float ax, float ay, float bx, float by)
    {
        if (_state != State.Single || count != 2) { Cancel(); return false; }
        _state = State.Pair;
        (_ax, _ay, _bx, _by) = (ax, ay, bx, by);
        _pairMoved = _singleMoved || Far(ax - _x, ay - _y);
        return true;
    }

    private bool Far(float dx, float dy) => Math.Max(Math.Abs(dx), Math.Abs(dy)) > slop;

    internal void MoveSingle(float x, float y)
    {
        if (_state == State.Single) _singleMoved |= Far(x - _x, y - _y);
    }

    internal WorldTouchAction MovePair(float ax, float ay, float bx, float by)
    {
        if (_state != State.Pair) return WorldTouchAction.None;
        _pairMoved |= Far(ax - _ax, ay - _ay) || Far(bx - _bx, by - _by);
        if (_ducking ||
            !Along(ay - _ay, ax - _ax) || !Along(by - _by, bx - _bx)) return WorldTouchAction.None;
        _ducking = true;
        return WorldTouchAction.DuckStart;
    }

    internal WorldTouchAction LiftOne(float ax, float ay, float bx, float by, long time = 0, bool firstRemains = false)
    {
        if (_state != State.Pair) return Cancel();
        _state = State.PairReleased;
        (_remainingX, _remainingY) = firstRemains ? (ax, ay) : (bx, by);
        if (_ducking)
        {
            _ducking = false;
            return WorldTouchAction.DuckEnd;
        }
        float dx1 = ax - _ax, dy1 = ay - _ay, dx2 = bx - _bx, dy2 = by - _by;
        _pairAction = Along(-dy1, dx1) && Along(-dy2, dx2) ? WorldTouchAction.Jump :
            Along(-dx1, dy1) && Along(-dx2, dy2) ? WorldTouchAction.TurnLeft :
            Along(dx1, dy1) && Along(dx2, dy2) ? WorldTouchAction.TurnRight :
            !_pairMoved && !Far(dx1, dy1) && !Far(dx2, dy2) && time - _start < longPress ? WorldTouchAction.Inventory : WorldTouchAction.None;
        return WorldTouchAction.None;
    }

    private bool Along(float primary, float cross) => primary >= swipe && primary >= Math.Abs(cross) * 1.25f;

    internal WorldTouchAction Finish(float x, float y, long time)
    {
        var state = _state;
        var pairAction = _pairAction;
        var release = Cancel();
        if (release != WorldTouchAction.None) return release;
        if (state == State.PairReleased)
            return pairAction == WorldTouchAction.Inventory && (time - _start >= longPress || Far(x - _remainingX, y - _remainingY)) ? WorldTouchAction.None : pairAction;
        if (state != State.Single) return WorldTouchAction.None;
        float dx = x - _x, dy = y - _y;
        float ax = Math.Abs(dx), ay = Math.Abs(dy);
        if (ax >= swipe && ax >= ay * 1.25f) return dx < 0 ? WorldTouchAction.StepLeft : WorldTouchAction.StepRight;
        if (ay >= swipe && ay >= ax * 1.25f) return dy < 0 ? WorldTouchAction.Forward : WorldTouchAction.Back;
        if (!_singleMoved && !Far(dx, dy)) return time - _start >= longPress ? WorldTouchAction.Actions : WorldTouchAction.Tap;
        return WorldTouchAction.None;
    }

    internal WorldTouchAction Cancel()
    {
        bool release = _ducking;
        _ducking = false;
        _state = State.Idle;
        _pairAction = WorldTouchAction.None;
        return release ? WorldTouchAction.DuckEnd : WorldTouchAction.None;
    }
}
