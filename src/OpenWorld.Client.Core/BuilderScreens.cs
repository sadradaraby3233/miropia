using OpenWorld.Engine.Forms;
using OpenWorld.Shared;

namespace OpenWorld.Client;

/// <summary>
/// The Builder: staff-only, form-based, in plain language. Every kind
/// of content the server has — items, people, recipes, the map itself,
/// the world rules — is a data file, and this builds that file from
/// inside the game and loads it live. Nothing here knows JSON; a
/// builder types what players will see and the server writes the file.
/// </summary>
public sealed partial class BuilderScreens
{
    private readonly IClientPresentation _screens;
    private readonly Action<string, byte> _send;
    private readonly Action _pump;
    private readonly Engine.Audio.SpeechOutput _speech;

    public BuilderScreens(IClientPresentation screens, Engine.Audio.SpeechOutput speech, Action<string, byte> send, Action pump)
    {
        _screens = screens; _speech = speech; _send = send; _pump = pump;
    }

    private void Say(string text) => _speech.Say(text, Engine.Audio.SpeechPriority.Response);

    public void Open()
    {
        var form = new AudioForm(_speech);
        ListControl what = form.AddList("What do you want to build?",
            new[] { "Open the live editor", "Create an item", "Create a person", "Create a recipe", "Open the activity workshop" });
        ButtonControl next = form.AddButton("Next", isDefault: true);
        form.AddButton("Cancel", isCancel: true);
        _screens.RunForm(form, _pump);
        if (form.Cancelled || form.Pressed != next) { Say("Builder closed."); return; }
        switch (what.SelectedIndex)
        {
            case 0: OpenLiveMenu(); break;
            case 1: ItemForm(); break;
            case 2: NpcForm(); break;
            case 3: RecipeForm(); break;
            case 4: _send(Packets.Make(Protocol.Activity, ("op", "staff_menu")), Protocol.ChannelEvent); break;
        }
    }

    private bool Saved(AudioForm form, ButtonControl save)
    {
        if (form.Cancelled || form.Pressed != save) { Say("Nothing was saved."); return false; }
        return true;
    }

    private void ItemForm()
    {
        var form = new AudioForm(_speech);
        EditControl name = form.AddEdit("Name in the files (one word, like frying_pan)");
        EditControl display = form.AddEdit("Name players see");
        EditControl description = form.AddEdit("Description (what examining it says)");
        ComboControl kind = form.AddCombo("Kind of thing",
            new[] { "food", "container", "vehicle", "tool", "resource", "clothing", "other" }, "other");
        EditControl weight = form.AddEdit("Weight in kilograms (like 0.5)");
        weight.HelpText = "How heavy one of these is. Heavy things slow the carrier's steps.";
        EditControl flags = form.AddEdit("Special behaviours (comma list: heatable, rideable, throwable — or blank)");
        flags.HelpText = "Words that change what the thing can do. heatable: it can cook over heat. rideable: it can be ridden. throwable: it flies when thrown.";
        ButtonControl save = form.AddButton("Save this item", isDefault: true);
        form.AddButton("Cancel", isCancel: true);
        _screens.RunForm(form, _pump);
        if (!Saved(form, save)) return;
        string id = (name.Text.Length > 0 ? name.Text : display.Text).Trim().ToLowerInvariant().Replace(' ', '_');
        _send(Packets.Make(Protocol.Build, ("op", "item"), ("name", id), ("display", display.Text),
            ("description", description.Text), ("class", kind.Text),
            ("weight", double.TryParse(weight.Text, System.Globalization.CultureInfo.InvariantCulture, out double w) ? w : 0.0),
            ("flags", flags.Text)), Protocol.ChannelControl);
    }

    private void NpcForm()
    {
        var form = new AudioForm(_speech);
        EditControl name = form.AddEdit("Their name");
        EditControl x = form.AddEdit("East-west position (a map number)");
        EditControl y = form.AddEdit("North-south position (a map number)");
        EditControl says = form.AddEdit("What they say when talked to");
        ButtonControl save = form.AddButton("Save this person", isDefault: true);
        form.AddButton("Cancel", isCancel: true);
        _screens.RunForm(form, _pump);
        if (!Saved(form, save)) return;
        _send(Packets.Make(Protocol.Build, ("op", "npc"), ("name", name.Text),
            ("x", int.TryParse(x.Text, out int px) ? px : 0), ("y", int.TryParse(y.Text, out int py) ? py : 0),
            ("says", says.Text)), Protocol.ChannelControl);
    }

    private void RecipeForm()
    {
        var form = new AudioForm(_speech);
        EditControl name = form.AddEdit("Name of the thing made (like clay)");
        EditControl needs = form.AddEdit("What it takes (like mud:1, dirt:1)");
        needs.HelpText = "Each thing needed, with how many, separated by commas. mud:1, dirt:1 means one mud and one dirt.";
        EditControl makes = form.AddEdit("How many it makes", "1");
        ButtonControl save = form.AddButton("Save this recipe", isDefault: true);
        form.AddButton("Cancel", isCancel: true);
        _screens.RunForm(form, _pump);
        if (!Saved(form, save)) return;
        _send(Packets.Make(Protocol.Build, ("op", "recipe"), ("name", name.Text),
            ("requires", needs.Text), ("makes", int.TryParse(makes.Text, out int m) ? m : 1)), Protocol.ChannelControl);
    }

}
