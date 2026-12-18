using System.Text.Json;
using OpenWorld.Physics;
using OpenWorld.Shared;

namespace OpenWorld.Server;

public sealed partial class GameServer
{
    private const int BallBalanceTicks = 4 * 60;
    private const int DownAfterBallTicks = 50;
    private const int BallRecoveryTaps = 3;

    // A side bump can roll the sphere, but starts no challenge. The foot
    // needs to pass over its upper part, at this step's real position.
    private bool TryBallBalance(ConnectedPlayer p, CharacterState state)
    {
        if (!FeatureOn("balance") || _tick < p.NextBallBalanceTick || p.BalanceUntil > 0 || !intendingNow(p) || p.MoveSpeed < 0.2) return false;
        foreach (CharacterContact contact in state.Contacts)
        {
            if (contact.LooseId == 0 ||
                !_loosePhysics.TryGetValue(contact.LooseId, out var prop) || prop.Kind != "ball") continue;
            LooseBodyState ball = Physics.GetLooseBody(contact.LooseId);
            double dx = ball.X - state.X, dy = ball.Y - state.Y;
            double heading = Movement.Norm(p.MoveHeading) * Math.PI / 180.0;
            double ahead = Math.Sin(heading) * dx + Math.Cos(heading) * dy;
            double across = Math.Cos(heading) * dx - Math.Sin(heading) * dy;
            // The character position is its capsule centre, behind its
            // leading foot. Require a lifted foot and upper-sphere contact
            // within that foot's forward reach, not a flat side collision.
            if (contact.NZ < 0.42 || ahead < -0.16 || ahead > 0.67 || Math.Abs(across) > 0.31 ||
                state.Z < ball.Z + 0.10) continue;
            CancelStride(p);
            p.BalanceId = _tick;
            p.BalanceUntil = _tick + BallBalanceTicks;
            p.BalanceTapMask = 0;
            if (Items.ById(contact.LooseId) is { } underfoot)
                HeardAt("items/drop/ball", underfoot.X, underfoot.Y, underfoot.Z, volumeDb: -7, pitch: 85);
            Send(p.PeerId, Packet(Protocol.BalanceCue, ("id", p.BalanceId), ("outcome", "start")), Protocol.ChannelEvent);
            return true;
        }
        return false;
    }

    private void CancelStride(ConnectedPlayer p)
    {
        p.MoveSpeed = 0;
        p.MoveIntentUntil = 0;
        p.TapActive = false;
        Physics.DriveCharacter(p.CharacterHandle, 0, 0);
    }

    private void DoBalanceTap(ConnectedPlayer p, JsonElement root)
    {
        if (p.BalanceUntil <= _tick || Num(root, "id") != p.BalanceId) return;
        int bit = Str(root, "arrow") switch { "up" => 1, "down" => 2, "left" => 4, "right" => 8, _ => 0 };
        if (bit == 0 || (p.BalanceTapMask & bit) != 0) return;
        p.BalanceTapMask |= bit;
        if (System.Numerics.BitOperations.PopCount((uint)p.BalanceTapMask) >= BallRecoveryTaps)
            FinishBallBalance(p, "recovered");
    }

    private void FinishBallBalance(ConnectedPlayer p, string outcome)
    {
        if (p.BalanceUntil == 0) return;
        p.BalanceUntil = 0;
        p.BalanceTapMask = 0;
        p.NextBallBalanceTick = _tick + 90;
        Send(p.PeerId, Packet(Protocol.BalanceCue, ("id", p.BalanceId), ("outcome", outcome)), Protocol.ChannelEvent);
    }

    private void StepBallBalance()
    {
        foreach (ConnectedPlayer p in _peers.Values)
        {
            if (!p.Playing) continue;
            if (p.BalanceUntil > 0 && _tick >= p.BalanceUntil)
            {
                FinishBallBalance(p, "fell");
                p.BalanceDownUntil = _tick + DownAfterBallTicks;
                ReleaseCarriedPatient(p);
                if (Physics.CharacterExists(p.CharacterHandle)) { Physics.RemoveCharacter(p.CharacterHandle); p.CharacterHandle = -1; }
                HeardAt("player/fall", p.X, p.Y, p.Z);
            }
            if (p.BalanceDownUntil != 0 && _tick >= p.BalanceDownUntil)
            {
                p.BalanceDownUntil = 0;
                HeardAt("player/stand", p.X, p.Y, p.Z);
                Notice(p, "You get back up.");
            }
        }
    }
}
