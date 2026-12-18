using System.Globalization;
using System.Text.Json;
using OpenWorld.Engine.Audio;
using OpenWorld.Engine.Forms;
using OpenWorld.Shared;

namespace OpenWorld.Client;

public sealed partial class GameSession
{
    private readonly HashSet<string> _blockedKeys = new(StringComparer.OrdinalIgnoreCase);
    private bool _canControlWorld;

    private void ReadDeveloperFlags(JsonElement packet)
    {
        _canControlWorld = Packets.Bool(packet, "control");
        _blockedKeys.Clear();
        if (packet.TryGetProperty("keys", out var keys) && keys.ValueKind == JsonValueKind.Array)
            foreach (var key in keys.EnumerateArray())
                if (key.ValueKind == JsonValueKind.String && key.GetString() is { } label) _blockedKeys.Add(label);
    }

    private void DeveloperSend(string op, params (string, object?)[] props)
    {
        var fields = new List<(string, object?)> { ("op", op) };
        fields.AddRange(props);
        _link.SendPacket(Packets.Make(Protocol.Developer, fields.ToArray()), Protocol.ChannelEvent);
    }

    private void OpenDeveloperDesk()
    {
        if (!IsStaff && !_canControlWorld) { _speech.Say("The developer desk is for staff.", SpeechPriority.Response); return; }
        var form = new AudioForm(_speech);
        var options = form.AddList("Developer and Builder tools", _canControlWorld ?
            new[] { "Edit existing content", "Create an item or person", "Activity workshop", "Live system switches", "Key bindings", "JSON and map files", "Create a map" } :
            new[] { "Edit existing content", "Create an item or person", "Activity workshop" });
        var open = form.AddButton("Open", isDefault: true);
        form.AddButton("Cancel", isCancel: true);
        _screens.RunForm(form, PumpOnce);
        if (!InWorld || form.Cancelled || form.Pressed != open) return;
        var builder = new BuilderScreens(_screens, _speech, (json, ch) => _link.SendPacket(json, ch), PumpOnce);
        switch (options.SelectedIndex)
        {
            case 0: builder.OpenLiveMenu(); break;
            case 1: builder.Open(); break;
            case 2: SendActivity("staff_menu"); break;
            case 3: DeveloperSend("list", ("kind", "systems")); break;
            case 4: DeveloperSend("list", ("kind", "keys")); break;
            case 5: OpenFileSelector(); break;
            case 6: OpenMapCreator(); break;
        }
    }

    private void OpenDeveloperControls(JsonElement packet)
    {
        if (!_canControlWorld || !packet.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array) return;
        var list = entries.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object && Packets.Str(e, "Id").Length > 0).Take(70).ToArray();
        if (list.Length == 0) return;
        string kind = Packets.Str(packet, "kind");
        var form = new AudioForm(_speech);
        var selector = form.AddList(kind == "keys" ? "Gameplay key or chord" : "Gameplay system", list.Select(e =>
            Packets.Str(e, "Label") + ", " + (Packets.Bool(e, "Enabled") ? "enabled" : "disabled")).ToArray());
        var select = form.AddButton("Change selected switch", isDefault: true);
        form.AddButton("Cancel", isCancel: true);
        _screens.RunForm(form, PumpOnce);
        if (form.Cancelled || form.Pressed != select || !InWorld) return;
        var item = list[selector.SelectedIndex];
        bool enable = !Packets.Bool(item, "Enabled");
        string change = enable ? "Enable" : "Disable";
        if (_screens.Choose($"{change} {Packets.Str(item, "Label")} in the running world?", ["Cancel", change], PumpOnce, keepOpen: () => InWorld) != 1) return;
        DeveloperSend("set", ("kind", kind), ("id", Packets.Str(item, "Id")), ("enabled", enable), ("revision", Packets.Str(packet, "revision")));
    }

    private void OpenFileSelector()
    {
        var form = new AudioForm(_speech);
        string[] types = ["item", "npc", "recipe", "map", "data"];
        var type = form.AddList("Authored file type", new[] { "Item JSON", "Person or animal JSON", "Recipe JSON", "Map", "World system JSON" });
        var file = form.AddEdit("File ID without extension, such as starting or activities", maxLength: 56);
        var line = form.AddEdit("Line number, or the next line to append", "1", maxLength: 6);
        var open = form.AddButton("Read line", isDefault: true);
        form.AddButton("Cancel", isCancel: true);
        _screens.RunForm(form, PumpOnce);
        if (!InWorld || form.Cancelled || form.Pressed != open) return;
        if (!int.TryParse(line.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int n)) { _speech.Say("Enter a whole line number."); return; }
        DeveloperSend("file_read", ("kind", types[type.SelectedIndex]), ("id", file.Text), ("line", n));
    }

    private void EditContentLine(JsonElement packet)
    {
        if (!_canControlWorld) return;
        string id = Packets.Str(packet, "id"), kind = Packets.Str(packet, "kind"), original = Packets.Str(packet, "text");
        int line = (int)Packets.Num(packet, "line"), count = (int)Packets.Num(packet, "count");
        var form = new AudioForm(_speech);
        var text = form.AddEdit($"{id}, line {line} of {count}", original, maxLength: 2000);
        var prev = form.AddButton("Previous line"); var next = form.AddButton("Next line");
        var preview = form.AddButton("Validate and preview", isDefault: true);
        form.AddButton("Cancel", isCancel: true);
        _screens.RunForm(form, PumpOnce);
        if (!InWorld || form.Cancelled) return;
        if (form.Pressed == prev || form.Pressed == next)
        {
            DeveloperSend("file_read", ("kind", kind), ("id", id), ("line", Math.Clamp(line + (form.Pressed == prev ? -1 : 1), 1, count + 1)));
        }
        else if (form.Pressed == preview)
            DeveloperSend("file_preview", ("kind", kind), ("id", id), ("line", line), ("old", original), ("text", text.Text));
    }

    private void OpenMapCreator()
    {
        var form = new AudioForm(_speech);
        var file = form.AddEdit("New map ID", maxLength: 56);
        var name = form.AddEdit("Spoken map name", maxLength: 70);
        var x = form.AddEdit("East-west bounds", "32", maxLength: 3);
        var y = form.AddEdit("North-south bounds", "32", maxLength: 3);
        var preview = form.AddButton("Preview new map", isDefault: true);
        form.AddButton("Cancel", isCancel: true);
        _screens.RunForm(form, PumpOnce);
        if (!InWorld || form.Cancelled || form.Pressed != preview) return;
        if (!int.TryParse(x.Text, out int w) || !int.TryParse(y.Text, out int h)) { _speech.Say("Use whole bounds between 10 and 256."); return; }
        DeveloperSend("file_create_map", ("kind", "map"), ("id", file.Text), ("label", name.Text), ("width", w), ("height", h));
    }
}
