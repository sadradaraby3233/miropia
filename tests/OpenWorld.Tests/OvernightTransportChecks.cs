using OpenWorld.AndroidApp;
using OpenWorld.Client;
using OpenWorld.Engine.Audio;
using OpenWorld.Engine.Forms;
using OpenWorld.Engine.Input;
using OpenWorld.Engine.Timing;
using OpenWorld.Server;
using OpenWorld.Shared;

internal static class OvernightTransportChecks
{
    public static void Run(string fixture, SoundLibrary audioLibrary, Action<bool, string> check)
    {
        Directory.CreateDirectory(fixture);
        string map = Path.Combine(fixture, "world.map");
        File.WriteAllText(map, """
            general concrete local control test
            bounds 32 32 16
            spawn 0 0 0 0
            item crafting_book 0 1 0
            wall 5 -2 5 2 0 6 wood a test wall
            """);
        Directory.CreateDirectory(Path.Combine(fixture, "recipes"));
        foreach (string recipe in Directory.GetFiles("server/recipes", "*.json"))
            File.Copy(recipe, Path.Combine(fixture, "recipes", Path.GetFileName(recipe)));
        using var game = new GameServer();
        var loaded = game.Load(map, "server/items", Path.Combine(fixture, "npcs"), Path.Combine(fixture, "players"),
            "local-controls-test-key", fixture);
        check(loaded.Ok, "multiplayer controls: private map loaded");
        using var host = new LiteNetSecureServer(game, 0, loopbackOnly: true);
        using var oneWire = new NetGameLink("127.0.0.1", (ushort)host.Port);
        using var twoWire = new NetGameLink("127.0.0.1", (ushort)host.Port);
        var clock = TickClock.FromStopwatch();
        void Pump() { host.PollEvents(); game.Poll(clock.Advance()); host.FlushAll(); oneWire.Pump(0); twoWire.Pump(0); }
        bool Until(Func<bool> condition, int limit = 4000)
        {
            long end = Environment.TickCount64 + limit;
            while (Environment.TickCount64 < end) { Pump(); if (condition()) return true; Thread.Sleep(2); }
            return false;
        }
        bool connected = Until(() => oneWire.Ready && twoWire.Ready);
        check(connected, "multiplayer controls: two encrypted UDP connections on an ephemeral loopback port");
        if (!connected) return;

        var oneSpeech = new RecordingSpeechSink(); var twoSpeech = new RecordingSpeechSink();
        var oneSound = new RecordingAudioBackend(); var twoSound = new RecordingAudioBackend();
        var android = new ScriptedScreen(windows: false); var windows = new ScriptedScreen(windows: true);
        using var one = new GameSession(new NetworkDrive(oneWire, Pump), new SpeechOutput(oneSpeech), new WorldAudio(audioLibrary, oneSound, new MixerBank()), android);
        using var two = new GameSession(new NetworkDrive(twoWire, Pump), new SpeechOutput(twoSpeech), new WorldAudio(audioLibrary, twoSound, new MixerBank()), windows);
        const string alpha = "gesture_alpha", bravo = "controls_bravo";
        bool signedIn = one.Authenticate(new(alpha, "test-android-pass", "alpha@example.invalid", 1990, 1, 1), true) &&
                        two.Authenticate(new(bravo, "test-windows-pass", "bravo@example.invalid", 1990, 1, 1), true);
        check(signedIn, "multiplayer controls: both real game sessions register and receive snapshots");
        if (!signedIn) return;
        ConnectedPlayer first = game.AllPlayers().Single(p => p.Account.Name == alpha);
        ConnectedPlayer second = game.AllPlayers().Single(p => p.Account.Name == bravo);
        game.TeleportPlayer(second, 0, -3, 0);

        var router = new WorldTouchGesture(42, 8, 500);
        WorldTouchAction Pair(float x, float y)
        {
            router.Begin(0, 0, 0); router.AddFinger(2, 0, 0, 60, 0);
            router.LiftOne(x, y, 60 + x, y);
            return router.Finish(x, y, 125);
        }
        check(Pair(65, 0) == WorldTouchAction.TurnRight && Pair(0, -65) == WorldTouchAction.Jump,
            "multiplayer controls: touch classifier produces the scripted turn and jump actions");
        double remotePeak = 0;
        bool openedInventory = false;
        android.OnInventory = (labels, equip, pump) =>
        {
            openedInventory = true;
            int mug = labels().ToList().FindIndex(label => label.StartsWith("mug x 1", StringComparison.OrdinalIgnoreCase));
            check(mug >= 0, "inventory gestures: a mapped double tap picks up the ground mug before inventory is shown");
            if (mug >= 0) equip(mug, InventoryHand.Left);
            check(Until(() => { pump(); return first.LeftHand == "mug" && !labels().Any(l => l.StartsWith("mug x", StringComparison.OrdinalIgnoreCase)); }),
                "inventory gestures: left swipe equips through the server and updates the open inventory");
            int pot = labels().ToList().FindIndex(label => label.StartsWith("pot x 1", StringComparison.OrdinalIgnoreCase));
            check(pot >= 0, "inventory gestures: another item stays browseable after equipping");
            if (pot >= 0) equip(pot, InventoryHand.Right);
            check(Until(() => { pump(); return first.RightHand == "pot" && labels().SequenceEqual(["Inventory is empty"]); }),
                "inventory gestures: right swipe equips and the empty inventory stays open until close");
        };
        first.Carrying.Add("pot");
        var lockedBook = new WorldInputBuffer();
        android.Tick = () =>
        {
            two.PumpOnce();
            foreach (var sample in two.RemotePositions())
                if (sample.Name == alpha) remotePeak = Math.Max(remotePeak, sample.Z);
        };
        android.OnForm = (form, pump) =>
        {
            lockedBook.SetPaused(WorldInputBuffer.Pause.Modal, true);
            pump();
            check(oneSpeech.Spoken.Count(s => s == "unducked") == 1,
                "multiplayer controls: opening a recipe modal releases the owner's duck exactly once while it pumps");
            check(form.Title == "Crafting book" && form.Focused is ListControl { SelectedItem: "Containers" },
                "multiplayer book: server response opens the book form for the requesting player");
            form.Handle(GameKey.Tab); form.Handle(GameKey.Enter); form.Handle(GameKey.Tab);
            check(form.Focused is ListControl { SelectedItem: var line } && line.StartsWith("Gather from scratch:", StringComparison.Ordinal),
                "multiplayer book: received stock content becomes focused recipe details without a craft action");
            form.Handle(GameKey.Escape);
            lockedBook.SetPaused(WorldInputBuffer.Pause.Modal, false);
        };
        android.OnRelease = lockedBook.ReleaseInterruptedDuck;
        lockedBook.Add(new(GameKey.None, WorldControl: WorldControl.DuckStart));
        lockedBook.TryRead(out var duck);
        android.Add(duck);
        android.Add(new(GameKey.Space)); // request the physical book while facing north
        var tap = new WorldTapGesture(400, 35);
        tap.Begin(180, 300, 0); tap.Tap(180, 300, 30, 360, 600); tap.Begin(180, 300, 140);
        android.Add(new(tap.Tap(180, 300, 160, 360, 600)), () =>
        {
            if (android.FormsOpened != 1) return false;
            game.TeleportPlayer(first, -3, -3, 0);
            game.Items.Place("mug", first.X, first.Y, first.Z);
            return true;
        });
        android.Add(new(GameKey.I), () => first.Carrying.CountOf("mug") == 1);
        android.Add(new(WorldTapGesture.SingleAt(30, 30, 360, 600)), () => openedInventory);
        android.Add(new(WorldTapGesture.SingleAt(330, 30, 360, 600)), () => oneSpeech.Spoken.Any(s => s.Equals("Left hand: mug.", StringComparison.OrdinalIgnoreCase)));
        android.Add(new(WorldTapGesture.SingleAt(180, 30, 360, 600)), () => oneSpeech.Spoken.Any(s => s.Equals("Right hand: pot.", StringComparison.OrdinalIgnoreCase)));
        android.Add(new(GameKey.None, WorldControl: WorldControl.TurnRight), () =>
        {
            if (!oneSpeech.Spoken.Any(s => s.Equals("Left hand: mug. Right hand: pot.", StringComparison.OrdinalIgnoreCase))) return false;
            game.TeleportPlayer(first, 0, 0, 0);
            return true;
        });
        android.Add(new(GameKey.None, WorldControl: WorldControl.TurnLeft), () => oneSpeech.Spoken.Contains("northeast"));
        android.Add(new(GameKey.None, WorldControl: WorldControl.TouchJump), () => first.Facing == 0 && oneSpeech.Spoken.Contains("north"));
        android.Add(new(GameKey.None, WorldControl: WorldControl.StepRight)); // send without waiting for a snapshot
        android.Add(new(GameKey.Escape), () => !first.Airborne && first.X > 0 && remotePeak > 0);
        android.Start(); one.Run();
        check(openedInventory && oneSpeech.Spoken.Any(s => s.Equals("Left hand: mug. Right hand: pot.", StringComparison.OrdinalIgnoreCase)),
            "inventory gestures: live hand announcements for left, right and both follow the ordered Android hand taps");
        check(android.Completed && first.X > 0 && remotePeak > 0,
            "multiplayer controls: ordered jump then swipe travels east and the second client renders the jump");
        check(!twoSpeech.Spoken.Any(s => s == "ducking" || s == "unducked" || s == "northeast") && windows.FormsOpened == 0,
            "multiplayer controls: duck/turn speech and recipe form stay private to the active player");
        check(first.Carrying.CountOf("pot") == 0 && first.LeftHand == "mug" && first.RightHand == "pot" && game.Items.HasAtTile("crafting_book", 0, 1, 0),
            "multiplayer book: reading does not pick up the book or create an item");

        windows.Add(new(GameKey.E)); // actual Windows world binding sent through the session
        windows.Add(new(GameKey.F), () => twoSpeech.Spoken.Count(s => s == "northeast") == 1);
        windows.Add(new(GameKey.Q), () => twoSpeech.Spoken.Count(s => s == "northeast") == 2);
        windows.Add(new(GameKey.Right), () => second.Facing == 0);
        windows.Add(new(GameKey.Escape), () => second.X > 0);
        windows.Start(); two.Run();
        check(windows.Completed && second.Facing == 0 && second.X > 0 && twoSpeech.Spoken.Count(s => s == "northeast") == 2,
            "multiplayer controls: Windows E then F reports northeast twice, Q returns north, arrow steps east");
    }

    private sealed class NetworkDrive(IGameLink wire, Action pump) : IGameLink
    {
        public bool Ready => wire.Ready;
        public void SendPacket(string json, byte channel = Protocol.ChannelControl) => wire.SendPacket(json, channel);
        public List<string> DrainIncoming() => wire.DrainIncoming();
        public void Pump(int ticks) => pump();
        public void Close() => wire.Close();
    }

    private sealed class ScriptedScreen(bool windows) : IClientPresentation
    {
        private readonly Queue<(ClientInput Input, Func<bool> Ready)> _planned = new();
        private long _end;
        public bool Completed => _planned.Count == 0;
        public bool PumpingScreen { get; private set; }
        public bool UsesWindowsWorldControls => windows;
        public bool UsesInventoryGestures => !windows;
        public Action<Func<IReadOnlyList<string>>, Action<int, InventoryHand>, Action>? OnInventory { get; set; }
        public void BrowseInventory(Func<IReadOnlyList<string>> labels, Action<int, InventoryHand> equip, Action pump, Func<bool> keepOpen) =>
            OnInventory?.Invoke(labels, equip, pump);
        public int FormsOpened { get; private set; }
        public Action? Tick { get; set; }
        public Func<bool>? OnRelease { get; set; }
        public Action<AudioForm, Action>? OnForm { get; set; }
        public void Add(ClientInput input, Func<bool>? when = null) => _planned.Enqueue((input, when ?? (() => true)));
        public void Start() => _end = Environment.TickCount64 + 4500;
        public bool TryRead(out ClientInput input)
        {
            Tick?.Invoke();
            if (_planned.TryPeek(out var next) && next.Ready()) { input = _planned.Dequeue().Input; return true; }
            if (Environment.TickCount64 > _end) { input = new(GameKey.Escape); return true; }
            input = default; return false;
        }
        public bool ReleaseInterruptedDuck() => OnRelease?.Invoke() ?? false;
        public void RunForm(AudioForm form, Action pump)
        {
            FormsOpened++;
            PumpingScreen = true;
            try { OnForm?.Invoke(form, pump); }
            finally { PumpingScreen = false; }
        }
        public void Dlg(string message, Action pump, string sound = "") => pump();
        public string AskText(string title, string prompt, Action pump, string preset = "") => "";
        public int Choose(string title, List<string> labels, Action pump, int initialIndex = 0, Func<bool>? keepOpen = null) => -1;
        public void PreviewChoices(string title, List<string> labels, Action pump, Func<int, bool> preview, Action stop, Func<bool>? keepOpen = null) { }
    }
}
