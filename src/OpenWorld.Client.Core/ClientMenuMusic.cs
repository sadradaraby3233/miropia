using OpenWorld.Engine.Audio;

namespace OpenWorld.Client;

/// <summary>The single music bed used by desktop and mobile main menus.
/// It resumes after leaving a menu, but never plays over the world soundtrack.</summary>
public sealed class ClientMenuMusic(WorldAudio worldAudio, MixerBank mixer, SettingsStore settings)
{
    public const string Track = "music/menuloop";
    private const double MenuBaseDb = -5;
    private const double StepDb = 3;
    private readonly MusicPlayer _player = worldAudio.CreateMusicPlayer();
    private bool _open;

    public void Enter()
    {
        _open = true;
        _player.Play(Track, MenuBaseDb);
    }

    public void Leave()
    {
        _open = false;
        _player.Stop();
    }

    public string Adjust(bool louder)
    {
        settings.VolumeMusic = Math.Clamp(settings.VolumeMusic + (louder ? StepDb : -StepDb), -60, 0);
        mixer.SetVolume(MixerCategory.Music, settings.VolumeMusic);
        if (_open) _player.Play(Track, MenuBaseDb);
        settings.Save();
        // Report the actual dB position. These are quiet steps, not a
        // percentage that might be mistaken for linear acoustic gain.
        return $"Music volume, {settings.VolumeMusic:0} decibels.";
    }
}
