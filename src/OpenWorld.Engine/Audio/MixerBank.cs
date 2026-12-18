namespace OpenWorld.Engine.Audio;

public enum MixerCategory { Master, World, Sfx, Ambience, Music, Ui, Speech }

/// <summary>Behaviour preserved from the previous engine (see MIGRATION.md)
/// category, categories derived from the logical sound name so a new sound
/// lands in the right group by being named correctly. Volumes are decibels,
/// 0 loudest, -100 silent — the same scale the settings file already uses,
/// so existing player settings carry over unchanged at cut-over.</summary>
public sealed class MixerBank
{
    private readonly Dictionary<MixerCategory, double> _volumes = new();

    public MixerBank()
    {
        foreach (MixerCategory c in Enum.GetValues<MixerCategory>()) _volumes[c] = 0.0;
        _volumes[MixerCategory.Ambience] = -10.0;
        _volumes[MixerCategory.Music] = -15.0;
    }

    public void SetVolume(MixerCategory category, double db) =>
        _volumes[category] = Math.Clamp(db, -100.0, 0.0);

    public double GetVolume(MixerCategory category) => _volumes[category];

    /// <summary>Effective gain: category volume under its parent. Tree:
    /// master -> world -> {sfx, ambience}; master -> {music, ui}.
    /// World exists so the world can be muffled (blackout) without muffling
    /// the menus that explain what happened.</summary>
    public double EffectiveDb(MixerCategory category) => category switch
    {
        MixerCategory.Master => _volumes[MixerCategory.Master],
        MixerCategory.World => _volumes[MixerCategory.Master] + _volumes[MixerCategory.World],
        MixerCategory.Sfx => EffectiveDb(MixerCategory.World) + _volumes[MixerCategory.Sfx],
        MixerCategory.Ambience => EffectiveDb(MixerCategory.World) + _volumes[MixerCategory.Ambience],
        MixerCategory.Music => _volumes[MixerCategory.Master] + _volumes[MixerCategory.Music],
        MixerCategory.Ui => _volumes[MixerCategory.Master] + _volumes[MixerCategory.Ui],
        MixerCategory.Speech => _volumes[MixerCategory.Master] + _volumes[MixerCategory.Speech],
        _ => 0.0,
    };

    /// <summary>Which category a logical sound name belongs to. Prefix
    /// matching on whole path segments, so "ui/" cannot swallow "uicorn/".</summary>
    public static MixerCategory Route(string logical)
    {
        if (logical.StartsWith("ui/", StringComparison.Ordinal)) return MixerCategory.Ui;
        if (logical.StartsWith("ambiences/", StringComparison.Ordinal)) return MixerCategory.Ambience;
        if (logical.StartsWith("music/", StringComparison.Ordinal)) return MixerCategory.Music;
        return MixerCategory.Sfx;
    }
}
