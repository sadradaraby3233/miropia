using OpenWorld.Client;
using OpenWorld.Engine.Input;

namespace OpenWorld.AndroidApp;

internal static class WorldActions
{
    private sealed record Command(string Label, ClientInput Input);
    private sealed record Group(string Name, Command[] Actions);
    private static Command Key(string label, GameKey key, bool shift = false, bool alt = false, bool control = false) =>
        new(label, new(key, Shift: shift, Alt: alt, Control: control));
    private static Command Typed(string label, char typed) => new(label, new(GameKey.None, typed));

    private static readonly Group[] Groups =
    [
        new("Around me", [Key("Look", GameKey.L), Key("Nearby", GameKey.P), Key("Talk", GameKey.Enter),
            Key("Put hands together or open held book", GameKey.T), Key("Track people", GameKey.Y), Key("Track places", GameKey.K),
            Key("Track items", GameKey.M), Key("Check tracking", GameKey.N), Key("Stop tracking", GameKey.N, shift: true),
            Key("Landmarks", GameKey.F6), Key("Time", GameKey.C), Key("Weather", GameKey.F10)]),
        new("Move and ride", [Key("Climb up", GameKey.PageUp), Key("Climb down", GameKey.PageDown), Key("Sit or stand", GameKey.R),
            Key("Walk or run", GameKey.W), Key("Mount or dismount", GameKey.B), Typed("Drag or release", '.'),
            Key("Spire", GameKey.R, shift: true)]),
        new("Items and work", [Key("Gather", GameKey.G, shift: true), Key("Drop something from the bag", GameKey.I, shift: true),
            Key("Left hand", GameKey.Z), Key("Right hand", GameKey.Z, shift: true), Key("Trade", GameKey.X), Key("Jobs", GameKey.J),
            Key("Activities", GameKey.F12)]),
        new("Health and animals", [Key("Health", GameKey.H), Key("Hunger", GameKey.U), Key("Thirst", GameKey.S),
            Key("Check dirt", GameKey.W, shift: true), Key("Survey animals", GameKey.A), Key("Track animals", GameKey.A, shift: true),
            Key("Animal list", GameKey.F7), Key("Pets", GameKey.P, alt: true)]),
        new("People and messages", [Typed("Write a chat message", '/'), Key("Online players and private messages", GameKey.F1),
            Key("Chat channel", GameKey.F5), Key("Player beacons", GameKey.F4), Key("Help desk", GameKey.F11)]),
        new("Game", [Typed("Game help and sound guide", '?'), Key("Server information", GameKey.F2), Key("Latency", GameKey.F3, shift: true),
            Key("Leave world", GameKey.Escape)])
    ];

    public static ClientInput? Choose(AndroidPresentation screens, Action pump, Func<bool> keepOpen, bool staff)
    {
        var groups = Groups.ToList();
        if (staff) groups.Add(new("Developer", [Key("Developer desk", GameKey.D, alt: true)]));
        int group = screens.Choose("Actions", groups.Select(x => x.Name).ToList(), pump, keepOpen: keepOpen);
        if (group < 0) return null;
        Command[] commands = groups[group].Actions;
        int index = screens.Choose(groups[group].Name, commands.Select(x => x.Label).ToList(), pump, keepOpen: keepOpen);
        return index < 0 ? null : commands[index].Input;
    }
}
