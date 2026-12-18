using Android.Content;
using Android.OS;
using Android.Views;
using Android.Widget;
using OpenWorld.Client;
using OpenWorld.Engine.Input;

namespace OpenWorld.AndroidApp;

/// <summary>Gestures only inside the world surface, never on menus or with TalkBack active.</summary>
internal sealed class TouchSurface : TextView
{
    private readonly Func<bool> _exploring;
    private readonly Action<ClientInput> _input;
    private readonly Func<int> _epoch;
    private int _startEpoch;
    private readonly WorldTouchGesture _gesture;
    private readonly int _tapWindow = Math.Max(400, ViewConfiguration.DoubleTapTimeout);
    private readonly Handler _timer = new(Looper.MainLooper!);
    private readonly WorldTapGesture _taps;
    private Java.Lang.Runnable? _pendingTap;
    private int _firstPointerId, _secondPointerId;

    public TouchSurface(Context context, Func<bool> exploring, Func<int> epoch, Action<ClientInput> input) : base(context)
    {
        _exploring = exploring;
        _input = input;
        _epoch = epoch;
        float threshold = 42 * (context.Resources?.DisplayMetrics?.Density ?? 1);
        var config = ViewConfiguration.Get(context)!;
        _gesture = new(threshold, config.ScaledTouchSlop * 1.7f, ViewConfiguration.LongPressTimeout);
        _taps = new(_tapWindow, config.ScaledDoubleTapSlop);
        Gravity = GravityFlags.Center;
        Clickable = true;
        TextSize = 21;
        SetPadding((int)threshold / 3, 0, (int)threshold / 3, 0);
    }

    public override bool PerformClick()
    {
        if (_exploring() || _epoch() != _startEpoch) return false;
        base.PerformClick();
        _input(new(GameKey.Space));
        return true;
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e is null || _exploring()) { Cancel(); return false; }
        int epoch = _epoch();
        if (e.ActionMasked != MotionEventActions.Down && epoch != _startEpoch) { Cancel(); return true; }
        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
                StopTapTimer();
                if (_startEpoch != epoch) _taps.Cancel();
                _startEpoch = epoch;
                _taps.Begin(e.GetX(), e.GetY(), e.EventTime);
                Parent?.RequestDisallowInterceptTouchEvent(true);
                Emit(_gesture.Cancel());
                _gesture.Begin(e.GetX(), e.GetY(), e.EventTime);
                return true;
            case MotionEventActions.PointerDown:
                _taps.Cancel();
                if (e.PointerCount != 2) { Cancel(); return true; }
                if (_gesture.AddFinger(e.PointerCount, e.GetX(0), e.GetY(0), e.GetX(1), e.GetY(1)))
                    (_firstPointerId, _secondPointerId) = (e.GetPointerId(0), e.GetPointerId(1));
                return true;
            case MotionEventActions.Move:
            case MotionEventActions.PointerUp:
                if (!_gesture.TrackingPair)
                {
                    if (e.ActionMasked == MotionEventActions.Move) _gesture.MoveSingle(e.GetX(), e.GetY());
                    return true;
                }
                int a = e.FindPointerIndex(_firstPointerId), b = e.FindPointerIndex(_secondPointerId);
                if (e.PointerCount != 2 || a < 0 || b < 0) { Cancel(); return true; }
                Emit(e.ActionMasked == MotionEventActions.Move
                    ? _gesture.MovePair(e.GetX(a), e.GetY(a), e.GetX(b), e.GetY(b))
                    : _gesture.LiftOne(e.GetX(a), e.GetY(a), e.GetX(b), e.GetY(b), e.EventTime, firstRemains: e.ActionIndex == b));
                return true;
            case MotionEventActions.Up:
                Parent?.RequestDisallowInterceptTouchEvent(false);
                var action = _gesture.Finish(e.GetX(), e.GetY(), e.EventTime);
                if (action == WorldTouchAction.Tap) QueueTap(e);
                else { _taps.Cancel(); Emit(action); }
                return true;
            case MotionEventActions.Cancel:
                Cancel();
                return true;
            default: return true;
        }
    }

    public override void OnWindowFocusChanged(bool hasWindowFocus)
    {
        if (!hasWindowFocus) Cancel();
        base.OnWindowFocusChanged(hasWindowFocus);
    }

    protected override void OnDetachedFromWindow()
    {
        Cancel();
        base.OnDetachedFromWindow();
    }

    private void Emit(WorldTouchAction action)
    {
        switch (action)
        {
            case WorldTouchAction.Forward: _input(new(GameKey.Up, WorldControl: WorldControl.TouchForward)); break;
            case WorldTouchAction.Back: _input(new(GameKey.Down, WorldControl: WorldControl.TouchBack)); break;
            case WorldTouchAction.StepLeft: _input(new(GameKey.None, WorldControl: WorldControl.StepLeft)); break;
            case WorldTouchAction.StepRight: _input(new(GameKey.None, WorldControl: WorldControl.StepRight)); break;
            case WorldTouchAction.TurnLeft: _input(new(GameKey.None, WorldControl: WorldControl.TurnLeft)); break;
            case WorldTouchAction.TurnRight: _input(new(GameKey.None, WorldControl: WorldControl.TurnRight)); break;
            case WorldTouchAction.Inventory: _input(new(GameKey.I)); break;
            case WorldTouchAction.Actions: _input(new(GameKey.None, OpenActions: true)); break;
            case WorldTouchAction.Jump: _input(new(GameKey.None, WorldControl: WorldControl.TouchJump)); break;
            case WorldTouchAction.DuckStart: _input(new(GameKey.None, WorldControl: WorldControl.DuckStart)); break;
            case WorldTouchAction.DuckEnd: _input(new(GameKey.None, WorldControl: WorldControl.DuckEnd)); break;
        }
    }

    private void QueueTap(MotionEvent e)
    {
        var key = _taps.Tap(e.GetX(), e.GetY(), e.EventTime, Width, Height);
        if (key != GameKey.None) { _input(new(key)); return; }
        _pendingTap = new Java.Lang.Runnable(() =>
        {
            var single = _taps.CompleteSingle();
            if (_epoch() != _startEpoch || _exploring()) return;
            if (single == GameKey.Space) PerformClick();
            else if (single != GameKey.None) _input(new(single));
        });
        _timer.PostDelayed(_pendingTap, _tapWindow);
    }

    private void StopTapTimer()
    {
        if (_pendingTap is null) return;
        _timer.RemoveCallbacks(_pendingTap);
        _pendingTap.Dispose();
        _pendingTap = null;
    }

    private void Cancel()
    {
        StopTapTimer();
        _taps.Cancel();
        Emit(_gesture.Cancel());
        Parent?.RequestDisallowInterceptTouchEvent(false);
    }
}
