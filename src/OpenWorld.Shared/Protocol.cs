using System.Globalization;
using System.Text;

namespace OpenWorld.Shared;

/// <summary>
/// Wire protocol constants (Phase 1; provenance in MIGRATION.md).
/// Shared by client and server so the two halves cannot disagree about an
/// action name; a mismatch there is a desync, and desyncs are the expensive
/// kind of bug. Phase 3 replaces the JSON-over-socket transport with the
/// C# server keeping these exact action names, so packet dumps stay readable across the cut-over.
/// </summary>
public static class Protocol
{
    public const byte ChannelControl = 0;   // handshake, auth, session control — reliable
    public const byte ChannelIntent = 1;    // client intent — unreliable, superseded fast
    public const byte ChannelSnapshot = 2;  // world state — unreliable, same reason
    public const byte ChannelEvent = 3;     // chat, transactions — reliable
    public const ushort DefaultPort = 37337;

    public const int BeaconPitchMiddle = 100;
    public const int BeaconPitchSpread = 5; // so 95 at the bottom, 105 at the top

    // Client -> server
    public const string Hello = "hello", Auth = "auth", Register = "register", Exists = "exists";
    public const string Move = "move", Turn = "turn", Jump = "jump", Climb = "climb", Look = "look", FacingAsk = "facing_ask";
    public const string Chat = "chat", Channel = "channel", Gather = "gather", Inventory = "inventory";
    public const string Hand = "hand", Pickup = "pickup", Throw = "throw", TakeOut = "takeout";
    public const string Time = "time", Talk = "talk", Trade = "trade", Buy = "buy", Sell = "sell";
    public const string Health = "health", Sit = "sit", Drag = "drag", Use = "use", Peek = "peek";
    public const string Spire = "spire", MenuAsk = "menu_ask", MenuPick = "menu_pick", Give = "give";
    public const string GiveNpc = "give_npc", BalanceTap = "balance_tap", Animal = "animal";
    public const string Barter = "barter", Track = "track", Interact = "interact", Space = "space";
    public const string Craft = "craft", RecipeRead = "recipe_read", Landmark = "landmark";
    public const string Nearby = "nearby", Build = "build", Unbuild = "unbuild", Drop = "drop";
    public const string Describe = "describe", Job = "job", Mount = "mount", Dismount = "dismount";
    public const string Ride = "ride", Bye = "bye", Thirst = "thirst", Hunger = "hunger", Dirty = "dirty";

    // Server -> client
    public const string Challenge = "challenge", Joined = "joined", Denied = "denied", State = "state";
    public const string Peers = "peers", Said = "said", Notice = "notice", Carrying = "carrying";
    public const string Hands = "hands", Spoke = "spoke", Told = "told", Offer = "offer", World = "world";
    public const string Fires = "fires", DoorUpdate = "door_update", Peeked = "peeked", Looked = "looked";
    public const string Menu = "menu", Tracked = "tracked", Trackables = "trackables";
    public const string NearbyReply = "nearby_reply", Built = "built", Heard = "heard";
    public const string Online = "online", OnlineReply = "online_reply", Private = "pm", Social = "social";
    public const string Stats = "stats", StatsReply = "stats_reply", Ping = "ping", Pong = "pong";
    public const string Craftable = "craftable", LandmarkList = "landmark_list", BalanceCue = "balance_cue";
    public const string Developer = "developer", DeveloperControls = "developer_controls", DeveloperFlags = "developer_flags", ContentEditor = "content_editor";
    public const string Activity = "activity", ActivityMenu = "activity_menu", ActivityEditor = "activity_editor";
    public const string LiveBuild = "live_build", BuilderEditor = "builder_editor";
    public const string Ticket = "ticket", TicketMenu = "ticket_menu", StaffRank = "staff_rank";
    public const string WeatherAsk = "weather_ask", WeatherState = "weather_state";
    public const string Pet = "pet", PetMenu = "pet_menu";
    public const string NpcAmbient = "npc_ambient";
    public const string WorkMenu = "work_menu", WorkGuide = "work_guide";
    public const string AnimalSurvey = "animal_survey";
    public const string AnimalMenu = "animal_menu", AnimalSupply = "animal_supply";
    public const string ExistsReply = "exists_reply", Riding = "riding";
}

/// <summary>Chat rules both halves agree on .
/// Enforced server-side where it counts; the client copies exist so a player
/// sees the same cap the server will apply.</summary>
public static class ChatRules
{
    public const int MaxLength = 200;

    public static readonly string[] ChannelIds =
        { "english", "spanish", "portuguese", "french", "german", "italian", "russian", "turkish", "arabic", "polish", "persian" };
    public static readonly string[] ChannelNames =
        { "English", "Spanish", "Portuguese", "French", "German", "Italian", "Russian", "Turkish", "Arabic", "Polish", "Persian" };
    public const string DefaultChannel = "english";

    public static bool ChannelIsKnown(string id) => Array.IndexOf(ChannelIds, id.ToLowerInvariant()) >= 0;

    public static string ChannelDisplayName(string id)
    {
        int i = Array.IndexOf(ChannelIds, id.ToLowerInvariant());
        return i < 0 ? "English" : ChannelNames[i];
    }

    /// <summary>Strip control characters (they would be read out as noise or
    /// swallow the rest of the line) and cap the length.</summary>
    public static string Clamp(string text)
    {
        var clean = new StringBuilder(Math.Min(text.Length, MaxLength));
        // Strip control characters, not script joiners (for example Persian
        // half-spaces). Stop on a whole text element so a cap never half-sends
        // an emoji or throws away the combining mark on the last letter.
        foreach (Rune rune in text.EnumerateRunes())
            if (!Rune.IsControl(rune)) clean.Append(rune.ToString());
        string printable = clean.ToString();
        if (printable.Length <= MaxLength) return printable;
        int end = 0;
        var elements = StringInfo.GetTextElementEnumerator(printable);
        while (elements.MoveNext())
        {
            int next = elements.ElementIndex + elements.GetTextElement().Length;
            if (next > MaxLength) break;
            end = next;
        }
        return printable[..end];
    }
}
