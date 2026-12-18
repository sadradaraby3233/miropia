using System.Globalization;
using System.Text.Json;
using OpenWorld.Engine.Audio;
using OpenWorld.Engine.Forms;
using OpenWorld.Shared;

namespace OpenWorld.Client;

public sealed partial class GameSession
{
    private void SendActivity(string op, string id = "", string revision = "", string choice = "", params (string, object?)[] props)
    {
        var fields = new List<(string, object?)> { ("op", op), ("id", id), ("revision", revision), ("choice", choice) };
        fields.AddRange(props);
        _link.SendPacket(Packets.Make(Protocol.Activity, fields.ToArray()), Protocol.ChannelEvent);
    }

    private void OpenActivityMenu(JsonElement packet)
    {
        if (!packet.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array) return;
        var items = entries.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object && Packets.Str(e, "Label").Length > 0).Take(32).ToArray();
        if (items.Length == 0) return;
        int pick = _screens.Choose(Packets.Str(packet, "title"), items.Select(e => Packets.Str(e, "Label")).ToList(), PumpOnce, keepOpen: () => InWorld);
        if (pick < 0) return;
        var selected = items[pick];
        string op = Packets.Str(selected, "Op");
        if (op is "leave" or "staff_discard" && _screens.Choose(op == "leave" ? "Leave this activity without pay?" : "Discard the activity draft?",
            ["Keep working", "Yes"], PumpOnce, keepOpen: () => InWorld) != 1) return;
        SendActivity(op, Packets.Str(selected, "Id"), Packets.Str(packet, "revision"), Packets.Str(selected, "Choice"));
    }

    private void OpenActivityEditor(JsonElement packet)
    {
        string mode = Packets.Str(packet, "form"), title = Packets.Str(packet, "title");
        if (mode == "confirm")
        {
            if (_screens.Choose(title, ["Keep drafting", "Publish to the running world"], PumpOnce, keepOpen: () => InWorld) == 1)
                SendActivity("staff_publish", "", "", "", ("token", Packets.Str(packet, "token")));
            else if (InWorld) SendActivity("staff_draft");
            return;
        }
        var form = new AudioForm(_speech);
        var values = new List<(string Key, EditControl Edit, bool Numeric)>();
        void Field(string key, string label, int limit, bool numeric = false, string fallback = "")
        {
            string value = numeric ? (Packets.Has(packet, key) ? Packets.Num(packet, key).ToString(CultureInfo.InvariantCulture) : fallback) : Packets.Str(packet, key);
            values.Add((key, form.AddEdit(label, value, maxLength: limit), numeric));
        }
        void Metadata()
        {
            Field("title_value", "Activity name", 70); Field("summary", "Instructions", 190);
            Field("pay", "Coins on completion, 0 through 50", 3, true, "0");
            Field("cooldown", "Cooldown in seconds, at least 45 if paid", 5, true, "45");
        }
        void Place()
        {
            Field("label", "Name of this location", 70);
            Field("approach", "Plain directions for getting here", 230);
        }
        CheckBoxControl? move = null;
        string id = Packets.Str(packet, "id");
        switch (mode)
        {
            case "new": Field("id_input", "New unique activity ID", 56); Metadata(); Place(); break;
            case "details": Metadata(); break;
            case "start": Place(); break;
            case "step":
                Place();
                if (id.Length > 0) move = form.AddCheckBox("Move this objective to where I am standing");
                Field("action_text", "What the player does", 125); Field("result", "What happens", 190);
                if (!Packets.Bool(packet, "branches")) Field("item", "Optional item to hand in from bag", 56);
                Field("choice_a", "Optional choice to continue, blank for no choice", 125);
                Field("choice_b", "Optional choice to stop, blank for no choice", 125);
                break;
            default: return;
        }
        _speech.Say(title, SpeechPriority.Response);
        var save = form.AddButton("Save to draft", isDefault: true);
        form.AddButton("Cancel", isCancel: true);
        _screens.RunForm(form, PumpOnce);
        if (!InWorld || form.Cancelled || form.Pressed != save) return;
        var props = new List<(string, object?)>();
        foreach (var (key, edit, numeric) in values)
        {
            if (key == "id_input") { id = edit.Text.Trim(); continue; }
            if (!numeric) { props.Add((key, edit.Text)); continue; }
            if (!int.TryParse(edit.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int number))
            { _speech.Say("Use whole numbers for payout and cooldown. Nothing was changed.", SpeechPriority.Response); return; }
            props.Add((key, number));
        }
        if (move is not null) props.Add(("move", move.Checked));
        SendActivity("staff_" + mode, id, "", "", props.ToArray());
    }
}
