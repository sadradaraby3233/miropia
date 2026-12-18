using System.Text.Json;

namespace OpenWorld.Server;

public sealed partial class GameServer
{
    private sealed record SavedHand(string Item, string Contents, int HeatTicks, int BurnTicks);

    private string SaveHands(ConnectedPlayer player)
    {
        if (player.LeftHand.Length == 0 && player.RightHand.Length == 0) return "";
        SavedHand SaveHand(int hand, string item)
        {
            ContainerState? c = ContainerOf(player, hand);
            return c?.Kind == item && item.Length > 0
                ? new SavedHand(item, c.Contents.Serialise(), c.HeatTicks, c.BurnTicks)
                : new SavedHand(item, "", 0, 0);
        }
        return Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(new[]
            { SaveHand(0, player.LeftHand), SaveHand(1, player.RightHand) }));
    }

    private void RestoreHands(ConnectedPlayer player, string saved)
    {
        if (saved.Length == 0) return;
        try
        {
            var hands = JsonSerializer.Deserialize<SavedHand?[]>(Convert.FromBase64String(saved));
            if (hands is not { Length: 2 }) return;
            for (int i = 0; i < hands.Length; i++)
            {
                if (hands[i] is not { Item.Length: > 0 } hand) continue;
                if (i == 0) player.LeftHand = hand.Item; else player.RightHand = hand.Item;
                if (Items.KindOf(hand.Item) is { } kind && kind.Has("containing"))
                {
                    ContainerState container = EnsureContainer(player, i, hand.Item);
                    container.Contents.Deserialise(hand.Contents);
                    container.HeatTicks = Math.Max(0, hand.HeatTicks);
                    container.BurnTicks = Math.Max(0, hand.BurnTicks);
                }
                else if (!string.IsNullOrEmpty(hand.Contents))
                {
                    // A content update can turn a kind into a non-container.
                    // Keep the contents in the bag rather than dropping them.
                    var loose = new Inventory();
                    loose.Deserialise(hand.Contents);
                    foreach (string item in loose.Names) player.Carrying.Add(item, loose.CountOf(item));
                }
            }
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            Log.Add($"Could not restore held items for {player.Account.Name}.");
        }
    }
}
