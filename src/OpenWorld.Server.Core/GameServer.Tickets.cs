using System.Globalization;
using System.Text.Json;
using OpenWorld.Engine.Security;
using OpenWorld.Engine.Storage;
using OpenWorld.Shared;

namespace OpenWorld.Server;

internal sealed record TicketReply(string By, string Text, long At);
internal sealed record HelpTicket(int Id, string Reporter, string Topic, string State, string Assigned, TicketReply[] Replies, int Revision);

public sealed partial class GameServer
{
    private const int TicketStoreLimit = 1500, TicketThreadLimit = 48, TicketPageSize = 14;
    private HelpTicket[] _tickets = [];
    private string _ticketPath = "";
    private IRecordProtection? _ticketProtection;
    private bool _ticketsAvailable;

    private void LoadTickets(string directory, IRecordProtection? protection)
    {
        _ticketPath = Path.Combine(directory, "help-desk.dat");
        _ticketProtection = protection;
        _ticketsAvailable = protection is not null;
        _tickets = [];
        if (!_ticketsAvailable) return;
        try
        {
            if (!File.Exists(_ticketPath)) return;
            if (new FileInfo(_ticketPath).Length > 100 * 1024 * 1024) { _ticketsAvailable = false; return; }
            string plaintext = protection!.Decode(File.ReadAllText(_ticketPath));
            var list = JsonSerializer.Deserialize<HelpTicket[]>(plaintext);
            if (list is null || list.Length > TicketStoreLimit || list.Select(t => t?.Id).Distinct().Count() != list.Length ||
                !list.All(t => t is not null && t.Id > 0 && t.Revision is >= 0 and < int.MaxValue && PlayerName.Valid(t.Reporter) &&
                    WorkText(t.Topic, 90) && t.Assigned is not null && (t.Assigned.Length == 0 || PlayerName.Valid(t.Assigned)) &&
                    t.State is "open" or "closed" && t.Replies is { Length: >= 1 and <= TicketThreadLimit } &&
                    t.Replies.All(r => r is not null && WorkText(r.By, 65) && WorkText(r.Text, 600) && r.At >= 0)))
            { _ticketsAvailable = false; return; }
            _tickets = list;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { _ticketsAvailable = false; }
        finally { if (!_ticketsAvailable) Log.Add("HELP DESK could not open its existing store; kept untouched"); }
    }

    private bool SaveTickets(ConnectedPlayer p, HelpTicket[] next)
    {
        string secured = _ticketProtection?.Encode(JsonSerializer.Serialize(next)) ?? "";
        if (secured.Length == 0 || !AtomicTextFile.TryWrite(_ticketPath, secured))
        { Notice(p, "The help desk could not save that change. Try again later."); return false; }
        _tickets = next;
        return true;
    }

    private void AnnounceTicketInbox(ConnectedPlayer p)
    {
        if (!_ticketsAvailable || !FeatureOn("tickets")) return;
        int open = _tickets.Count(t => t.State == "open" && (CanHandleTickets(p) || t.Reporter == p.Account.Name));
        if (open > 0) Notice(p, $"{open} open {(open == 1 ? "ticket" : "tickets")} {(CanHandleTickets(p) ? "at the help desk" : "on your account")}. Press F11 to check.");
    }

    private sealed record DeskEntry(string Label, string Op, int Id = 0, int Revision = 0, int Page = 0, string Text = "");

    private void DeskMenu(ConnectedPlayer p, string title, IEnumerable<DeskEntry> entries) =>
        Send(p.PeerId, Packet(Protocol.TicketMenu, ("title", title), ("entries", JsonSerializer.SerializeToElement(entries)),
            ("can_ranks", CanSetStaffRanks(p))), Protocol.ChannelEvent);

    private void TicketList(ConnectedPlayer p, bool inbox, int page, bool closed = false)
    {
        if (inbox && !CanHandleTickets(p)) { Notice(p, "The staff inbox is not available to your rank."); return; }
        var list = _tickets.Where(t => inbox ? t.State == (closed ? "closed" : "open") : t.Reporter == p.Account.Name)
            .OrderBy(t => t.State == "closed").ThenByDescending(t => t.Id).ToArray();
        page = Math.Clamp(page, 0, Math.Max(0, (list.Length - 1) / TicketPageSize));
        var entries = list.Skip(page * TicketPageSize).Take(TicketPageSize)
            .Select(t => new DeskEntry($"Ticket {t.Id}, {t.Topic}, {t.State}" + (inbox ? $", from {t.Reporter}, " +
                (t.Assigned.Length > 0 ? $"assigned to {t.Assigned}" : "unclaimed") : ""), "read", t.Id)).ToList();
        string op = inbox ? (closed ? "archive" : "inbox") : "mine";
        if (page > 0) entries.Add(new("Previous page", op, Page: page - 1));
        if ((page + 1) * TicketPageSize < list.Length) entries.Add(new("Next page", op, Page: page + 1));
        entries.Add(new("Back to help desk", "menu"));
        DeskMenu(p, $"{(inbox ? closed ? "Closed staff tickets" : "Open staff tickets" : "Your tickets")}. {list.Length} total. Page {page + 1}.", entries);
    }

    private void TicketThread(ConnectedPlayer p, HelpTicket ticket, int page)
    {
        page = Math.Clamp(page, 0, (ticket.Replies.Length - 1) / TicketPageSize);
        bool mayHandle = CanHandleTickets(p) && (ticket.Assigned.Length == 0 || ticket.Assigned == p.Account.Name || p.Account.IsAdmin);
        var entries = new List<DeskEntry>();
        if (ticket.State == "open")
        {
            if (ticket.Reporter == p.Account.Name || mayHandle)
                entries.Add(new("Add a reply", "reply_form", ticket.Id, ticket.Revision));
            if (mayHandle && ticket.Assigned != p.Account.Name)
                entries.Add(new("Assign to me", "claim", ticket.Id, ticket.Revision));
            if (mayHandle || ticket.Reporter == p.Account.Name)
                entries.Add(new("Close this ticket", "close", ticket.Id, ticket.Revision));
        }
        else if (mayHandle || ticket.Reporter == p.Account.Name)
            entries.Add(new("Reopen this ticket", "reopen", ticket.Id, ticket.Revision));
        entries.AddRange(ticket.Replies.Reverse().Skip(page * TicketPageSize).Take(TicketPageSize).Select((r, i) =>
            new DeskEntry($"Read message {ticket.Replies.Length - page * TicketPageSize - i}, from {r.By}", "local_message", ticket.Id, Page: page, Text: r.By + ": " + r.Text)));
        if (page > 0) entries.Add(new("Newer messages", "read", ticket.Id, Page: page - 1));
        if ((page + 1) * TicketPageSize < ticket.Replies.Length) entries.Add(new("Older messages", "read", ticket.Id, Page: page + 1));
        entries.Add(new("Back to help desk", "menu"));
        DeskMenu(p, $"Ticket {ticket.Id}. {ticket.Topic}. {ticket.State}. From {ticket.Reporter}. " +
            (ticket.Assigned.Length == 0 ? "Unclaimed." : $"Assigned to {ticket.Assigned}."), entries);
    }

    private void DoTicket(ConnectedPlayer p, JsonElement root)
    {
        if (!_ticketsAvailable) { Notice(p, "The help desk is unavailable right now."); return; }
        string op = Str(root, "op");
        int page = root.TryGetProperty("page", out var pg) && pg.ValueKind == JsonValueKind.Number && pg.TryGetInt32(out int n) ? n : 0;
        if (op == "menu")
        {
            var choices = new List<DeskEntry> { new("File a ticket", "new_form"), new("Read your tickets", "mine") };
            if (CanHandleTickets(p))
            {
                choices.Add(new("Open staff ticket inbox", "inbox"));
                choices.Add(new("Read closed staff tickets", "archive"));
            }
            if (CanSetStaffRanks(p)) choices.Add(new("Change a player's staff rank", "rank_form"));
            DeskMenu(p, $"Help desk. Your rank: {StaffLabel(p)}.", choices); return;
        }
        if (op is "mine" or "inbox" or "archive") { TicketList(p, op != "mine", page, op == "archive"); return; }
        if (op == "set_rank") { SetStaffRank(p, Str(root, "name").Trim(), Str(root, "rank")); return; }
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (op == "create")
        {
            string topic = Str(root, "topic").Trim(), body = Str(root, "text").Trim();
            if (!WorkText(topic, 90) || !WorkText(body, 600)) { Notice(p, "Use a subject up to 90 characters and a message up to 600."); return; }
            if (_tickets.Length >= TicketStoreLimit || _tickets.Length > 0 && _tickets.Max(t => t.Id) == int.MaxValue)
            { Notice(p, "The help desk is full. Let a staff member know."); return; }
            if (_tickets.Count(t => t.Reporter == p.Account.Name && t.State == "open") >= 5 ||
                _tickets.Any(t => t.Reporter == p.Account.Name && now - t.Replies[0].At < 30))
            { Notice(p, "Please wait before filing another ticket, or reply to one you already opened."); return; }
            int id = _tickets.Length == 0 ? 1 : _tickets.Max(t => t.Id) + 1;
            var ticket = new HelpTicket(id, p.Account.Name, topic, "open", "", [new(p.Name, body, now)], 1);
            if (!SaveTickets(p, [.. _tickets, ticket])) return;
            Notice(p, $"Ticket {id} was filed. You can check for replies under F11.");
            foreach (var staff in AllPlayers().Where(q => q != p && CanHandleTickets(q)))
                Notice(staff, $"New help ticket {id}. Press F11 for the staff inbox.");
            return;
        }
        if (!root.TryGetProperty("id", out var idValue) || idValue.ValueKind != JsonValueKind.Number || !idValue.TryGetInt32(out int requested)) return;
        int index = Array.FindIndex(_tickets, t => t.Id == requested);
        if (index < 0 || _tickets[index].Reporter != p.Account.Name && !CanHandleTickets(p))
        { Notice(p, "No ticket available with that number."); return; }
        var current = _tickets[index];
        if (op == "read") { TicketThread(p, current, page); return; }
        if (Str(root, "revision") != current.Revision.ToString(CultureInfo.InvariantCulture) || current.Revision >= int.MaxValue - 1)
        { Notice(p, "That ticket changed. Reopen it before making another change."); return; }
        bool reporter = current.Reporter == p.Account.Name;
        bool handles = CanHandleTickets(p) && (current.Assigned.Length == 0 || current.Assigned == p.Account.Name || p.Account.IsAdmin);
        if (!(reporter || handles) || op == "claim" && !handles) { Notice(p, "That ticket is assigned to someone else."); return; }
        HelpTicket next = current;
        switch (op)
        {
            case "claim" when current.State == "open" && current.Assigned != p.Account.Name:
                next = current with { Assigned = p.Account.Name }; break;
            case "reply" when current.State == "open":
                string text = Str(root, "text").Trim();
                if (!WorkText(text, 600)) { Notice(p, "Write a reply up to 600 characters."); return; }
                if (current.Replies.Length >= TicketThreadLimit) { Notice(p, "This thread is full. Refer to it from a new ticket."); return; }
                if (current.Replies[^1].By == p.Name && now - current.Replies[^1].At < 2) { Notice(p, "Wait a moment between replies."); return; }
                next = current with { Replies = [.. current.Replies, new(p.Name, text, now)] }; break;
            case "close" when current.State == "open": next = current with { State = "closed" }; break;
            case "reopen" when current.State == "closed": next = current with { State = "open", Assigned = "" }; break;
            default: return;
        }
        var revised = _tickets.ToArray();
        revised[index] = next with { Revision = next.Revision + 1 };
        if (!SaveTickets(p, revised)) return;
        Notice(p, $"Ticket {next.Id} updated.");
        foreach (var recipient in AllPlayers().Where(q => q != p && (q.Account.Name == next.Reporter ||
            CanHandleTickets(q) && (next.Assigned == q.Account.Name || op == "reopen"))))
            Notice(recipient, $"Ticket {next.Id} was updated. Press F11 to read it.");
        Log.Add($"HELP DESK ticket {next.Id} {op} by {p.Account.Name}");
    }
}
