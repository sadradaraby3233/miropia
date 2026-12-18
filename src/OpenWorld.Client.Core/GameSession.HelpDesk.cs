using System.Globalization;
using System.Text.Json;
using OpenWorld.Engine.Forms;
using OpenWorld.Shared;

namespace OpenWorld.Client;

public sealed partial class GameSession
{
    private void SendDesk(string op, int id = 0, int revision = 0, int page = 0) =>
        _link.SendPacket(Packets.Make(Protocol.Ticket, ("op", op), ("id", id), ("revision", revision.ToString(CultureInfo.InvariantCulture)), ("page", page)),
            Protocol.ChannelEvent);

    private void OpenHelpDesk(JsonElement packet)
    {
        if (!packet.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array) return;
        var choices = entries.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object && Packets.Str(e, "Label").Length > 0).Take(24).ToArray();
        if (choices.Length == 0) return;
        int pick = _screens.Choose(Packets.Str(packet, "title"), choices.Select(e => Packets.Str(e, "Label")).ToList(), PumpOnce, keepOpen: () => InWorld);
        if (pick < 0) return;
        var choice = choices[pick];
        string op = Packets.Str(choice, "Op");
        int id = (int)Packets.Num(choice, "Id"), revision = (int)Packets.Num(choice, "Revision"), page = (int)Packets.Num(choice, "Page");
        switch (op)
        {
            case "new_form": TicketForm(0, 0); break;
            case "reply_form": TicketForm(id, revision); break;
            case "rank_form" when Packets.Bool(packet, "can_ranks"): RankForm(); break;
            case "local_message":
                _screens.Dlg(Packets.Str(choice, "Text"), PumpOnce);
                if (InWorld) SendDesk("read", id, page: page);
                break;
            case "close":
                if (_screens.Choose("Close this ticket?", ["Keep open", "Close"], PumpOnce, keepOpen: () => InWorld) == 1)
                    SendDesk(op, id, revision, page);
                break;
            default: SendDesk(op, id, revision, page); break;
        }
    }

    private void TicketForm(int id, int revision)
    {
        var form = new AudioForm(_speech);
        EditControl? topic = id == 0 ? form.AddEdit("Ticket subject", maxLength: 90) : null;
        EditControl body = form.AddEdit(id == 0 ? "Message for staff" : "Reply", maxLength: 600);
        body.HelpText = "This goes to the help desk, not the public chat. Do not include a password or other secrets.";
        var send = form.AddButton(id == 0 ? "File ticket" : "Send reply", isDefault: true);
        form.AddButton("Cancel", isCancel: true);
        _screens.RunForm(form, PumpOnce);
        if (!InWorld || form.Cancelled || form.Pressed != send) return;
        _link.SendPacket(Packets.Make(Protocol.Ticket, ("op", id == 0 ? "create" : "reply"), ("id", id), ("topic", topic?.Text ?? ""),
            ("text", body.Text), ("revision", revision.ToString(CultureInfo.InvariantCulture))), Protocol.ChannelEvent);
    }

    private void RankForm()
    {
        var form = new AudioForm(_speech);
        EditControl account = form.AddEdit("Exact account name", maxLength: 36);
        string[] ids = ["normal", "wayfinder", "worldwright", "developer"];
        var role = form.AddList("New role", new[] { "Player", "Wayfinder, handles tickets", "Worldwright, handles tickets and edits the world", "Developer, all developer controls" });
        var change = form.AddButton("Continue", isDefault: true);
        form.AddButton("Cancel", isCancel: true);
        _screens.RunForm(form, PumpOnce);
        if (!InWorld || form.Cancelled || form.Pressed != change || string.IsNullOrWhiteSpace(account.Text)) return;
        if (_screens.Choose($"Change {account.Text} to {ids[role.SelectedIndex]}?", ["Cancel", "Change rank"], PumpOnce, keepOpen: () => InWorld) != 1) return;
        _link.SendPacket(Packets.Make(Protocol.Ticket, ("op", "set_rank"), ("name", account.Text), ("rank", ids[role.SelectedIndex])), Protocol.ChannelEvent);
    }
}
