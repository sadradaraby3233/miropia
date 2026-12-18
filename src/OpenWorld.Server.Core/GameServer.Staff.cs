using OpenWorld.Shared;

namespace OpenWorld.Server;

public static class StaffRanks
{
    public const string Player = "normal", Wayfinder = "wayfinder", Worldwright = "worldwright", Keystone = "keystone", Developer = "developer";
    public static string Canonical(string rank) => rank switch
    {
        "admin" or Keystone => Keystone, Developer => Developer, Worldwright => Worldwright, Wayfinder => Wayfinder, _ => Player
    };
    public static string Label(string rank) => Canonical(rank) switch
    {
        Keystone => "Keystone", Developer => "Developer", Worldwright => "Worldwright", Wayfinder => "Wayfinder", _ => "Player"
    };
    public static bool Supports(string rank) => Canonical(rank) != Player;
    public static bool IsOperator(string rank) => Canonical(rank) is Keystone or Developer;
    public static bool Builds(string rank) => Canonical(rank) is Worldwright or Keystone or Developer;
}

public sealed partial class GameServer
{
    public bool CanHandleTickets(ConnectedPlayer p) => StaffRanks.Supports(p.Account.Rank);
    public bool CanEditWorld(ConnectedPlayer p) => StaffRanks.Builds(p.Account.Rank) || p.DevAdmin;
    public bool CanSetStaffRanks(ConnectedPlayer p) => p.Account.IsAdmin;

    private string StaffLabel(ConnectedPlayer p) => StaffRanks.Label(p.Account.Rank) + (p.DevAdmin && !CanHandleTickets(p) ? ", local builder" : "");

    private void SendStaffRank(ConnectedPlayer p) => Send(p.PeerId, Packet(Protocol.StaffRank,
        ("label", StaffLabel(p)), ("tickets", CanHandleTickets(p)), ("builder", CanEditWorld(p)),
        ("ranks", CanSetStaffRanks(p)), ("developer", CanControlWorld(p))), Protocol.ChannelEvent);

    private void SetStaffRank(ConnectedPlayer p, string name, string rank)
    {
        if (!CanSetStaffRanks(p)) { Notice(p, "Only a Keystone or Developer can set staff roles."); return; }
        if (rank is not (StaffRanks.Player or StaffRanks.Wayfinder or StaffRanks.Worldwright or StaffRanks.Developer))
        { Notice(p, "Choose Player, Wayfinder, Worldwright or Developer. Keystone is assigned in the server staff list."); return; }
        bool owner = StaffRanks.Canonical(p.Account.Rank) == StaffRanks.Keystone;
        if (rank == StaffRanks.Developer && !owner) { Notice(p, "Only a Keystone can appoint a Developer."); return; }
        if (!Accounts.Load(name, out StoredAccount stored)) { Notice(p, "No such account."); return; }
        if (stored.Name == p.Account.Name || StaffRanks.Canonical(stored.Rank) == StaffRanks.Keystone ||
            !owner && StaffRanks.Canonical(stored.Rank) == StaffRanks.Developer || _bootstrapAdmins.Contains(stored.Name))
        { Notice(p, "You cannot change a Keystone or your own rank in-game."); return; }
        var online = FindPlayer(stored.Name);
        var target = online?.Account ?? stored;
        if (StaffRanks.Canonical(target.Rank) == rank) { Notice(p, $"{target.DisplayName} already has rank {StaffRanks.Label(rank)}."); return; }
        string before = target.Rank;
        target.Rank = rank;
        // Save the live account, not a re-read older snapshot, if the
        // affected player is present. A failed save changes no privileges.
        if (!(online is null ? Accounts.Save(target) : Persist(online)))
        { target.Rank = before; Notice(p, "The rank change could not be saved."); return; }
        if (online is not null)
        {
            SendStaffRank(online);
            Notice(online, $"Your rank is now {StaffRanks.Label(rank)}.");
        }
        Notice(p, $"{target.DisplayName} is now {StaffRanks.Label(rank)}.");
        Log.Add($"RANK {p.Account.Name} {target.Name} {StaffRanks.Label(before)} -> {StaffRanks.Label(rank)}");
    }
}
