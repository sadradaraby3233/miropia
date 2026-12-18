using Android.Content;
using Android.OS;
using Android.Views;
using Android.Widget;

namespace OpenWorld.AndroidApp;



/// <summary>Touch input scoped to a focused Miropia screen. Two-finger
/// gestures suppress every pending single-finger action for that contact.</summary>
internal sealed class MenuGestureSurface : TextView
{
    private readonly Func<bool> _exploration;
    private readonly bool _inventory;
    private readonly Action<MenuGesture> _input;
    private readonly Handler _timer = new(Looper.MainLooper!);
    private readonly float _swipe, _tapSlop, _doubleSlop;
    // Give self-voicing players a little more time than Android's default
    // double-tap slot without making the single-tap repeat feel sluggish.
    private readonly int _tapWindow = Math.Max(400, ViewConfiguration.DoubleTapTimeout);
    private Java.Lang.Runnable? _pending;
    private float _x, _y, _tapX, _tapY, _ax, _ay, _bx, _by;
    private MenuGesture? _pairGesture;
    private int _firstPointerId = -1, _secondPointerId = -1;
    private long _tapTime = -1;
    private bool _valid, _two, _consumed, _secondTap, _wentFar;

    internal MenuGestureSurface(Context context, Func<bool> exploration, Action<MenuGesture> input, bool inventory = false) : base(context)
    {
        _exploration = exploration;
        _inventory = inventory;
        _input = input;
        float density = context.Resources?.DisplayMetrics?.Density ?? 1;
        _swipe = 42 * density;
        _tapSlop = ViewConfiguration.Get(context)!.ScaledTouchSlop * 1.7f;
        _doubleSlop = ViewConfiguration.Get(context)!.ScaledDoubleTapSlop;
        SetMinimumHeight((int)(224 * density));
        Gravity = GravityFlags.Center;
        TextSize = 22;
        Focusable = true;
        FocusableInTouchMode = true;
        Clickable = true;
    }

    private void DropRepeat()
    {
        if (_pending is not null) { _timer.RemoveCallbacks(_pending); _pending.Dispose(); _pending = null; }
        _tapTime = -1;
    }

    private void Signal(MenuGesture gesture)
    {
        if (!_exploration()) _input(gesture);
    }

    public override bool PerformClick()
    {
        base.PerformClick();
        Signal(MenuGesture.Repeat);
        return true;
    }

    protected override void OnDetachedFromWindow()
    {
        DropRepeat();
        base.OnDetachedFromWindow();
    }

    public override void OnWindowFocusChanged(bool hasWindowFocus)
    {
        if (!hasWindowFocus) { DropRepeat(); _valid = false; }
        base.OnWindowFocusChanged(hasWindowFocus);
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e is null || _exploration()) { DropRepeat(); _valid = false; return false; }
        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
                _valid = true; _two = false; _consumed = false; _wentFar = false; _pairGesture = null;
                _x = e.GetX(); _y = e.GetY();
                _secondTap = _pending is not null && _tapTime >= 0 && e.EventTime - _tapTime <= _tapWindow &&
                    Math.Max(Math.Abs(_x - _tapX), Math.Abs(_y - _tapY)) <= _doubleSlop;
                if (_secondTap) DropRepeat();
                Parent?.RequestDisallowInterceptTouchEvent(true);
                return true;
            case MotionEventActions.PointerDown:
                DropRepeat();
                if (!_valid || e.PointerCount != 2 || _two) { _valid = false; return true; }
                _two = true;
                _firstPointerId = e.GetPointerId(0); _secondPointerId = e.GetPointerId(1);
                _ax = e.GetX(0); _ay = e.GetY(0); _bx = e.GetX(1); _by = e.GetY(1);
                return true;
            case MotionEventActions.Move when _valid && !_two:
                _wentFar |= Math.Max(Math.Abs(e.GetX() - _x), Math.Abs(e.GetY() - _y)) > _tapSlop;
                return true;
            case MotionEventActions.PointerUp when _valid && _two && !_consumed:
                _consumed = true;
                int ia = e.FindPointerIndex(_firstPointerId), ib = e.FindPointerIndex(_secondPointerId);
                if (ia < 0 || ib < 0) return true;
                float dx1 = e.GetX(ia) - _ax, dy1 = e.GetY(ia) - _ay;
                float dx2 = e.GetX(ib) - _bx, dy2 = e.GetY(ib) - _by;
                if (Math.Abs(dy1) >= _swipe && Math.Abs(dy2) >= _swipe && Math.Sign(dy1) == Math.Sign(dy2) &&
                    Math.Abs(dy1) > 1.25f * Math.Abs(dx1) && Math.Abs(dy2) > 1.25f * Math.Abs(dx2))
                    _pairGesture = MenuGestureMapping.PairVertical(_inventory, dy1 < 0);
                return true;
            case MotionEventActions.Up:
                Parent?.RequestDisallowInterceptTouchEvent(false);
                if (!_valid) return true;
                _valid = false;
                if (_two || _consumed)
                {
                    if (_pairGesture is { } pair) Signal(pair);
                    return true;
                }
                float x = e.GetX() - _x, y = e.GetY() - _y, ax = Math.Abs(x), ay = Math.Abs(y);
                if (ax >= _swipe && ax > ay * 1.25f) { DropRepeat(); Signal(MenuGestureMapping.Horizontal(_inventory, x < 0)); }
                else if (ay >= _swipe && ay > ax * 1.25f) { DropRepeat(); Signal(y < 0 ? MenuGesture.Previous : MenuGesture.Next); }
                else if (!_wentFar && Math.Max(ax, ay) <= _tapSlop && e.EventTime - e.DownTime <= ViewConfiguration.LongPressTimeout)
                {
                    if (_secondTap) Signal(MenuGestureMapping.DoubleTap(_inventory));
                    else
                    {
                        DropRepeat();
                        _tapX = _x; _tapY = _y; _tapTime = e.EventTime;
                        _pending = new Java.Lang.Runnable(() => { _tapTime = -1; PerformClick(); });
                        _timer.PostDelayed(_pending, _tapWindow);
                    }
                }
                return true;
            case MotionEventActions.Cancel:
                _valid = false;
                DropRepeat();
                Parent?.RequestDisallowInterceptTouchEvent(false);
                return true;
            default: return true;
        }
    }
}
