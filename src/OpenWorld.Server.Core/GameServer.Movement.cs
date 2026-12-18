using System.Text.Json;
using OpenWorld.Physics;
using OpenWorld.Shared;

namespace OpenWorld.Server;

/// <summary>
/// Continuous movement (Jolt). A move packet states intent — a direction,
/// a gait, and how long it carries (a tap is a step's worth, a held key
/// keeps refreshing it) — and the body accelerates toward it, slides
/// along walls it meets shallowly, and stops against what it meets
/// squarely. Tiles remain the spoken, saved and wire truth: a crossing
/// announces exactly the way a step used to. Speeds are the cadences the
/// game has always had, now reached instead of assumed.
/// </summary>
public sealed partial class GameServer
{
    private const double WalkSpeed = 2.0, GroundRunLimit = 3.0; // metres/second, independent of input repeat
    private const double Acceleration = 10.0, Deceleration = 14.0; // m/s²
    private const long IntentTicksTap = 40, IntentTicksHold = 20; // a tap clears on arrival; 40 is only the never-arrived cap
    private const double TripMinSpeed = 2.5;  // m/s: catching a low thing faster than this trips you
    private const long BlockedNoticeGap = 60; // ticks between "blocked" repeats on one obstruction

    /// <summary>A move packet is intent, not a step: remember where the
    /// player means to go; the tick loop moves the body.</summary>
    private void DoMove(ConnectedPlayer p, JsonElement root)
    {
        if (p.Sitting) { Notice(p, "Stand up first."); return; }
        int forward = (int)Num(root, "forward"), strafe = (int)Num(root, "strafe");
        if (forward == 0 && strafe == 0) return;
        if (p.TouchJumping)
        {
            if (Bool(root, "touch"))
                SetAirDrive(p, Movement.HeadingFrom(p.Facing, Math.Sign(forward), Math.Sign(strafe)),
                    Bool(root, "running") ? GroundRunLimit : WalkSpeed);
            return;
        }
        p.MoveHeading = Movement.HeadingFrom(p.Facing, forward, strafe);
        p.MoveRunning = Bool(root, "running");
        bool tapped = Bool(root, "tap");
        p.MoveIntentUntil = _tick + (tapped ? (WeatherWalkFactor(p) < 1.0 ? IntentTicksTap + 16 : IntentTicksTap) : IntentTicksHold);
        // A tap is a step: it ends at the next tile's centre, so one
        // press remains exactly one tile at either gait.
        if (tapped)
        {
            int h = Movement.HeadingFrom(p.Facing, forward, strafe);
            p.TapActive = true;
            p.TapTargetX = p.X + Movement.HeadingDx(h);
            p.TapTargetY = p.Y + Movement.HeadingDy(h);
        }
    }

    private void DriveCharacters()
    {
        EnsurePhysicsWorld();
        SyncPersonProxies();
        foreach (ConnectedPlayer p in _peers.Values)
        {
            if (p.Playing && p.TouchJumping && Physics.CharacterExists(p.CharacterHandle))
            {
                Physics.SetCharacterIgnoreBody(p.CharacterHandle, Physics.PersonProxyId("p:" + p.PeerId));
                Physics.DriveCharacter(p.CharacterHandle, p.AirDriveX, p.AirDriveY);
                continue;
            }
            if (!p.Playing || p.RidingKind.Length > 0 || p.Airborne || p.Sitting || p.BalanceDownUntil > 0)
            {
                if (Physics.CharacterExists(p.CharacterHandle)) Physics.RemoveCharacter(p.CharacterHandle);
                p.CharacterHandle = -1;
                p.MoveSpeed = 0; p.MoveIntentUntil = 0; p.TapActive = false;
                continue;
            }
            if (!Physics.CharacterExists(p.CharacterHandle))
                p.CharacterHandle = Physics.AddCharacter(p.X, p.Y, p.Z);
            Physics.SetCharacterIgnoreBody(p.CharacterHandle, Physics.PersonProxyId("p:" + p.PeerId));

            if (p.TapActive)
            {
                double rad2 = Movement.Norm(p.MoveHeading) * Math.PI / 180.0;
                double ux = Math.Sin(rad2), uy = Math.Cos(rad2);
                if ((p.FX - (p.TapTargetX + 0.5)) * ux + (p.FY - (p.TapTargetY + 0.5)) * uy >= 0)
                { p.TapActive = false; p.MoveIntentUntil = 0; }
            }
            bool intending = _tick <= p.MoveIntentUntil && p.MoveHeading >= 0;
            double target = intending ? (p.MoveRunning ? GroundRunLimit : WalkSpeed) : 0.0;
            // Dragging weighs on your pace, the way carrying always has:
            // free to 3 kg, then heavier is slower, down to a crawl.
            if (p.RibsFractured) target = Math.Min(target, WalkSpeed * 1.125);
            if (p.CarryingPatient.Length > 0) target = Math.Min(target, WalkSpeed * 0.65);
            if (target > 0 && p.DraggingId != 0 && Items.ById(p.DraggingId) is { } dragging)
            {
                double kg = Items.KindOf(dragging.ItemKind)?.Weight ?? 0;
                target *= Math.Clamp(1.0 - Math.Max(0, kg - Movement.CarryFreeKg) * 0.06, 0.4, 1.0);
            }
            if (target > 0) target *= WeatherWalkFactor(p);
            target = Math.Clamp(target, 0, GroundRunLimit);
            double pace = Math.Clamp(p.MoveSpeed, 0, GroundRunLimit);
            p.MoveSpeed = pace < target ? Math.Min(target, pace + Acceleration / 60.0)
                : Math.Max(target, pace - Deceleration / 60.0);
            double rad = Movement.Norm(p.MoveHeading < 0 ? 0 : p.MoveHeading) * Math.PI / 180.0;
            Physics.DriveCharacter(p.CharacterHandle,
                Math.Sin(rad) * p.MoveSpeed, Math.Cos(rad) * p.MoveSpeed);
        }
    }

    private static void SetAirDrive(ConnectedPlayer p, int heading, double speed)
    {
        double radians = Movement.Norm(heading) * (Math.PI / 180.0);
        p.AirDriveX = Math.Sin(radians) * speed;
        p.AirDriveY = Math.Cos(radians) * speed;
    }

    private void BeginTouchJump(ConnectedPlayer p)
    {
        EnsurePhysicsWorld();
        if (!Physics.CharacterExists(p.CharacterHandle))
            p.CharacterHandle = Physics.AddCharacter(p.X, p.Y, p.Z);
        p.TouchJumping = true;
        p.HasFallTarget = false;
        p.PeakZ = p.Z;
        SetAirDrive(p, p.MoveHeading >= 0 ? p.MoveHeading : p.Facing, intendingNow(p) ? p.MoveSpeed : 0);
        p.MoveSpeed = 0;
        p.MoveIntentUntil = 0;
        p.TapActive = false;
        Physics.LaunchCharacter(p.CharacterHandle, 4f);
    }

    private void UpdateTouchJump(ConnectedPlayer p, CharacterState state)
    {
        int nx = (int)Math.Floor(state.X), ny = (int)Math.Floor(state.Y);
        int nz = Math.Max(0, (int)Math.Round(state.Z) - 1);
        p.FX = state.X; p.FY = state.Y;
        p.AirZ = state.Z - 1.0;
        p.PeakZ = Math.Max(p.PeakZ, p.AirZ);
        if (World.InsideBounds(nx, ny, nz) && World.SolidAt(nx, ny, nz) is null)
            (p.X, p.Y, p.Z) = (nx, ny, nz);
        if (!state.Grounded || state.VZ > 0) return;
        p.TouchJumping = p.Airborne = false;
        p.PeakZ = p.AirZ = p.Z;
        p.PositionNeedsSave = true;
        Physics.EndCharacterJump(p.CharacterHandle);
        FinishJumpLanding(p, Math.Abs(state.VZ));
    }

    private void PostCharacters(Dictionary<int, CharacterState> states)
    {
        foreach (ConnectedPlayer p in _peers.Values)
        {
            if (!Physics.CharacterExists(p.CharacterHandle) ||
                !states.TryGetValue(p.CharacterHandle, out CharacterState st)) continue;
            if (p.TouchJumping) { UpdateTouchJump(p, st); continue; }

            // Walking off an edge: the floor is gone and the fall system
            // takes over with the walk's momentum, as it does for jumps.
            int floorHere = World.FloorUnder((int)Math.Floor(st.X), (int)Math.Floor(st.Y), p.Z);
            if (!st.Grounded && p.Z > floorHere)
            {
                p.UngroundedTicks++;
                if (p.UngroundedTicks >= 3)
                {
                    int heading = p.MoveHeading >= 0 ? p.MoveHeading : p.Facing;
                    ReleaseCarriedPatient(p);
                    p.Airborne = true; p.Vz = 0; p.AirZ = p.Z; p.PeakZ = p.Z;
                    Physics.RemoveCharacter(p.CharacterHandle); p.CharacterHandle = -1;
                    BeginMomentumFall(p, heading, Math.Max(p.MoveSpeed, 0.5), 0.0, floorHere);
                    HeardAt("player/fall", p.X, p.Y, p.Z);
                    p.MoveSpeed = 0; p.MoveIntentUntil = 0; p.UngroundedTicks = 0;
                    continue;
                }
            }
            else p.UngroundedTicks = 0;

            // Feet height to tile: feet rest at (z + 1) half-metres, so the
            // tile is one below the rounded height (as SyncRiderTile does).
            p.FX = st.X; p.FY = st.Y;
            int nx = (int)Math.Floor(st.X), ny = (int)Math.Floor(st.Y);
            int nz = Math.Max(0, (int)Math.Round(st.Z) - 1);
            bool crossed = (nx, ny, nz) != (p.X, p.Y, p.Z);
            // Catching a rise at speed trips you: at a walk you simply
            // step up; at a run your foot does not clear it.
            bool balancing = TryBallBalance(p, st);
            if (!balancing && crossed && nz > p.Z && p.MoveSpeed >= TripMinSpeed)
            {
                string what = st.Contacts.FirstOrDefault(c => c.TopZ == nz) is { Name.Length: > 0 } c1 ? c1.Name : "the rise";
                string whatMaterial = st.Contacts.FirstOrDefault(c => c.TopZ == nz) is { Name.Length: > 0 } c2 ? c2.Material : "standard";
                p.MoveSpeed = 0; p.MoveIntentUntil = 0; p.TapActive = false;
                Physics.DriveCharacter(p.CharacterHandle, 0, 0);
                Notice(p, $"You trip over {what} and catch yourself.");
                HeardAt("walls/" + whatMaterial, nx, ny, p.Z);
            }
            if (crossed && World.SolidAt(nx, ny, nz) is null && World.InsideBounds(nx, ny, nz))
            {
                string beforeSurface = WeatherSurface(p.X, p.Y, p.Z);
                int wasX = p.X, wasY = p.Y;
                p.X = nx; p.Y = ny; p.Z = nz;
                if (p.DraggingId != 0 && Items.ById(p.DraggingId) is { } dragged)
                {
                    // A thing you drag follows where it physically fits:
                    // wide things only drag straight and never through a
                    // doorway; when one catches, your hands come off it.
                    ItemKind? dragKind = Items.KindOf(dragged.ItemKind);
                    bool wide = (dragKind?.SizeAcross ?? 0) > 0.5;
                    bool diagonal = wasX != dragged.X && wasY != dragged.Y;
                    bool throughDoor = World.DoorwayAt(wasX, wasY, p.Z) is not null ||
                                       World.DoorwayAt(dragged.X, dragged.Y, dragged.Z) is not null;
                    if (wide && (diagonal || throughDoor))
                    {
                        p.DraggingId = 0;
                        Notice(p, $"The {dragged.Describe()} catches; you have to let go.");
                        HeardAt("player/dragstop", p.X, p.Y, p.Z);
                    }
                    else
                    {
                        (dragged.X, dragged.Y, dragged.Z) = (wasX, wasY, p.Z);
                        HeardAt("player/drag", wasX, wasY, p.Z, volumeDb: -8);
                    }
                }
                p.PositionNeedsSave = true;
                SendState(p);
                string surface = WeatherSurface(p.X, p.Y, p.Z);
                HeardAt("tiles/" + surface, p.X, p.Y, p.Z, except: p.PeerId);
                WeatherStep(p, beforeSurface, surface);
            }

            // Contacts: square hits stop and are announced; shallow ones
            // the character simply slides past; low ones at speed trip.
            if (balancing || !intendingNow(p)) continue;
            foreach (CharacterContact c in st.Contacts)
            {
                double rad = Movement.Norm(p.MoveHeading) * Math.PI / 180.0;
                double alignment = -(Math.Sin(rad) * c.NX + Math.Cos(rad) * c.NY);
                double closing = alignment * p.MoveSpeed;
                if (c.LooseId != 0)
                {
                    TouchLooseItem(p, c, closing);
                    if (!intendingNow(p)) break;
                    continue;
                }
                if (c.NZ > 0.7 || c.Material.Length == 0) continue; // floors are not obstacles
                if (closing > 0.8 && _tick - p.LastBlockedNoticeTick >= BlockedNoticeGap)
                {
                    p.LastBlockedNoticeTick = _tick;
                    int bx = p.X + Movement.HeadingDx(p.MoveHeading), by = p.Y + Movement.HeadingDy(p.MoveHeading);
                    if (c.Material == "person")
                    {
                        // People are solid, but bumping someone is not
                        // announced like a wall: the same bump sounds,
                        // nothing is spoken, and nobody is hurt.
                        HeardAt("walls/standard", bx, by, p.Z);
                        continue;
                    }
                    Send(p.PeerId, Packet(Protocol.State,
                        ("x", p.X), ("y", p.Y), ("z", p.Z), ("facing", p.FacingDouble),
                        ("blocked", true), ("blocker", c.Name), ("material", c.Material),
                        ("blocker_x", bx), ("blocker_y", by),
                        ("surface", WeatherSurface(p.X, p.Y, p.Z)), ("place", World.Describe(p.X, p.Y, p.Z))), Protocol.ChannelSnapshot);
                    HeardAt("walls/" + c.Material, bx, by, p.Z);
                    if (alignment >= 0.9) BumpHarm(p, closing);
                }
            }
        }
    }

    /// <summary>Walking into the world head-on costs health the way
    /// crashes and landings always have, gentler for walking speeds: five
    /// health per metre per second of closing speed (gs_body scale).
    /// Keep doing it - five bumps inside three seconds of each other -
    /// and the character fractures their skull. It mends after six
    /// minutes, like an in-game leg fracture. Glancing contact does not
    /// count, even if its normal component is fast enough to sound.</summary>
    private void BumpHarm(ConnectedPlayer p, double closing)
    {
        int harm = Math.Max(1, (int)(closing * 5.0));
        p.Health = Math.Max(1, p.Health - harm);
        p.NeedsSave = true;
        if (_tick - p.LastBumpTick > 180) p.BumpStreak = 0;
        p.LastBumpTick = _tick;
        if (!FeatureOn("injuries") || p.skullBroken || ++p.BumpStreak < 5) return;
        p.skullBroken = true;
        p.SkullBoneTicksLeft = 60 * 60 * 6;
        p.BumpStreak = 0;
        // Rare and serious enough to carry a sound, like blacking out.
        Send(p.PeerId, Packet(Protocol.Notice, ("text", "Your skull is fractured."),
            ("sound", "player/bonebreak"), ("important", true)), Protocol.ChannelEvent);
    }

    private bool intendingNow(ConnectedPlayer p) => _tick <= p.MoveIntentUntil && p.MoveHeading >= 0;

    /// <summary>Every out-of-body position change goes here: the walking
    /// body is discarded and remade at the new tile on the next tick, so
    /// no stale position can pull the player back.</summary>
    public void TeleportPlayer(ConnectedPlayer p, int x, int y, int z)
    {
        ReleaseCarriedPatient(p); // Teleports never deliver a patient.
        FinishBallBalance(p, "canceled");
        p.BalanceDownUntil = 0;
        if (Physics.CharacterExists(p.CharacterHandle)) { Physics.RemoveCharacter(p.CharacterHandle); p.CharacterHandle = -1; }
        if (p.TouchJumping) { p.TouchJumping = p.Airborne = false; p.HasFallTarget = false; }
        p.X = x; p.Y = y; p.Z = z;
        p.FX = x + 0.5; p.FY = y + 0.5;
        p.MoveSpeed = 0; p.MoveIntentUntil = 0; p.TapActive = false; p.UngroundedTicks = 0;
        p.PositionNeedsSave = true;
    }
}
