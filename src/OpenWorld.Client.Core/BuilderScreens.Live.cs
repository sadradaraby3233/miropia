using System.Globalization;
using System.Text.Json;
using OpenWorld.Engine.Forms;
using OpenWorld.Shared;

namespace OpenWorld.Client;

public sealed partial class BuilderScreens
{
    public void OpenLiveMenu()
    {
        string[] kinds = ["item", "npc", "recipe", "rules", "map"];
        int index = _screens.Choose("Live editor", ["Edit an existing item", "Edit a person's dialogue", "Edit an existing recipe",
            "Change survival rates", "Add to the active map"], _pump);
        if (index < 0) return;
        string id = "";
        if (index < 3)
        {
            var form = new AudioForm(_speech);
            var input = form.AddEdit("Exact content ID, such as eastgate_market or bread", maxLength: 56);
            var load = form.AddButton("Open", isDefault: true);
            form.AddButton("Cancel", isCancel: true);
            _screens.RunForm(form, _pump);
            if (form.Cancelled || form.Pressed != load) return;
            id = input.Text.Trim();
        }
        LiveSend("open", kinds[index], id);
    }

    private void LiveSend(string op, string kind = "", string id = "", params (string, object?)[] values)
    {
        var fields = new List<(string, object?)> { ("op", op), ("kind", kind), ("id", id) };
        fields.AddRange(values);
        _send(Packets.Make(Protocol.LiveBuild, fields.ToArray()), Protocol.ChannelEvent);
    }

    public void ReceiveLiveEditor(JsonElement packet)
    {
        string kind = Packets.Str(packet, "kind"), id = Packets.Str(packet, "id"), title = Packets.Str(packet, "title");
        if (kind == "confirm")
        {
            int confirmed = _screens.Choose(title, ["Discard", "Apply now"], _pump);
            if (confirmed == 1) LiveSend("apply", "", "", ("token", Packets.Str(packet, "token")));
            else LiveSend("discard");
            return;
        }
        var form = new AudioForm(_speech);
        var fields = new List<(string Key, EditControl Control, bool Numeric)>();
        void Field(string key, string label, int limit, bool numeric = false)
        {
            string value = numeric ? Packets.Num(packet, key).ToString(CultureInfo.InvariantCulture) : Packets.Str(packet, key);
            fields.Add((key, form.AddEdit(label, value, maxLength: limit), numeric));
        }
        switch (kind)
        {
            case "item": Field("display", "Spoken name", 70); Field("description", "Description", 300); Field("weight", "Weight in kilograms", 10, true); break;
            case "npc": Field("line", "What they say when you speak to them", 220); Field("greeting", "Approach greeting, blank for default", 120); break;
            case "recipe": Field("needs", "Ingredient ID and count pairs, like mud:1, dirt:1", 220); Field("makes", "Whole output count", 4, true); break;
            case "rules": Field("thirst", "Thirst per minute", 8, true); Field("hunger", "Hunger per minute", 8, true); break;
            case "map": Field("statement", "One map line, for example sign 0 0 1 1 0 0 Turn left", 240); break;
            default: return;
        }
        Say(title);
        var preview = form.AddButton("Preview change", isDefault: true);
        form.AddButton("Cancel", isCancel: true);
        _screens.RunForm(form, _pump);
        if (form.Cancelled || form.Pressed != preview) return;
        var values = new List<(string, object?)>();
        foreach (var (key, control, numeric) in fields)
        {
            if (!numeric) { values.Add((key, control.Text)); continue; }
            if (!double.TryParse(control.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) || !double.IsFinite(number))
            { Say("Use a number for " + control.Label + ". Nothing changed."); return; }
            values.Add((key, number));
        }
        LiveSend("preview", kind, id, values.ToArray());
    }
}
