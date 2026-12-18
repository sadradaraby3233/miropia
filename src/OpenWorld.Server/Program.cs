using OpenWorld.Engine.Timing;
using OpenWorld.Server;
using OpenWorld.Shared;

// OpenWorld server — authoritative, encrypted, UDP.
// Usage: OpenWorld.Server [port] [serverDir]
// The account encryption key comes from the environment
// (OPENWORLD_DATA_KEY), never from a committed file.

string serverDir = args.Length > 1 ? args[1] : "server";
ushort port = args.Length > 0 && ushort.TryParse(args[0], out ushort p) ? p : (ushort)37337;
string accountKey = Environment.GetEnvironmentVariable("OPENWORLD_DATA_KEY") ?? "";
if (accountKey.Length == 0)
{
    // Legacy transition (Phase 5): the old loose key file is honoured
    // once so existing accounts open, with a loud warning. It is
    // retired at the Phase 7 cut-over; new deployments set the env var.
    string legacyKeyPath = new[] { "datakey.txt", "../datakey.txt" }.FirstOrDefault(File.Exists) ?? "";
    if (legacyKeyPath.Length > 0)
    {
        accountKey = File.ReadAllText(legacyKeyPath).Trim();
        Console.Error.WriteLine("WARNING: using the legacy datakey.txt. Rotate at cut-over (OpenWorld.Packer rekey-players) and set OPENWORLD_DATA_KEY.");
    }
}
if (accountKey.Length == 0)
{
    Console.Error.WriteLine("OPENWORLD_DATA_KEY is not set; account files cannot be read or written. Set it to the server's secret key.");
    return 1;
}

string FindUp(string relative)
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    for (int i = 0; i < 8 && dir is not null; i++, dir = dir.Parent)
    {
        string candidate = Path.Combine(dir.FullName, relative);
        if (File.Exists(candidate) || Directory.Exists(candidate)) return candidate;
    }
    return relative;
}

using var game = new GameServer();
var result = game.Load(
    FindUp(Path.Combine(serverDir, "map", "starting.map")),
    FindUp(Path.Combine(serverDir, "items")),
    FindUp(Path.Combine(serverDir, "npcs")),
    FindUp(Path.Combine(serverDir, "players")),
    accountKey,
    FindUp(serverDir));
foreach (string problem in result.Problems) Console.Error.WriteLine("map problem: " + problem);
foreach (string line in game.Log) Console.WriteLine(line);

using var host = new LiteNetSecureServer(game, port);
Console.WriteLine($"{GameBrand.Title} Server listening on UDP {host.Port} (encrypted, ECDH + AES-256-GCM). Ctrl+C to stop.");

var clock = TickClock.FromStopwatch();
bool stopping = false;
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stopping = true; };
while (!stopping)
{
    host.PollEvents(5);
    int ticks = clock.Advance();
    if (ticks > 0)
    {
        game.Poll(ticks);
        host.FlushAll();
    }
    if (ticks == 0) Thread.Sleep(1);
}
int saveFailures = 0;
foreach (var player in game.AllPlayers()) if (!game.Persist(player)) saveFailures++;
if (saveFailures > 0)
{
    Console.Error.WriteLine($"Server stopped; {saveFailures} player account(s) could not be saved. The previous files were kept.");
    return 1;
}
Console.WriteLine("Server stopped; all players saved.");
return 0;
