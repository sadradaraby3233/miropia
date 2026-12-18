using Android.Media;
using Android.OS;
using OpenWorld.Engine.Audio;

namespace OpenWorld.AndroidApp;

/// <summary>Let Android stream large music tracks instead of decoding a
/// full PCM copy on the game thread before the player can use the menu.</summary>
internal sealed class AndroidMusicVoice : IAudioVoice
{
    private readonly Handler _handler;
    private readonly Func<bool> _audible;
    private MediaPlayer? _player;
    private bool _prepared, _start, _following;
    private int _stopped;
    private int _seek;
    private float _volume = 1, _speed = 1;
    private int _position;

    public AndroidMusicVoice(Handler handler, string path, bool loop, Func<bool> audible)
    {
        _handler = handler;
        _audible = audible;
        _handler.Post(() => Open(path, loop));
    }

    private void Open(string path, bool loop)
    {
        if (!IsPlaying) return;
        try
        {
            var player = new MediaPlayer();
            _player = player;
            using var attr = new AudioAttributes.Builder()!.SetUsage(AudioUsageKind.Game)!.SetContentType(AudioContentType.Music)!.Build();
            player.SetAudioAttributes(attr);
            player.Prepared += (_, _) =>
            {
                if (!IsPlaying || _player is null) return;
                _prepared = true;
                player.SetVolume(_volume, _volume);
                if (_seek > 0) player.SeekTo(_seek);
                if (_start) BeginFollowing();
            };
            player.Error += (_, e) => { e.Handled = true; Stop(); };
            player.Completion += (_, _) => Stop();
            player.SetDataSource(path);
            player.Looping = loop;
            player.PrepareAsync();
        }
        catch (Java.Lang.Exception) { Stop(); }
    }

    public bool IsPlaying => Volatile.Read(ref _stopped) == 0;
    public long PositionMilliseconds => Volatile.Read(ref _position);

    private void Send(Action apply) => _handler.Post(() =>
    {
        if (!IsPlaying) return;
        try { apply(); }
        catch (Java.Lang.IllegalStateException) { Stop(); }
    });

    public void StartPlayback() => Send(() => { _start = true; if (_prepared) BeginFollowing(); });

    private void BeginFollowing()
    {
        if (_following) return;
        _following = true;
        FollowPlayback();
    }

    private void FollowPlayback()
    {
        if (!IsPlaying || _player is not { } player) return;
        try
        {
            if (_audible())
            {
                if (!player.IsPlaying) { player.Start(); ApplySpeed(); }
            }
            else if (player.IsPlaying) player.Pause();
            Volatile.Write(ref _position, player.CurrentPosition);
        }
        catch (Java.Lang.IllegalStateException) { Stop(); return; }
        _handler.PostDelayed(FollowPlayback, 180);
    }

    public void SeekMilliseconds(long position) => Send(() =>
    {
        _seek = (int)Math.Clamp(position, 0, int.MaxValue);
        if (_prepared) _player?.SeekTo(_seek);
    });

    public void SetVolumeDb(double db) => Send(() =>
    {
        _volume = (float)Math.Clamp(Math.Pow(10, db / 20), 0, 1);
        if (_prepared) _player?.SetVolume(_volume, _volume);
    });

    public void SetPitchRatio(double ratio) => Send(() =>
    {
        _speed = (float)Math.Clamp(ratio, .25, 4.0);
        if (_prepared && _player?.IsPlaying == true) ApplySpeed();
    });

    private void ApplySpeed()
    {
        if (_player is null || _speed == 1 && _player.PlaybackParams?.Speed == 1) return;
        try
        {
            using var parameters = _player.PlaybackParams;
            if (parameters is not null)
            {
                parameters.SetPitch(_speed);
                parameters.SetSpeed(_speed);
                _player.PlaybackParams = parameters;
            }
        }
        catch (Java.Lang.IllegalArgumentException) { /* Keep the track playing at the supported rate. */ }
    }

    public void SetSpatial(double pan, double gainDb, double cutoffHz) { }

    public void Stop()
    {
        if (Interlocked.Exchange(ref _stopped, 1) != 0) return;
        _handler.Post(() =>
        {
            _player?.Release();
            _player?.Dispose();
            _player = null;
        });
    }
}
