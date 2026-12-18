using OpenWorld.AndroidApp;
using OpenWorld.Client;
using OpenWorld.Engine.Audio;
using OpenWorld.Server;
using OpenWorld.Shared;

internal static class OfflineUpgradePlaycheck
{
    public static void Run(string fixture, SoundLibrary sounds, Action<bool, string> check)
    {
        CopyTree("tests/OpenWorld.Tests/Fixtures/OfflineWorld3/map", Path.Combine(fixture, "map"));
        CopyTree("tests/OpenWorld.Tests/Fixtures/OfflineWorld3/recipes", Path.Combine(fixture, "recipes"));
        CopyTree("server/items", Path.Combine(fixture, "items"), except: "crafting_book.json");
        const string key = "offline-upgrade-test-record-protection";
        string map = Path.Combine(fixture, "map", "starting.map");
        string items = Path.Combine(fixture, "items");
        string npcs = Path.Combine(fixture, "npcs");
        string players = Path.Combine(fixture, "players");
        var creds = new Credentials("old_offline", "offline-test-pass-only", "old@example.invalid", 1990, 1, 1);
        var recordings = new RecordingSpeechSink();
        var speech = new SpeechOutput(recordings);
        GameSession Make(LoopbackLink link) => new(link, speech, new WorldAudio(sounds, new RecordingAudioBackend(), new MixerBank()), new Screens(speech));
        void Send(LoopbackLink link, string act, params (string, object?)[] args) => link.SendPacket(Packets.Make(act, args), Protocol.ChannelEvent);
        string? savedFile;
        byte[] originalRecord;
        (int X, int Y, int Z, int Direction) before;
        using (var old = new GameServer())
        {
            check(old.Load(map, items, npcs, players, key, fixture).Ok && !old.Items.HasAtTile("crafting_book", 6, 5, 0),
                "offline restart: exact build 3 fixture boots without a crafting book");
            var link = new LoopbackLink(old);
            using var initial = Make(link);
            if (!initial.Authenticate(creds, true)) { check(false, "offline restart: build 3 fixture account registers"); return; }
            var player = old.AllPlayers().Single();
            player.Carrying.Add("wood", 2);
            player.Carrying.Add("sack");
            Send(link, Protocol.TakeOut, ("item", "sack"), ("hand", "right"));
            Send(link, Protocol.Turn, ("degrees", 90));
            Send(link, Protocol.Move, ("forward", 1), ("tap", true)); link.Pump(55);
            before = (player.X, player.Y, player.Z, player.Facing);
            check(before.X == 7 && before.Direction == 90 && player.RightHand == "sack", "offline restart: build 3 fixture saved a walked position, turn and held object");
            link.Close();
            savedFile = Directory.GetFiles(players, "*.plinfo").SingleOrDefault();
            if (savedFile is null) { check(false, "offline restart: encrypted account file was saved"); return; }
            originalRecord = File.ReadAllBytes(savedFile);
            check(originalRecord.Length > 0, "offline restart: account written to disk before upgrade");
        }

        byte[] originalMap = File.ReadAllBytes(map);
        bool failedOpen = false;
        try { StockWorldUpgrade.AddCraftingBook(fixture, _ => throw new IOException("test asset interrupted")); }
        catch (IOException) { failedOpen = true; }
        check(failedOpen && File.ReadAllBytes(map).SequenceEqual(originalMap) && File.ReadAllBytes(savedFile).SequenceEqual(originalRecord),
            "offline restart: missing asset fails before mutating map or account");
        check(StockWorldUpgrade.AddCraftingBook(fixture, n => File.OpenRead(Path.Combine("server", n))) &&
            File.ReadAllBytes(savedFile).SequenceEqual(originalRecord), "offline restart: successful retry uses the stock upgrade but never rewrites the account");
        using (var newer = new GameServer())
        {
            check(newer.Load(map, items, npcs, players, key, fixture).Ok, "offline restart: upgraded server fully reloads map and recipes");
            var link = new LoopbackLink(newer);
            using var continued = Make(link);
            if (!continued.Authenticate(creds, false)) { check(false, "offline restart: existing player signs in after upgrade"); return; }
            var player = newer.AllPlayers().Single();
            check((player.X, player.Y, player.Z, player.Facing) == before && player.RightHand == "sack" && player.Carrying.CountOf("wood") == 2,
                "offline restart: existing player retains position, facing, hand and bag after a cold world reload");
            Send(link, Protocol.Hand, ("hand", "right"));
            Send(link, Protocol.Turn, ("degrees", -90));
            Send(link, Protocol.Move, ("strafe", -1), ("tap", true)); link.Pump(55);
            Send(link, Protocol.Use);
            string[] transcript = link.DrainIncoming().ToArray();
            check(player.X == 6 && transcript.Count(line => line.Contains("\"action\":\"recipe_read\"")) == 1 &&
                transcript.Any(line => line.Contains("Containers")), "offline restart: returning to the original bedroom reaches the newly installed book and categories");
            link.Close();
        }
        check(!StockWorldUpgrade.AddCraftingBook(fixture, _ => throw new InvalidOperationException("already upgraded")),
            "offline restart: later loads don't reapply the migration or need the asset");
    }

    private static void CopyTree(string source, string destination, string? except = null)
    {
        Directory.CreateDirectory(destination);
        foreach (string path in Directory.GetFiles(source))
            if (Path.GetFileName(path) != except) File.Copy(path, Path.Combine(destination, Path.GetFileName(path)));
    }
}
