using OpenWorld.Engine.Audio;

namespace OpenWorld.Client;

public sealed record SoundLesson(string Cue, string Category, string Label);

/// <summary>Browse this build's own loaded audio. Logical names group
/// alternate recordings of the same cue. No new sound files are needed.</summary>
public static class LearnSounds
{
    private static readonly string[] Categories =
    {
        "Footsteps and surfaces", "Doors", "Bumps and impacts", "Items and the ball", "Movement and injuries",
        "Interface and tracking", "Vehicles", "Surroundings and music", "Other game audio"
    };

    public static IReadOnlyList<SoundLesson> Catalogue(WorldAudio audio) => audio.SoundNames()
        .Where(cue => !string.IsNullOrWhiteSpace(cue))
        .Select(Describe).OrderBy(lesson => Array.IndexOf(Categories, lesson.Category))
        .ThenBy(lesson => lesson.Label, StringComparer.OrdinalIgnoreCase).ThenBy(lesson => lesson.Cue, StringComparer.Ordinal).ToArray();

    private static SoundLesson Describe(string cue)
    {
        string[] segments = cue.Split('/');
        string leaf = Words(segments[^1]);
        string names = string.Join(", ", segments.Skip(1).Select(Words));
        return cue switch
        {
            "walls/standard" => new(cue, Categories[2], "Standard wall bump. This also plays when you walk into a person."),
            "items/use/whistle" => new(cue, Categories[3], "Whistle. A player blew a whistle nearby."),
            "items/drop/ball" => new(cue, Categories[3], "Football impact. You hear it on a kick and as the ball bounces, and more softly while it is rolling or underfoot."),
            "player/bonebreak" => new(cue, Categories[4], "Bone fracture. A serious injury such as repeated head-on wall bumps."),
            "player/blackout" => new(cue, Categories[4], "Blackout. You lost consciousness and were moved back home."),
            "player/fall" => new(cue, Categories[4], "Fall. You stepped off a ledge or are falling."),
            "player/dragstart" => new(cue, Categories[4], "Drag started. You took hold of an item."),
            "player/dragstop" => new(cue, Categories[4], "Drag stopped. You let go or the item caught."),
            "ui/playerbeacon" => new(cue, Categories[5], "Player beacon. With beacons on, its direction points to a nearby player."),
            "ui/pm" => new(cue, Categories[5], "Private message received."),
            _ => segments[0] switch
            {
                "tiles" when segments.Length == 2 => new(cue, Categories[0], $"Footsteps on {leaf}."),
                "tiles" => new(cue, Categories[0], $"Surface sound: {names}."),
                "doors" => new(cue, Categories[1], $"Door sound: {leaf}."),
                "walls" => new(cue, Categories[2], $"Bump or impact material: {leaf}."),
                "items" => new(cue, Categories[3], $"Item sound: {names}."),
                "player" => new(cue, Categories[4], $"Body sound: {leaf}."),
                "ui" => new(cue, Categories[5], $"Interface cue: {leaf}."),
                "vehicles" => new(cue, Categories[6], $"Vehicle sound: {names}."),
                "ambiences" => new(cue, Categories[7], $"Background ambience: {names}."),
                "music" => new(cue, Categories[7], $"Music: {names}."),
                _ => new(cue, Categories[8], $"Game sound: {string.Join(", ", segments.Select(Words))}.")
            }
        };
    }

    private static string Words(string value) => value.Replace('_', ' ').Replace('-', ' ');

    public static void Open(IClientPresentation screens, WorldAudio audio, Action pump, Func<bool>? keepOpen = null)
    {
        var groups = Catalogue(audio).GroupBy(lesson => lesson.Category).ToArray();
        int focus = 0;
        if (groups.Length == 0)
        {
            screens.Choose("No sounds are loaded in this installation.", new() { "Back" }, pump, keepOpen: keepOpen);
            return;
        }
        var labels = groups.Select(group => $"{group.Key}, {group.Count()} cues").ToList();
        using var preview = new CuePreview(audio);
        while (keepOpen?.Invoke() != false)
        {
            focus = screens.Choose("Learn the sounds. Choose a category, or press Escape to go back.",
                labels, pump, initialIndex: focus, keepOpen: keepOpen);
            if (focus < 0) return;
            var lessons = groups[focus].ToArray();
            screens.PreviewChoices($"{groups[focus].Key}. Up and Down browse. Enter plays a preview. Space repeats its description. Escape goes back.",
                lessons.Select(lesson => lesson.Label).ToList(), pump, index => preview.Play(lessons[index]), preview.Stop, keepOpen);
        }
    }
}

/// <summary>A preview owns only its own voice. Leaving the menu must not
/// stop other gameplay sounds or leave a preview playing under them.</summary>
public sealed class CuePreview(WorldAudio audio) : IDisposable
{
    private int _voice = -1;
    public bool Play(SoundLesson lesson)
    {
        Stop();
        _voice = audio.PlayUi(lesson.Cue, volumeDb: -6);
        return _voice >= 0;
    }
    public void Stop()
    {
        if (_voice >= 0) audio.Stop(_voice);
        _voice = -1;
    }
    public void Dispose() => Stop();
}
