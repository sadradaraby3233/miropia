namespace OpenWorld.Server;

public sealed partial class GameServer
{
    private const int NaturalMendTicks = 6 * 60 * 60;
    private const int SupportedMendTicks = 30 * 60;

    private static void ClearFractures(ConnectedPlayer p)
    {
        p.legBroken = p.skullBroken = false;
        p.BoneTicksLeft = p.SkullBoneTicksLeft = p.ArmBoneTicksLeft = p.RibBoneTicksLeft = 0;
        p.BumpStreak = 0;
    }

    private static string DescribeHealth(ConnectedPlayer p)
    {
        string health = $"Your health is {p.Health * 100 / HealthMax} percent.";
        if (p.legBroken) health += " Your leg is broken. A leg brace helps it mend faster.";
        if (p.skullBroken) health += " Your skull is fractured. A head support helps it mend faster.";
        if (p.ArmFractured) health += " Your arm is fractured. Throws are weaker. An arm splint helps it mend faster.";
        if (p.RibsFractured) health += " Your ribs are fractured. You can't run at full pace. A rib support helps them mend faster.";
        return health + DescribeCare(p);
    }

    /// <summary>Health pills restore health. Supports only shorten the
    /// matching fracture timer, whether bought or crafted.</summary>
    private bool TryUseMedicine(ConnectedPlayer p)
    {
        string? reason = null;
        for (int hand = 0; hand < 2; hand++)
        {
            string held = hand == 0 ? p.LeftHand : p.RightHand;
            ItemKind? item = Items.KindOf(held);
            if (item is null) continue;
            if (item.UseDoes == "restore_health" && item.UseAmount > 0)
            {
                if (p.Health >= HealthMax)
                {
                    reason = "Your health is already full.";
                    continue;
                }
                p.Health += Math.Min(item.UseAmount, HealthMax - p.Health);
                UseUpMedicine(p, hand, $"You take the {item.DisplayName}. Your health is now {p.Health * 100 / HealthMax} percent.");
                return true;
            }
            ref long ticks = ref p.BoneTicksLeft;
            string bone;
            bool fractured;
            switch (item.UseDoes)
            {
                case "support_leg": bone = "leg"; fractured = p.legBroken; break;
                case "support_skull": bone = "skull"; ticks = ref p.SkullBoneTicksLeft; fractured = p.skullBroken; break;
                case "support_arm": bone = "arm"; ticks = ref p.ArmBoneTicksLeft; fractured = p.ArmFractured; break;
                case "support_ribs": bone = "ribs"; ticks = ref p.RibBoneTicksLeft; fractured = p.RibsFractured; break;
                default: continue;
            }
            if (!fractured)
            {
                reason ??= bone == "ribs" ? "Your ribs are not fractured." : $"Your {bone} is not fractured.";
                continue;
            }
            if (ticks <= SupportedMendTicks)
            {
                reason ??= $"Your {bone} is already close to mending.";
                continue;
            }
            ticks = SupportedMendTicks;
            UseUpMedicine(p, hand, $"You put on the {item.DisplayName}. Your {bone} should mend in about 30 seconds.");
            return true;
        }
        if (reason is null) return false;
        Notice(p, reason);
        return true;
    }

    private void RegisterArmFracture(ConnectedPlayer p, double landing)
    {
        if (!FeatureOn("injuries")) return;
        if (landing < 10.5 || p.ArmFractured) return;
        p.ArmBoneTicksLeft = NaturalMendTicks;
        Notice(p, "Your arm is fractured. An arm splint can help.");
    }

    private void RegisterRibFracture(ConnectedPlayer p, double sidewaysImpact)
    {
        if (!FeatureOn("injuries")) return;
        if (sidewaysImpact < Vehicle.ThrowSpeed || p.RibsFractured) return;
        p.RibBoneTicksLeft = NaturalMendTicks;
        Notice(p, "Your ribs are fractured. A rib support can help.");
    }

    private void UseUpMedicine(ConnectedPlayer p, int hand, string message)
    {
        if (hand == 0) p.LeftHand = ""; else p.RightHand = "";
        _containers.Remove((p.PeerId, hand));
        p.NeedsSave = true;
        SendHands(p, message);
    }
}
