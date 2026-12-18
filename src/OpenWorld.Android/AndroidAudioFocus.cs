using Android.App;
using Android.Content;
using Android.Media;

namespace OpenWorld.AndroidApp;

/// <summary>Only the foreground activity with Android audio focus may speak
/// or play game audio. The simulation and transport keep running silently.</summary>
internal sealed class AndroidAudioFocus(Activity host, Action<bool> changed)
    : Java.Lang.Object, AudioManager.IOnAudioFocusChangeListener
{
    private readonly AudioManager? _manager = host.GetSystemService(Context.AudioService) as AudioManager;
    private AudioFocusRequestClass? _request;
    private bool _acquired, _foreground, _closed;
    private volatile bool _audible;
    public bool Audible => _audible;

    public void Foreground(bool foreground)
    {
        if (_closed) return;
        _foreground = foreground;
        if (!foreground) { Abandon(); return; }
        if (_manager is null || _acquired) return;
        AudioFocusRequest result;
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            if (_request is null)
            {
                using var attr = new AudioAttributes.Builder()!.SetUsage(AudioUsageKind.Game)!
                    .SetContentType(AudioContentType.Speech)!.Build();
                using var builder = new AudioFocusRequestClass.Builder(AudioFocus.Gain);
                builder.SetAudioAttributes(attr!);
                builder.SetAcceptsDelayedFocusGain(true);
                builder.SetWillPauseWhenDucked(true);
                builder.SetOnAudioFocusChangeListener(this);
                _request = builder.Build();
            }
            result = _manager.RequestAudioFocus(_request!);
        }
        else
        {
#pragma warning disable CS0618 // AudioFocusRequest is not available before Android 8.
            result = _manager.RequestAudioFocus(this, global::Android.Media.Stream.Music, AudioFocus.Gain);
#pragma warning restore CS0618
        }
        _acquired = result == AudioFocusRequest.Granted ||
            (OperatingSystem.IsAndroidVersionAtLeast(26) && result == AudioFocusRequest.Delayed);
        Update(result == AudioFocusRequest.Granted);
    }

    public void OnAudioFocusChange(AudioFocus focusChange)
    {
        if (_closed || !_foreground || !_acquired) return;
        if (focusChange == AudioFocus.Loss) _acquired = false;
        Update(focusChange == AudioFocus.Gain);
    }

    private void Update(bool audible)
    {
        if (_audible == audible) return;
        _audible = audible;
        changed(audible);
    }

    private void Abandon()
    {
        Update(false);
        if (!_acquired || _manager is null) return;
        _acquired = false;
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            if (_request is not null) _manager.AbandonAudioFocusRequest(_request);
        }
        else
        {
#pragma warning disable CS0618 // Legacy counterpart of RequestAudioFocus.
            _manager.AbandonAudioFocus(this);
#pragma warning restore CS0618
        }
    }

    public void Close()
    {
        Foreground(false);
        _closed = true;
        _request?.Dispose();
        _request = null;
        _manager?.Dispose();
        Dispose();
    }
}
