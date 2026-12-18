using OpenWorld.Physics;

namespace OpenWorld.Server;

public sealed partial class GameServer
{
    // Tile positions remain the authority for inventory, pickup, and tracking.
    // This mirror records the last position we published so a manual move or
    // a change of kind replaces its old body instead of pulling the item back.
    private sealed record LooseBinding(string Kind, int X, int Y, int Z);
    private readonly Dictionary<ulong, LooseBinding> _loosePhysics = new();
    private readonly Dictionary<ulong, long> _lastPropSound = new();

    private void SyncLooseBodies()
    {
        var dragged = _peers.Values.Where(p => p.Playing && p.DraggingId != 0).Select(p => p.DraggingId).ToHashSet();
        foreach (ulong id in _loosePhysics.Keys.ToArray())
        {
            LooseItem? item = Items.ById(id);
            LooseBinding old = _loosePhysics[id];
            if (item is not null && !dragged.Contains(id) && (item.ItemKind, item.X, item.Y, item.Z) == (old.Kind, old.X, old.Y, old.Z)) continue;
            Physics.RemoveLooseBody(id);
            _loosePhysics.Remove(id);
            _lastPropSound.Remove(id);
        }
        foreach (LooseItem item in Items.Loose)
        {
            // Tall fixtures keep the existing solid map areas. An authored
            // item hanging above the floor (such as the towel) stays there.
            if (_loosePhysics.ContainsKey(item.Id) || dragged.Contains(item.Id) || item.SolidArea is not null ||
                World.FloorUnder(item.X, item.Y, item.Z) != item.Z || !World.Passable(item.X, item.Y, item.Z) ||
                Items.KindOf(item.ItemKind) is not { } kind) continue;
            bool crushable = kind.CrushesInto.Length > 0;
            if (!crushable && kind.Kind is not ("ball" or "box" or "sack")) continue;
            bool round = kind.Kind == "ball";
            double width = crushable ? 0.07 : round ? 0.22 : Math.Clamp(kind.SizeAcross * 0.65, 0.10, 0.8);
            double height = crushable ? 0.04 : round ? width : kind.Kind == "sack" ? 0.18 : Math.Clamp(kind.SizeHeight * 0.64, 0.06, 0.7);
            string material = kind.SizeMaterial is "wood" or "metal" or "brick" ? kind.SizeMaterial : "standard";
            Physics.AddLooseBody(item.Id, item.X, item.Y, item.Z, width, height, kind.Weight,
                                round, !crushable, item.DisplayName, material);
            _loosePhysics[item.Id] = new(item.ItemKind, item.X, item.Y, item.Z);
        }
    }

    private void SyncLoosePositions()
    {
        foreach (ulong id in _loosePhysics.Keys.ToArray())
        {
            if (Items.ById(id) is not { } item) continue;
            LooseBodyState body = Physics.GetLooseBody(id);
            int x = (int)Math.Floor(body.X), y = (int)Math.Floor(body.Y), z = Math.Max(0, (int)Math.Round(body.Z) - 1);
            if ((x, y, z) == (item.X, item.Y, item.Z) || !World.Passable(x, y, z)) continue;
            (item.X, item.Y, item.Z) = (x, y, z);
            _loosePhysics[id] = new(item.ItemKind, x, y, z);
            // Use the already shipped football contact at lower level and pitch.
            // A stationary ball does not emit anything; throttle fast tile crossings.
            if (item.ItemKind == "ball" && Math.Abs(body.Z - (z + 1)) < 0.18 && body.VX * body.VX + body.VY * body.VY >= 0.18 &&
                _tick - _lastPropSound.GetValueOrDefault(id, -60) >= 22)
            {
                _lastPropSound[id] = _tick;
                HeardAt("items/drop/ball", x, y, z, volumeDb: -12, pitch: 75);
            }
        }
    }

    private void TouchLooseItem(ConnectedPlayer p, CharacterContact contact, double closing)
    {
        if (Items.ById(contact.LooseId) is not { } item || Items.KindOf(item.ItemKind) is not { } kind || closing < 0.65) return;
        // Eggs and similar fragile items use their authored pressure timer,
        // not the generic push, so a foot can actually break them.
        if (kind.CrushesInto.Length > 0) return;
        if (contact.NZ < 0.75 && item.ItemKind != "ball") Physics.PushLooseBody(item.Id, contact.NX, contact.NY, closing);
        if (_tick - _lastPropSound.GetValueOrDefault(item.Id, -60) >= 35)
        {
            _lastPropSound[item.Id] = _tick;
            HeardAt(item.ItemKind == "ball" ? "items/drop/ball" : "walls/" + contact.Material, item.X, item.Y, item.Z);
        }
        if (item.ItemKind == "ball" || kind.SizeHeight < 0.12 || p.MoveSpeed < TripMinSpeed || closing < 1.4 ||
            _tick < p.NextLooseTripTick) return;
        p.NextLooseTripTick = _tick + 60;
        p.MoveSpeed = 0;
        p.MoveIntentUntil = 0;
        p.TapActive = false;
        Physics.DriveCharacter(p.CharacterHandle, 0, 0);
        Notice(p, $"You trip over {item.DisplayName} and catch yourself.");
    }
}
