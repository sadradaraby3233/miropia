using OpenWorld.Engine.Input;

namespace OpenWorld.AndroidApp;

/// <summary>Defers a lone tap until it cannot be the first half of a pickup.</summary>
internal sealed class WorldTapGesture(int window, float doubleSlop)
{
    private long _time;
    private float _x, _y;
    private GameKey _single;
    private bool _pending, _second;

    internal void Begin(float x, float y, long time)
    {
        _second = _pending && time - _time <= window &&
            Math.Max(Math.Abs(x - _x), Math.Abs(y - _y)) <= doubleSlop;
        _pending = false;
    }

    internal GameKey Tap(float x, float y, long time, int width, int height)
    {
        if (_second) { Cancel(); return GameKey.G; }
        (_x, _y, _time, _single, _pending) = (x, y, time, SingleAt(x, y, width, height), true);
        return GameKey.None;
    }

    internal GameKey CompleteSingle()
    {
        var key = _pending ? _single : GameKey.None;
        Cancel();
        return key;
    }

    internal void Cancel() => _pending = _second = false;

    internal static GameKey SingleAt(float x, float y, int width, int height)
    {
        if (width <= 0 || height <= 0 || x < 0 || y < 0 || x >= width || y >= height) return GameKey.None;
        if (y < height / 3f)
            return x < width / 3f ? GameKey.D1 : x >= width * 2f / 3 ? GameKey.D2 : GameKey.D3;
        return GameKey.Space;
    }
}
