using Android.Content;
using Android.Graphics;
using Android.Views;
using OpenWorld.Engine.Forms;

namespace OpenWorld.AndroidApp;

/// <summary>Listen while sliding; only release inside a key commits.</summary>
internal sealed class TouchKeyboardView : View
{
    private readonly Func<bool> _blocked;
    private readonly Action<TouchKey> _explore, _commit;
    private readonly Paint _paint = new(PaintFlags.AntiAlias);
    private TouchKey[] _keys;
    private TouchKey? _highlight;
    private bool _tracking;
    private readonly float _density;

    public TouchKeyboardView(Context context, IReadOnlyList<TouchKey> keys, Func<bool> blocked,
        Action<TouchKey> explore, Action<TouchKey> commit) : base(context)
    {
        _keys = keys.ToArray(); _blocked = blocked; _explore = explore; _commit = commit;
        _density = context.Resources?.DisplayMetrics?.Density ?? 1;
        SetMinimumHeight((int)(214 * _density));
        ContentDescription = "Miropia touch keyboard";
        Focusable = true;
    }

    public void UpdateKeys(IReadOnlyList<TouchKey> keys)
    {
        _keys = keys.ToArray();
        if (!_tracking) _highlight = null;
        Invalidate();
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        double dx = Width / TouchKeyboard.Width, dy = Height / TouchKeyboard.Height;
        if (dx <= 0 || dy <= 0) return;
        foreach (TouchKey key in _keys)
        {
            float left = (float)(dx * key.X) + 1, right = (float)(dx * (key.X + key.Width)) - 1;
            float top = (float)(dy * key.Y) + 1, bottom = (float)(dy * (key.Y + key.Height)) - 1;
            _paint.Color = key == _highlight ? new Color(22, 93, 166) : new Color(40, 45, 52);
            canvas.DrawRoundRect(left, top, right, bottom, 3 * _density, 3 * _density, _paint);
            string face = key.Action switch
            {
                TouchKeyAction.Character when key.Character == '\n' => "↵+",
                TouchKeyAction.Character => char.ToUpperInvariant(key.Character).ToString(),
                TouchKeyAction.Space => "Space",
                TouchKeyAction.Delete => "⌫",
                TouchKeyAction.Enter => "Enter",
                TouchKeyAction.Shift => "Shift",
                TouchKeyAction.Symbols => key.Name,
                _ => "F3"
            };
            _paint.Color = Color.White;
            _paint.TextAlign = Paint.Align.Center;
            _paint.TextSize = Math.Min(17 * _density, (float)dx * .7f);
            float maxWord = Math.Max(1, right - left - 4);
            float width = _paint.MeasureText(face);
            if (width > maxWord) _paint.TextSize *= maxWord / width;
            canvas.DrawText(face, (left + right) * .5f, (top + bottom) * .5f - (_paint.Ascent() + _paint.Descent()) * .5f, _paint);
        }
    }

    private TouchKey? Hit(MotionEvent e)
    {
        if (Width <= 0 || Height <= 0) return null;
        double x = e.GetX() * TouchKeyboard.Width / Width, y = e.GetY() * TouchKeyboard.Height / Height;
        foreach (var key in _keys) if (key.Contains(x, y)) return key;
        return null;
    }

    private void Explore(TouchKey? key)
    {
        if (_highlight == key) return;
        _highlight = key;
        Invalidate();
        if (key is { } found) _explore(found);
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e is null || _blocked()) { _tracking = false; Explore(null); return false; }
        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
                _tracking = true;
                Parent?.RequestDisallowInterceptTouchEvent(true);
                Explore(Hit(e));
                return true;
            case MotionEventActions.Move:
                if (_tracking) Explore(Hit(e));
                return true;
            case MotionEventActions.PointerDown:
            case MotionEventActions.Cancel:
                _tracking = false; Explore(null);
                Parent?.RequestDisallowInterceptTouchEvent(false);
                return true;
            case MotionEventActions.Up:
                if (_tracking && Hit(e) is { } key) _commit(key);
                Explore(null); _tracking = false;
                Parent?.RequestDisallowInterceptTouchEvent(false);
                return true;
            default: return true;
        }
    }
}
