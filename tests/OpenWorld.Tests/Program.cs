using System.Security.Cryptography;
using System.Text.Json;
using OpenWorld.Engine.Audio;
using OpenWorld.Backends;
using OpenWorld.Engine.Input;
using OpenWorld.Engine.Menus;
using OpenWorld.Engine.Security;
using OpenWorld.Engine.Timing;
using OpenWorld.Engine.Storage;
using OpenWorld.Engine.World;
using OpenWorld.Shared;
using OpenWorld.Server;
using OpenWorld.Client;
using OpenWorld.Engine.Forms;
using OpenWorld.Physics;
using OpenWorld.AndroidApp;

// Dependency-free test runner (xUnit arrives with the Phase 2 SDK restore
// in CI; this keeps `dotnet run` self-verifying anywhere). Exit code = failures.
int failures = 0;
void Check(bool ok, string name)
{
    Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
    if (!ok) failures++;
}
void Eq<T>(T want, T got, string name) => Check(EqualityComparer<T>.Default.Equals(want, got), $"{name} (want {want}, got {got})");

// Keep existing desktop key semantics while allowing a non-console host.
var desktopArrow = ConsoleDesktopInput.Map(new ConsoleKeyInfo('\0', ConsoleKey.DownArrow, false, false, false));
Check(desktopArrow.Key == GameKey.Down && desktopArrow.ShortcutKey == GameKey.Down,
    "desktop host input: arrow commands are unchanged");
var desktopControl = ConsoleDesktopInput.Map(new ConsoleKeyInfo('\x01', ConsoleKey.A, false, false, true));
Check(desktopControl.Key == GameKey.None && desktopControl.ShortcutKey == GameKey.A && desktopControl.Control,
    "desktop host input: modified letters still reach gameplay shortcuts without becoming form text");
var desktopChar = ConsoleDesktopInput.Map(new ConsoleKeyInfo('Ê', ConsoleKey.E, true, false, false));
Check(desktopChar.Typed == 'Ê' && desktopChar.Shift,
    "desktop host input: typed characters and modifiers survive host mapping");

Check(SdlDesktopInput.MapKeyDown((1 << 30) | 81, 0xc0) is { Key: GameKey.Down, Control: true },
    "SDL desktop input: navigation and modifier commands map to game input");
Check(SdlDesktopInput.MapKeyDown('a', 3) is null && SdlDesktopInput.MapText('A', 3) is { Key: GameKey.A, Typed: 'A', Shift: true },
    "SDL desktop input: SDL text events alone supply printable input");
Check(SdlDesktopInput.MapKeyDown('z', 0x40) is { ShortcutKey: GameKey.Z, Control: true, Typed: '\0' },
    "SDL desktop input: control shortcuts carry a logical key but don't insert text");
Check(SdlDesktopInput.MapKeyDown('e', 0x240) is null && SdlDesktopInput.MapText('é', 0x240) is { Typed: 'é' } && SdlDesktopInput.MapText('z', 0x40) is null,
    "SDL desktop input: AltGr and accented text do not become extra shortcuts");
Check(SdlDesktopInput.MapText('2') is { Key: GameKey.D2 } && SdlDesktopInput.MapText(' ') is { Key: GameKey.Space },
    "SDL desktop input: digit and space text events keep gameplay bindings");

var touchSpeechSink = new RecordingSpeechSink();
var touchSpeech = new SpeechOutput(touchSpeechSink);
var sdlForm = new AudioForm(touchSpeech);
var sdlBoardTest = new SdlTouchBoard(sdlForm.AddEdit("Name"), touchSpeech, null);
sdlBoardTest.Pointer(0, 1, true, 20, 120, 720, 548);
sdlBoardTest.Pointer(1, 1, true, 80, 120, 720, 548);
Check(sdlBoardTest.Result?.Text == "", "SDL touch board: a contact can explore without inserting text");
sdlBoardTest.Pointer(2, 1, true, 80, 120, 720, 548);
Check(sdlBoardTest.Result?.Text == "2", "SDL touch board: release commits only the final key");
sdlBoardTest.Pointer(0, 1, true, 20, 120, 720, 548);
sdlBoardTest.Pointer(0, 2, true, 80, 120, 720, 548);
sdlBoardTest.Pointer(2, 1, true, 20, 120, 720, 548);
sdlBoardTest.Pointer(2, 2, true, 80, 120, 720, 548);
Check(sdlBoardTest.Result?.Text == "2", "SDL touch board: overlapping contacts do not type anything");
sdlBoardTest.Pointer(0, 3, true, 20, 120, 720, 548);
sdlBoardTest.CancelContacts();
sdlBoardTest.Pointer(2, 3, true, 20, 120, 720, 548);
Check(sdlBoardTest.Result?.Text == "2", "SDL touch board: focus loss cancels any incomplete contact");
var sdlProtectedBoard = new SdlTouchBoard(sdlForm.AddEdit("Password", masked: true), touchSpeech, null);
sdlProtectedBoard.Key(SdlDesktopInput.MapText('x')!.Value);
Check(touchSpeech.HistoryNewestFirst().FirstOrDefault() == "star", "SDL touch board: physical protected input speaks a mask, not the character");
sdlProtectedBoard.Key(SdlDesktopInput.MapKeyDown(27, 0)!.Value);
Check(sdlProtectedBoard.Done && sdlProtectedBoard.Result is null, "SDL touch board: Escape discards the edit buffer");

// Desktop announcements have one route by default, so a screen reader that
// reads terminal updates does not get a second copy of the same event.
var primaryDesktopSpeech = new TrackingSpeechSink();
var consoleDesktopSpeech = new TrackingSpeechSink();
var routedMenuSpeech = DesktopSpeechRouting.Select([], () => primaryDesktopSpeech, consoleDesktopSpeech);
var platformMenu = new OpenWorld.Engine.Menus.Menu(new SpeechOutput(routedMenuSpeech), new InputModeStack());
platformMenu.Add("First", "first"); platformMenu.Add("Second", "second"); platformMenu.MoveNext();
Check(primaryDesktopSpeech.Spoken.Count == 1 && consoleDesktopSpeech.Spoken.Count == 0,
    "desktop speech: one menu move speaks once without a console copy");
Check(ReferenceEquals(consoleDesktopSpeech, DesktopSpeechRouting.Select(["--text"],
    () => throw new InvalidOperationException("text mode must not load speech"), consoleDesktopSpeech)),
    "desktop speech: --text uses only the terminal and does not initialize a reader");
Check(ReferenceEquals(consoleDesktopSpeech, DesktopSpeechRouting.Select([], () => new RecordingSpeechSink(), consoleDesktopSpeech)),
    "desktop speech: no speech backend falls back to visible terminal output");
var mirroredSpeech = DesktopSpeechRouting.Select(["--speech-and-text"], () => primaryDesktopSpeech, consoleDesktopSpeech);
mirroredSpeech.Speak("Mirror this", interrupt: false);
Check(primaryDesktopSpeech.Spoken.LastOrDefault() == "Mirror this" && consoleDesktopSpeech.Spoken.SequenceEqual(["Mirror this"]),
    "desktop speech: simultaneous output remains opt-in");

// Android world touch recognition, separate from the menu's two-finger volume.
var worldTouch = new WorldTouchGesture(swipe: 42, slop: 8, longPress: 500);
WorldTouchAction WorldSingle(float x, float y, long time)
{
    worldTouch.Begin(0, 0, 0);
    return worldTouch.Finish(x, y, time);
}
WorldTouchAction WorldPair(float ax, float ay, float bx, float by)
{
    worldTouch.Begin(100, 200, 0);
    worldTouch.AddFinger(2, 100, 200, 150, 210);
    worldTouch.LiftOne(100 + ax, 200 + ay, 150 + bx, 210 + by);
    return worldTouch.Finish(150 + bx, 210 + by, 270);
}
Eq(WorldTouchAction.Forward, WorldSingle(2, -80, 200), "world touch: one finger up still moves");
Eq(WorldTouchAction.StepRight, WorldSingle(80, 2, 200), "world touch: one finger right steps right");
Eq(WorldTouchAction.StepLeft, WorldSingle(-65, 0, 200), "world touch: one finger left steps left");
Eq(WorldTouchAction.Back, WorldSingle(0, 65, 200), "world touch: one finger down steps back");
Eq(WorldTouchAction.TurnLeft, WorldPair(-75, 2, -85, -1), "world touch: two left swipes turn left");
Eq(WorldTouchAction.TurnRight, WorldPair(75, 2, 85, -1), "world touch: two right swipes turn right");
Eq(WorldTouchAction.Inventory, WorldPair(6, 2, 8, -1), "world touch: two finger tap opens inventory");
Eq(WorldTouchAction.Tap, WorldSingle(3, -2, 100), "world touch: short contact maps through the tap recognizer");
Eq(WorldTouchAction.Actions, WorldSingle(3, -2, 550), "world touch: hold still opens Actions");
Eq(WorldTouchAction.Jump, WorldPair(8, -55, -8, -60), "world touch: two vertical fingers up jump");
Eq(WorldTouchAction.None, worldTouch.Finish(142, 150, 315), "world touch: jump does not fire twice");
Eq(WorldTouchAction.None, WorldPair(4, 60, 0, 55), "world touch: released down swipe without held move does not jump or step");
Eq(WorldTouchAction.None, WorldPair(0, -75, 2, -25), "world touch: one stationary finger cannot jump");
Eq(WorldTouchAction.None, WorldPair(75, -70, 0, -70), "world touch: reject a diagonal pair");
Eq(WorldTouchAction.None, WorldPair(0, -85, 0, 85), "world touch: reject opposite swipes");
worldTouch.Begin(100, 200, 0);
worldTouch.AddFinger(2, 100, 200, 150, 210);
worldTouch.LiftOne(100, 140, 150, 150);
worldTouch.AddFinger(2, 150, 150, 200, 180);
Eq(WorldTouchAction.None, worldTouch.Finish(150, 145, 320), "world touch: replacing a finger cancels the jump");
worldTouch.Begin(100, 200, 0);
worldTouch.AddFinger(2, 100, 200, 150, 210);
worldTouch.AddFinger(3, 100, 200, 150, 210);
Eq(WorldTouchAction.None, worldTouch.Finish(100, 120, 260), "world touch: three fingers never fall back to movement");
worldTouch.Begin(100, 200, 0);
worldTouch.AddFinger(2, 100, 200, 150, 210);
worldTouch.LiftOne(100, 140, 150, 150);
worldTouch.Cancel();
Eq(WorldTouchAction.None, worldTouch.Finish(150, 145, 350), "world touch: cancellation clears a pending jump");

worldTouch.Begin(100, 200, 0);
worldTouch.AddFinger(2, 100, 200, 150, 210);
Eq(WorldTouchAction.None, worldTouch.MovePair(102, 259, 150, 234), "world touch: both fingers must travel down");
Eq(WorldTouchAction.DuckStart, worldTouch.MovePair(102, 259, 150, 280), "world touch: duck begins before fingers release");
Eq(WorldTouchAction.None, worldTouch.MovePair(103, 265, 152, 285), "world touch: duck is not reannounced during hold");
Eq(WorldTouchAction.DuckEnd, worldTouch.LiftOne(102, 255, 150, 273), "world touch: lifting one finger ends two-finger hold");
Eq(WorldTouchAction.None, worldTouch.Finish(102, 250, 777), "world touch: final release does not reannounce or step");
worldTouch.Begin(100, 200, 0);
worldTouch.AddFinger(2, 100, 200, 150, 210);
worldTouch.MovePair(102, 259, 150, 280);
Eq(WorldTouchAction.DuckEnd, worldTouch.Cancel(), "world touch: a cancelled hold unducks once");
Eq(WorldTouchAction.None, worldTouch.Cancel(), "world touch: cancelled hold has no second release");
worldTouch.Begin(100, 200, 0);
worldTouch.AddFinger(2, 100, 200, 150, 210);
worldTouch.MovePair(120, 201, 171, 211);
worldTouch.LiftOne(100, 200, 150, 210, 150);
Eq(WorldTouchAction.None, worldTouch.Finish(150, 210, 155), "world touch: a returned pair swipe never becomes an inventory tap");
worldTouch.Begin(100, 200, 0);
worldTouch.AddFinger(2, 100, 200, 150, 210);
worldTouch.LiftOne(100, 200, 150, 210, 120);
Eq(WorldTouchAction.None, worldTouch.Finish(150, 210, 530), "world touch: a long pair contact is not an inventory tap");
worldTouch.Begin(100, 200, 0);
worldTouch.MoveSingle(130, 200);
Eq(WorldTouchAction.None, worldTouch.Finish(100, 200, 550), "world touch: wandering drag cannot become a hold-for-Actions");
Eq(GameKey.D1, WorldTapGesture.SingleAt(23, 40, 360, 600), "world tap zones: top left reads left hand");
Eq(GameKey.D2, WorldTapGesture.SingleAt(330, 40, 360, 600), "world tap zones: top right reads right hand");
Eq(GameKey.D3, WorldTapGesture.SingleAt(170, 40, 360, 600), "world tap zones: top center reads both hands");
Eq(GameKey.Space, WorldTapGesture.SingleAt(170, 290, 360, 600), "world tap zones: center is Space");
var taps = new WorldTapGesture(400, 35);
taps.Begin(180, 300, 5);
Eq(GameKey.None, taps.Tap(180, 300, 30, 360, 600), "world tap: defer single until double-tap window expires");
Eq(GameKey.Space, taps.CompleteSingle(), "world tap: emit lone center tap exactly once");
Eq(GameKey.None, taps.CompleteSingle(), "world tap: no stale repeat");
taps.Begin(180, 300, 100);
taps.Tap(180, 300, 130, 360, 600);
taps.Begin(182, 298, 270);
Eq(GameKey.G, taps.Tap(182, 298, 300, 360, 600), "world tap: double-tap picks up through desktop-independent G binding");
Eq(GameKey.None, taps.CompleteSingle(), "world tap: pickup cannot also use");
taps.Begin(180, 20, 400);
taps.Tap(180, 20, 430, 360, 600);
taps.Begin(182, 21, 550);
taps.Cancel();
Eq(GameKey.None, taps.CompleteSingle(), "world tap: pair, drag or lost focus can cancel pending hand speech");
Eq(MenuGesture.EquipLeft, MenuGestureMapping.Horizontal(true, true), "inventory touch: swipe left equips left hand");
Eq(MenuGesture.EquipRight, MenuGestureMapping.Horizontal(true, false), "inventory touch: swipe right equips right hand");
Eq(MenuGesture.First, MenuGestureMapping.PairVertical(true, true), "inventory touch: two fingers up go to first item");
Eq(MenuGesture.Last, MenuGestureMapping.PairVertical(true, false), "inventory touch: two fingers down go to last item");
Eq(MenuGesture.Back, MenuGestureMapping.DoubleTap(true), "inventory touch: double-tap closes rather than picking an item");
Eq(MenuGesture.First, MenuGestureMapping.Horizontal(false, true), "normal menu: one-finger left still goes to first item");
Eq(MenuGesture.Quieter, MenuGestureMapping.PairVertical(false, false), "normal menu: two-finger down still reduces volume");
Eq(MenuGesture.Select, MenuGestureMapping.DoubleTap(false), "normal menu: double-tap still selects");
var directions = new[] { "north", "northeast", "east", "southeast", "south", "southwest", "west", "northwest" };
for (int i = 0; i < directions.Length; i++) Eq(directions[i], Compass.Direction(i * 45), "turn compass: " + directions[i]);
Eq("northwest", Compass.Direction(-45), "turn compass: left wraps from north");
Eq("north", Compass.Direction(360), "turn compass: right wraps to north");

// The Android lifecycle and Windows polling must finish every duck the game saw,
// even when a foreground switch discards queued gestures or opens a modal.
var duckStart = new ClientInput(GameKey.None, WorldControl: WorldControl.DuckStart);
var duckEnd = new ClientInput(GameKey.None, WorldControl: WorldControl.DuckEnd);
var worldBuffer = new WorldInputBuffer(2);
worldBuffer.Add(duckStart);
Check(worldBuffer.TryRead(out var startDuck) && startDuck == duckStart, "world input: duck reaches session");
worldBuffer.Add(new(GameKey.Up)); worldBuffer.Add(new(GameKey.Right)); worldBuffer.Add(duckEnd);
Check(worldBuffer.TryRead(out var keepUp) && keepUp.Key == GameKey.Up &&
    worldBuffer.TryRead(out var keepRight) && keepRight.Key == GameKey.Right &&
    worldBuffer.TryRead(out var cappedDuckEnd) && cappedDuckEnd == duckEnd, "world input: full queue never drops ordered release");
foreach (var reason in Enum.GetValues<WorldInputBuffer.Pause>())
{
    var buffered = new WorldInputBuffer();
    buffered.Add(duckStart); buffered.TryRead(out _); buffered.Add(new(GameKey.Up)); buffered.Add(duckEnd);
    int previousEpoch = buffered.Epoch;
    buffered.SetPaused(reason, true); buffered.SetPaused(reason, true);
    buffered.Add(new(GameKey.Right)); buffered.Add(duckEnd);
    Check(buffered.Epoch == previousEpoch + 1 && buffered.ReleaseInterruptedDuck() && !buffered.TryRead(out _),
        $"world input: {reason} cancels stale movement and releases while the world is paused");
    buffered.SetPaused(reason, false); buffered.Add(duckEnd); buffered.Add(duckStart);
    Check(buffered.TryRead(out var resumed) && resumed == duckStart && !buffered.TryRead(out _),
        $"world input: {reason} resume requires a new gesture and doesn't repeat release");
}
var blockedQueue = new WorldInputBuffer();
blockedQueue.Add(duckStart);
blockedQueue.SetPaused(WorldInputBuffer.Pause.Background, true);
blockedQueue.SetPaused(WorldInputBuffer.Pause.Modal, true);
blockedQueue.SetPaused(WorldInputBuffer.Pause.Background, false);
blockedQueue.Add(duckStart);
Check(!blockedQueue.TryRead(out _), "world input: clearing an unread press has no false release and one remaining block still blocks");
blockedQueue.SetPaused(WorldInputBuffer.Pause.Modal, false);
blockedQueue.Add(duckStart); blockedQueue.TryRead(out _); blockedQueue.SetPaused(WorldInputBuffer.Pause.Modal, true);
blockedQueue.SetPaused(WorldInputBuffer.Pause.Modal, false);
blockedQueue.Add(duckStart);
Check(blockedQueue.TryRead(out var interruptedRelease) && interruptedRelease == duckEnd &&
    blockedQueue.TryRead(out var nextDuck) && nextDuck == duckStart, "world input: queued synthetic release precedes a new duck after interruption");
var winDuck = new WindowsDuckChord();
Check(!winDuck.Begin(false, 23) && !winDuck.Begin(true, 0) && winDuck.Begin(true, 23) && !winDuck.Begin(true, 23),
    "Windows duck: focused exact chord begins once, without a repeat");
Check(!winDuck.ReleaseIfNeeded(true, 23) && winDuck.ReleaseIfNeeded(false, 23) && !winDuck.ReleaseIfNeeded(false, 23),
    "Windows duck: releasing either key ends it once");
Check(winDuck.Begin(true, 23) && winDuck.ReleaseIfNeeded(true, 24) && !winDuck.IsHeld,
    "Windows duck: losing the foreground releases it even with both keys still down");

// --- TickClock: absolute-target math must not drift, stalls are capped ---
long now = 0;
var tick = new TickClock(() => now);
now = 16_666; Eq(0, tick.Advance(), "tick: no tick before 16.667ms");
now = 16_667; Eq(1, tick.Advance(), "tick: first tick at 16.667ms");
now = 1_000_000; Eq(5, tick.Advance(), "tick: stall capped at MaxCatchUp");
Check(tick.Stalled, "tick: stall flagged");
Eq(60L, tick.TickCount, "tick: backlog skipped, count at 60 after 1s");
const long nsPerSecond = 1_000_000_000;
const long oneDaySeconds = 86_400;
Eq(86_400_000_017L, TickClock.ToMicroseconds(oneDaySeconds * nsPerSecond + 17_001, nsPerSecond),
   "tick: one full day on a nanosecond clock converts without integer overflow");
now = TickClock.ToMicroseconds(oneDaySeconds * nsPerSecond, nsPerSecond);
Eq(5, tick.Advance(), "tick: a long pause is still capped after one day");
now += 16_667;
Eq(1, tick.Advance(), "tick: simulation keeps advancing after one day");

// --- WorldMath / Entity  ---
Eq(90.0, WorldMath.NearestMultiple(97.0, 45.0), "math: nearest multiple");
Eq(-90.0, WorldMath.AngleDifference(0.0, 270.0), "math: angle difference wraps");
Eq(5, WorldMath.DistanceBetween(0, 0, 3, 4), "math: 3-4-5 distance");
var e = new Entity { Kind = "item", X = 1, Y = 1 };
Check(e.Within(1, 2, 1) && !e.Within(3, 3, 1), "entity: within uses squared distance");

// --- Speech priority  ---
var sink = new RecordingSpeechSink();
var speech = new SpeechOutput(sink);
sink.IsSpeaking = true;
Check(!speech.Say("zone name", SpeechPriority.Ambient), "speech: ambient dropped while speaking");
Check(speech.Say("you are hurt", SpeechPriority.Critical), "speech: critical interrupts");
sink.IsSpeaking = false;
speech.Verbosity = Verbosity.Terse;
Check(!speech.Say("verbose detail", SpeechPriority.Response, Verbosity.Verbose), "speech: verbosity gate");
Eq(1, sink.Spoken.Count, "speech: only the critical line was spoken");

// --- Menu  ---
var input = new InputModeStack();
var menu = new Menu(speech, input);
menu.Reset("Main menu");
menu.Add("Play", "play"); menu.Add("Options", "options"); menu.Add("Exit", "exit");
Eq("play", menu.SelectedId, "menu: first item focused on open");
int utterances = sink.Spoken.Count;
menu.AnnounceIntro();
Check(sink.Spoken.Count == utterances + 1 && sink.Spoken[^1] == "Main menu. Play",
      "menu: the opening title and focused choice are spoken in one utterance");
speech.SayMenuOpening("Shop closed. Opens at 8:00.", "Give Tomas something");
Eq("Shop closed. Opens at 8:00. Give Tomas something", sink.Spoken[^1],
   "menu: useful context keeps its punctuation and is not interrupted by the choice");
menu.MovePrevious(); Eq("exit", menu.SelectedId, "menu: wraps to last");
menu.MoveNext(); Eq("play", menu.SelectedId, "menu: wraps to first");
Check(menu.JumpToLetter('o') && menu.SelectedId == "options", "menu: first-letter jump");
Check(WorldHelp.Topics.Count > 1 && WorldHelp.Topics.All(topic => topic.Topic.Length > 0 && topic.Text.Length < 420),
      "help: current controls are split into short named topics for speech");
Check(WorldHelp.Topics[0].Text.Contains("Left and Right turn", StringComparison.Ordinal) &&
      !WorldHelp.Topics.Any(topic => topic.Text.Contains("Q and E turn", StringComparison.Ordinal)),
      "help: movement instructions match the current arrow keys");
input.Push(InputMode.Menu); Check(input.Owns(InputMode.Menu), "input: menu owns keyboard");
input.Reset(); Check(input.Owns(InputMode.World), "input: reset returns ownership to world");

// --- SoundLibrary variants  ---
string tmp = Path.Combine(Path.GetTempPath(), "ow_tests_" + Guid.NewGuid().ToString("N"));

// Upgrade the byte-for-byte Android build 3 fixture, not a newly extracted map.
string oldFixture = Path.Combine("tests", "OpenWorld.Tests", "Fixtures", "OfflineWorld3");
string upgradeRoot = Path.Combine(tmp, "offline-upgrade");
string customRoot = Path.Combine(tmp, "offline-custom");
string conflictRoot = Path.Combine(tmp, "offline-item-conflict");
void CopyUpgradeFixture(string root)
{
    foreach (string source in Directory.EnumerateFiles(oldFixture, "*", SearchOption.AllDirectories).Where(f => !Path.GetFileName(f).StartsWith('.')))
    {
        string target = Path.Combine(root, Path.GetRelativePath(oldFixture, source));
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(source, target);
    }
}
Stream OpenUpgradeAsset(string name) => File.OpenRead(Path.Combine("server", name));
CopyUpgradeFixture(upgradeRoot);
string retainedSave = Path.Combine(upgradeRoot, "players", "saved-game.plinfo");
Directory.CreateDirectory(Path.GetDirectoryName(retainedSave)!);
byte[] savedBytes = [4, 55, 10, 33, 2, 85]; File.WriteAllBytes(retainedSave, savedBytes);
string editedRecipe = Path.Combine(upgradeRoot, "recipes", "leg_brace.json");
File.AppendAllText(editedRecipe, "\r\n"); byte[] beforeEdit = File.ReadAllBytes(editedRecipe);
Check(StockWorldUpgrade.AddCraftingBook(upgradeRoot, OpenUpgradeAsset), "offline upgrade: recognises the exact delivered world and adds the book");
string upgradedMap = Path.Combine(upgradeRoot, "map", "starting.map");
Check(File.ReadAllBytes(upgradedMap).SequenceEqual(File.ReadAllBytes(Path.Combine("server", "map", "starting.map"))) &&
    File.Exists(Path.Combine(upgradeRoot, "items", "crafting_book.json")), "offline upgrade: fresh and upgraded stock maps place the same book");
Check(File.ReadAllBytes(retainedSave).SequenceEqual(savedBytes) && File.ReadAllBytes(editedRecipe).SequenceEqual(beforeEdit),
    "offline upgrade: saves and modified recipes are untouched");
Check(File.ReadAllText(Path.Combine(upgradeRoot, "recipes", "pot.json")).Contains("\"category\": \"Containers\""),
    "offline upgrade: known stock recipes receive their book categories");
Check(!StockWorldUpgrade.AddCraftingBook(upgradeRoot, OpenUpgradeAsset) &&
    File.ReadLines(upgradedMap).Count(line => line.StartsWith("item crafting_book")) == 1,
    "offline upgrade: a second startup cannot put down another book");
CopyUpgradeFixture(customRoot);
string editedMap = Path.Combine(customRoot, "map", "starting.map");
File.AppendAllText(editedMap, "\n# player map change\n"); byte[] editedMapBytes = File.ReadAllBytes(editedMap);
Check(!StockWorldUpgrade.AddCraftingBook(customRoot, OpenUpgradeAsset) && File.ReadAllBytes(editedMap).SequenceEqual(editedMapBytes) &&
    !File.Exists(Path.Combine(customRoot, "items", "crafting_book.json")), "offline upgrade: custom worlds are not changed");
CopyUpgradeFixture(conflictRoot);
string conflictItem = Path.Combine(conflictRoot, "items", "crafting_book.json");
Directory.CreateDirectory(Path.GetDirectoryName(conflictItem)!);
File.WriteAllText(conflictItem, "{\"name\":\"crafting_book\",\"description\":\"Custom\"}");
Check(!StockWorldUpgrade.AddCraftingBook(conflictRoot, OpenUpgradeAsset) && File.ReadAllText(conflictItem).Contains("Custom") &&
    !File.ReadAllText(Path.Combine(conflictRoot, "map", "starting.map")).Contains("item crafting_book"),
    "offline upgrade: a user item with the same name is never overwritten or placed automatically");

Directory.CreateDirectory(Path.Combine(tmp, "tiles", "carpet"));
Directory.CreateDirectory(Path.Combine(tmp, "doors"));
Directory.CreateDirectory(Path.Combine(tmp, "ambiences"));
File.WriteAllText(Path.Combine(tmp, "ambiences", "roomtone3.ogg"), "x");
File.WriteAllText(Path.Combine(tmp, "ambiences", "roomtone4.ogg"), "x");
for (int i = 1; i <= 3; i++) File.WriteAllText(Path.Combine(tmp, "tiles", "carpet", i + ".ogg"), "x");
File.WriteAllText(Path.Combine(tmp, "doors", "dooropen1.ogg"), "x");
File.WriteAllText(Path.Combine(tmp, "doors", "dooropen2.ogg"), "x");
var lib = new SoundLibrary(new Random(42));
lib.Scan(tmp);
Eq(3, lib.VariantCount("tiles/carpet"), "sounds: digit-only files group into the directory set");
Eq(1, lib.VariantCount("doors/dooropen1"), "sounds: doors are their own logical names");
Check(lib.Resolve("tiles/carpet").Length > 0 && lib.Resolve("nope") == "", "sounds: resolve / missing");
var realLib = new SoundLibrary();
realLib.Scan(Path.Combine("client", "sounds"));
Check(realLib.Resolve("items/drop/ball").EndsWith("ball.ogg", StringComparison.Ordinal), "sounds: the approved football impact resolves");
Eq(MixerCategory.Ambience, MixerBank.Route("ambiences/wind1"), "mixers: category from logical name");
Check(lib.Has("ambiences/roomtone3") && lib.Resolve("ambiences/roomtone3") == "ambiences/roomtone3.ogg",
      "sounds: exact room tone resolves to the named asset");
Eq(2, lib.VariantCount("ambiences/roomtone"), "sounds: authors can still request all room tone variants as a group");
Eq("tiles/carpet/2.ogg", lib.Resolve("tiles/carpet/2"), "sounds: exact digit-only variant resolves by path");
var packedFixture = new SoundLibrary();
packedFixture.AddPackEntry("ambiences/wind2.ogg");
Eq("pack:ambiences/wind2.ogg", packedFixture.Resolve("ambiences/wind2"), "sounds: packed entries have the same aliases");

// Learn the sounds uses the same library with no new assets or backend.
var learnLib = new SoundLibrary();
learnLib.Scan(Path.Combine("client", "sounds"));
var learnDevice = new RecordingAudioBackend();
var learnAudio = new WorldAudio(learnLib, learnDevice, new MixerBank());
var lessons = LearnSounds.Catalogue(learnAudio);
Check(lessons.Count == learnLib.Size, "learn sounds: every loaded logical cue is in the catalogue once");
Check(learnLib.Has("items/use/whistle") && learnLib.Resolve("items/use/whistle") == "items/use/whistle.ogg",
      "whistle: the live cue resolves to the shipped recording");

Check(lessons.Any(lesson => lesson.Cue == "tiles/carpet" && lesson.Label.Contains("Footsteps")) &&
      lessons.Any(lesson => lesson.Cue == "doors/dooropen1") &&
      lessons.Any(lesson => lesson.Cue == "walls/standard" && lesson.Label.Contains("person")) &&
      lessons.Any(lesson => lesson.Cue == "items/drop/ball" && lesson.Label.Contains("bounces")) &&
      lessons.Any(lesson => lesson.Cue == "player/bonebreak" && lesson.Label.Contains("fracture")),
      "learn sounds: descriptions cover footsteps, doors, people, the ball and injuries");
Check(LearnSounds.Catalogue(new WorldAudio(packedFixture, learnDevice, new MixerBank())).Single().Cue == "ambiences/wind",
      "learn sounds: packed libraries also group variants as one cue");
learnAudio.LoopHere("ui/playerbeacon");
var otherVoice = learnDevice.StartedSounds.Last().Voice;
using (var lessonPreview = new CuePreview(learnAudio))
{
    Check(lessonPreview.Play(lessons.Single(lesson => lesson.Cue == "items/drop/ball")), "learn sounds: a cue plays");
    var oldClip = learnDevice.StartedSounds.Last();
    Check(!oldClip.Loop && oldClip.Entry.EndsWith("items/drop/ball.ogg") && oldClip.Voice.Pan == 0,
          "learn sounds: preview is the existing game asset, once and centered");
    lessonPreview.Play(lessons.Single(lesson => lesson.Cue == "player/bonebreak"));
    Check(!oldClip.Voice.IsPlaying && learnDevice.StartedSounds.Last().Voice.IsPlaying,
          "learn sounds: playing the next preview stops the old one");
}
Check(!learnDevice.StartedSounds.Last().Voice.IsPlaying && otherVoice.IsPlaying,
      "learn sounds: leaving stops only the preview, not gameplay audio");
using (var silentPreview = new CuePreview(new WorldAudio(learnLib, new SilentAudioBackend(), new MixerBank())))
    Check(!silentPreview.Play(lessons[0]), "learn sounds: an unavailable audio device is reported without a crash");

Eq("ui/playerbeacon", GameSession.BeaconSound, "sounds: player beacon uses the shipped asset name");

// --- Spatializer: ahead is centred, a wall dulls before it quiets ---
var ahead = Spatializer.Compute(0, 4, 0, new ListenerPose(0, 0, 0, 0), blockage: 0);
Check(Math.Abs(ahead.Pan) < 0.001, "spatial: directly ahead pans centre");
var behindWall = Spatializer.Compute(0, 4, 0, new ListenerPose(0, 0, 0, 0), blockage: 1);
Check(behindWall.CutoffHz <= 301 && behindWall.GainDb < ahead.GainDb, "spatial: full blockage -> 300 Hz, quieter");

// --- Running audio services the device and drops only finished effects. ---
var audioDevice = new RecordingAudioBackend();
var worldAudio = new WorldAudio(lib, audioDevice, new MixerBank());
int endedSound = worldAudio.PlayHere("doors/dooropen1");
int liveLoop = worldAudio.LoopHere("tiles/carpet");
audioDevice.StartedSounds[0].Voice.Stop();
worldAudio.Pump();
Eq(1, audioDevice.Updates, "audio device: pump services backend once");
worldAudio.SetLoop(endedSound, -20);
Eq(0.0, audioDevice.StartedSounds[0].Voice.VolumeDb, "audio device: finished voice released from world registry");
Check(worldAudio.Playing(liveLoop), "audio device: pumping keeps live loops");

// Own sound must remain centered for its entire lifetime, including after
// the next server position/facing snapshot. World sources keep their place.
var ownCueOutput = new RecordingAudioBackend();
var ownCueWorld = new WorldAudio(lib, ownCueOutput, new MixerBank());
ownCueWorld.SetListener(4, 4, 0, 0);
ownCueWorld.PlayHere("tiles/carpet");
ownCueWorld.PlayAt("tiles/carpet", 4, 4, 0);
ownCueWorld.SetListener(5, 6, 0, 90);
var bodyCue = ownCueOutput.StartedSounds[0].Voice;
var tileCue = ownCueOutput.StartedSounds[1].Voice;
Check(bodyCue.Pan == 0 && bodyCue.GainDb == 0 && bodyCue.CutoffHz == Spatializer.MaxCutoffHz,
    "self sound: a footstep stays centered when the listener moves and turns");
Check(Math.Abs(tileCue.Pan) > 0.1 && tileCue.SourcePosition == (2.0, 2.0, 0.0),
    "self sound: a sound from someone else's tile stays positional");

// --- Map ambience arrives over the same game protocol online and offline. ---
var ambientBackend = new RecordingAudioBackend();
var ambientGame = new GameServer();
using (var ambientSession = new GameSession(new LoopbackLink(ambientGame), speech,
           new WorldAudio(lib, ambientBackend, new MixerBank()), new Screens(speech)))
{
    ambientSession.HandlePacket(Packets.Make(Protocol.World,
        ("ambiences", "bad,0,0,0,0,0,ambiences/roomtone4;4,2,0,4,0,1,ambiences/roomtone4;0,4,0,4,0,1,ambiences/roomtone3,-18")));
    Eq(0, ambientBackend.StartedSounds.Count, "map audio: wait for listener pose if world data arrives first");
    ambientSession.HandlePacket(Packets.Make(Protocol.Joined, ("x", 1), ("y", 2), ("z", 0)));
    var toneBed = ambientBackend.StartedSounds.Single();
    Check(toneBed.Loop && toneBed.Category == MixerCategory.Ambience && toneBed.Entry == "ambiences/roomtone3.ogg",
          "map audio: start only the valid ambience, using its exact named asset");
    Eq((0.5, 1.0, 0.0), toneBed.Voice.SourcePosition, "map audio: room tone surrounds listener inside the region");
    ambientSession.HandlePacket(Packets.Make(Protocol.State, ("x", 8), ("y", 2), ("z", 0)));
    Eq((2.0, 1.0, 0.0), toneBed.Voice.SourcePosition, "map audio: outside the box, the sound follows its edge");
    Check(toneBed.Voice.GainDb < 0 || toneBed.Voice.Pan < 0, "map audio: outside edge is spatially separate from the player");
}
Check(!ambientBackend.StartedSounds.Single().Voice.IsPlaying, "map audio: loops stop when leaving a session");

// --- Map-authored music loads from the real world packet and follows zones. ---
string musicDir = Path.Combine(tmp, "music-world");
Directory.CreateDirectory(musicDir);
string musicMap = Path.Combine(musicDir, "world.map");
File.WriteAllText(musicMap, """
    general concrete sound test
    bounds 20 20 4
    spawn 1 1 0 0
    music music/ground -5 100
    music_zone 0 0 2 2 0 1 music/ground -12 90
    music_zone 3 0 5 2 0 1 music/ground -3 110
    music_zone 6 0 8 2 0 1 music/other -7 100
    """);
var musicGame = new GameServer();
musicGame.Load(musicMap, Path.Combine(musicDir, "items"), Path.Combine(musicDir, "npcs"), Path.Combine(musicDir, "players"), "music-test-key", musicDir);
var musicLink = new LoopbackLink(musicGame);
var musicLib = new SoundLibrary();
musicLib.AddPackEntry("music/ground.ogg"); musicLib.AddPackEntry("music/other.ogg");
var musicMix = new MixerBank();
var musicBackend = new RecordingAudioBackend();
using (var musicSession = new GameSession(musicLink, speech, new WorldAudio(musicLib, musicBackend, musicMix), new Screens(speech)))
{
    Check(musicSession.Authenticate(new Credentials("music_test", "test-only-pass", "music@example.invalid", 1990, 1, 1), true),
          "world music: join a map with authored zones");
    var openingTrack = musicBackend.StartedSounds.Single();
    Check(openingTrack.Entry == "pack:music/ground.ogg" && openingTrack.Category == MixerCategory.Music && openingTrack.Loop &&
          openingTrack.Voice.PitchRatio == 0.9 && openingTrack.Voice.VolumeDb == -27,
          "world music: joining inside a zone uses that track, gain and pitch");
    openingTrack.Voice.PositionMilliseconds = 1234;
    musicSession.HandlePacket(Packets.Make(Protocol.State, ("x", 4), ("y", 1), ("facing", 180)));
    Check(musicBackend.StartedSounds.Count == 1 && openingTrack.Voice.VolumeDb == -18 && openingTrack.Voice.PitchRatio == 1.1 &&
          openingTrack.Voice.PositionMilliseconds == 1234 && openingTrack.Voice.Pan == 0,
          "world music: same-track zone updates gain and pitch without a restart or pan");
    musicMix.SetVolume(MixerCategory.Music, -25);
    musicSession.HandlePacket(Packets.Make(Protocol.State, ("x", 4), ("y", 1)));
    Check(openingTrack.Voice.VolumeDb == -28 && musicBackend.StartedSounds.Count == 1,
          "world music: volume preference applies independently of the map mix");
    musicSession.HandlePacket(Packets.Make(Protocol.State, ("x", 7), ("y", 1)));
    Check(!openingTrack.Voice.IsPlaying && musicBackend.StartedSounds.Last().Entry == "pack:music/other.ogg",
          "world music: a new track replaces rather than layers over its predecessor");
    musicSession.HandlePacket(Packets.Make(Protocol.State, ("x", 11), ("y", 1)));
    var resumed = musicBackend.StartedSounds.Last();
    Check(resumed.Entry == "pack:music/ground.ogg" && resumed.Voice.PositionMilliseconds == 1234 &&
          resumed.Voice.VolumeDb == -30 && resumed.Voice.PitchRatio == 1,
          "world music: default resumes its saved position after leaving a zone");
    musicSession.HandlePacket(Packets.Make(Protocol.World, ("music", "music/ground,NaN,100"),
        ("music_zones", "5,4,0,4,0,0,music/ground,0,100;0,12,0,5,0,4,music/other,0,nope")));
    Check(!musicBackend.StartedSounds.Any(sound => sound.Voice.IsPlaying),
          "world music: malformed gain, pitch and regions are skipped without a stuck track");
    musicSession.HandlePacket(Packets.Make(Protocol.World, ("music", "music/ground,-5,100")));
    Check(musicBackend.StartedSounds.Last().Voice.IsPlaying, "world music: a valid replacement world sound can start again");
}
Check(!musicBackend.StartedSounds.Any(sound => sound.Voice.IsPlaying), "world music: leave the session with no track playing");

var menusSpeechSink = new RecordingSpeechSink();
var gesturesMenu = new OpenWorld.Engine.Menus.Menu(new SpeechOutput(menusSpeechSink), new InputModeStack());
gesturesMenu.Add("First", "first"); gesturesMenu.Add("Middle", "middle"); gesturesMenu.Add("Last", "last");
gesturesMenu.MoveNext();
Eq("Middle", menusSpeechSink.Spoken.Last(), "touch menu: normal navigation speaks the option without a count");
gesturesMenu.RepeatFocusedWithPosition();
Eq("Middle, 2 of 3", menusSpeechSink.Spoken.Last(), "touch menu: explicit repeat includes position");
gesturesMenu.MoveLast();
Eq("last", gesturesMenu.SelectedId, "touch menu: jump to bottom focuses the last option");
gesturesMenu.MoveFirst();
Eq("first", gesturesMenu.SelectedId, "touch menu: jump to top focuses the first option");
var menuLibrary = new SoundLibrary();
menuLibrary.AddPackEntry("music/menuloop.ogg");
var menuBackend = new RecordingAudioBackend();
var menuMixer = new MixerBank();
var menuSettings = new SettingsStore();
var menuTrack = new ClientMenuMusic(new WorldAudio(menuLibrary, menuBackend, menuMixer), menuMixer, menuSettings);
menuTrack.Enter();
var menuVoice = menuBackend.StartedSounds.Single();
Check(menuVoice.Entry == "pack:music/menuloop.ogg" && menuVoice.Loop && menuVoice.Voice.IsPlaying,
    "menu music: canonical existing menu track starts as a loop");
double previousVolume = menuVoice.Voice.VolumeDb;
menuTrack.Adjust(louder: false);
Check(menuVoice.Voice.VolumeDb == previousVolume - 3 && menuBackend.StartedSounds.Count == 1,
    "menu music: volume changes on the playing voice without restarting");
menuTrack.Leave();
Check(!menuVoice.Voice.IsPlaying, "menu music: home loop stops before entering the world");
musicLink.Close();

// --- Shared Android/Windows touch keyboard and typing feedback. ---
var board = new TouchKeyboard();
TouchKey BoardKey(double x, double y) => board.At(x, y) ?? throw new InvalidOperationException("No key at point");
Eq('1', BoardKey(.5, .5).Character, "touch keyboard: number row at the top");
Eq('q', BoardKey(.5, 1.5).Character, "touch keyboard: Q is first on the second row");
Eq('p', BoardKey(9.5, 1.5).Character, "touch keyboard: P is last on the second row");
Eq('a', BoardKey(1, 2.5).Character, "touch keyboard: A starts the inset home row");
Eq(TouchKeyAction.Shift, BoardKey(.5, 3.5).Action, "touch keyboard: Shift is below A");
Eq('z', BoardKey(1.65, 3.5).Character, "touch keyboard: Z is next to Shift");
Eq('.', BoardKey(9.65, 3.5).Character, "touch keyboard: period ends the bottom letters row");
Eq(TouchKeyAction.Delete, BoardKey(11, .5).Action, "touch keyboard: backspace sits above Enter");
Eq(TouchKeyAction.Enter, BoardKey(11, 2).Action, "touch keyboard: Enter sits at the right");
Eq(TouchKeyAction.Space, BoardKey(6, 4.5).Action, "touch keyboard: Space is centered under the letters");
Check(board.At(-.1, 1) is null && board.At(12, 1) is null && board.At(6, 5) is null,
    "touch keyboard: outside the board is not a key");
Eq("", board.Text, "touch keyboard: hitting keys performs exploration without editing");
board.Press(BoardKey(.5, 3.5));
board.Press(BoardKey(1, 2.5));
board.Press(BoardKey(1, 2.5));
Eq("Aa", board.Text, "touch keyboard: shift applies to one key, then resets");
board.Press(BoardKey(1, 4.5));
Eq('@', BoardKey(1.5, .5).Character, "touch keyboard: symbol page includes the at sign");
board.Press(BoardKey(11, 2));
board.Insert('Z');
Check(board.Done && board.Text == "Aa", "touch keyboard: Enter accepts without adding a character");
var protectedBoard = new TouchKeyboard("e\u0301🙂", masked: true, maxLength: 5);
Eq("••", protectedBoard.Display, "touch keyboard: protected text masks each text element");
Eq("star", protectedBoard.Insert('x'), "touch keyboard: a protected typed character is not spoken");
Eq("Maximum length reached", protectedBoard.Insert('q'), "touch keyboard: honors the field's maximum length");
protectedBoard.Backspace(); protectedBoard.Backspace();
Eq("e\u0301", protectedBoard.Text, "touch keyboard: backspace deletes full Unicode text elements");
protectedBoard.MoveCursor(false);
protectedBoard.Insert('x');
Eq("xe\u0301", protectedBoard.Text, "touch keyboard: insertion uses the field cursor");
var strikeBackend = new RecordingAudioBackend();
var strikeSpeech = new RecordingSpeechSink();
var strikeSettings = new SettingsStore();
string strikeDir = Path.Combine(tmp, "keyboard-settings");
Check(strikeSettings.Load(strikeDir), "typing sounds: preferences open in an isolated test profile");
var typeFeedback = new ClientTypingFeedback(new WorldAudio(realLib, strikeBackend, new MixerBank()), new SpeechOutput(strikeSpeech), strikeSettings);
Eq(6, realLib.VariantCount(ClientTypingFeedback.Strikes), "typing sounds: six approved letter strikes form one pool");
typeFeedback.Strike(TouchKeyAction.Character);
typeFeedback.Strike(TouchKeyAction.Space);
typeFeedback.Strike(TouchKeyAction.Enter);
typeFeedback.Physical(GameKey.Backspace, '\0', false, false);
Check(strikeBackend.StartedSounds.Count == 4 && strikeBackend.StartedSounds[1].Entry.EndsWith("space.wav") &&
      strikeBackend.StartedSounds[2].Entry.EndsWith("enter.wav") && strikeBackend.StartedSounds[3].Entry.EndsWith("backspace.wav"),
      "typing sounds: the letter pool and dedicated Space, Enter and Backspace cues play");
typeFeedback.Toggle();
typeFeedback.Strike(TouchKeyAction.Space);
var reopenStrikes = new SettingsStore();
Check(strikeBackend.StartedSounds.Count == 4 && strikeSpeech.Spoken.Last() == "Keyboard sounds off." &&
      reopenStrikes.Load(strikeDir) && !reopenStrikes.KeyboardSounds, "typing sounds: F3 mutes feedback and persists when reopened");

// --- Stereo mixer: exercise rendering without a host audio device. ---
var stereoMixer = new StereoMixer();
float[] RenderStereo() { float[] b = new float[256]; stereoMixer.Render(b); return b; }
double StereoEnergy(float[] b, int channel) => b.Where((_, i) => i % 2 == channel).Sum(x => x * x);
var tone = new StereoClip(Enumerable.Repeat(0.35f, 4096).ToArray(), 1, StereoMixer.OutputRate);
var stereoVoice = stereoMixer.Add(tone, loop: false)!;
Check(RenderStereo().All(v => v == 0), "stereo: no output before initial voice parameters are set");
stereoVoice.SetSpatial(-1, 0, Spatializer.MaxCutoffHz);
stereoVoice.StartPlayback();
float[] left = RenderStereo();
Check(StereoEnergy(left, 0) > 0.1 && StereoEnergy(left, 1) == 0, "stereo: hard left only reaches left");
stereoVoice.SetSpatial(1, 0, Spatializer.MaxCutoffHz);
float[] right = RenderStereo();
Check(StereoEnergy(right, 1) > 0.1 && StereoEnergy(right, 0) == 0, "stereo: hard right only reaches right");
stereoVoice.SetVolumeDb(-6);
stereoVoice.SetSpatial(1, -6, Spatializer.MaxCutoffHz);
Check(StereoEnergy(RenderStereo(), 1) < StereoEnergy(right, 1) * 0.07, "stereo: mixer and distance attenuation combine");
stereoVoice.SetPitchRatio(2);
stereoVoice.SeekMilliseconds(12);
long before = stereoVoice.PositionMilliseconds;
RenderStereo();
Check(stereoVoice.PositionMilliseconds >= before + 5, "stereo: seeking and pitch advance the source cursor");
stereoVoice.Stop();
Check(!stereoVoice.IsPlaying && RenderStereo().All(v => v == 0), "stereo: stopped voice yields silence");

var high = new StereoClip(Enumerable.Range(0, 64).Select(i => i % 2 == 0 ? 0.9f : -0.9f).ToArray(), 1, StereoMixer.OutputRate);
var loop = stereoMixer.Add(high, loop: true)!;
loop.StartPlayback();
double clearEnergy = StereoEnergy(RenderStereo(), 0);
loop.SetSpatial(0, 0, 300);
RenderStereo(); // Let the filter settle after changing its cutoff.
Check(StereoEnergy(RenderStereo(), 0) < clearEnergy * 0.02 && loop.IsPlaying, "stereo: wall low-pass attenuates highs while the loop stays active");
loop.Stop();
var single = stereoMixer.Add(high, loop: false)!;
single.StartPlayback();
RenderStereo();
Check(!single.IsPlaying, "stereo: one-shot finishes after its last frame");
var a = stereoMixer.Add(tone, loop: true)!;
var b = stereoMixer.Add(tone, loop: true)!;
a.SetVolumeDb(20); b.SetVolumeDb(20); a.StartPlayback(); b.StartPlayback();
float[] mixed = RenderStereo();
Check(mixed.All(x => Math.Abs(x) <= 0.950001f) && mixed.Any(x => x > 0.9f), "stereo: overlapping voices peak-limit without clipping");
stereoMixer.Clear();
Check(!a.IsPlaying && !b.IsPlaying && RenderStereo().All(x => x == 0), "stereo: clearing mixer stops every voice");

// A two-sample 16-bit mono WAV, decoded without an audio device.
string stereoWav = Path.Combine(tmp, "stereo-fixture.wav");
using (var wavWriter = new BinaryWriter(File.Create(stereoWav)))
{
    wavWriter.Write("RIFF"u8); wavWriter.Write(40); wavWriter.Write("WAVEfmt "u8);
    wavWriter.Write(16); wavWriter.Write((short)1); wavWriter.Write((short)1);
    wavWriter.Write(48000); wavWriter.Write(96000);
    wavWriter.Write((short)2); wavWriter.Write((short)16);
    wavWriter.Write("data"u8); wavWriter.Write(4);
    wavWriter.Write((short)16384); wavWriter.Write((short)-16384);
}
var decoded = StereoBackend.Decode(stereoWav);
Check(decoded is { Channels: 1, Rate: 48000, Frames: 2 } && decoded.Samples.SequenceEqual(new[] { 0.5f, -0.5f }), "stereo: PCM WAV decodes to the expected samples");

// Optional native-device integration check. The caller can select the OpenAL
// Soft null output driver or force unavailable OpenAL with an invalid driver.
if (Environment.GetEnvironmentVariable("MIROPIA_EXPECT_AUDIO_BACKEND") is { Length: > 0 } expectedAudio)
{
    using var chosenAudio = new DesktopAudioDevice(tmp);
    Eq(expectedAudio, chosenAudio.Name, "desktop audio: selected the expected native backend");
    var voice = chosenAudio.Backend.Play(Path.GetFileName(stereoWav), MixerCategory.Sfx, loop: true);
    Check(voice is not null, "desktop audio: native backend accepted and loaded a WAV fixture");
    if (voice is not null)
    {
        chosenAudio.Backend.SetListener(new ListenerPose(0, 0, 0, 45));
        voice.SetSourcePosition(1, 0, 0);
        voice.SetVolumeDb(-18);
        voice.SetSpatial(1, -6, 1800);
        voice.SetPitchRatio(1);
        voice.SeekMilliseconds(0);
        voice.StartPlayback();
        System.Threading.Thread.Sleep(60);
        Check(voice.IsPlaying, "desktop audio: native playback remains active for a looping fixture");
        voice.Stop();
        chosenAudio.Backend.Update();
        Check(!voice.IsPlaying, "desktop audio: stopping releases the playing voice");
    }
}

// --- Vault + SecureStore: round-trip, wrong key, tamper  ---
Directory.CreateDirectory(Path.Combine(tmp, "sfx"));
File.WriteAllBytes(Path.Combine(tmp, "sfx", "step.ogg"), new byte[] { 1, 2, 3, 4 });
string vault = Path.Combine(tmp, "sounds.owv");
SoundVault.Create(Path.Combine(tmp, "sfx"), vault, "correct horse");
Check(SoundVault.Extract(vault, "correct horse", "step.ogg").SequenceEqual(new byte[] { 1, 2, 3, 4 }), "vault: round-trip");
try { SoundVault.Extract(vault, "wrong", "step.ogg"); Check(false, "vault: wrong passphrase rejected"); }
catch (CryptographicException) { Check(true, "vault: wrong passphrase rejected"); }
byte[] bytes = File.ReadAllBytes(vault); bytes[^1] ^= 0xFF; File.WriteAllBytes(vault, bytes);
try { SoundVault.Extract(vault, "correct horse", "step.ogg"); Check(false, "vault: tampering detected"); }
catch (CryptographicException) { Check(true, "vault: tampering detected"); }
string stored = SecureStore.Encode("turn_degrees=45", "key");
Eq("turn_degrees=45", SecureStore.Decode(stored, "key"), "secure store: round-trip");
Eq("", SecureStore.Decode(stored, "other"), "secure store: wrong key -> empty, never garbage");
Eq("", SecureStore.Encode("x", ""), "secure store: empty key refuses to write");

// --- Disk writes install a complete new copy or leave the destination alone. ---
string writeTest = Path.Combine(tmp, "write-test");
Directory.CreateDirectory(writeTest);
string target = Path.Combine(writeTest, "encrypted-record");
Check(AtomicTextFile.TryWrite(target, "first") && AtomicTextFile.TryWrite(target, "second"),
      "save: replacing a record works without manual deletion");
Eq("second", File.ReadAllText(target), "save: replacement content is complete");
string obstructed = Path.Combine(writeTest, "blocked");
Directory.CreateDirectory(obstructed);
File.WriteAllText(Path.Combine(obstructed, "preserve"), "previous data");
Check(!AtomicTextFile.TryWrite(obstructed, "can't replace a directory") && File.Exists(Path.Combine(obstructed, "preserve")),
      "save: failed replacement preserves the destination");
Check(!Directory.EnumerateFiles(writeTest, "*.tmp").Any(), "save: no abandoned staged files after success or failure");
string legacySettings = Path.Combine(writeTest, "settings-legacy.txt");
File.WriteAllText(legacySettings, "turn_degrees=30");
string blockedSettings = Path.Combine(writeTest, "settings.json");
Directory.CreateDirectory(blockedSettings);
var import = new SettingsStore();
Check(!import.Load(writeTest) && import.TurnDegrees == 30 && File.Exists(legacySettings) && !import.ImportedLegacy,
      "save: failed legacy import keeps the original preference file");
Directory.Delete(blockedSettings);
var retriedImport = new SettingsStore();
Check(retriedImport.Load(writeTest) && retriedImport.ImportedLegacy && File.Exists(legacySettings + ".migrated"),
      "save: retry migrates settings after the destination is writable");
var reloadedSettings = new SettingsStore();
Check(reloadedSettings.Load(writeTest) && reloadedSettings.TurnDegrees == 30,
      "save: migrated preferences reload from the encrypted settings");

// A platform host can supply a protector without creating a loose key or
// replacing settings when the configured protector cannot read them.
string scopedDir = Path.Combine(tmp, "protected-platform-settings");
var platformPrefs = new SettingsStore();
var scopedProtection = new PassphraseRecordProtection("test-scope-only");
Check(platformPrefs.Load(scopedDir, scopedProtection), "save: host can supply an isolated preferences protector");
platformPrefs.TurnDegrees = 90;
Check(platformPrefs.Save() && !File.Exists(Path.Combine(scopedDir, "settings.key")),
      "save: supplied protector does not write a separate passphrase key");
var platformReload = new SettingsStore();
Check(platformReload.Load(scopedDir, scopedProtection) && platformReload.TurnDegrees == 90,
      "save: supplied protector reopens the same settings");
string originalProtected = File.ReadAllText(Path.Combine(scopedDir, "settings.json"));
var wrongProtection = new SettingsStore();
Check(!wrongProtection.Load(scopedDir, new PassphraseRecordProtection("test-wrong-scope")) &&
      !wrongProtection.Save() && originalProtected == File.ReadAllText(Path.Combine(scopedDir, "settings.json")),
      "save: lost platform protection does not replace unreadable preferences");

// --- Options save feedback ---
// The Options screen said "Options saved." whatever Save() returned, so a player
// whose settings could not be written lost the change at exit with no warning.
// wrongProtection above is a real failed save rather than a stand-in.
Eq("Options saved.", Screens.OptionsSavedMessage(true),
   "options: a successful save is reported as saved");
Eq("The options could not be saved.", Screens.OptionsSavedMessage(wrongProtection.Save()),
   "options: a failed save is reported as a failure, and says only that");

// A private release may update only if the API supplies exactly one valid
// Windows setup asset, and the bytes agree with that API's digest and size.
Check(!reloadedSettings.AutomaticUpdates, "updates: older settings leave automatic updates off");
reloadedSettings.AutomaticUpdates = true;
var updaterPreferences = new SettingsStore();
Check(reloadedSettings.Save() && updaterPreferences.Load(writeTest) && updaterPreferences.AutomaticUpdates && updaterPreferences.TurnDegrees == 30,
      "updates: opt-in is saved alongside existing preferences");
byte[] sampleInstaller = Enumerable.Range(0, 1024).Select(i => (byte)(i % 253)).ToArray();
string setupSha = Convert.ToHexString(SHA256.HashData(sampleInstaller)).ToLowerInvariant();
ReleaseUpdates.Release? ParseUpdate(string tag = "v1.0.10", string? digest = null, long size = 1024, bool draft = false,
    bool prerelease = false, bool duplicate = false, string name = ReleaseUpdates.SetupName)
{
    var asset = new { name, digest = digest ?? "sha256:" + setupSha, size, id = 123L, state = "uploaded", url = "https://untrusted.invalid/" };
    var data = JsonSerializer.SerializeToElement(new { tag_name = tag, draft, prerelease, assets = duplicate ? new[] { asset, asset } : new[] { asset } });
    return ReleaseUpdates.SelectRelease(data, "1.0.9");
}
Check(ReleaseUpdates.Repository == "sadradaraby3233/miropia", "updates: Windows follows the public Miropia channel");
Check(ReleaseUpdates.IsTrustedAssetRedirect(new Uri("https://release-assets.githubusercontent.com/release")) &&
      !ReleaseUpdates.IsTrustedAssetRedirect(new Uri("http://release-assets.githubusercontent.com/release")) &&
      !ReleaseUpdates.IsTrustedAssetRedirect(new Uri("https://release-assets.githubusercontent.com.example.invalid/release")) &&
      !ReleaseUpdates.IsTrustedAssetRedirect(new Uri("https://github.com:444/release")),
    "updates: redirect policy permits HTTPS GitHub assets only");
Check(ReleaseUpdates.SetupName == "Miropia-Setup-win-x64.exe", "updates: Miropia setup artifact name is stable");
Check(ParseUpdate() is { AssetId: 123, Tag: "v1.0.10" }, "updates: a newer stable release is selected numerically by official asset ID");
Check(ParseUpdate("v1.0.9") is null && ParseUpdate("v0.9.0") is null && ParseUpdate("v2.0.0-preview.1") is null &&
      ParseUpdate("v2.00.0") is null, "updates: no rollback, reinstall, preview, or malformed version");
Check(ParseUpdate(draft: true) is null && ParseUpdate(prerelease: true) is null && ParseUpdate(duplicate: true) is null,
      "updates: draft, prerelease and ambiguous setup metadata are rejected");
Check(ParseUpdate(digest: "missing") is null && ParseUpdate(size: long.MaxValue) is null && ParseUpdate(name: "other.exe") is null,
      "updates: missing digest, oversized installer and unexpected file names are rejected");
var candidateUpdate = ParseUpdate()!;
Check(ReleaseUpdates.MatchesInstaller(new MemoryStream(sampleInstaller), candidateUpdate), "updates: exact bytes pass the release SHA-256 check");
byte[] corruptInstaller = sampleInstaller.ToArray(); corruptInstaller[40] ^= 1;
Check(!ReleaseUpdates.MatchesInstaller(new MemoryStream(corruptInstaller), candidateUpdate) &&
      !ReleaseUpdates.MatchesInstaller(new MemoryStream(sampleInstaller[..^1]), candidateUpdate),
      "updates: same-size tampering and truncated files both fail verification");

var oldAccounts = new AccountRegistry();
oldAccounts.Init("write-test-key", writeTest);
var accountModel = new StoredAccount { Name = "atomic_player", DisplayName = "atomic_player", Money = 21 };
Check(oldAccounts.Save(accountModel), "save: account is written");
string accountFile = oldAccounts.PathFor(accountModel.Name)!;
string interruptedFile = accountFile + ".tmp";
File.WriteAllText(interruptedFile, "an incomplete old stage");
Check(oldAccounts.Load(accountModel.Name, out var goodAccount) && goodAccount.Money == 21,
      "save: old partial stage does not overwrite a good account");
File.Move(accountFile, interruptedFile, overwrite: true);
Check(oldAccounts.Exists(accountModel.Name), "save: reserved name with only a recovery stage cannot be registered over");
Check(oldAccounts.Load(accountModel.Name, out var recoveredAccount) && recoveredAccount.Money == 21 && File.Exists(accountFile),
      "save: a validated old stage recovers a missing account");

// --- Chat rules  ---
Eq("English", ChatRules.ChannelDisplayName("klingon"), "chat: unknown channel falls back to English");
Eq(200, ChatRules.Clamp(new string('a', 250)).Length, "chat: 200-char cap");
Eq("Persian", ChatRules.ChannelDisplayName("PERSIAN"), "chat: Persian is a selectable channel");
Eq("می‌خواهم", ChatRules.Clamp("می‌خواهم"), "chat: keep the Persian half-space");
Eq("ab", ChatRules.Clamp("a\t\u007Fb"), "chat: remove controls including Delete");
Eq(new string('a', 199), ChatRules.Clamp(new string('a', 199) + "🙂"), "chat: cap does not split an emoji");
Eq(new string('a', 199), ChatRules.Clamp(new string('a', 199) + "e\u0301"), "chat: cap does not split a combining character");

// --- The local sign-up form can stay open longer than the network peer limit. ---
string signup = Path.Combine(tmp, "signup");
Directory.CreateDirectory(signup);
var game = new GameServer();
game.Load(Path.Combine(signup, "map"), Path.Combine(signup, "items"), Path.Combine(signup, "npcs"),
          Path.Combine(signup, "players"), "test-only-key", signup);
var local = new LoopbackLink(game);
const ulong remotePeer = 2;
game.OnConnect(remotePeer);
local.Pump(30 * TickClock.TickRate);
Check(game.Find(remotePeer) is not null, "sign-up: remote peer gets the existing 30-second window");
local.Pump(15 * TickClock.TickRate);
Check(game.Find(remotePeer) is null, "sign-up: unauthenticated remote peer expires after the window");
var session = new GameSession(local, speech, new WorldAudio(lib, new RecordingAudioBackend(), new MixerBank()), new Screens(speech));
bool joined = session.Authenticate(new Credentials("local_test", "test-only-pass", "local@example.invalid", 1990, 1, 1), register: true);
Check(joined && session.InWorld && game.PlayerCount == 1, "sign-up: local registration joins after 45 seconds");
local.Close();
Check(game.PlayerCount == 0, "sign-up: closing local play still disconnects");

// --- Shopping: time changes while a trade menu can still be open. ---
var daytimeShop = new TradingHours(8, 20);
Check(!daytimeShop.IsOpen(7) && daytimeShop.IsOpen(8) && daytimeShop.IsOpen(19) && !daytimeShop.IsOpen(20),
      "shop: opening inclusive, closing exclusive");
var lateShop = new TradingHours(20, 4);
Check(!lateShop.IsOpen(19) && lateShop.IsOpen(20) && lateShop.IsOpen(0) && lateShop.IsOpen(3) && !lateShop.IsOpen(4),
      "shop: overnight hours wrap midnight");
string shop = Path.Combine(tmp, "shop");
Directory.CreateDirectory(shop);
string shopMap = Path.Combine(shop, "world.map");
File.WriteAllText(shopMap, "general concrete test shop\nbounds 20 20 4\nspawn 0 0 0 0\n");
string merchantPath = Path.Combine(shop, "merchant.json");
File.WriteAllText(merchantPath, """
    {"id":"merchant","name":"Test grocer","shopHours":{"opens":8,"closes":9},
     "buys":{"stone":8},"sells":{"bread":6}}
    """);
var shopGame = new GameServer();
shopGame.Load(shopMap, Path.Combine(shop, "items"), shop, Path.Combine(shop, "players"), "test-only-key", shop);
Eq(new TradingHours(8, 9), shopGame.Npcs.All.Single().ShopHours!.Value, "shop: JSON hours loaded");
var shopLink = new LoopbackLink(shopGame);
var shopSession = new GameSession(shopLink, speech, new WorldAudio(lib, new RecordingAudioBackend(), new MixerBank()), new Screens(speech));
Check(shopSession.Authenticate(new Credentials("shop_test", "test-only-pass", "shop@example.invalid", 1990, 1, 1), true),
      "shop: local shopper can join");
var shopper = shopGame.AllPlayers().Single();
shopper.Money = 20;
shopper.Carrying.Add("stone", 3);
shopLink.DrainIncoming();
bool ShopReply(string action, string text, string item = "", string npc = "")
{
    shopLink.SendPacket(Packets.Make(action, ("item", item), ("npc", npc)), Protocol.ChannelEvent);
    return shopLink.DrainIncoming().Any(packet => packet.Contains(text, StringComparison.Ordinal));
}
Check(ShopReply(Protocol.Trade, "bread,6"), "shop: daytime menu has prices");
Check(ShopReply(Protocol.Buy, "You buy", "bread") && shopper.Money == 14 && shopper.Carrying.CountOf("bread") == 1,
      "shop: daytime purchase charges the price and gives the item");
while (shopGame.GameHour == 8)
{
    shopLink.Pump(60);
    shopLink.DrainIncoming();
}
Check(ShopReply(Protocol.Trade, "Test grocer is closed. Opens at 8:00."), "shop: closed menu says when it reopens");
Check(!ShopReply(Protocol.Trade, "bread,6"), "shop: closed menu does not offer prices");
foreach (var (verb, item) in new[] { (Protocol.Buy, "bread"), (Protocol.Sell, "stone"), (Protocol.Barter, "stone") })
    Check(ShopReply(verb, "Test grocer is closed. Opens at 8:00.", item), $"shop: stale {verb} gets closing notice");
Check(shopper.Money == 14 && shopper.Carrying.CountOf("bread") == 1 && shopper.Carrying.CountOf("stone") == 3,
      "shop: closed trade leaves wallet and inventory alone");
Check(ShopReply(Protocol.GiveNpc, "You give", "stone") && shopper.Carrying.CountOf("stone") == 2,
      "shop: gifts still work after closing");
shopLink.Close();
File.WriteAllText(merchantPath, """{"shopHours":{"opens":8,"closes":8}}""");
Check(!shopGame.Npcs.LoadFile(merchantPath) && shopGame.Npcs.All.Single().ShopHours == new TradingHours(8, 9),
      "shop: invalid hours are reported without replacing the loaded NPC");
File.WriteAllText(merchantPath, """{"id":"merchant","sells":{"bread":6}}""");
Check(shopGame.Npcs.LoadFile(merchantPath) && shopGame.Npcs.All.Single().ShopHours is null,
      "shop: NPCs without hours remain unrestricted");

// --- A trade menu is for one merchant, even if someone else walks closer. ---
File.WriteAllText(Path.Combine(shop, "other.json"), """
    {"id":"other","name":"Other merchant","sells":{"bread":1},"buys":{"stone":1}}
    """);
Check(shopGame.Npcs.LoadFile(Path.Combine(shop, "other.json")), "trade target: second merchant loaded");
var lockedLink = new LoopbackLink(shopGame);
var lockedSession = new GameSession(lockedLink, speech, new WorldAudio(lib, new RecordingAudioBackend(), new MixerBank()), new Screens(speech));
Check(lockedSession.Authenticate(new Credentials("shop_test", "test-only-pass", "", 0, 0, 0), false),
      "trade target: player can rejoin the same world");
var tradePlayer = shopGame.AllPlayers().Single();
tradePlayer.Money = 20;
var selectedMerchant = shopGame.Npcs.All.Single(n => n.Id == "merchant");
var otherMerchant = shopGame.Npcs.All.Single(n => n.Id == "other");
(selectedMerchant.X, selectedMerchant.Y) = (tradePlayer.X + 4, tradePlayer.Y);
(otherMerchant.X, otherMerchant.Y) = (tradePlayer.X + 5, tradePlayer.Y);
bool TradeReply(string action, string text, string item = "", string npc = "")
{
    lockedLink.SendPacket(Packets.Make(action, ("item", item), ("npc", npc)), Protocol.ChannelEvent);
    return lockedLink.DrainIncoming().Any(packet => packet.Contains(text, StringComparison.Ordinal));
}
Check(TradeReply(Protocol.Trade, "\"npc\":\"merchant\""), "trade target: menu identifies selected merchant");
otherMerchant.X = tradePlayer.X;
Check(TradeReply(Protocol.Buy, "for 6", "bread", "merchant") && tradePlayer.Money == 14,
      "trade target: a nearer vendor does not take over the order");
selectedMerchant.X = tradePlayer.X + 7;
Check(TradeReply(Protocol.Buy, "no longer close enough", "bread", "merchant") && tradePlayer.Money == 14,
      "trade target: departure rejects the action instead of switching merchants");
Check(TradeReply(Protocol.Buy, "for 1", "bread") && tradePlayer.Money == 13,
      "trade target: older clients without an NPC ID still trade normally");
lockedLink.Close();

// --- NPCs keep time, take a passable detour and make positional footsteps. ---
string routes = Path.Combine(tmp, "routes");
Directory.CreateDirectory(routes);
string routeMap = Path.Combine(routes, "world.map");
File.WriteAllText(routeMap, """
    general concrete test walkway
    bounds 80 80 4
    spawn 0 -2 0 0
    wall 1 -2 1 2 0 3 wood a divider
    """);
File.WriteAllText(Path.Combine(routes, "walker.json"), """
    {"id":"walker","name":"Walker","at":{"x":0,"y":0},
     "goes":[{"hour":19,"x":0,"y":0},{"hour":8,"x":4,"y":0},{"hour":7,"x":0,"y":0}]}
    """);
var npcGame = new GameServer();
npcGame.Load(routeMap, Path.Combine(routes, "items"), routes, Path.Combine(routes, "players"), "test-only-key", routes);
var walker = npcGame.Npcs.All.Single();
Eq((4, 0), walker.TargetForHour(8), "NPC routines: choose latest applicable stop even if JSON is unsorted");
Eq((0, 0), walker.TargetForHour(1), "NPC routines: before the first stop, use yesterday's last stop");
var npcLink = new LoopbackLink(npcGame);
var npcSession = new GameSession(npcLink, speech, new WorldAudio(lib, new RecordingAudioBackend(), new MixerBank()), new Screens(speech));
Check(npcSession.Authenticate(new Credentials("route_test", "test-only-pass", "route@example.invalid", 1990, 1, 1), true),
      "NPC routines: listener joins the world");
var walkerSteps = new List<(int X, int Y)>();
var heardSteps = new List<string>();
for (int i = 0; i < 20; i++)
{
    var beforeStep = (walker.X, walker.Y);
    npcLink.Pump((int)Movement.WalkStepTicks);
    if ((walker.X, walker.Y) != beforeStep) walkerSteps.Add((walker.X, walker.Y));
    heardSteps.AddRange(npcLink.DrainIncoming().Where(packet => packet.Contains("tiles/concrete", StringComparison.Ordinal)));
}
Eq((4, 0), (walker.X, walker.Y), "NPC routines: detour reaches the scheduled stop");
Check(walkerSteps.Count > 0 && walkerSteps.Any(step => Math.Abs(step.Y) >= 3) &&
      walkerSteps.All(step => npcGame.World.Passable(step.X, step.Y, 0)), "NPC routines: detour skirts the wall without entering solid tiles");
Check(heardSteps.Count == walkerSteps.Count && heardSteps.Any(packet => packet.Contains("\"blocked\":", StringComparison.Ordinal)),
      "NPC routines: one routed surface sound per nearby step and none while stopped");
var listener = npcGame.AllPlayers().Single();
npcGame.TeleportPlayer(listener, 79, 79, 0);
walker.Schedule.Clear();
walker.Schedule.Add((8, 5, 0));
npcLink.Pump((int)Movement.WalkStepTicks);
Check((walker.X, walker.Y) == (5, 0) && !npcLink.DrainIncoming().Any(packet => packet.Contains("tiles/concrete", StringComparison.Ordinal)),
      "NPC routines: distant walkers move without sending a footstep to the listener");
npcLink.Close();
var gate = npcGame.World.AddSolidRef("closed gate", 6, 6, 0, 0, 0, 3, "wood");
walker.Schedule.Clear();
walker.Schedule.Add((8, 6, 0));
npcGame.Poll(240);
Eq((5, 0), (walker.X, walker.Y), "NPC routines: keep a blocked stop blocked, even with no players");
gate.Active = false;
npcGame.Poll((int)Movement.WalkStepTicks);
Eq((6, 0), (walker.X, walker.Y), "NPC routines: resume when the gate opens, with nobody signed in");

// --- Position-only changes are checkpointed; other actions still persist. ---
string checkpoints = Path.Combine(tmp, "checkpoints");
Directory.CreateDirectory(checkpoints);
var saveGame = new GameServer();
saveGame.Load(shopMap, Path.Combine(checkpoints, "items"), Path.Combine(checkpoints, "npcs"),
    Path.Combine(checkpoints, "players"), "checkpoint-test-key", checkpoints);
var saveLink = new LoopbackLink(saveGame);
var saveSession = new GameSession(saveLink, speech, new WorldAudio(lib, new RecordingAudioBackend(), new MixerBank()), new Screens(speech));
Check(saveSession.Authenticate(new Credentials("checkpoint_test", "test-only-pass", "checkpoint@example.invalid", 1990, 1, 1), true),
      "checkpoint: player joins clean local game");
var savedPlayer = saveGame.AllPlayers().Single();
string savePath = saveGame.Accounts.PathFor(savedPlayer.Account.Name)!;
string originalSave = File.ReadAllText(savePath);
int originalY = savedPlayer.Y;
for (int i = 0; i < 12; i++)
{
    saveLink.SendPacket(Packets.Make(Protocol.Move, ("forward", 1), ("tap", true)), Protocol.ChannelIntent);
    saveLink.Pump((int)Movement.WalkStepTicks); // the cadence a held key repeats at
}
Check(savedPlayer.Y == originalY + 12 && File.ReadAllText(savePath) == originalSave,
      "checkpoint: 12 real movement intents advance the player without encrypting 12 saves");
saveLink.Pump(GameServer.PositionCheckpointTicks);
Check(saveGame.Accounts.Load(savedPlayer.Account.Name, out var checkpoint) && checkpoint.Y == savedPlayer.Y,
      "checkpoint: position saved by the next periodic checkpoint");
savedPlayer.Money += 3;
savedPlayer.NeedsSave = true;
saveLink.Pump(1);
Check(saveGame.Accounts.Load(savedPlayer.Account.Name, out var committedTrade) && committedTrade.Money == savedPlayer.Money,
      "checkpoint: important changes still write immediately");
string temporarilyMoved = savePath + ".hold";
File.Move(savePath, temporarilyMoved);
Directory.CreateDirectory(savePath);
savedPlayer.Money += 4;
savedPlayer.NeedsSave = true;
saveLink.Pump(60);
Check(savedPlayer.NeedsSave && saveGame.Log.Count(line => line.StartsWith("Could not save account", StringComparison.Ordinal)) == 1,
      "checkpoint: a failed write keeps dirty state and retries later, not every tick");
Directory.Delete(savePath);
File.Move(temporarilyMoved, savePath);
saveLink.Pump(GameServer.PositionCheckpointTicks);
Check(saveGame.Accounts.Load(savedPlayer.Account.Name, out var retrySave) && retrySave.Money == savedPlayer.Money,
      "checkpoint: retry saves the current state after storage recovers");
saveLink.Pump((int)Movement.WalkStepTicks);
saveLink.SendPacket(Packets.Make(Protocol.Move, ("forward", 1), ("tap", true)), Protocol.ChannelIntent);
int finalPosition = savedPlayer.Y;
saveLink.Close();
Check(saveGame.Accounts.Load(savedPlayer.Account.Name, out var exited) && exited.Y == finalPosition,
      "checkpoint: normal exit flushes the latest position before the timer");

// --- Fire snapshots carry stable, listener-specific position and stage. ---
string fires = Path.Combine(tmp, "fires");
Directory.CreateDirectory(fires);
string fireItems = Path.Combine(fires, "items");
Directory.CreateDirectory(fireItems);
File.WriteAllText(Path.Combine(fireItems, "starter.json"), """{"name":"starter","lights":{}}""");
File.WriteAllText(Path.Combine(fireItems, "pan.json"), """{"name":"pan","class":"container","flags":["heatable"]}""");
File.WriteAllText(Path.Combine(fireItems, "wood.json"), """{"name":"wood","burns":{"for":2}}""");
File.WriteAllText(Path.Combine(fireItems, "egg.json"), """{"name":"egg","cooks":{"into":"cooked_egg","cook_ticks":4}}""");
string fireMap = Path.Combine(fires, "fire.map");
File.WriteAllText(fireMap, """
    general concrete fire test
    bounds 80 80 6
    spawn 0 0 0 0
    wall -1 -1 -1 1 0 4 wood a divider
    """);
var fireGame = new GameServer();
fireGame.Load(fireMap, fireItems, Path.Combine(fires, "npcs"), Path.Combine(fires, "players"), "fire-test-key", fires);
var fireSounds = new SoundLibrary();
foreach (string name in new[] { "start", "loop", "low", "settle", "out" }) fireSounds.AddPackEntry($"fire/{name}.ogg");
var fireDevice = new RecordingAudioBackend();
var fireLink = new LoopbackLink(fireGame);
using var fireSession = new GameSession(fireLink, speech, new WorldAudio(fireSounds, fireDevice, new MixerBank()), new Screens(speech));
Check(fireSession.Authenticate(new Credentials("fire_test", "test-only-pass", "fire@example.invalid", 1990, 1, 1), true),
      "fire audio: listener joins");
var firePlayer = fireGame.AllPlayers().Single();
firePlayer.LeftHand = "starter";
void FlushFire()
{
    foreach (string packet in fireLink.DrainIncoming()) fireSession.HandlePacket(packet);
}
fireLink.SendPacket(Packets.Make(Protocol.Use), Protocol.ChannelEvent);
FlushFire();
var burn = fireDevice.StartedSounds.Single(sound => sound.Entry == "pack:fire/loop.ogg");
Check(burn.Loop && fireDevice.StartedSounds.Count(sound => sound.Entry == "pack:fire/start.ogg") == 1,
      "fire audio: lighting creates one burn loop and one strike cue");
fireGame.TeleportPlayer(firePlayer, -2, 0, 0);
fireLink.Pump(30);
FlushFire();
Check(burn.Voice.IsPlaying && burn.Voice.CutoffHz < Spatializer.MaxCutoffHz &&
      fireDevice.StartedSounds.Count(sound => sound.Entry == "pack:fire/loop.ogg") == 1,
      "fire audio: wall muffles the existing loop without restarting it");
fireGame.TeleportPlayer(firePlayer, 79, 79, 0);
fireLink.Pump(30);
FlushFire();
Check(!burn.Voice.IsPlaying && !fireDevice.StartedSounds.Any(sound => sound.Entry == "pack:fire/out.ogg"),
      "fire audio: leaving hearing range stops the loop without a false burnout cue");
fireGame.TeleportPlayer(firePlayer, 0, 0, 0);
fireLink.Pump(30);
FlushFire();
Check(fireDevice.StartedSounds.Count(sound => sound.Entry == "pack:fire/loop.ogg") == 2 &&
      fireDevice.StartedSounds.Count(sound => sound.Entry == "pack:fire/start.ogg") == 1,
      "fire audio: on return an already-lit fire does not play another strike");
fireLink.Pump(2200);
FlushFire();
Check(fireDevice.StartedSounds.Single(sound => sound.Entry == "pack:fire/low.ogg").Voice.IsPlaying &&
      fireDevice.StartedSounds.All(sound => sound.Entry != "pack:fire/loop.ogg" || !sound.Voice.IsPlaying),
      "fire audio: the low stage is announced by a different loop before burnout");
fireLink.Pump(200);
FlushFire();
Check(fireDevice.StartedSounds.Count(sound => sound.Entry == "pack:fire/out.ogg") == 1 &&
      fireDevice.StartedSounds.All(sound => !sound.Loop || !sound.Voice.IsPlaying),
      "fire audio: real burnout plays once and stops the last loop");
// Fuel is opt-in content; a hot fire is also a real cooking source.
fireLink.SendPacket(Packets.Make(Protocol.Use), Protocol.ChannelEvent);
FlushFire();
firePlayer.RightHand = "pan";
fireLink.SendPacket(Packets.Make(Protocol.Use), Protocol.ChannelEvent);
Check(fireLink.DrainIncoming().Any(packet => packet.Contains("Bring something burnable", StringComparison.Ordinal)) &&
      firePlayer.RightHand == "pan", "fire balance: a pan is never accidentally consumed as fuel");
firePlayer.LeftHand = "wood";
fireLink.SendPacket(Packets.Make(Protocol.Use), Protocol.ChannelEvent);
Check(fireLink.DrainIncoming().Any(packet => packet.Contains("You feed the fire", StringComparison.Ordinal)) &&
      firePlayer.LeftHand.Length == 0 && firePlayer.RightHand == "pan", "fire balance: consume only the fuel item even when other hand is full");
firePlayer.LeftHand = "egg";
fireLink.SendPacket(Packets.Make(Protocol.Interact), Protocol.ChannelEvent);
fireLink.Pump(4);
fireLink.SendPacket(Packets.Make(Protocol.Interact), Protocol.ChannelEvent);
Check(firePlayer.LeftHand == "cooked_egg", "fire balance: a lit fire cooks food in a held pan");
fireLink.DrainIncoming();
fireLink.Pump(2396);
Check(!fireLink.DrainIncoming().Any(packet => packet.Contains("fire/out", StringComparison.Ordinal)),
      "fire balance: fire is still present at the original burnout point thanks to fuel");
fireLink.Pump(120);
Check(fireLink.DrainIncoming().Any(packet => packet.Contains("fire/out", StringComparison.Ordinal)),
      "fire balance: fire expires after the fuel time specified by the item data");
firePlayer.LeftHand = "egg";
fireLink.SendPacket(Packets.Make(Protocol.Interact), Protocol.ChannelEvent);
fireLink.Pump(6);
fireLink.SendPacket(Packets.Make(Protocol.Interact), Protocol.ChannelEvent);
Check(firePlayer.LeftHand == "egg", "fire balance: the cold tile no longer cooks anything");
fireLink.Close();

// --- Real UDP sessions keep working after sustained normal packet traffic. ---
string network = Path.Combine(tmp, "network");
Directory.CreateDirectory(network);
var netGame = new GameServer();
netGame.Load(shopMap, Path.Combine(network, "items"), Path.Combine(network, "npcs"),
    Path.Combine(network, "players"), "network-test-key", network);
using (var host = new LiteNetSecureServer(netGame, 0, loopbackOnly: true))
using (var networkLink = new NetGameLink("127.0.0.1", (ushort)host.Port))
{
    bool PumpNetwork(Func<bool> done)
    {
        long deadline = Environment.TickCount64 + 5000;
        while (!done() && Environment.TickCount64 < deadline && networkLink.Failure is null)
        {
            host.PollEvents();
            networkLink.Pump(0);
            Thread.Sleep(1);
        }
        return done();
    }
    Check(PumpNetwork(() => networkLink.Ready), "UDP: real loopback client establishes an encrypted session");
    string onlineSalt = ClientPasswords.NewSalt();
    networkLink.SendPacket(Packets.Make(Protocol.Register, ("name", "network_test"), ("email", "network@example.invalid"),
        ("salt", onlineSalt), ("hash", ClientPasswords.Hash(onlineSalt, "test-only-pass")),
        ("birth_year", 1990), ("birth_month", 1), ("birth_day", 1)));
    bool onlineJoined = false;
    Check(PumpNetwork(() => onlineJoined |= networkLink.DrainIncoming().Any(packet =>
        packet.Contains("\"action\":\"joined\"", StringComparison.Ordinal))), "UDP: account registration completes over the actual network transport");
    Check(!netGame.AllPlayers().Single().DevAdmin && !netGame.CanEditWorld(netGame.AllPlayers().Single()),
        "staff: even a local-network client cannot acquire the in-process editor grant");
    var firstNetworkPlayer = netGame.AllPlayers().Single();
    Eq(0UL, firstNetworkPlayer.PeerId, "UDP: the first client occupies peer zero");
    bool firstHeardJump = false;
    networkLink.SendPacket(Packets.Make(Protocol.Jump), Protocol.ChannelEvent);
    Check(PumpNetwork(() => firstHeardJump |= networkLink.DrainIncoming().Any(packet =>
    {
        using var doc = JsonDocument.Parse(packet);
        return Packets.Str(doc.RootElement, "action") == Protocol.Heard &&
               Packets.Str(doc.RootElement, "sound") == "player/jump" && Packets.Bool(doc.RootElement, "self");
    })), "UDP: peer zero receives its own jump as centered audio");
    const int ordinaryPings = 300;
    for (int i = 1; i <= ordinaryPings; i++) networkLink.SendPacket(Packets.Make(Protocol.Ping, ("t", i)));
    var replies = new HashSet<int>();
    Check(PumpNetwork(() =>
    {
        foreach (string packet in networkLink.DrainIncoming())
        {
            using var document = JsonDocument.Parse(packet);
            var reply = document.RootElement;
            if (Packets.Str(reply, "action") == Protocol.Pong) replies.Add((int)Packets.Num(reply, "t"));
        }
        return replies.Count == ordinaryPings;
    }) && replies.SetEquals(Enumerable.Range(1, ordinaryPings)) && networkLink.Ready,
        "UDP: all 300 normal pings round-trip without disconnecting the player");
}

OvernightTransportChecks.Run(Path.Combine(tmp, "overnight-transport"), realLib, Check);
OfflineUpgradePlaycheck.Run(Path.Combine(tmp, "offline-upgrade-playcheck"), realLib, Check);

// --- NPCs remember personal encounters across a complete world restart. ---
string memoryWorld = Path.Combine(tmp, "memory-world");
Directory.CreateDirectory(memoryWorld);
File.WriteAllText(Path.Combine(memoryWorld, "testnpc.json"), """
    {"id":"test-person","name":"Story Keeper","says":{
      "default":"Nice to meet you.","returning":"Good to see you again.",
      "gift":"That was kind.","thanks_again":"I remember your gift."}}
    """);
var beforeMemories = new StoredAccount { Name = "old_account", DisplayName = "old_account" };
var oldRecord = beforeMemories.Serialise().Split('|');
var legacyRead = new StoredAccount();
Check(legacyRead.Deserialise(string.Join('|', oldRecord[..23])) && legacyRead.NpcMemories == "",
      "NPC memory: a prior account format has no memory by default");
GameServer LoadMemoryWorld()
{
    var server = new GameServer();
    server.Load(shopMap, Path.Combine(memoryWorld, "items"), memoryWorld, Path.Combine(memoryWorld, "players"), "memory-test-key", memoryWorld);
    return server;
}
LoopbackLink JoinMemoryWorld(GameServer server, string name, bool register)
{
    var link = new LoopbackLink(server);
    using var visitor = new GameSession(link, speech, new WorldAudio(lib, new RecordingAudioBackend(), new MixerBank()), new Screens(speech));
    Check(visitor.Authenticate(new Credentials(name, "test-only-pass", "visitor@example.invalid", 1990, 1, 1), register),
          "NPC memory: visitor can join or rejoin the world");
    return link;
}
bool NpcReply(LoopbackLink link, string action, string phrase, string item = "")
{
    link.SendPacket(Packets.Make(action, ("npc", "test-person"), ("item", item)), Protocol.ChannelEvent);
    return link.DrainIncoming().Any(packet => packet.Contains(phrase, StringComparison.Ordinal));
}
var memoryGame = LoadMemoryWorld();
var firstVisit = JoinMemoryWorld(memoryGame, "first_visitor", true);
Check(NpcReply(firstVisit, Protocol.Talk, "Nice to meet you."), "NPC memory: first conversation uses the ordinary greeting");
Check(NpcReply(firstVisit, Protocol.Talk, "Good to see you again."), "NPC memory: repeat conversation recognizes the player");
var giftGiver = memoryGame.AllPlayers().Single();
Check(NpcReply(firstVisit, Protocol.GiveNpc, "You are not carrying that.", "stone") &&
      NpcReply(firstVisit, Protocol.Talk, "Good to see you again."), "NPC memory: a refused gift is never remembered as given");
giftGiver.Carrying.Add("stone");
Check(NpcReply(firstVisit, Protocol.GiveNpc, "That was kind.", "stone") && giftGiver.Carrying.CountOf("stone") == 0,
      "NPC memory: a real gift is taken and acknowledged");
firstVisit.Close();
var restartedWorld = LoadMemoryWorld();
var newVisit = JoinMemoryWorld(restartedWorld, "first_visitor", false);
Check(NpcReply(newVisit, Protocol.Talk, "I remember your gift."), "NPC memory: the gift is remembered after reloading from disk");
newVisit.Close();
var otherVisit = JoinMemoryWorld(restartedWorld, "other_visitor", true);
Check(NpcReply(otherVisit, Protocol.Talk, "Nice to meet you."), "NPC memory: different accounts do not share relationships");
otherVisit.Close();

// --- Hands and contents survive an encrypted account round-trip and restart. ---
string handsWorld = Path.Combine(tmp, "saved-hands");
Directory.CreateDirectory(handsWorld);
string handsMap = Path.Combine(handsWorld, "heat.map");
File.WriteAllText(handsMap, "general concrete kitchen\nbounds 8 8 4\nspawn 0 0 0 0\nheat 0 0 0 0 0 1 stove\n");
GameServer LoadHandsWorld()
{
    var server = new GameServer();
    server.Load(handsMap, fireItems, Path.Combine(handsWorld, "npcs"), Path.Combine(handsWorld, "players"), "hands-test-key", handsWorld);
    return server;
}
var kitchen = LoadHandsWorld();
var kitchenLink = JoinMemoryWorld(kitchen, "cook_test", true);
var cook = kitchen.AllPlayers().Single();
cook.Carrying.Add("pan"); cook.Carrying.Add("egg"); cook.Carrying.Add("wood");
kitchenLink.SendPacket(Packets.Make(Protocol.TakeOut, ("item", "pan"), ("hand", "left")), Protocol.ChannelEvent);
kitchenLink.SendPacket(Packets.Make(Protocol.TakeOut, ("item", "egg"), ("hand", "right")), Protocol.ChannelEvent);
kitchenLink.SendPacket(Packets.Make(Protocol.Interact), Protocol.ChannelEvent);
kitchenLink.Pump(2);
kitchenLink.SendPacket(Packets.Make(Protocol.TakeOut, ("item", "wood"), ("hand", "right")), Protocol.ChannelEvent);
Check(cook.LeftHand == "pan" && cook.RightHand == "wood" && kitchen.ContainerOf(cook, 0) is { HeatTicks: 2 },
      "hands: test cook has two occupied hands and a pan midway through cooking");
kitchen.TeleportPlayer(cook, 1, cook.Y, cook.Z); // save away from the stove so sign-in ticks do not cook the egg
kitchenLink.Close();
Check(kitchen.ContainerOf(cook, 0) is null, "hands: live container state is removed when the connection closes");
var newKitchen = LoadHandsWorld();
var newKitchenLink = JoinMemoryWorld(newKitchen, "cook_test", false);
var restoredCook = newKitchen.AllPlayers().Single();
Check(restoredCook.LeftHand == "pan" && restoredCook.RightHand == "wood" &&
      newKitchen.ContainerOf(restoredCook, 0)?.Contents.CountOf("egg") == 1 && restoredCook.Carrying.Total == 0,
      "hands: restored pan, its contents and the other item without duplicating them in the bag");
Check(newKitchen.ContainerOf(restoredCook, 0) is { HeatTicks: 2 },
      "hands: saved cooking progress is retained without cooking in real time offline");
newKitchen.TeleportPlayer(restoredCook, 0, restoredCook.Y, restoredCook.Z);
newKitchenLink.Pump(2);
Check(newKitchen.ContainerOf(restoredCook, 0)?.Contents.CountOf("cooked_egg") == 1,
      "hands: cooking resumes at the last checkpoint and can finish");
newKitchenLink.Close();

string chatWorld = Path.Combine(tmp, "chat-world");
Directory.CreateDirectory(chatWorld);
var chatGame = new GameServer();
chatGame.Load(shopMap, Path.Combine(chatWorld, "items"), Path.Combine(chatWorld, "npcs"), Path.Combine(chatWorld, "players"), "chat-test-key", chatWorld);
var chatLink = new LoopbackLink(chatGame);
using var chatSession = new GameSession(chatLink, speech, new WorldAudio(lib, new RecordingAudioBackend(), new MixerBank()), new Screens(speech)) { ChatChannel = "persian" };
Check(chatSession.Authenticate(new Credentials("persian_test", "test-only-pass", "chat@example.invalid", 1990, 1, 1), true) &&
      chatGame.AllPlayers().Single().Channel == "persian", "chat: saved language applies on actual local sign-in");
const ulong englishPeer = 12;
chatGame.OnConnect(englishPeer);
string demoSalt = ClientPasswords.NewSalt();
chatGame.Receive(englishPeer, Packets.Make(Protocol.Register, ("name", "english_test"), ("email", "english@example.invalid"),
    ("salt", demoSalt), ("hash", ClientPasswords.Hash(demoSalt, "test-only-pass")),
    ("birth_year", 1990), ("birth_month", 1), ("birth_day", 1)));
chatGame.Drain(englishPeer);
chatLink.Pump(60);
chatLink.SendPacket(Packets.Make(Protocol.Chat, ("text", "salam")), Protocol.ChannelEvent);
Check(chatLink.DrainIncoming().Any(packet => packet.Contains("salam", StringComparison.Ordinal)) &&
      !chatGame.Drain(englishPeer).Any(packet => packet.Json.Contains("salam", StringComparison.Ordinal)),
      "chat: different channels do not receive each other's nearby speech");
chatGame.Receive(englishPeer, Packets.Make(Protocol.Channel, ("language", "persian")));
Check(chatGame.Drain(englishPeer).Any(packet => packet.Json.Contains("Persian channel", StringComparison.Ordinal)),
      "chat: explicitly changing channels is acknowledged");
chatLink.Pump(60);
chatLink.SendPacket(Packets.Make(Protocol.Chat, ("text", "salam again")), Protocol.ChannelEvent);
Check(chatGame.Drain(englishPeer).Any(packet => packet.Json.Contains("salam again", StringComparison.Ordinal)),
      "chat: people in the same language channel can hear each other");
chatGame.OnDisconnect(englishPeer);
chatLink.Close();

var dropping = new DisconnectableLink();
var dropSpeech = new RecordingSpeechSink();
var dropAudio = new RecordingAudioBackend();
using (var dropSession = new GameSession(dropping, new SpeechOutput(dropSpeech), new WorldAudio(lib, dropAudio, new MixerBank()), new Screens(new SpeechOutput(dropSpeech))))
{
    dropSession.HandlePacket(Packets.Make(Protocol.Joined, ("place", "test room")));
    dropSession.HandlePacket(Packets.Make(Protocol.World, ("ambiences", "0,4,0,4,0,1,ambiences/roomtone3,-18")));
    Check(dropSession.InWorld && dropAudio.StartedSounds.Single().Voice.IsPlaying,
          "disconnect: connected session begins with working world ambience");
    dropping.Ready = false;
    dropSession.PumpOnce();
    dropSession.PumpOnce();
    Check(!dropSession.InWorld && !dropAudio.StartedSounds.Single().Voice.IsPlaying,
          "disconnect: a lost link ends world play and stops the loop");
    Eq(1, dropSpeech.Spoken.Count(line => line.Contains("connection to the world was lost", StringComparison.Ordinal)),
       "disconnect: announce the lost connection once, not every update");
    dropSession.Run(); // must return without waiting for an input key
}

// --- Physics (Jolt): thrown-item ballistics ---
var physWorld = new World { BoundX = 300, BoundY = 300 };
var restartableServer = new GameServer();
var restartablePhysics = restartableServer.Physics;
int trackedWalker = restartablePhysics.AddCharacter(3, 4, 0);
int trackedVehicle = restartablePhysics.AddVehicle(5, 4, 0);
Check(restartablePhysics.CharacterExists(trackedWalker) && restartablePhysics.VehicleExists(trackedVehicle),
      "offline lifecycle: native objects exist before leaving");
restartableServer.Dispose();
restartableServer.Dispose();
Check(!restartablePhysics.CharacterExists(trackedWalker) && !restartablePhysics.VehicleExists(trackedVehicle),
      "offline lifecycle: leaving releases live native characters and vehicles once");
bool useAfterCloseRejected = false;
try { _ = restartableServer.Physics; } catch (ObjectDisposedException) { useAfterCloseRejected = true; }
Check(useAfterCloseRejected, "offline lifecycle: a closed server cannot recreate native state");
using (var newLocalServer = new GameServer())
    Check(newLocalServer.Physics.AddCharacter(3, 4, 0) > 0, "offline lifecycle: another local session can open after disposal");

using var physics = new PhysicsWorld();
physics.SetWorld(GameServer.PhysicsSnapshotOf(physWorld));

// Open ground: the same throw always lands the same way (deterministic sim).
var lightA = physics.Throw(0, 0, 0, 12.73, 3.5, 0, 0.5, 0.15);
var lightB = physics.Throw(0, 0, 0, 12.73, 3.5, 0, 0.5, 0.15);
Check(lightA.X == lightB.X && lightA.Y == lightB.Y && lightA.Z == lightB.Z &&
      lightA.Settled == lightB.Settled && lightA.Impacts.Count == lightB.Impacts.Count,
      "physics: identical throws land identically");
Check(lightA.Settled, "physics: a thrown item settles instead of timing out");
Check(lightA.X >= 12, $"physics: a light item carries metres, not a fixed tile count (landed +{lightA.X})");
Check(lightA.PeakZ > 5.0, $"physics: a throw arcs through the air (peak {lightA.PeakZ:0.0} units)");
Check(physWorld.Passable(lightA.X, lightA.Y, lightA.Z), "physics: rest tile is open ground");
Eq(0, lightA.Z, "physics: open-ground throw comes down to the ground");

// Mass matters: the same arm effort throws a heavy thing a shorter way.
var heavy = physics.Throw(0, 0, 0, 3.18, 3.5, 0, 8.0, 0.15);
Check(heavy.X < lightA.X - 8, $"physics: 8 kg lands far short of 0.5 kg (+{heavy.X} vs +{lightA.X})");
Check(heavy.X >= 2, $"physics: 8 kg still leaves the hand (+{heavy.X})");
Check(physWorld.Passable(heavy.X, heavy.Y, heavy.Z), "physics: heavy rest tile is open ground");

// A wall stops the flight and the impact is reported with the wall's material.
var wallWorld = new World { BoundX = 300, BoundY = 300 };
wallWorld.Add("a brick wall", 10, 10, -10, 10, 0, 8, 20, AreaFlags.Solid, "brick", "concrete");
using var physicsWall = new PhysicsWorld();
physicsWall.SetWorld(GameServer.PhysicsSnapshotOf(wallWorld));
var intoWall = physicsWall.Throw(0, 0, 0, 12.73, 3.5, 0, 0.5, 0.15);
Check(intoWall.X <= 9, $"physics: a wall stops the item on the thrower's side (+{intoWall.X})");
Check(intoWall.Impacts.Any(i => i.Material == "brick"), "physics: the wall impact names the brick");
Check(wallWorld.Passable(intoWall.X, intoWall.Y, intoWall.Z) || intoWall.X <= 9, "physics: never rests inside the wall");
Check(!wallWorld.Areas.Any(a => a.Has(AreaFlags.Solid) && a.Contains(intoWall.X, intoWall.Y, intoWall.Z)),
      "physics: rest tile is not inside a solid area");

// A raised floor is a landing, not a wall: a lobbed item comes down on top.
var platWorld = new World { BoundX = 300, BoundY = 300 };
platWorld.AddPlatform("a loading dock", 3, 30, -5, 5, 1, 1, "concrete");
using var physicsPlat = new PhysicsWorld();
physicsPlat.SetWorld(GameServer.PhysicsSnapshotOf(platWorld));
var lob = physicsPlat.Throw(0, 0, 0, 3.18, 3.5, 0, 8.0, 0.15);
Check(lob.Z >= 1, $"physics: lobbed item lands on the raised dock (z {lob.Z}, x {lob.X})");
Check(lob.X >= 3 && lob.X <= 31, $"physics: dock landing is on the dock (x {lob.X})");

// --- Riding and the ball through the whole client/server path ---
string ride = Path.Combine(tmp, "ride");
Directory.CreateDirectory(ride);
File.WriteAllText(Path.Combine(ride, "world.map"), """
    general concrete test ride
    bounds 40 40 4
    spawn 0 0 0 0
    wall 8 -10 8 10 0 8 brick a brick wall
    """);
Directory.CreateDirectory(Path.Combine(ride, "items"));
File.Copy(Path.Combine("server", "items", "bike.json"), Path.Combine(ride, "items", "bike.json"));
File.Copy(Path.Combine("server", "items", "ball.json"), Path.Combine(ride, "items", "ball.json"));
var rideGame = new GameServer();
rideGame.Load(Path.Combine(ride, "world.map"), Path.Combine(ride, "items"), ride,
              Path.Combine(ride, "players"), "test-only-key", ride);
var rideLink = new LoopbackLink(rideGame);
var rideDevice = new RecordingAudioBackend();
using var rideSession = new GameSession(rideLink, speech, new WorldAudio(realLib, rideDevice, new MixerBank()), new Screens(speech));
bool HasRideSound(string name, bool? loop = null) => rideDevice.StartedSounds.Any(v => v.Entry.StartsWith("vehicles/bike/" + name, StringComparison.Ordinal) && (loop is null || loop == v.Loop));
Check(rideSession.Authenticate(new Credentials("ride_test", "test-only-pass", "ride@example.invalid", 1990, 1, 1), true),
      "riding: rider joins the world");
var rider = rideGame.AllPlayers().Single();
rider.FacingDouble = 90; // east, toward the brick wall eight tiles off
rideGame.Items.Place("wood", 0, 0, 0); // Nearby junk must not hide a rideable bike.
rideGame.Items.Place("bike", 1, 0, 0);
rideLink.SendPacket(Packets.Make(Protocol.Mount), Protocol.ChannelEvent);
rideLink.Pump(3); rideSession.PumpOnce();
Check(rider.RidingKind == "bike", "riding: mounting beside the bike works even with a closer non-vehicle item");
bool HeardRadar() => rideDevice.StartedSounds.Any(v => v.Entry == "ui/radar_wall.ogg");
Check(HasRideSound("draw", false) && !HasRideSound("bikemove") && !HeardRadar(),
      "riding audio: stationary mount starts neither rolling nor radar");
void Pedal(int n) { for (int i = 0; i < n; i++) { rideLink.SendPacket(Packets.Make(Protocol.Ride, ("drive", 1)), Protocol.ChannelEvent); rideLink.Pump(2); } }
Pedal(3); // 6 m/s: under the throw-off speed
rideSession.PumpOnce();
Check(HasRideSound("pedal", false) && HasRideSound("bikemove", true), "riding audio: actual movement starts a rolling loop and a pedal cue through the client");
Check(HeardRadar(), "riding audio: moving toward an authoritative wall starts the client radar");
Eq(-1.0, rideGame.World.ClearAhead(0, 0, 0, 0), "riding radar: no obstacle in a clear heading");
Check(Math.Abs(rideGame.World.ClearAhead(0, 0, 0, 90) - 7.5) < 0.01,
      "riding radar: measures to the actual near edge of the wall");
rideLink.Pump(24); rideSession.PumpOnce();
Check(HasRideSound("coast", true), "riding audio: a moving bike freewheels when the pedal is released");
rideLink.SendPacket(Packets.Make(Protocol.Ride, ("brake", 1)), Protocol.ChannelIntent);
rideLink.Pump(3); rideSession.PumpOnce();
Check(HasRideSound("brake", false), "riding audio: a braking rider gets the brake cue");
rideLink.Pump(280); rideSession.PumpOnce();
Check(rideDevice.StartedSounds.Where(v => v.Entry.StartsWith("vehicles/bike/", StringComparison.Ordinal) && v.Loop).All(v => !v.Voice.IsPlaying),
      "riding audio: the wheel and coast are silent once the bike stops");
Check(rider.RidingKind == "bike" && rider.X <= 7, $"riding: a slow wall hit is a bump, not a crash (x {rider.X})");
Check(rider.X >= 4, $"riding: the bike actually carries the rider (x {rider.X})");
Pedal(8); // well over 8 m/s into the same wall
rideLink.Pump(300);
string rideLog = string.Join("\n", rideLink.DrainIncoming());
Check(rider.RidingKind == "" && rider.Health < GameServer.HealthMax,
      $"riding: a fast wall hit throws the rider and hurts (health {rider.Health})");
Check(rideLog.Contains("thrown from", StringComparison.Ordinal), "riding: the throw-off is announced");
Check(rider.RibsFractured && !rider.ArmFractured && rideLog.Contains("Your ribs are fractured"),
      "new fractures: real lateral bike crash fractures ribs but not an arm");
Check(rideGame.Items.NearestWithin(rider.X, rider.Y, rider.Z, 2) is { ItemKind: "bike" },
      "riding: the bike is left where the rider came off");
Check(rideLog.Contains("\"sfx\":52", StringComparison.Ordinal), "riding audio: the throw-off arrives with crash, fall and stop flags");
rideGame.TeleportPlayer(rider, -10, -15, 0); rider.FacingDouble = 0;
for (int i = 0; i < 20; i++)
{
    rideLink.SendPacket(Packets.Make(Protocol.Move, ("forward", 1), ("running", true)), Protocol.ChannelIntent);
    rideLink.Pump(3);
}
Check(rider.Y > -15 && rider.MoveSpeed > 2.0 && rider.MoveSpeed < 2.5, "new fractures: injured ribs limit running without preventing movement");

// The ball: kick it, pick it up, throw it, and it never duplicates.
var ballPlayer = rideGame.AllPlayers().Single();
ballPlayer.FacingDouble = 0; // north, clear ground
rideGame.Items.Place("ball", ballPlayer.X, ballPlayer.Y + 1, ballPlayer.Z);
rideLink.SendPacket(Packets.Make(Protocol.Use), Protocol.ChannelEvent);
rideLink.Pump(5);
string kickLog = string.Join("\n", rideLink.DrainIncoming());
LooseItem? kicked = null;
for (int bx = -40; bx <= 40; bx++) for (int by = -40; by <= 40; by++)
    if (rideGame.Items.AtTile(bx, by, 0) is { ItemKind: "ball" } kb) kicked = kb;
Check(kickLog.Contains("You kick", StringComparison.Ordinal) && kicked is not null && kicked.Y > ballPlayer.Y + 2,
      $"ball: a kick sends the ball ahead (landed y {(kicked is null ? -1 : kicked.Y)} from {ballPlayer.Y})");
int ballCount = 0;
for (int bx = -40; bx <= 40; bx++) for (int by = -40; by <= 40; by++)
    if (rideGame.Items.AtTile(bx, by, 0) is { ItemKind: "ball" }) ballCount++;
Eq(1, ballCount, "ball: exactly one loose ball after the kick");
// behind you it is not kicked
LooseItem behind = rideGame.Items.Place("ball", ballPlayer.X - 1, ballPlayer.Y, ballPlayer.Z);
rideLink.SendPacket(Packets.Make(Protocol.Use), Protocol.ChannelEvent);
rideLink.Pump(3);
Check(string.Join("\n", rideLink.DrainIncoming()).Contains("nothing here to use", StringComparison.Ordinal) &&
      rideGame.Items.ById(behind.Id) is not null, "ball: a ball behind you is not kicked and Space still falls through");
rideGame.Items.Remove(behind);
// pick it up, hold it, throw it with Space
rideGame.TeleportPlayer(ballPlayer, kicked!.X, kicked.Y, kicked.Z);
rideLink.SendPacket(Packets.Make(Protocol.Pickup), Protocol.ChannelEvent);
rideLink.Pump(3);
Check(ballPlayer.Carrying.CountOf("ball") == 1, "ball: picked up into the bag");
rideLink.SendPacket(Packets.Make(Protocol.TakeOut, ("item", "ball"), ("hand", "left")), Protocol.ChannelEvent);
rideLink.Pump(3);
Check(ballPlayer.LeftHand == "ball", "ball: taken out into the left hand");
ballPlayer.X = 7; ballPlayer.Y = 0; ballPlayer.Z = 0; // open ground, no wall ahead
ballPlayer.FacingDouble = 0; // north, clear ground
rideLink.SendPacket(Packets.Make(Protocol.Use), Protocol.ChannelEvent);
rideLink.Pump(5);
Check(ballPlayer.LeftHand == "" && ballPlayer.Carrying.CountOf("ball") == 0, "ball: Space throws the held ball");
int balls2 = 0; LooseItem? thrown = null;
for (int bx = -40; bx <= 40; bx++) for (int by = -40; by <= 40; by++)
    if (rideGame.Items.AtTile(bx, by, 0) is { ItemKind: "ball" } found) { balls2++; thrown = found; }
Eq(1, balls2, "ball: exactly one ball exists after the throw");
Check(thrown is not null && thrown.Y > ballPlayer.Y + 3, $"ball: the thrown ball lands ahead (y {thrown?.Y} from {ballPlayer.Y})");
rideLink.Close();

// --- Momentum through the air: jumps travel, ledge falls carry forward ---
string falls = Path.Combine(tmp, "falls");
Directory.CreateDirectory(falls);
File.WriteAllText(Path.Combine(falls, "world.map"), """
    general concrete test falls
    bounds 40 40 30
    spawn 0 0 0 0
    platform -2 4 2 4 1 3 concrete a loading dock
    platform 16 10 17 10 18 18 concrete a high ledge
    wall 30 -4 30 4 0 8 brick a high wall
    """);
Directory.CreateDirectory(Path.Combine(falls, "items"));
File.Copy(Path.Combine("server", "items", "ball.json"), Path.Combine(falls, "items", "ball.json"));
File.WriteAllText(Path.Combine(falls, "target.json"), """
    {"id":"target","name":"Target","at":{"x":0,"y":3},
     "goes":[{"hour":0,"x":0,"y":3},{"hour":23,"x":0,"y":3}]}
    """);
var fallGame = new GameServer();
fallGame.Load(Path.Combine(falls, "world.map"), Path.Combine(falls, "items"), falls,
              Path.Combine(falls, "players"), "test-only-key", falls);
var fallLink = new LoopbackLink(fallGame);
var fallSession = new GameSession(fallLink, speech, new WorldAudio(lib, new RecordingAudioBackend(), new MixerBank()), new Screens(speech));
Check(fallSession.Authenticate(new Credentials("fall_test", "test-only-pass", "fall@example.invalid", 1990, 1, 1), true),
      "falls: player joins the world");
var jumper = fallGame.AllPlayers().Single();

// A standing jump comes down where it went up.
jumper.FacingDouble = 0;
fallLink.SendPacket(Packets.Make(Protocol.Jump), Protocol.ChannelEvent);
fallLink.Pump(120);
Eq((0, 0, 0), (jumper.X, jumper.Y, jumper.Z), "falls: a standing jump lands where it started");
Check(!jumper.Airborne, "falls: the standing jump ends");

// A jump on the move travels. Put the ball target outside the run-up lane.
fallGame.Npcs.All.Single().Schedule.Clear();
fallGame.Npcs.All.Single().X = 10;
for (int i = 0; i < 3; i++)
{
    fallLink.SendPacket(Packets.Make(Protocol.Move, ("forward", 1), ("running", true)), Protocol.ChannelIntent);
    fallLink.Pump(10); // held key repeats; up to stride before the jump
}
fallLink.SendPacket(Packets.Make(Protocol.Jump), Protocol.ChannelEvent);
fallLink.Pump(120);
Check(jumper.Y >= 3, $"falls: a running jump carries forward (landed y {jumper.Y})");
Check(!jumper.Airborne && jumper.X == 0, "falls: the moving jump ends on the line of travel");

// Touch uses ordered inputs and the continuous capsule, not an arbitrary
// reposition on landing: swipes steer while rising and cannot tunnel.
fallGame.TeleportPlayer(jumper, 21, 0, 0); jumper.FacingDouble = 0;
fallLink.SendPacket(Packets.Make(Protocol.Jump, ("touch", true)), Protocol.ChannelEvent);
fallLink.Pump(8);
Check(jumper.Airborne && jumper.AirZ > 0.4, "touch jump: capsule leaves the floor when standing");
fallLink.SendPacket(Packets.Make(Protocol.Move, ("strafe", 1), ("touch", true)), Protocol.ChannelEvent);
fallLink.Pump(18);
Check(jumper.Airborne && jumper.X > 21, "touch jump: airborne swipe steers east before landing");
fallLink.Pump(70);
Check(!jumper.Airborne && jumper.X > 21 && jumper.Y == 0 && jumper.Z == 0, "touch jump: lands east safely");
fallGame.TeleportPlayer(jumper, 29, 0, 0); jumper.FacingDouble = 0;
fallLink.SendPacket(Packets.Make(Protocol.Jump, ("touch", true)), Protocol.ChannelEvent);
fallLink.SendPacket(Packets.Make(Protocol.Move, ("strafe", 1), ("touch", true), ("running", true)), Protocol.ChannelEvent);
fallLink.Pump(85);
Check(!jumper.Airborne && jumper.X == 29 && jumper.Z == 0, "touch jump: rapid swipe stays on this side of the high wall");
fallLink.DrainIncoming();
fallLink.SendPacket(Packets.Make(Protocol.Turn, ("degrees", 45), ("announce", true)), Protocol.ChannelEvent);
fallLink.Pump(4);
Check(jumper.Facing == 45 && fallLink.DrainIncoming().Any(packet =>
    packet.Contains("\"text\":\"northeast\"") && packet.Contains("ui/onposition")), "turn: confirmed world heading plays cue and says only northeast");
fallLink.SendPacket(Packets.Make(Protocol.FacingAsk), Protocol.ChannelEvent);
Check(fallLink.DrainIncoming().Any(packet => packet.Contains("\"text\":\"northeast\"") && !packet.Contains("ui/onposition")),
    "turn: facing check reports the authoritative heading without repeating the turn cue");

// Walking off the dock keeps the walk's momentum: the landing is beyond
// the edge, not directly below it.
fallGame.TeleportPlayer(jumper, 2, 4, 3); jumper.FacingDouble = 90; // on the dock's east edge, facing east
fallLink.SendPacket(Packets.Make(Protocol.Move, ("forward", 1), ("running", true), ("tap", true)), Protocol.ChannelIntent);
for (int i = 0; i < 10 && !jumper.Airborne; i++) fallLink.Pump(10);
Check(jumper.Airborne, $"falls: running off the high dock starts a fall (z {jumper.Z})");
fallLink.Pump(180);
Check(!jumper.Airborne && jumper.Z == 0, "falls: the fall ends on the ground");
Check(jumper.X >= 4, $"falls: the landing kept the walk's momentum (x {jumper.X})");
// A kicked ball bounces off a person instead of passing through.
fallGame.Npcs.All.Single().X = 0;
fallGame.TeleportPlayer(jumper, 0, 0, 0); jumper.FacingDouble = 0;
fallGame.Items.Place("ball", 0, 1, 0);
fallLink.SendPacket(Packets.Make(Protocol.Use), Protocol.ChannelEvent);
fallLink.Pump(5);
string hitLog = string.Join("\n", fallLink.DrainIncoming());
LooseItem? bounced = null;
for (int bx = -40; bx <= 40; bx++) for (int by = -40; by <= 40; by++)
    if (fallGame.Items.AtTile(bx, by, 0) is { ItemKind: "ball" } fb) bounced = fb;
Check(hitLog.Contains("It hits Target.", StringComparison.Ordinal), "falls: the thrower hears the ball met someone");
// The first impact is allowed early; the rest must arrive over time.
int earlyDrops = hitLog.Split("items/drop/ball").Length - 1;
fallLink.Pump(150);
string bounceLog = string.Join("\n", fallLink.DrainIncoming());
int laterDrops = bounceLog.Split("items/drop/ball").Length - 1;
Check(laterDrops > earlyDrops, $"falls: bounce sounds arrive over time, not in one tick ({earlyDrops} then {laterDrops})");
Check(bounced is not null && bounced.Y < 8, $"falls: the ball did not pass through the person (rest y {bounced?.Y})");
fallGame.TeleportPlayer(jumper, 17, 10, 18); jumper.FacingDouble = 90;
fallLink.SendPacket(Packets.Make(Protocol.Move, ("forward", 1), ("running", true), ("tap", true)), Protocol.ChannelIntent);
for (int i = 0; i < 10 && !jumper.Airborne; i++) fallLink.Pump(10);
fallLink.Pump(170);
Check(jumper.Z == 0 && jumper.ArmFractured && !jumper.RibsFractured && fallLink.DrainIncoming().Any(p => p.Contains("Your arm is fractured")),
      "new fractures: stepping off a high ledge causes an arm fracture on landing but not a rib fracture");
// Throw the same football from the same spot, injured and then healed.
int ArmThrowRange()
{
    fallGame.TeleportPlayer(jumper, -15, -25, 0); jumper.FacingDouble = 0; jumper.LeftHand = "ball";
    fallLink.SendPacket(Packets.Make(Protocol.Throw, ("hand", "left")), Protocol.ChannelEvent);
    LooseItem thrownArmBall = fallGame.Items.Loose.Last(i => i.ItemKind == "ball");
    int range = thrownArmBall.Y + 25;
    fallGame.Items.Remove(thrownArmBall);
    return range;
}
int injuredRange = ArmThrowRange();
jumper.ArmBoneTicksLeft = 0;
Check(ArmThrowRange() > injuredRange, "new fractures: an arm fracture reduces the actual distance of a throw");
fallLink.Close();

// --- Surfaces answer bounce and roll: grass grabs, concrete returns. ---
using var physicsGrass = new PhysicsWorld();
physicsGrass.SetWorld(new StaticSnapshot(300, 300, 0, Array.Empty<StaticBox>(), "grass"));
var grassThrow = physicsGrass.Throw(0, 0, 0, 12.73, 3.5, 0, 0.5, 0.15);
using var physicsConcrete = new PhysicsWorld();
physicsConcrete.SetWorld(new StaticSnapshot(300, 300, 0, Array.Empty<StaticBox>(), "concrete"));
var concreteThrow = physicsConcrete.Throw(0, 0, 0, 12.73, 3.5, 0, 0.5, 0.15);
Check(concreteThrow.X > grassThrow.X + 10,
      $"physics: grass stops a roll far sooner than concrete (+{grassThrow.X} vs +{concreteThrow.X})");
Check(grassThrow.Impacts.Count < concreteThrow.Impacts.Count,
      $"physics: soft ground returns fewer bounces ({grassThrow.Impacts.Count} vs {concreteThrow.Impacts.Count})");

// --- Character probe: would a continuous body agree with tile walking? ---
var probeGame = new GameServer();
probeGame.Load(Path.Combine("server", "map", "starting.map"), Path.Combine(tmp, "probe-items"),
               tmp, Path.Combine(tmp, "probe-players"), "test-only-key", tmp);
using var probePhysics = new PhysicsWorld();
foreach (WorldArea d in probeGame.World.Areas.Where(a => a.Has(AreaFlags.Door))) d.Active = false; // doors open, as when walked through
probePhysics.SetWorld(GameServer.PhysicsSnapshotOf(probeGame.World));
int doorwayChecks = 0, doorwayOk = 0;
foreach (WorldArea way in probeGame.World.Areas.Where(a => a.Has(AreaFlags.Doorway)))
{
    bool alongX = way.MaxX - way.MinX <= way.MaxY - way.MinY;
    foreach (int z in Enumerable.Range(way.MinZ, way.MaxZ - way.MinZ + 1).Take(1))
    {
        int fromX = alongX ? way.MinX - 1 : way.MinX, toX = alongX ? way.MaxX + 1 : way.MinX;
        int fromY = alongX ? way.MinY : way.MinY - 1, toY = alongX ? way.MinY : way.MaxY + 1;
        if (!probeGame.World.Passable(fromX, fromY, z) || !probeGame.World.Passable(toX, toY, z)) continue;
        doorwayChecks++;
        var (px, py, _, grounded) = probePhysics.ProbeWalk(fromX, fromY, z, alongX ? 1 : 0, alongX ? 0 : 1,
            Math.Abs(toX - fromX) + Math.Abs(toY - fromY));
        if (Math.Abs(px - (toX + 0.5)) < 0.7 && Math.Abs(py - (toY + 0.5)) < 0.7 && grounded) doorwayOk++;
    }
}
Check(doorwayChecks > 0 && doorwayOk == doorwayChecks,
      $"character: a capsule walks every doorway the tiles allow ({doorwayOk}/{doorwayChecks})");
int moveChecks = 0, moveOk = 0;
var rngProbe = new Random(7);
var openTiles = new List<(int X, int Y)>();
for (int x = -probeGame.World.BoundX; x <= probeGame.World.BoundX; x++)
for (int y = -probeGame.World.BoundY; y <= probeGame.World.BoundY; y++)
    if (probeGame.World.Passable(x, y, 0)) openTiles.Add((x, y));
foreach (var (x, y) in openTiles.OrderBy(_ => rngProbe.Next()).Take(40))
{
    foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
    {
        if (!probeGame.World.Passable(x + dx, y + dy, 0)) continue;
        moveChecks++;
        var (px, py, _, grounded) = probePhysics.ProbeWalk(x, y, 0, dx, dy, 1);
        if (Math.Abs(px - (x + dx + 0.5)) < 0.7 && Math.Abs(py - (y + dy + 0.5)) < 0.7 && grounded) moveOk++;
    }
}
Check(moveChecks > 0 && moveOk == moveChecks,
      $"character: a capsule reproduces ordinary one-tile moves ({moveOk}/{moveChecks})");

// --- Continuous movement: acceleration, walls, glancing, tripping ---
string move = Path.Combine(tmp, "move");
Directory.CreateDirectory(move);
File.WriteAllText(Path.Combine(move, "world.map"), """
    general concrete test move
    bounds 40 40 4
    spawn 0 0 0 0
    wall 8 -10 8 10 0 8 brick a brick wall
    wall 4 -15 4 -12 0 1 wood a low crate
    """);
Directory.CreateDirectory(Path.Combine(move, "items"));
File.WriteAllText(Path.Combine(move, "walker_npc.json"), """
    { "id": "walker_npc", "name": "Test Bystander", "at": { "x": 0, "y": -5 },
      "says": { "default": "Mind yourself." } }
    """);
var moveGame = new GameServer();
moveGame.Load(Path.Combine(move, "world.map"), Path.Combine(move, "items"), move,
              Path.Combine(move, "players"), "test-only-key", move);
var moveLink = new LoopbackLink(moveGame);
var moveSession = new GameSession(moveLink, speech, new WorldAudio(lib, new RecordingAudioBackend(), new MixerBank()), new Screens(speech));
Check(moveSession.Authenticate(new Credentials("move_test", "test-only-pass", "move@example.invalid", 1990, 1, 1), true),
      "movement: player joins the world");
var walker2 = moveGame.AllPlayers().Single();
void Hold(string dir, bool running, int packets, int pump)
{
    for (int i = 0; i < packets; i++)
    {
        moveLink.SendPacket(Packets.Make(Protocol.Move, ("forward", 1), ("running", running)), Protocol.ChannelIntent);
        moveLink.Pump(pump);
    }
}

// Acceleration is real: from standstill the first second covers less than cruising does.
walker2.FacingDouble = 0;
Hold("forward", true, 4, 15); // 1.0 s held
int firstSecond = walker2.Y;
Hold("forward", true, 4, 15); // another 1.0 s
int secondSecond = walker2.Y - firstSecond;
Check(secondSecond > firstSecond, $"movement: acceleration, not instant speed ({firstSecond} then {secondSecond} tiles)");
Check(walker2.MoveSpeed > 2.9 && walker2.MoveSpeed <= 3.0, $"movement: run pace tops out at the old cadence ({walker2.MoveSpeed:0.00} m/s)");

// SDL/terminal keyboard repeats arrive as taps. Verify actual displacement
// on an open stretch, not just the server's requested gait value.
moveGame.TeleportPlayer(walker2, -10, -38, 0); walker2.FacingDouble = 0;
double maxHeldRun = 0, totalHeldRun = 0;
for (int i = 0; i < 600; i++)
{
    if (i % 2 == 0)
        moveLink.SendPacket(Packets.Make(Protocol.Move, ("forward", 1), ("running", true), ("tap", true)), Protocol.ChannelIntent);
    double xBefore = walker2.FX, yBefore = walker2.FY;
    moveLink.Pump(1);
    double delta = Math.Sqrt(Math.Pow(walker2.FX - xBefore, 2) + Math.Pow(walker2.FY - yBefore, 2)) * WorldMath.UnitM;
    maxHeldRun = Math.Max(maxHeldRun, delta * 60);
    totalHeldRun += delta;
}
Check(maxHeldRun <= 3.01 && totalHeldRun >= 28 && totalHeldRun <= 30.01,
    $"movement: 30 Hz repeat cannot exceed a 3 m/s run ({maxHeldRun:0.000} m/s peak, {totalHeldRun:0.0} m in 10 s)");
var runningCues = new FootstepCadence();
var walkingCues = new FootstepCadence();
int heardRun = 0, heardWalk = 0;
for (long i = 0; i < 300; i++)
{
    if (runningCues.ShouldPlay(i * 1000 / 30, running: true)) heardRun++;
    if (walkingCues.ShouldPlay(i * 1000 / 30, running: false)) heardWalk++;
}
Check(heardRun is > 20 and <= 36 && heardWalk is > 20 and <= 29 && heardWalk < heardRun,
    $"movement audio: 300 repeats produce a footfall cadence ({heardRun} running, {heardWalk} walking)");
Check(runningCues.ShouldPlay(11_000, running: true), "movement audio: a new step after idle plays immediately");

// Head-on into the brick wall: stopped, told, and the wall sounds.
moveGame.TeleportPlayer(walker2, 0, 0, 0); walker2.FacingDouble = 90;
int healthBeforeWall = walker2.Health;
Hold("forward", true, 6, 15);
string wallLog = string.Join("\n", moveLink.DrainIncoming());
Check(walker2.X <= 7, $"movement: a head-on wall stops you (x {walker2.X})");
Check(wallLog.Contains("\"blocked\":true", StringComparison.Ordinal) && wallLog.Contains("walls/brick", StringComparison.Ordinal),
      "movement: the block is announced with the wall's material");
Check(healthBeforeWall - walker2.Health is > 0 and <= 15,
      "movement: an ordinary capped head-on run can still cause collision damage");

// At forty-five degrees the same wall is a slide, not a stop.
moveGame.TeleportPlayer(walker2, 0, -8, 0); walker2.FacingDouble = 45;
Hold("forward", true, 10, 15);
Check(walker2.Y > -4, $"movement: a shallow wall hit glances along the wall (y {walker2.Y})");
Check(walker2.X <= 7, $"movement: glancing never enters the wall (x {walker2.X})");

// The low crate: walked into, it blocks; run into, it trips.
moveGame.TeleportPlayer(walker2, 4, -17, 0); walker2.FacingDouble = 0;
Hold("forward", false, 5, 15);
moveLink.DrainIncoming();
Check(walker2.Y <= -13, $"movement: the low crate blocks a walker (y {walker2.Y})");
moveGame.TeleportPlayer(walker2, 4, -17, 0);
Hold("forward", true, 5, 15);
string tripLog = string.Join("\n", moveLink.DrainIncoming());
Check(tripLog.Contains("You trip over a low crate", StringComparison.Ordinal), "movement: catching it at a run trips you");
moveLink.Pump(150); // the trip leaves you mid-air by the crate: land and stand before the next test
moveLink.DrainIncoming();

// --- People are solid: an NPC stops you like a wall, without a spoken blocker ---
moveGame.TeleportPlayer(walker2, 0, -10, 0); walker2.FacingDouble = 0;
Hold("forward", true, 6, 15);
string npcLog = string.Join("\n", moveLink.DrainIncoming());
Check(!walker2.Airborne && walker2.Y == -6, $"people: an NPC stops you like a wall (y {walker2.Y})");
Check(!npcLog.Contains("\"blocked\":true", StringComparison.Ordinal), "people: a person bump is not announced like a wall");
Check(npcLog.Contains("walls/standard", StringComparison.Ordinal), "people: a person bump plays the wall bump sound");
int healthBeforePeople = walker2.Health;

var moveLink2 = new LoopbackLink(moveGame, peer: 2);
var moveSession2 = new GameSession(moveLink2, speech, new WorldAudio(lib, new RecordingAudioBackend(), new MixerBank()), new Screens(speech));
Check(moveSession2.Authenticate(new Credentials("move_test2", "test-only-pass", "move2@example.invalid", 1990, 1, 1), true),
      "people: a second player joins");
var bystander = moveGame.AllPlayers().First(q => !ReferenceEquals(q, walker2));
moveGame.TeleportPlayer(bystander, 0, 5, 0);
moveLink2.DrainIncoming();
moveGame.TeleportPlayer(walker2, 0, 0, 0); walker2.FacingDouble = 0;
Hold("forward", true, 6, 15);
string playerLog = string.Join("\n", moveLink.DrainIncoming());
Check(walker2.Y == 4, $"people: another player stops you like a wall (y {walker2.Y})");
Check(!playerLog.Contains("\"blocked\":true", StringComparison.Ordinal) && playerLog.Contains("walls/standard", StringComparison.Ordinal),
      "people: a player bump sounds but is not spoken");
Check(walker2.Health == healthBeforePeople, "people: bumping people does not hurt");

// Owner and observer hear the same physical action differently: a late
// packet is centered only for the actor and positional for the observer.
moveGame.TeleportPlayer(walker2, 4, 4, 0);
moveGame.TeleportPlayer(bystander, 8, 10, 0);
moveLink.DrainIncoming(); moveLink2.DrainIncoming();
moveGame.Items.Place("wood", walker2.X, walker2.Y, walker2.Z);
moveLink.SendPacket(Packets.Make(Protocol.Pickup), Protocol.ChannelEvent);
moveLink.SendPacket(Packets.Make(Protocol.Jump), Protocol.ChannelEvent);
moveLink.Pump(100); moveLink2.Pump(0);
string[] ownMessages = moveLink.DrainIncoming().ToArray(), observerMessages = moveLink2.DrainIncoming().ToArray();
static string? HeardPacket(IEnumerable<string> messages, string name, bool self)
{
    foreach (string packet in messages)
    {
        using var doc = JsonDocument.Parse(packet);
        var r = doc.RootElement;
        if (Packets.Str(r, "action") == Protocol.Heard && Packets.Str(r, "sound") == name && Packets.Bool(r, "self") == self)
            return packet;
    }
    return null;
}
foreach (string cue in new[] { "items/get/wood", "player/jump", "tiles/concrete/land" })
    Check(HeardPacket(ownMessages, cue, true) is not null && HeardPacket(observerMessages, cue, false) is not null,
        $"self sound: {cue} is centered only for the actor");
var packetCueLibrary = new SoundLibrary();
packetCueLibrary.AddPackEntry("player/jump.ogg");
var packetCueOutput = new RecordingAudioBackend();
var packetCueWorld = new WorldAudio(packetCueLibrary, packetCueOutput, new MixerBank());
var packetCueSession = new GameSession(moveLink, speech, packetCueWorld, new Screens(speech));
packetCueWorld.SetListener(5, 6, 0, 0);
if (HeardPacket(ownMessages, "player/jump", true) is { } personalJump &&
    HeardPacket(observerMessages, "player/jump", false) is { } positionalJump)
{
    packetCueSession.HandlePacket(personalJump);
    packetCueSession.HandlePacket(positionalJump);
    Check(packetCueOutput.StartedSounds.Count == 2 && packetCueOutput.StartedSounds[0].Voice.Pan == 0 &&
          Math.Abs(packetCueOutput.StartedSounds[1].Voice.Pan) > 0.1,
        "self sound: client ignores stale coordinates only for its own cue");
}
moveLink2.Close();

// NPC schedules cannot step into a standing player.
var scheduledWalker = moveGame.Npcs.All.Single();
moveGame.TeleportPlayer(walker2, 0, 0, 0);
scheduledWalker.Schedule.Add((0, 0, 0));
moveLink.Pump(150);
Check(scheduledWalker.Y == -1 && walker2.Y == 0, "people: a scheduled NPC waits rather than stepping into a player");
scheduledWalker.Schedule.Clear();

// --- Head-on wall bumps hurt; five in a row fracture your skull ---
moveGame.TeleportPlayer(walker2, 6, 0, 0); walker2.FacingDouble = 90;
Hold("forward", true, 1, 15); // reach the brick wall at x=8
moveLink.DrainIncoming();
int healthBefore = walker2.Health;
Hold("forward", true, 24, 15); // keep pushing: one bump a second
Check(walker2.Health < healthBefore, $"walls: head-on bumps lower health ({healthBefore} -> {walker2.Health})");
Check(walker2.skullBroken, "walls: five quick bumps fracture your skull");
string bumpLog = string.Join("\n", moveLink.DrainIncoming());
Check(bumpLog.Contains("Your skull is fractured", StringComparison.Ordinal), "walls: the fracture is announced");
Check(bumpLog.Contains("player/bonebreak", StringComparison.Ordinal), "walls: the fracture sounds");
Check(walker2.SkullBoneTicksLeft > 0 && walker2.SkullBoneTicksLeft <= 60 * 60 * 6,
      "walls: fracture uses the six-minute bone healing cadence");
walker2.SkullBoneTicksLeft = 1;
moveGame.TeleportPlayer(walker2, -10, 0, 0);
moveLink.Pump(1);
Check(!walker2.skullBroken && moveLink.DrainIncoming().Any(p => p.Contains("Your skull has mended", StringComparison.Ordinal)),
      "walls: the fracture mends and the player is told");

// Glancing contact never hurts.
moveGame.TeleportPlayer(walker2, 0, -8, 0); walker2.FacingDouble = 45;
int glanceHealth = walker2.Health;
long lastBump = walker2.LastBumpTick;
Hold("forward", true, 10, 15);
Check(walker2.Health >= glanceHealth && walker2.LastBumpTick == lastBump, "walls: sliding along a wall does not hurt");
moveLink.Close();
// --- Fracture treatment via normal item and slash-command paths ---
string medDir = Path.Combine(tmp, "medical");
Directory.CreateDirectory(Path.Combine(medDir, "recipes"));
File.WriteAllText(Path.Combine(medDir, "admins.txt"), "med_admin\n");
foreach (string recipe in new[] { "leg_brace.json", "head_support.json", "arm_splint.json", "rib_support.json", "clay.json", "pot.json" })
    File.Copy(Path.Combine("server", "recipes", recipe), Path.Combine(medDir, "recipes", recipe));
var medGame = new GameServer { DevAccountsAreAdmin = true };
medGame.Load(Path.Combine(move, "world.map"), Path.Combine("server", "items"), medDir,
             Path.Combine(medDir, "players"), "medical-test-key", medDir);
var medLink = new LoopbackLink(medGame);
var medSession = new GameSession(medLink, speech, new WorldAudio(lib, new RecordingAudioBackend(), new MixerBank()), new Screens(speech));
Check(medSession.Authenticate(new Credentials("med_player", "test-only-pass", "med@example.invalid", 1990, 1, 1), true),
      "medical: ordinary player joins");
var patient = medGame.AllPlayers().Single();
Check(!patient.Account.IsAdmin && patient.DevAdmin, "medical: dev grant alone is not an admin account");
void MedicalSend(LoopbackLink link, string command, params (string, object?)[] values)
{
    link.SendPacket(Packets.Make(command, values), Protocol.ChannelEvent);
}
const int fullMend = 6 * 60 * 60, supportedMend = 30 * 60;
patient.Health = 750;
patient.legBroken = true;
patient.BoneTicksLeft = fullMend;
patient.skullBroken = true;
patient.SkullBoneTicksLeft = fullMend;
MedicalSend(medLink, Protocol.Health);
Check(medLink.DrainIncoming().Any(p => p.Contains("leg brace") && p.Contains("head support")),
      "medical: health status tells the player which supports to use");
MedicalSend(medLink, Protocol.Craft, ("recipe", "leg_brace"));
Check(patient.LeftHand == "" && patient.RightHand == "", "medical: crafting requires ingredients");
RecipeEntry[]? ReadTestBook(LoopbackLink link)
{
    foreach (string packet in link.DrainIncoming())
    {
        using var doc = JsonDocument.Parse(packet);
        if (RecipeBook.Read(doc.RootElement) is { } entries) return entries;
    }
    return null;
}
Check(patient.Carrying.CountOf("crafting_book") == 0 && patient.LeftHand != "crafting_book", "recipe book: not granted on join");
MedicalSend(medLink, Protocol.Craft, ("book", true));
Check(ReadTestBook(medLink) is null, "recipe book: no reference from a bare shortcut or stale request");
var groundBook = medGame.Items.Place("crafting_book", patient.X, patient.Y, patient.Z);
MedicalSend(medLink, Protocol.Use);
var bookBefore = ReadTestBook(medLink);
Check(bookBefore?.Where(r => r.Category == "First aid").Select(entry => entry.Id)
    .SequenceEqual(new[] { "arm_splint", "head_support", "leg_brace", "rib_support" }) == true &&
      bookBefore.All(entry => !RecipeBook.CanMake(entry)),
      "recipe book: ground Space reads categories and all real recipes even when nothing is ready");
var legRecipe = bookBefore?.FirstOrDefault(entry => entry.Id == "leg_brace");
Check(legRecipe is not null && legRecipe.Ingredients.All(need => need.InBag == 0 && need.Required == 1) &&
      RecipeBook.Detail(legRecipe).Contains("wood: need 1, in bag 0, missing 1"),
      "recipe book: the real needed, owned and missing counts remain available");
var potRecipe = bookBefore?.FirstOrDefault(entry => entry.Id == "pot");
var potLines = potRecipe is null ? [] : RecipeBook.ReadingLines(potRecipe);
Check(potLines.Length == 5 && potLines[0].Contains("2 mud") && potLines[0].Contains("2 dirt") &&
      potLines[2].Contains("Repeat with fresh materials until you have done this 2 times") &&
      potLines[3].Contains("Hold clay in one hand and clay in the other") && potLines[^1] == "Final result: 1 pot.",
      "recipe book: pot guide lists resources, two clay batches, then the real final two-clay combination");
if (bookBefore is not null)
{
    var readForm = RecipeBook.CreateForm(bookBefore, speech);
    Check(readForm.Focused is ListControl { SelectedItem: "Containers" }, "recipe book: keyboard starts on the category list");
    readForm.Handle(GameKey.Down);
    readForm.Handle(GameKey.Tab);
    Check(readForm.Focused is ListControl { SelectedItem: "arm splint" }, "recipe book: advancing category and Tab opens its recipe list");
    readForm.Handle(GameKey.Enter);
    Check(!readForm.Done && readForm.Focused is ListControl { SelectedItem: "arm splint" }, "recipe book: Enter activates the row without closing the book or crafting");
    readForm.Handle(GameKey.Tab);
    Check(readForm.Focused is ListControl { SelectedItem: var firstLine } && firstLine.StartsWith("Gather from scratch:"), "recipe book: next Tab reads resources first");
}
Check(patient.Carrying.CountOf("leg_brace") == 0 && patient.LeftHand == "" && medGame.Items.ById(groundBook.Id) is not null,
      "recipe book: opening and reading on the ground do not craft or collect the item");
MedicalSend(medLink, Protocol.Pickup);
MedicalSend(medLink, Protocol.TakeOut, ("item", "crafting_book"), ("hand", "right"));
Check(patient.RightHand == "crafting_book" && patient.LeftHand.Length == 0 && medGame.Items.ById(groundBook.Id) is null,
      "recipe book: ordinary pickup and hold use a real item");
patient.Carrying.Add("wood"); patient.Carrying.Add("sack");
MedicalSend(medLink, Protocol.Interact);
var bookAfter = ReadTestBook(medLink);
Check(bookAfter?.Single(entry => entry.Id == "leg_brace") is { } readyBrace && RecipeBook.CanMake(readyBrace) &&
      !RecipeBook.CanMake(bookAfter.Single(entry => entry.Id == "head_support")),
      "recipe book: T with an empty other hand reads it, regardless of recipe availability");
Check(patient.Carrying.CountOf("wood") == 1 && patient.Carrying.CountOf("sack") == 1 && patient.RightHand == "crafting_book",
      "recipe book: inspecting ready recipes does not spend materials or the book");
MedicalSend(medLink, Protocol.TakeOut, ("item", "wood"), ("hand", "left"));
MedicalSend(medLink, Protocol.Interact);
Check(ReadTestBook(medLink) is null && patient.LeftHand == "wood" && patient.RightHand == "crafting_book",
    "recipe book: T will not open with an occupied other hand or consume what's held");
MedicalSend(medLink, Protocol.Hand, ("hand", "left"));
MedicalSend(medLink, Protocol.Hand, ("hand", "right"));
MedicalSend(medLink, Protocol.Drop, ("item", "crafting_book"));
MedicalSend(medLink, Protocol.Use);
Check(ReadTestBook(medLink)?.Length == 6, "recipe book: a player can drop the book and open it again with Space");
medGame.Items.Remove(medGame.Items.AtTile(patient.X, patient.Y, patient.Z)!);
MedicalSend(medLink, Protocol.Interact);
Check(medLink.DrainIncoming().Any(packet => packet.Contains("craftable") && !packet.Contains("\"book\"")),
      "recipe book: existing T fallback still sends the craftable-only packet");

MedicalSend(medLink, Protocol.Craft);
Check(medLink.DrainIncoming().Any(p => p.Contains("leg_brace")), "medical: the leg recipe is discoverable with ingredients");
MedicalSend(medLink, Protocol.Craft, ("recipe", "leg_brace"));
Check(patient.LeftHand == "leg_brace" && patient.Carrying.CountOf("wood") == 0 && patient.Carrying.CountOf("sack") == 0,
      "medical: bag crafting consumes wood and sack and puts the brace in hand");
MedicalSend(medLink, Protocol.Use);
Check(patient.LeftHand == "" && patient.BoneTicksLeft == supportedMend && patient.SkullBoneTicksLeft == fullMend && patient.Health == 750,
      "medical: leg brace is spent on the leg only, with no health refill");
Check(medLink.DrainIncoming().Any(p => p.Contains("leg brace") && p.Contains("30 seconds")),
      "medical: applying a support gives a readable confirmation");
patient.Carrying.Add("clay"); patient.Carrying.Add("sack");
MedicalSend(medLink, Protocol.TakeOut, ("item", "sack"), ("hand", "left"));
MedicalSend(medLink, Protocol.TakeOut, ("item", "clay"), ("hand", "right"));
MedicalSend(medLink, Protocol.Interact);
Check(patient.LeftHand == "head_support" && patient.RightHand == "", "medical: both hands can craft head support");
MedicalSend(medLink, Protocol.Hand, ("hand", "left")); // free the hand holding the head support
patient.Carrying.Add("clay", 2);
MedicalSend(medLink, Protocol.TakeOut, ("item", "clay"), ("hand", "left"));
MedicalSend(medLink, Protocol.TakeOut, ("item", "clay"), ("hand", "right"));
MedicalSend(medLink, Protocol.Interact);
Check(patient.LeftHand == "pot" && patient.RightHand.Length == 0, "recipe book: matching two copies in the hands makes the pot as described");
MedicalSend(medLink, Protocol.Hand, ("hand", "left")); // put the finished pot away
MedicalSend(medLink, Protocol.TakeOut, ("item", "head_support"), ("hand", "left"));
patient.skullBroken = false; patient.SkullBoneTicksLeft = 0;
MedicalSend(medLink, Protocol.Use);
Check(patient.LeftHand == "head_support" && patient.BoneTicksLeft == supportedMend,
      "medical: wrong support does not get spent or affect another injury");
patient.skullBroken = true; patient.SkullBoneTicksLeft = fullMend;
MedicalSend(medLink, Protocol.Use);
Check(patient.LeftHand == "" && patient.SkullBoneTicksLeft == supportedMend && patient.BoneTicksLeft == supportedMend,
      "medical: the head support treats only the skull fracture");
patient.Carrying.Add("head_support");
MedicalSend(medLink, Protocol.TakeOut, ("item", "head_support"));
MedicalSend(medLink, Protocol.Use);
Check(patient.LeftHand == "head_support" && patient.SkullBoneTicksLeft == supportedMend,
      "medical: no support is wasted when the fracture is already close to mending");
MedicalSend(medLink, Protocol.Hand, ("hand", "left"));
patient.ArmBoneTicksLeft = fullMend; patient.RibBoneTicksLeft = fullMend;
MedicalSend(medLink, Protocol.Health);
Check(medLink.DrainIncoming().Any(p => p.Contains("arm splint") && p.Contains("rib support")), "new fractures: health names both matching supports");
patient.Carrying.Add("wood"); patient.Carrying.Add("clay");
MedicalSend(medLink, Protocol.Craft, ("recipe", "arm_splint"));
Check(patient.LeftHand == "arm_splint" && patient.Carrying.CountOf("wood") == 0 && patient.Carrying.CountOf("clay") == 0,
      "new fractures: wood and clay make the splint");
MedicalSend(medLink, Protocol.Use);
Check(patient.LeftHand == "" && patient.ArmBoneTicksLeft == supportedMend && patient.RibBoneTicksLeft == fullMend,
      "new fractures: arm splint treats only the arm");
patient.Carrying.Add("sack", 2);
MedicalSend(medLink, Protocol.Craft, ("recipe", "rib_support"));
Check(patient.LeftHand == "rib_support" && patient.Carrying.CountOf("sack") == 0, "new fractures: two sacks make rib support through the book");
MedicalSend(medLink, Protocol.Use);
Check(patient.LeftHand == "" && patient.RibBoneTicksLeft == supportedMend && patient.ArmBoneTicksLeft == supportedMend,
      "new fractures: rib support treats only ribs");
patient.ArmBoneTicksLeft = 1; patient.RibBoneTicksLeft = 2;
medLink.Pump(3);
var mendNotices = medLink.DrainIncoming().ToArray();
Check(mendNotices.Count(p => p.Contains("player/mend", StringComparison.Ordinal)) == 2,
      "medical audio: each completed fracture recovery sends its mend sound to the affected player");
Check(!patient.ArmFractured && !patient.RibsFractured && mendNotices.Any(p => p.Contains("ribs have mended")),
      "new fractures: both timers heal naturally and speak recovery");
patient.ArmBoneTicksLeft = fullMend; patient.RibBoneTicksLeft = fullMend;
medLink.Pump(10);
int healthBeforeCommand = patient.Health;
MedicalSend(medLink, Protocol.Chat, ("text", "/heal"));
Check(patient.Health == healthBeforeCommand && patient.legBroken && patient.skullBroken,
      "medical: unranked account cannot use /heal, even with dev grant");
medLink.Pump(10);
MedicalSend(medLink, Protocol.Chat, ("text", "/bone"));
Check(patient.legBroken && patient.skullBroken, "medical: /bone cannot bypass /heal's admin gate");
var medAdmin = new LoopbackLink(medGame, peer: 2);
var medAdminSession = new GameSession(medAdmin, speech, new WorldAudio(lib, new RecordingAudioBackend(), new MixerBank()), new Screens(speech));
Check(medAdminSession.Authenticate(new Credentials("med_admin", "test-only-pass", "admin@example.invalid", 1990, 1, 1), true) &&
      medGame.AllPlayers().Any(p => p.Account.IsAdmin), "medical: administrator joins with the stored rank");
MedicalSend(medAdmin, Protocol.Chat, ("text", "/bone " + patient.Name));
Check(!patient.legBroken && !patient.skullBroken && !patient.ArmFractured && !patient.RibsFractured && patient.Health < GameServer.HealthMax,
      "medical: admin /bone mends fractures without refilling health");
patient.legBroken = true; patient.BoneTicksLeft = fullMend;
medAdmin.Pump(10);
MedicalSend(medAdmin, Protocol.Chat, ("text", "/heal " + patient.Name));
Check(!patient.legBroken && patient.Health == GameServer.HealthMax && patient.NeedsSave,
      "medical: admin /heal restores and saves health and clears fractures");
medAdmin.Close(); medLink.Close();
Check(medGame.Accounts.Load("med_player", out StoredAccount healedAccount) && healedAccount.Health == GameServer.HealthMax,
      "medical: admin healing is persisted through the normal account save");

// --- Dragging: weight slows you, wide things snag ---
string drag = Path.Combine(tmp, "drag");
Directory.CreateDirectory(drag);
File.WriteAllText(Path.Combine(drag, "world.map"), """
    general concrete test drag
    bounds 40 40 4
    spawn 0 0 0 0
    wall -1 -5 1 -5 0 6 standard a wall
    wall -1 -7 -1 -5 0 6 standard a wall
    wall 1 -7 1 -7 0 6 standard a wall
    door 0 -6 0 -6 0 6 door1 a narrow door
    wall 24 6 31 6 0 4 standard a testing wall
    wall 24 4 24 6 0 4 standard a testing side wall
    wall 26 4 26 6 0 4 standard a testing side wall
    """);
Directory.CreateDirectory(Path.Combine(drag, "items"));
File.Copy(Path.Combine("server", "items", "bike.json"), Path.Combine(drag, "items", "bike.json"));
File.Copy(Path.Combine("server", "items", "ball.json"), Path.Combine(drag, "items", "ball.json"));
var dragGame = new GameServer();
dragGame.Load(Path.Combine(drag, "world.map"), Path.Combine(drag, "items"), drag,
              Path.Combine(drag, "players"), "test-only-key", drag);
var dragLink = new LoopbackLink(dragGame);
var dragSession = new GameSession(dragLink, speech, new WorldAudio(lib, new RecordingAudioBackend(), new MixerBank()), new Screens(speech));
Check(dragSession.Authenticate(new Credentials("drag_test", "test-only-pass", "drag@example.invalid", 1990, 1, 1), true),
      "drag: player joins the world");
var dragger = dragGame.AllPlayers().Single();

// Ordinary drag: the ball follows into the tile you leave.
dragger.FacingDouble = 0;
dragGame.Items.Place("ball", 0, 1, 0);
dragLink.SendPacket(Packets.Make(Protocol.Drag), Protocol.ChannelEvent);
dragLink.Pump(3);
Check(dragger.DraggingId != 0, "drag: taking hold works");
dragLink.SendPacket(Packets.Make(Protocol.Move, ("forward", -1), ("tap", true)), Protocol.ChannelIntent);
for (int i = 0; i < 6 && dragger.Y == 0; i++) dragLink.Pump(10);
Check(dragger.Y == -1 && dragGame.Items.AtTile(0, 0, 0) is { ItemKind: "ball" },
      "drag: the ball follows into the vacated tile");

// Heavy drags are slow drags.
dragger.DraggingId = 0; // let go of the ball first
dragger.FacingDouble = 180; // south, toward the bike
dragGame.Items.Place("bike", 0, -2, 0);
dragLink.SendPacket(Packets.Make(Protocol.Drag), Protocol.ChannelEvent);
dragLink.Pump(3);
Check(dragger.DraggingId != 0, "drag: taking hold of the bike works");
dragLink.SendPacket(Packets.Make(Protocol.Move, ("forward", 1), ("tap", true)), Protocol.ChannelIntent);
double heavySpeed = 0;
for (int i = 0; i < 12; i++) { dragLink.Pump(5); heavySpeed = Math.Max(heavySpeed, dragger.MoveSpeed); }
Check(heavySpeed > 0.5 && heavySpeed < 1.6, $"drag: a 12 kg bike drags at a crawl ({heavySpeed:0.00} m/s)");
dragger.DraggingId = 0;

// Wide things catch in a doorway instead of teleporting through.
dragGame.TeleportPlayer(dragger, 0, -7, 0); dragger.FacingDouble = 0; // door at (0,-6) ahead
LooseItem heldBike = dragGame.Items.Place("bike", 0, -6, 0); // the bike stands in the doorway
dragLink.SendPacket(Packets.Make(Protocol.Drag), Protocol.ChannelEvent);
dragLink.Pump(3);
Check(dragger.DraggingId == heldBike.Id, "drag: holding the bike beside the door");
dragLink.SendPacket(Packets.Make(Protocol.Move, ("forward", -1), ("tap", true)), Protocol.ChannelIntent);
for (int i = 0; i < 10 && dragger.DraggingId != 0; i++) dragLink.Pump(10);
string snagLog = string.Join("\n", dragLink.DrainIncoming());
Check(dragger.DraggingId == 0 && snagLog.Contains("catches", StringComparison.Ordinal),
      "drag: a bike will not fit through a doorway - it catches and you let go");
Check(dragGame.Items.AtTile(0, -6, 0) is { ItemKind: "bike" }, "drag: the caught bike stays on its side of the door");
dragLink.Close();

// Loose objects move in the real world, not merely in the throw preview.
foreach (string kind in new[] { "box", "sack", "egg", "broken_egg" })
    File.Copy(Path.Combine("server", "items", kind + ".json"), Path.Combine(drag, "items", kind + ".json"));
var propGame = new GameServer();
propGame.Load(Path.Combine(drag, "world.map"), Path.Combine(drag, "items"), drag,
              Path.Combine(drag, "prop-players"), "test-only-key", drag);
var propLink = new LoopbackLink(propGame);
var propSession = new GameSession(propLink, speech, new WorldAudio(lib, new RecordingAudioBackend(), new MixerBank()), new Screens(speech));
Check(propSession.Authenticate(new Credentials("prop_test", "test-only-pass", "prop@example.invalid", 1990, 1, 1), true),
      "loose physics: player joins");
var propWalker = propGame.AllPlayers().Single();
for (int lane = 0; lane < 3; lane++)
{
    int x = lane * 5;
    string kind = new[] { "ball", "box", "sack" }[lane];
    propGame.TeleportPlayer(propWalker, x, 0, 0); propWalker.FacingDouble = 0;
    LooseItem prop = propGame.Items.Place(kind, x, 3, 0);
    for (int i = 0; i < 26; i++)
    {
        propLink.SendPacket(Packets.Make(Protocol.Move, ("forward", 1)), Protocol.ChannelIntent);
        propLink.Pump(3);
    }
    LooseBodyState position = propGame.Physics.GetLooseBody(prop.Id);
    Check(prop.Y > 3 && propGame.Items.AtTile(prop.X, prop.Y, prop.Z)?.Id == prop.Id,
          $"loose physics: walking pushes the {kind} into a new authoritative tile (propWalker {propWalker.Y}; item {position.Y:0.00})");
    if (kind == "ball") Check(!propLink.DrainIncoming().Any(p => p.Contains("balance_cue")), "ball balance: a side shove rolls the ball without a balance challenge");
}
propGame.TeleportPlayer(propWalker, 15, 3, 0);
LooseItem eggUnderfoot = propGame.Items.Place("egg", 15, 3, 0);
propLink.Pump(10);
Check(eggUnderfoot.ItemKind == "egg", "loose physics: egg does not break before its pressure timer");
propLink.Pump(35);
Check(eggUnderfoot.ItemKind == "broken_egg" && eggUnderfoot.DisplayName == propGame.Items.DisplayOf("broken_egg"),
      "loose physics: standing on an egg crushes it and refreshes its name");
propGame.TeleportPlayer(propWalker, 20, 0, 0); propWalker.FacingDouble = 0;
LooseItem tripProp = propGame.Items.Place("box", 20, 5, 0);
for (int i = 0; i < 36; i++)
{
    propLink.SendPacket(Packets.Make(Protocol.Move, ("forward", 1), ("running", true)), Protocol.ChannelIntent);
    propLink.Pump(3);
}
Check(propLink.DrainIncoming().Any(packet => packet.Contains("You trip over box")),
      "loose physics: a running contact speaks the prop that tripped you");
propGame.TeleportPlayer(propWalker, tripProp.X, tripProp.Y - 1, tripProp.Z);
propLink.SendPacket(Packets.Make(Protocol.Pickup), Protocol.ChannelEvent);
propLink.Pump(3);
Check(propGame.Items.ById(tripProp.Id) is null && propWalker.Carrying.CountOf("box") > 0,
      "loose physics: moving props still go into the bag from their updated tile");
LooseItem? testBalanceBall = null;
long StepOntoTestBall(int x)
{
    // The back and side walls hold the football in a narrow lane so a small native
    // contact offset cannot roll it clear before the leading foot reaches it. The
    // open-field case above still proves a side shove does not start balancing.
    var misses = new List<string>();
    for (int start = 2; start >= 0; start--)
    {
        propGame.TeleportPlayer(propWalker, x, start, 0);
        propWalker.FacingDouble = 0;
        if (testBalanceBall is not null) propGame.Items.Remove(testBalanceBall);
        testBalanceBall = propGame.Items.Place("ball", x, 5, 0);
        propLink.DrainIncoming();
        int topZ = propWalker.Z;
        for (int i = 0; i < 48; i++)
        {
            propLink.SendPacket(Packets.Make(Protocol.Move, ("forward", 1)), Protocol.ChannelIntent);
            propLink.Pump(3);
            topZ = Math.Max(topZ, propWalker.Z);
            foreach (string packet in propLink.DrainIncoming())
            {
                using var doc = JsonDocument.Parse(packet);
                if (Packets.Str(doc.RootElement, "outcome") == "start") return (long)Packets.Num(doc.RootElement, "id");
            }
        }
        var ball = propGame.Physics.GetLooseBody(testBalanceBall.Id);
        misses.Add($"start={start} walker={propWalker.FX:F2},{propWalker.FY:F2} maxTileZ={topZ} ball={ball.X:F2},{ball.Y:F2},{ball.Z:F2}");
    }
    Console.WriteLine("Ball balance contact diagnostics: " + string.Join("; ", misses));
    return 0;
}
void TestBalanceTap(long id, string arrow) => propLink.SendPacket(Packets.Make(Protocol.BalanceTap, ("id", id), ("arrow", arrow)), Protocol.ChannelEvent);
long balanceChallenge = StepOntoTestBall(25);
Check(balanceChallenge > 0, "ball balance: physically stepping onto a football while walking starts the challenge");
if (balanceChallenge > 0)
{
    double headingBeforeBalance = propWalker.FacingDouble;
    TestBalanceTap(balanceChallenge - 1, "right");
    TestBalanceTap(balanceChallenge, "up"); TestBalanceTap(balanceChallenge, "up"); TestBalanceTap(balanceChallenge, "up");
    TestBalanceTap(balanceChallenge, "left");
    Check(!propLink.DrainIncoming().Any(p => p.Contains("recovered")), "ball balance: a stale challenge ID and repeated same arrow don't count");
    TestBalanceTap(balanceChallenge, "down");
    Check(propLink.DrainIncoming().Any(p => p.Contains("recovered")) && propWalker.FacingDouble == headingBeforeBalance,
          "ball balance: three different arrows recover without turning or walking");
}
propLink.Pump(100);
long missedBalance = StepOntoTestBall(25);
Check(missedBalance > 0, "ball balance: another ball can be stepped onto later");
if (missedBalance > 0)
{
    propLink.Pump(240);
    var fallPackets = propLink.DrainIncoming();
    Check(fallPackets.Any(p => p.Contains("fell")) && fallPackets.Any(p => p.Contains("player/fall")), "ball balance: missing the response makes you fall with the existing fall sound");
    propLink.SendPacket(Packets.Make(Protocol.Move, ("forward", -1), ("tap", true)), Protocol.ChannelIntent);
    propLink.Pump(20);
    Check(propWalker.MoveSpeed == 0, "ball balance: the fallen player cannot move immediately");
    propLink.Pump(50);
    Check(propLink.DrainIncoming().Any(p => p.Contains("get back up")), "ball balance: the player stands up again without a hidden key");
}
propLink.Close();
// --- Real-map smoke walk: the starting home, door and all ---
var homeGame = new GameServer();
homeGame.Load(Path.Combine("server", "map", "starting.map"), Path.Combine(tmp, "home-items"),
              tmp, Path.Combine(tmp, "home-players"), "test-only-key", tmp);
var homeLink = new LoopbackLink(homeGame);
var homeSession = new GameSession(homeLink, speech, new WorldAudio(lib, new RecordingAudioBackend(), new MixerBank()), new Screens(speech));
Check(homeSession.Authenticate(new Credentials("home_test", "test-only-pass", "home@example.invalid", 1990, 1, 1), true),
      "home: player joins the starting map");
var resident = homeGame.AllPlayers().Single();
var (hx, hy, hz) = (resident.X, resident.Y, resident.Z);
// Walk to the bedroom door, open it, walk through.
var door = homeGame.Loader.Doors.Single(d => d.Name.Contains("bedroom"));
homeGame.TeleportPlayer(resident, door.Cx, door.Cy - 1, door.Cz);
resident.FacingDouble = 0;
homeLink.SendPacket(Packets.Make(Protocol.Move, ("forward", 1), ("tap", true)), Protocol.ChannelIntent);
homeLink.Pump(45);
Check(!door.IsOpen && resident.Y < door.Cy, "home: the closed door stops a walking capsule");
homeLink.SendPacket(Packets.Make(Protocol.Use), Protocol.ChannelEvent);
homeLink.Pump(3);
Check(door.IsOpen, "home: the bedroom door opens");
for (int t = 0; t < 3 && resident.Y <= door.Cy; t++)
{
    homeLink.SendPacket(Packets.Make(Protocol.Move, ("forward", 1), ("tap", true)), Protocol.ChannelIntent);
    for (int i = 0; i < 8 && resident.Y <= door.Cy; i++) homeLink.Pump(10);
}
Check(resident.Y > door.Cy, $"home: walked through the open doorway (y {resident.Y} past {door.Cy})");
Check(homeGame.World.Passable(resident.X, resident.Y, resident.Z), "home: landed in the room, not in a wall");
homeLink.Close();
// --- Eastgate and the hospital: the real map, with no teleports along the walk ---
var cityGame = new GameServer();
MapLoadResult cityMap = cityGame.Load(Path.Combine("server", "map", "starting.map"), Path.Combine("server", "items"),
    Path.Combine("server", "npcs"), Path.Combine(tmp, "city-players"), "map-test-key", "server");
Check(cityMap.Ok, "city: real map has no loader problems: " + string.Join("; ", cityMap.Problems));
Check(cityGame.World.IsWater(cityGame.World.SurfaceAt(131, 25, 0)) && cityGame.World.ZoneAt(129, 23, 0) == "Eastgate fountain" &&
      cityGame.World.ZoneAt(143, 25, 0).Contains("Hospital Avenue") && cityGame.World.Passable(143, 25, 0),
      "animals: the real Eastgate fountain holds water without affecting Hospital Avenue");
Check(cityGame.Npcs.All.Count(n => n.Animal is not null) == 6 && cityGame.Npcs.All.Any(n => n.Id == "plaza_dog" && n.Animal?.Species == AnimalSpecies.Dog),
      "animals: the shipped world loads three dogs, a deer, a rabbit and a boar");
Check((cityMap.SpawnX, cityMap.SpawnY, cityMap.SpawnZ, cityMap.SpawnFacing) == (6, 4, 0, 0), "city: original spawn is unchanged");
var cityLink = new LoopbackLink(cityGame);
var citySession = new GameSession(cityLink, speech, new WorldAudio(lib, new RecordingAudioBackend(), new MixerBank()), new Screens(speech));
Check(citySession.Authenticate(new Credentials("city_test", "test-only-pass", "city@example.invalid", 1990, 1, 1), true),
      "city: join the expanded starting map");
var visitor = cityGame.AllPlayers().Single();
Check(cityGame.Items.HasAtTile("crafting_book", 6, 5, 0) && cityGame.World.ZoneAt(6, 5, 0) == "your bedroom" &&
    visitor.Carrying.CountOf("crafting_book") == 0, "recipe book: shipped house holds a discoverable physical copy, not a player grant");
cityLink.SendPacket(Packets.Make(Protocol.Use), Protocol.ChannelEvent);
Check(ReadTestBook(cityLink)?.Length == 6, "recipe book: from original spawn, Space opens the nearby book you face");
visitor.Carrying.Add("bread");
cityLink.SendPacket(Packets.Make(Protocol.TakeOut, ("item", "bread"), ("hand", "left")), Protocol.ChannelEvent);
Check(cityLink.DrainIncoming().Any(packet => packet.Contains("items/draw/bread", StringComparison.Ordinal)),
      "item audio: taking bread out of the bag emits its draw cue");
cityLink.SendPacket(Packets.Make(Protocol.Use), Protocol.ChannelEvent);
Check(visitor.LeftHand.Length == 0 && cityLink.DrainIncoming().Any(packet => packet.Contains("player/eat", StringComparison.Ordinal)),
      "item audio: using bread consumes it and emits the eat cue");
visitor.RightHand = "juice_box";
cityLink.SendPacket(Packets.Make(Protocol.Use), Protocol.ChannelEvent);
Check(visitor.RightHand.Length == 0 && cityLink.DrainIncoming().Any(packet => packet.Contains("player/drink", StringComparison.Ordinal)),
      "item audio: using a juice box consumes it and emits the drink cue");
void CityUse() => cityLink.SendPacket(Packets.Make(Protocol.Use), Protocol.ChannelEvent);
bool CityWalk(int tx, int ty)
{
    if (visitor.X != tx && visitor.Y != ty) return false;
    visitor.FacingDouble = visitor.X < tx ? 90 : visitor.X > tx ? 270 : visitor.Y < ty ? 0 : 180;
    int tiles = Math.Abs(visitor.X - tx) + Math.Abs(visitor.Y - ty);
    for (int i = 0; i < tiles; i++)
    {
        int x = visitor.X, y = visitor.Y;
        cityLink.SendPacket(Packets.Make(Protocol.Move, ("forward", 1), ("tap", true)), Protocol.ChannelIntent);
        cityLink.Pump(32);
        if ((visitor.X, visitor.Y) == (x, y)) return false;
    }
    return (visitor.X, visitor.Y, visitor.Z) == (tx, ty, 0);
}
var showerDevice = new RecordingAudioBackend();
using (var showerSession = new GameSession(cityLink, speech, new WorldAudio(realLib, showerDevice, new MixerBank()), new Screens(speech)))
{
    showerSession.HandlePacket(Packets.Make(Protocol.Joined, ("shower", true)));
    showerSession.HandlePacket(Packets.Make(Protocol.State, ("shower", true)));
    Check(showerDevice.StartedSounds.Count(s => s.Entry == "shower/shower.ogg" && s.Loop) == 1,
          "shower audio: entry starts one loop and repeated snapshots do not restart it");
    showerSession.HandlePacket(Packets.Make(Protocol.State, ("shower", false)));
    Check(showerDevice.StartedSounds.All(s => !s.Voice.IsPlaying), "shower audio: leaving stops its loop");
}
Check(CityWalk(4, 4) && CityWalk(4, 11), "city: original bedroom route works");
CityUse();
Check(CityWalk(4, 16) && CityWalk(83, 16) && cityGame.World.ZoneAt(visitor.X, visitor.Y, 0) == "Eastgate Main Street",
      $"city: walk from the house to Eastgate Main Street ({visitor.X}, {visitor.Y})");
Check(CityWalk(101, 16) && CityWalk(101, 10), "city: the market doors face Main Street");
CityUse();
Check(CityWalk(101, 3) && cityGame.World.ZoneAt(101, 3, 0) == "Eastgate Market Hall", "city: walk in from Main Street to the market seller");
visitor.Money = 100;
cityLink.SendPacket(Packets.Make(Protocol.Buy, ("npc", "eastgate_market"), ("item", "sack")), Protocol.ChannelEvent);
Check(visitor.Carrying.CountOf("sack") == 1 && visitor.Money == 88, "city: the market sells crafting supplies through existing trade");
cityLink.SendPacket(Packets.Make(Protocol.Buy, ("npc", "eastgate_market"), ("item", "whistle")), Protocol.ChannelEvent);
Check(visitor.Carrying.CountOf("whistle") == 1 && visitor.Money == 82, "whistle: Eastgate Market sells the whistle");
cityLink.SendPacket(Packets.Make(Protocol.TakeOut, ("item", "whistle"), ("hand", "right")), Protocol.ChannelEvent);
cityLink.DrainIncoming();
int beforeWhistleHealth = visitor.Health, beforeWhistleMoney = visitor.Money;
CityUse(); CityUse();
var whistlePackets = cityLink.DrainIncoming();
Check(whistlePackets.Count == 1 && whistlePackets.Single().Contains("items/use/whistle") && whistlePackets.Single().Contains("heard"),
      "whistle: Space sends only audio; repeat presses cannot pile up the same blast");
Check(visitor.RightHand == "whistle" && visitor.Health == beforeWhistleHealth && visitor.Money == beforeWhistleMoney,
      "whistle: use does not consume the whistle, change health or spend coins");
cityLink.Pump(42); cityLink.DrainIncoming(); CityUse();
Check(cityLink.DrainIncoming().Count(p => p.Contains("items/use/whistle")) == 1, "whistle: the next deliberate blow works");
cityLink.SendPacket(Packets.Make(Protocol.Hand, ("hand", "right")), Protocol.ChannelEvent);
Check(visitor.RightHand == "" && visitor.Carrying.CountOf("whistle") == 1, "whistle: stow it to use other items or doors normally");

Check(CityWalk(101, 16) && CityWalk(126, 16) && CityWalk(126, 11), "city: the public library doors face Main Street");
CityUse();
Check(CityWalk(126, 8) && cityGame.World.ZoneAt(126, 8, 0) == "Eastgate Public Library", "city: library is enterable from the street");
Check(CityWalk(126, 16) && CityWalk(155, 16) && CityWalk(155, -9) && CityWalk(160, -9), "study map: from Main Street through the transit stop to the university");
CityUse();
Check(CityWalk(160, -16) && cityGame.World.ZoneAt(visitor.X, visitor.Y, 0).Contains("University registrar"),
    "study map: a live door and walkable hall lead to the registrar");
Check(CityWalk(160, -9) && CityWalk(155, -9) && CityWalk(155, 16) && CityWalk(126, 16), "study map: can return from the registrar without teleporting");
Check(CityWalk(126, 16) && CityWalk(143, 16) && CityWalk(143, 29), "city: Hospital Avenue leads from Main Street to the hospital doors");
var mainHospitalDoor = cityGame.Loader.Doors.Single(d => d.Name == "the Eastgate General Hospital main doors");
Check(!mainHospitalDoor.IsOpen && !CityWalk(143, 30), "hospital: the real main door blocks entry while shut");
CityUse();
Check(mainHospitalDoor.IsOpen && CityWalk(143, 31), "hospital: Space opens the main door from the city and you can walk inside");
CityUse();
Check(!mainHospitalDoor.IsOpen, "hospital: the main door is reachable from the inside too");
CityUse();
Check(mainHospitalDoor.IsOpen && CityWalk(143, 33), "hospital: the inside approach can reopen a shut main door");
cityLink.DrainIncoming(); CityUse();
Check(cityLink.DrainIncoming().Any(p => p.Contains("Reception and waiting are on the left")), "hospital: the lobby sign reads out directions");
Check(CityWalk(143, 60) && CityWalk(146, 60), "hospital: walk through the hall and cross-corridor to the pharmacy");
CityUse();
Check(CityWalk(159, 60) && cityGame.World.ZoneAt(visitor.X, visitor.Y, 0).Contains("pharmacy"), "hospital: pharmacy has a working door and named floor");
var pharmacyStock = cityGame.Npcs.All.Single(n => n.Id == "eastgate_pharmacy").Sells;
var marketStock = cityGame.Npcs.All.Single(n => n.Id == "eastgate_market").Sells;
Check(pharmacyStock.Keys.Order().SequenceEqual(new[] { "arm_splint", "head_support", "health_pill", "leg_brace", "rib_support" }) &&
      pharmacyStock["leg_brace"] > marketStock["wood"] + marketStock["sack"] &&
      pharmacyStock["head_support"] > marketStock["clay"] + marketStock["sack"] &&
      pharmacyStock["arm_splint"] > marketStock["wood"] + marketStock["clay"] && pharmacyStock["rib_support"] > 2 * marketStock["sack"],
      "hospital: pharmacy stocks medical items while market materials make crafting cheaper");
void PharmacyBuy(string item) => cityLink.SendPacket(Packets.Make(Protocol.Buy, ("npc", "eastgate_pharmacy"), ("item", item)), Protocol.ChannelEvent);
void CityHold(string item, string hand) => cityLink.SendPacket(Packets.Make(Protocol.TakeOut, ("item", item), ("hand", hand)), Protocol.ChannelEvent);
PharmacyBuy("leg_brace"); PharmacyBuy("head_support"); PharmacyBuy("health_pill");
Check(visitor.Carrying.CountOf("leg_brace") == 1 && visitor.Carrying.CountOf("head_support") == 1 && visitor.Carrying.CountOf("health_pill") == 1 && visitor.Money == 24,
      "hospital: a player can buy both supports and a pill at the pharmacy");
CityHold("leg_brace", "left"); CityHold("health_pill", "right");
visitor.Health = 750;
visitor.skullBroken = true; visitor.SkullBoneTicksLeft = 21000;
cityLink.DrainIncoming(); CityUse();
Check(visitor.Health == 850 && visitor.RightHand == "" && visitor.LeftHand == "leg_brace" && visitor.SkullBoneTicksLeft == 21000 && visitor.NeedsSave,
      "hospital: held pill is spent, restores ten percentage points and leaves fractures alone");
Check(cityLink.DrainIncoming().Any(p => p.Contains("Your health is now 85 percent")), "hospital: using a pill announces resulting health");
PharmacyBuy("health_pill"); CityHold("health_pill", "right"); visitor.Health = GameServer.HealthMax;
cityLink.DrainIncoming(); CityUse();
Check(visitor.RightHand == "health_pill" && cityLink.DrainIncoming().Any(p => p.Contains("Your health is already full")),
      "hospital: a pill is not spent at full health");
visitor.Health = GameServer.HealthMax - 30; CityUse();
Check(visitor.Health == GameServer.HealthMax && visitor.RightHand == "", "hospital: pills cap health at the maximum");
visitor.legBroken = true; visitor.BoneTicksLeft = 21000;
CityUse();
Check(visitor.LeftHand == "" && visitor.BoneTicksLeft == 30 * 60 && visitor.SkullBoneTicksLeft == 21000,
      "hospital: a bought brace works the same as a crafted brace");
visitor.Money = 54;
PharmacyBuy("arm_splint"); PharmacyBuy("rib_support");
Check(visitor.Carrying.CountOf("arm_splint") == 1 && visitor.Carrying.CountOf("rib_support") == 1 && visitor.Money == 0,
      "new fractures: both new supports can be bought at the live pharmacy counter");
Check(CityWalk(143, 60) && CityWalk(143, 53) && CityWalk(113, 53), "hospital: a continuous route leads to the emergency doors");
var emergencyDoor = cityGame.Loader.Doors.Single(d => d.Name == "the Eastgate General Hospital emergency doors");
CityUse();
Check(emergencyDoor.IsOpen && CityWalk(110, 53), "hospital: the emergency doors lead back to the city");

// With the doors unlocked, each department has a connected walkable floor.
foreach (Door hospitalDoor in cityGame.Loader.Doors.Where(d => d.Cx >= 112)) { hospitalDoor.IsOpen = true; hospitalDoor.Apply(); }
var seenHospital = new HashSet<(int X, int Y)> { (143, 30) };
var hospitalTiles = new Queue<(int X, int Y)>();
hospitalTiles.Enqueue((143, 30));
while (hospitalTiles.TryDequeue(out var point))
    foreach (var (dx, dy) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1) })
    {
        var pos = (X: point.X + dx, Y: point.Y + dy);
        if (pos.X < 112 || pos.X > 174 || pos.Y < 30 || pos.Y > 76 || !cityGame.World.Passable(pos.X, pos.Y, 0) || !seenHospital.Add(pos)) continue;
        hospitalTiles.Enqueue(pos);
    }
foreach (var (name, x, y) in new[] { ("reception", 130, 36), ("outpatient clinic", 167, 37), ("triage", 132, 46), ("imaging", 155, 46),
    ("emergency treatment", 136, 61), ("pharmacy", 159, 60), ("inpatient ward", 135, 69), ("recovery ward", 158, 69) })
    Check(seenHospital.Contains((x, y)) && cityGame.World.ZoneAt(x, y, 0).Contains(name, StringComparison.Ordinal), $"hospital: {name} is reachable and announced");
Check(cityGame.Npcs.All.Where(npc => npc.Id.StartsWith("eastgate_", StringComparison.Ordinal))
    .All(npc => cityGame.World.Passable(npc.X, npc.Y, 0) && npc.Schedule.All(stop => cityGame.World.Passable(stop.X, stop.Y, 0))),
    "city: staff and market seller stand and end their routes on open floor");
Check(new[] { (168, 46), (170, 46), (171, 43), (136, 37), (131, 37), (141, 65), (153, 36), (158, 36), (131, 61), (124, 61), (132, 70), (158, 70) }
    .All(seenHospital.Contains), "work: training, pickup and bedside targets are on connected hospital floors");
void LandmarkRequest(LoopbackLink link, string op, string name = "", int fakeX = 0) =>
    link.SendPacket(Packets.Make(Protocol.Landmark, ("op", op), ("name", name), ("x", fakeX)), Protocol.ChannelEvent);
cityLink.DrainIncoming();
LandmarkRequest(cityLink, "save", "Hospital, west; door", fakeX: 777);
Check(cityLink.DrainIncoming().Any(packet => packet.Contains("Saved landmark: Hospital, west; door")), "landmarks: arbitrary named spot is saved");
LandmarkRequest(cityLink, "save", "hospital, WEST; door");
Check(cityLink.DrainIncoming().Any(packet => packet.Contains("already exists")), "landmarks: a duplicate cannot overwrite a spot silently");
LandmarkRequest(cityLink, "list");
Check(cityLink.DrainIncoming().Any(packet => packet.Contains("Hospital, west; door")), "landmarks: list preserves punctuation in names");
LandmarkRequest(cityLink, "guide", "Hospital, west; door");
Check(cityLink.DrainIncoming().Any(packet => packet.Contains("\"dx\":0") && packet.Contains("\"mode\":\"landmark\"")),
      "landmarks: server records actual position rather than the supplied fake coordinate");
cityLink.Close();
Check(cityGame.Accounts.Load("city_test", out StoredAccount citySave) && (citySave.X, citySave.Y, citySave.Z) == (110, 53, 0),
      "city: new coordinates save with the existing account format");
var landmarkLink = new LoopbackLink(cityGame, peer: 2);
var landmarkSession = new GameSession(landmarkLink, speech, new WorldAudio(lib, new RecordingAudioBackend(), new MixerBank()), new Screens(speech));
Check(landmarkSession.Authenticate(new Credentials("city_test", "test-only-pass", "city@example.invalid", 1990, 1, 1), false), "landmarks: owner signs back in");
var landmarkOwner = cityGame.AllPlayers().Single();
cityGame.TeleportPlayer(landmarkOwner, 100, 53, 0);
landmarkOwner.FacingDouble = 15;
LandmarkRequest(landmarkLink, "guide", "Hospital, west; door");
Check(landmarkLink.DrainIncoming().Any(packet => packet.Contains("\"dx\":10") && packet.Contains("\"facing\":15")) && landmarkOwner.X == 100,
      "landmarks: persisted guidance uses current position and heading without moving the player");
Check(GameSession.LandmarkCue("Home", 10, 0, 2, 15, SizingMetric.Metres).Contains("to your right") &&
      GameSession.LandmarkCue("Home", 10, 0, 2, 15, SizingMetric.Metres).Contains("above you"),
      "landmarks: speech handles non-cardinal facing and another level");
Eq("You are at Home.", GameSession.LandmarkCue("Home", 0, 0, 0, 0, SizingMetric.Metres), "landmarks: arrival is reported on demand");
var bystanderLandmarks = new LoopbackLink(cityGame, peer: 3);
var landmarkBystanderSession = new GameSession(bystanderLandmarks, speech, new WorldAudio(lib, new RecordingAudioBackend(), new MixerBank()), new Screens(speech));
Check(landmarkBystanderSession.Authenticate(new Credentials("not_owner", "test-only-pass", "other@example.invalid", 1990, 1, 1), true), "landmarks: a second account joins");
LandmarkRequest(bystanderLandmarks, "list");
Check(bystanderLandmarks.DrainIncoming().Any(packet => packet.Contains("\"names\":[]")), "landmarks: another account cannot see the owner's markers");
bystanderLandmarks.Close();
LandmarkRequest(landmarkLink, "remove", "Hospital, west; door");
Check(cityGame.Accounts.Load("city_test", out var noLandmark) && noLandmark.LandmarkData == "",
      "landmarks: deleting a spot persists immediately");
landmarkLink.Close();

// --- NPC care: real Jolt bike and kicked-object contacts, care and payment ---
string careDir = Path.Combine(tmp, "npc-care");
Directory.CreateDirectory(careDir);
File.WriteAllText(Path.Combine(careDir, "world.map"), """
    general concrete care test world
    bounds 50 40 8
    spawn 0 0 0 0
    zone 9 10 18 22 0 6 linoleum hospital reception and waiting room
    wall 8 9 10 9 0 6 brick reception south wall
    door 11 9 14 9 0 6 door1 reception entrance
    wall 15 9 19 9 0 6 brick reception south wall
    """);
File.WriteAllText(Path.Combine(careDir, "bike_target.json"), """
    { "id": "bike_target", "name": "Casey", "at": { "x": 0, "y": 7 } }
    """);
File.WriteAllText(Path.Combine(careDir, "ball_target.json"), """
    { "id": "ball_target", "name": "Morgan", "at": { "x": 20, "y": 4 } }
    """);
File.WriteAllText(Path.Combine(careDir, "throw_target.json"), """
    { "id": "throw_target", "name": "Casey", "at": { "x": -20, "y": 1 } }
    """);
GameServer StartCareGame()
{
    var server = new GameServer();
    server.Load(Path.Combine(careDir, "world.map"), Path.Combine("server", "items"), careDir,
        Path.Combine(careDir, "players"), "test-care-key", careDir);
    return server;
}
var careGame = StartCareGame();
var careLink = new LoopbackLink(careGame);
var careSession = new GameSession(careLink, speech, new WorldAudio(lib, new RecordingAudioBackend(), new MixerBank()), new Screens(speech));
var careCreds = new Credentials("care_test", "test-only-pass", "care@example.invalid", 1990, 1, 1);
Check(careSession.Authenticate(careCreds, true), "npc care: player joins care test world");
var careRider = careGame.AllPlayers().Single();
void CareSend(string action, params (string, object?)[] fields) => careLink.SendPacket(Packets.Make(action, fields), Protocol.ChannelEvent);
bool CareWalk(int tx, int ty)
{
    if (careRider.X != tx && careRider.Y != ty) return false;
    careRider.FacingDouble = careRider.X < tx ? 90 : careRider.X > tx ? 270 : careRider.Y < ty ? 0 : 180;
    int tiles = Math.Abs(careRider.X - tx) + Math.Abs(careRider.Y - ty);
    for (int i = 0; i < tiles; i++) { CareSend(Protocol.Move, ("forward", 1), ("tap", true)); careLink.Pump(38); }
    return (careRider.X, careRider.Y, careRider.Z) == (tx, ty, 0);
}
Check(CareWalk(0, 6) && !careRider.NeedsSave, "npc care: ordinary walk to an NPC doesn't create an injury");
CareSend(Protocol.Move, ("forward", 1), ("tap", true)); careLink.Pump(45);
CareSend(Protocol.Health);
Check(!careLink.DrainIncoming().Any(p => p.Contains("patient to bring")), "npc care: a walking bump does not injure people");
careGame.TeleportPlayer(careRider, 0, 0, 0); careRider.FacingDouble = 0;
careGame.Items.Place("bike", -2, 0, 0);
CareSend(Protocol.Mount);
Check(careRider.RidingKind == "bike", "npc care: player mounts the bike");
var injuryLog = new List<string>();
for (int i = 0; i < 25 && !injuryLog.Any(p => p.Contains("Casey is injured")); i++)
{
    CareSend(Protocol.Ride, ("drive", 1)); careLink.Pump(5);
    injuryLog.AddRange(careLink.DrainIncoming());
}
Check(injuryLog.Count(p => p.Contains("Casey is injured")) == 1 && careRider.Money == 20,
      $"npc care: real bike collision creates one obligation and no debit (careRider {careRider.X}, {careRider.Y})");
int npcWarnIndex = injuryLog.FindIndex(p => p.Contains("npc_ambient") && p.Contains("warning") && p.Contains("Casey"));
Check(npcWarnIndex >= 0 && npcWarnIndex < injuryLog.FindIndex(p => p.Contains("Casey is injured")) &&
      injuryLog.Count(p => p.Contains("npc_ambient") && p.Contains("warning")) == 1,
    "npc life: a real approaching bicycle gets one NPC shout before the collision");
int warningSound = injuryLog.FindIndex(p => p.Contains("player/bikewarning"));
Check(warningSound > npcWarnIndex && warningSound < injuryLog.FindIndex(p => p.Contains("Casey is injured")) &&
      injuryLog.Count(p => p.Contains("player/bikewarning")) == 1 && realLib.Has("player/bikewarning"),
    "npc life: the positional warning clip plays once at the NPC before impact, in addition to accessible speech");
CareSend(Protocol.Dismount);
// Pick up the patient from the side rather than walk through the dropped bike.
careGame.TeleportPlayer(careRider, 2, 7, 0);
CareSend(Protocol.Talk);
Check(careLink.DrainIncoming().Any(p => p.Contains("You pick up Casey")), "npc care: enter with free hands picks up the injured NPC");
CareSend(Protocol.Jump);
Check(!careRider.Airborne && careLink.DrainIncoming().Any(p => p.Contains("occupied carrying a patient")), "npc care: carrying prevents jumping and leaves an accessible explanation");
Check(CareWalk(12, 7) && CareWalk(12, 8), "npc care: carry the patient to the hospital without a teleport");
CareSend(Protocol.Use);
Check(CareWalk(12, 11), "npc care: the normal entrance door works while carrying");
CareSend(Protocol.Talk);
Check(careRider.Money == 8 && careLink.DrainIncoming().Any(p => p.Contains("takes Casey into care. You paid 12 coins")),
      "npc care: reception takes the patient and charges exactly once");
CareSend(Protocol.Talk);
Check(careRider.Money == 8, "npc care: repeating intake does not double-charge");
careLink.Pump(1830);
CareSend(Protocol.Nearby);
Check(careLink.DrainIncoming().Any(p => p.Contains("Casey") && p.Contains("nearby_reply")), "npc care: treated NPC returns after recovery");

careGame.TeleportPlayer(careRider, 20, 0, 0); careRider.FacingDouble = 0;
careGame.Items.Place("ball", 20, 1, 0);
CareSend(Protocol.Use); careLink.Pump(4);
Check(careLink.DrainIncoming().Any(p => p.Contains("Morgan is injured")), "npc care: hard kicked ball creates an obligation using its Jolt hit");
careGame.TeleportPlayer(careRider, 20, 2, 0);
CareSend(Protocol.Talk);
Check(careLink.DrainIncoming().Any(p => p.Contains("You pick up Morgan")), "npc care: player can carry the ball-impact patient");
Check(CareWalk(12, 2) && CareWalk(12, 7), "npc care: carry the second patient along the road");
careLink.Close();
var careRestart = StartCareGame();
var resumedCareLink = new LoopbackLink(careRestart);
var resumedCareSession = new GameSession(resumedCareLink, speech, new WorldAudio(lib, new RecordingAudioBackend(), new MixerBank()), new Screens(speech));
Check(careRestart.Npcs.All.Single(n => n.Id == "ball_target").X == 12, "npc care: offline injured NPC persists at the last safe drop tile after restart");
var helperLink = new LoopbackLink(careRestart, peer: 2);
var helperSession = new GameSession(helperLink, speech, new WorldAudio(lib, new RecordingAudioBackend(), new MixerBank()), new Screens(speech));
Check(helperSession.Authenticate(new Credentials("not_liable", "test-only-pass", "helper@example.invalid", 1990, 1, 1), true),
      "npc care: a second player joins");
careRestart.TeleportPlayer(careRestart.AllPlayers().Single(), 13, 7, 0);
helperLink.SendPacket(Packets.Make(Protocol.Talk), Protocol.ChannelEvent);
Check(helperLink.DrainIncoming().Any(p => p.Contains("waiting for the player responsible")), "npc care: a bystander cannot inherit or clear the bill");
helperLink.Close();
Check(resumedCareSession.Authenticate(careCreds, false), "npc care: saved account signs back in after restart");
careLink = resumedCareLink; careRider = careRestart.AllPlayers().Single();
CareSend(Protocol.Health);
Check(careLink.DrainIncoming().Any(p => p.Contains("1 patient to bring")), "npc care: status reports the saved responsibility after restart");
CareSend(Protocol.Talk);
Check(careLink.DrainIncoming().Any(p => p.Contains("You pick up Morgan")), "npc care: resume transport after rejoining");
Check(CareWalk(12, 8), "npc care: return to the hospital entrance");
CareSend(Protocol.Use);
Check(CareWalk(12, 11), "npc care: carry the patient into reception after restart");
CareSend(Protocol.Talk);
Check(careRider.Money == 8 && careLink.DrainIncoming().Any(p => p.Contains("takes Morgan into care. You owe 12 coins")),
      "npc care: care goes ahead for a player short on coins and an unpaid bill remains");
CareSend(Protocol.Talk);
Check(careRider.Money == 8 && careLink.DrainIncoming().Any(p => p.Contains("need 12 coins")), "npc care: underfunded payment does not charge anything");
careLink.Close();
var billRestart = StartCareGame(); careLink = new LoopbackLink(billRestart);
var billSession = new GameSession(careLink, speech, new WorldAudio(lib, new RecordingAudioBackend(), new MixerBank()), new Screens(speech));
Check(billSession.Authenticate(careCreds, false), "npc care: account with an unpaid bill survives restart");
careRider = billRestart.AllPlayers().Single();
CareSend(Protocol.Health);
Check(careLink.DrainIncoming().Any(p => p.Contains("owe 12 coins for care")), "npc care: unpaid bill survives restart and appears in health status");
careRider.Money += 10;
CareSend(Protocol.Talk);
Check(careRider.Money == 6 && careLink.DrainIncoming().Any(p => p.Contains("Remaining bills: 0 coins")), "npc care: reception settles the bill when the player can afford it");
CareSend(Protocol.Talk);
Check(careRider.Money == 6, "npc care: settled bill cannot charge again");
Check(billRestart.Accounts.Load("care_test", out var clearedCare) && clearedCare.NpcCareData.Length == 0 && clearedCare.Money == 6,
      "npc care: settling the bill atomically saves the debit and clears the case");
billRestart.TeleportPlayer(careRider, -20, 0, 0); careRider.FacingDouble = 0;
careRider.Carrying.Add("wood");
CareSend(Protocol.TakeOut, ("item", "wood"), ("hand", "left"));
CareSend(Protocol.Throw, ("hand", "left")); careLink.Pump(2);
Check(careLink.DrainIncoming().Any(p => p.Contains("Casey is injured")), "npc care: a real harmful throw can injure an NPC");
CareSend(Protocol.Talk);
Check(careLink.DrainIncoming().Any(p => p.Contains("You pick up Casey")),
      "npc care: an impact identifies the actual NPC even when two share the same name");
careLink.Close();
Directory.Delete(tmp, recursive: true);
// --- Animals: real loopback actions and paths around a wall ---
string animalDir = Path.Combine(tmp, "animal-cases");
Directory.CreateDirectory(animalDir);
File.WriteAllText(Path.Combine(animalDir, "world.map"), """
    general grass animal test plain
    bounds 32 32 4
    spawn -7 0 0 0
    wall 0 -4 0 4 0 4 brick a test wall
    tile 8 -1 9 1 0 1 shallow a test fountain
    zone 20 20 22 22 0 2 standard hospital reception and waiting room
    """);
void AddAnimalFixture(string name, string species, int x, int y, int hunger, int thirst) => File.WriteAllText(
    Path.Combine(animalDir, name + ".json"), JsonSerializer.Serialize(new { id = name, name, at = new { x, y }, animal = new { species, hunger, thirst } }));
AddAnimalFixture("Test dog", "dog", -5, 0, 65, 44);
AddAnimalFixture("Test deer", "deer", -6, -3, 30, 96);
AddAnimalFixture("Test boar", "boar", 15, -8, 25, 25);
var animalGame = new GameServer();
var animalMap = animalGame.Load(Path.Combine(animalDir, "world.map"), Path.Combine("server", "items"),
    animalDir, Path.Combine(animalDir, "players"), "animal-test-key", animalDir);
var keeperLink = new LoopbackLink(animalGame);
var keeperSession = new GameSession(keeperLink, speech, new WorldAudio(lib, new RecordingAudioBackend(), new MixerBank()), new Screens(speech));
Check(animalMap.Ok && keeperSession.Authenticate(new Credentials("keeper", "test-only-pass", "keeper@example.invalid", 1990, 1, 1), true),
      "animals: animal case loads and player joins");
var keeper = animalGame.AllPlayers().Single();
Npc testDog = animalGame.Npcs.All.Single(n => n.Animal?.Species == AnimalSpecies.Dog);
Npc testDeer = animalGame.Npcs.All.Single(n => n.Animal?.Species == AnimalSpecies.Deer);
Npc testBoar = animalGame.Npcs.All.Single(n => n.Animal?.Species == AnimalSpecies.Boar);
void AnimalPacket(string op, Npc? target = null, string from = "", string item = "") => keeperLink.SendPacket(
    Packets.Make(Protocol.Animal, ("op", op), ("id", target?.Id ?? ""), ("from", from), ("item", item)), Protocol.ChannelEvent);
AnimalPacket("list");
Check(keeperLink.DrainIncoming().Any(p => p.Contains("animal_menu") && p.Contains("Test dog") && p.Contains("Dx")),
      "animals: F7 request returns names and relative direction data");
AnimalPacket("inspect", testDog);
Check(keeperLink.DrainIncoming().Any(p => p.Contains("Test dog:") && p.Contains("hungry") && p.Contains("calm")),
      "animals: in-game condition announces hunger and mood");
animalGame.TeleportPlayer(keeper, testDog.X - 1, testDog.Y, testDog.Z);
keeper.Carrying.Add("bread"); keeper.Carrying.Add("stone"); keeper.RightHand = "water_bottle";
AnimalPacket("feed_options", testDog);
Check(keeperLink.DrainIncoming().Any(p => p.Contains("animal_supply") && p.Contains("bread") && !p.Contains("stone")),
      "animals: feeding menu lists suitable food, not arbitrary items");
double fedHunger = testDog.Animal!.Hunger;
AnimalPacket("feed", testDog, "bag", "stone");
Check(keeper.Carrying.CountOf("stone") == 1 && testDog.Animal.Hunger == fedHunger, "animals: invalid food does not get consumed");
AnimalPacket("feed", testDog, "bag", "bread");
Check(keeper.Carrying.CountOf("bread") == 0 && testDog.Animal.Hunger < fedHunger && keeperLink.DrainIncoming().Any(p => p.Contains("eats the bread")),
      "animals: feeding from the bag lowers hunger and spends only the chosen food");
double oldThirst = testDog.Animal.Thirst;
AnimalPacket("water", testDog, "right", "water_bottle");
Check(keeper.RightHand == "" && testDog.Animal.Thirst < oldThirst, "animals: giving held water lowers thirst and spends the selected bottle");
var deerStart = (testDeer.X, testDeer.Y);
var dogStart = (testDog.X, testDog.Y);
animalGame.TeleportPlayer(keeper, 5, 0, 0);
keeper.LeftHand = "whistle";
MedicalSend(keeperLink, Protocol.Use);
Check(testDog.Animal.CalledBy == keeper.PeerId && (testDog.X, testDog.Y) == dogStart && keeper.LeftHand == "whistle" &&
      keeperLink.DrainIncoming().Any(p => p.Contains("heard your whistle")), "animals: the whistle calls a reachable dog without teleporting or consuming the whistle");
bool dogPassedWallEnd = false, deerReachedWater = false, deerPassedWallEnd = false;
for (int i = 0; i < 70; i++)
{
    keeperLink.Pump(10);
    if (testDog.X == 0 && Math.Abs(testDog.Y) > 4) dogPassedWallEnd = true;
    if (testDeer.X == 0 && Math.Abs(testDeer.Y) > 4) deerPassedWallEnd = true;
    deerReachedWater |= animalGame.World.IsWater(animalGame.World.SurfaceAt(testDeer.X, testDeer.Y, testDeer.Z));
}
Check(dogPassedWallEnd && testDog.Within(keeper.X, keeper.Y, 2) && testDog.Animal.Activity == "beside the caller",
      $"animals: dog follows an actual detour and waits by the caller ({testDog.X},{testDog.Y})");
Check(deerPassedWallEnd && deerReachedWater && testDeer.Animal!.Thirst < 75 && (testDeer.X, testDeer.Y) != deerStart,
      $"animals: thirsty deer finds the route around the wall and drinks without a player action ({testDeer.X},{testDeer.Y}; {testDeer.Animal!.Thirst:0})");
keeper.LeftHand = "";
animalGame.TeleportPlayer(keeper, 9, 0, 0); keeper.Thirst = 70;
MedicalSend(keeperLink, Protocol.Use);
Check(keeper.Thirst == 35 && keeperLink.DrainIncoming().Any(p => p.Contains("drink from the water")), "animals: fountain water is usable by players too");
var witnessLink = new LoopbackLink(animalGame, peer: 2);
var witnessSession = new GameSession(witnessLink, speech, new WorldAudio(lib, new RecordingAudioBackend(), new MixerBank()), new Screens(speech));
Check(witnessSession.Authenticate(new Credentials("witness", "test-only-pass", "witness@example.invalid", 1990, 1, 1), true), "animals: a second player joins");
var witness = animalGame.AllPlayers().Single(p => p != keeper);
animalGame.TeleportPlayer(keeper, testBoar.X - 1, testBoar.Y, testBoar.Z);
animalGame.TeleportPlayer(witness, testBoar.X + 1, testBoar.Y, testBoar.Z);
int boarBefore = testBoar.Animal!.Health, keeperBefore = keeper.Health, witnessBefore = witness.Health;
AnimalPacket("attack", testBoar);
AnimalPacket("attack", testBoar);
Check(testBoar.Animal.Health == boarBefore - 16 && testBoar.Animal.AngryAt == keeper.PeerId && testBoar.Animal.Activity == "defensive",
      "animals: the in-range attack causes damage and anger, with a server cooldown");
keeperLink.Pump(90);
Check(keeper.Health < keeperBefore && witness.Health == witnessBefore && keeperLink.DrainIncoming().Any(p => p.Contains("lunges at you")),
      "animals: a provoked boar can hit the attacker, not a bystander");
MedicalSend(keeperLink, Protocol.Health);
Check(!keeperLink.DrainIncoming().Any(p => p.Contains("patient") || p.Contains("owe")), "animals: animal combat never produces a human hospital bill");
animalGame.TeleportPlayer(keeper, 20, -16, 0); keeper.FacingDouble = 0;
(testBoar.X, testBoar.Y, testBoar.Z) = (20, -13, 0);
int beforeKick = testBoar.Animal.Health;
animalGame.Items.Place("ball", 20, -15, 0);
MedicalSend(keeperLink, Protocol.Use);
Check(testBoar.Animal.Health < beforeKick && keeperLink.DrainIncoming().Any(p => p.Contains("Test boar is hurt")),
      "animals: a real Jolt football impact hurts the right animal through its stable ID");
keeperLink.Close(); witnessLink.Close();

// --- Work: real saved wages, a physical courier circuit, and bedside supply runs ---
string workSaves = Path.Combine(tmp, "work-saves");
GameServer LoadWorkGame()
{
    var game = new GameServer();
    game.Load("server/map/starting.map", "server/items", "server/npcs", workSaves, "work-test-key", "server");
    return game;
}
var workGame = LoadWorkGame();
var workLink = new LoopbackLink(workGame);
var workCredentials = new Credentials("work_test", "test-work-pass", "work@example.invalid", 1990, 1, 1);
GameSession WorkSession(LoopbackLink link) => new(link, speech, new WorldAudio(lib, new RecordingAudioBackend(), new MixerBank()), new Screens(speech));
Check(WorkSession(workLink).Authenticate(workCredentials, true), "work: authenticates with the shipped world");
var worker = workGame.AllPlayers().Single();
void WorkAt(int x, int y, int z = 0) => workGame.TeleportPlayer(worker, x, y, z);
string[] WorkSend(string op, string id = "", string revision = "")
{
    MedicalSend(workLink, Protocol.Job, ("op", op), ("id", id), ("revision", revision));
    return workLink.DrainIncoming().ToArray();
}
string WorkMenuVersion(string page = "menu")
{
    using var workMenu = JsonDocument.Parse(WorkSend(page).Single(p => p.Contains("work_menu")));
    return Packets.Str(workMenu.RootElement, "revision");
}
string[] WorkChoose(string op, string id) => WorkSend(op, id, WorkMenuVersion());
var courierBoard = WorkSend("courier");
var careBoard = WorkSend("care");
Check(courierBoard.Any(p => new[] { "library_returns", "clinic_supplies", "civic_mail", "eastgate_round", "ward_loop" }.All(p.Contains)) &&
      careBoard.Any(p => new[] { "helper_training", "clinic_helper", "ward_helper", "treatment_helper", "floor_helper" }.All(p.Contains)),
    "work: all five shipped routes and the hospital training and shifts validate and appear on their boards");
Check(WorkSend("start_guide", "library_returns").Any(p => p.Contains("work_guide") && p.Contains("north doors")),
    "work: remote board supplies spoken wayfinding and authoritative offsets");
Check(WorkChoose("accept", "library_returns").Any(p => p.Contains("Get beside")) && workGame.CarriedKg(worker) == 0,
    "work: cannot accept a parcel before going to dispatch");
WorkAt(101, 5);
Check(WorkChoose("accept", "eastgate_round").Any(p => p.Contains("assignments on this board")), "work: experience gate is server enforced");
Check(WorkChoose("accept", "library_returns").Any(p => p.Contains("Assignment accepted")) && workGame.CarriedKg(worker) == 2.1,
    "work: accepting at dispatch adds a sealed parcel to carried weight");
Check(WorkChoose("step", "library_returns").Any(p => p.Contains("Get beside")) && worker.Money == 20,
    "work: cannot deliver to the wrong building");
WorkAt(126, 4);
Check(WorkChoose("finish", "library_returns").Length == 0 && worker.Money == 20, "work: early sign-off cannot pay");
Check(WorkChoose("step", "library_returns").Any(p => p.Contains("book carton")) && workGame.CarriedKg(worker) == 0,
    "work: in-person handover records the receipt and removes parcel weight");
string wageVersion = WorkMenuVersion();
Check(WorkSend("finish", "library_returns", wageVersion).Any(p => p.Contains("earned 8")) && worker.Money == 28,
    "work: signed delivery pays the existing wallet");
Check(WorkSend("finish", "library_returns", wageVersion).Any(p => p.Contains("journal changed")) && worker.Money == 28,
    "work: replaying a payout does not pay twice");
WorkAt(95, 59);
Check(WorkChoose("accept", "civic_mail").Any(p => p.Contains("Assignment accepted")), "work: first route unlocks civic mail");
WorkAt(159, 5);
Check(WorkChoose("step", "civic_mail").Any(p => p.Contains("Get beside")), "work: cannot hand over the second parcel out of order");
Check(WorkChoose("cancel", "civic_mail").Any(p => p.Contains("without pay")) && workGame.CarriedKg(worker) == 0 && worker.Money == 28,
    "work: abandoning closes cargo and pays nothing");
const string clinicWork = "clinic_helper";
WorkAt(126, 36);
Check(WorkChoose("accept", clinicWork).Any(p => p.Contains("mannequin practice first")),
    "work: new helpers cannot start with real patients");
const string induction = "helper_training";
Check(WorkChoose("accept", induction).Any(p => p.Contains("Assignment accepted")), "work: reception enrolls a new helper in induction");
Check(WorkChoose("step", induction).Any(p => p.Contains("Orderly Darya") && p.Contains("Follow my footsteps")), "work: reception starts a walking escort to practice");
var orderly = workGame.Npcs.All.Single(n => n.Id == "orderly_darya");
workLink.Pump(140);
Check(orderly.X is > 127 and < 138, "work: the real orderly walks a short way and waits for the learner");
WorkAt(136, 36);
workLink.Pump(134);
Check(workGame.Loader.Doors.Single(d => d.Name == "the reception doors").IsOpen && orderly.X >= 139,
    "work: the orderly opens the reception doors on the escort route");
WorkAt(142, 36);
workLink.Pump(126);
WorkAt(145, 44);
workLink.Pump(144);
Check(workGame.Loader.Doors.Single(d => d.Name == "the imaging doors").IsOpen && orderly.X >= 147,
    "work: the escort also opens the imaging door leading to the practice bay");
WorkAt(151, 44);
workLink.Pump(150);
WorkAt(157, 49);
workLink.Pump(140);
WorkAt(164, 49);
workLink.Pump(170);
Check(orderly.Within(168, 47, 2) && workLink.DrainIncoming().Any(p => p.Contains("This is the practice bay")),
    "work: the orderly completes the walk and introduces the mannequin room");
WorkAt(168, 46);
Check(WorkChoose("step", induction).Any(p => p.Contains("training mannequin")), "work: in-person practice introduction distinguishes the mannequin from patients");
WorkAt(171, 43);
WorkChoose("pickup", induction);
WorkAt(170, 46);
Check(WorkChoose("step", induction).Any(p => p.Contains("blanket is in place")), "work: supply collection and an actual practice attempt are required");
WorkAt(168, 46);
WorkChoose("step", induction);
WorkAt(126, 36);
Check(WorkChoose("finish", induction).Any(p => p.Contains("earned 4")) && worker.Money == 32, "work: reception signs off the tutorial");
Check(WorkChoose("accept", induction).Any(p => p.Contains("already signed off")), "work: tutorial cannot be farmed");
WorkChoose("accept", clinicWork);
WorkAt(153, 36);
Check(WorkChoose("step", clinicWork).Any(p => p.Contains("Dr. Farah") && p.Contains("nearby") && p.Contains("chart")), "work: doctor makes a live request to the helper");
Check(WorkChoose("step", clinicWork).Any(p => p.Contains("requested supply first")), "work: bedside action cannot invent a supply");
WorkAt(141, 37);
Check(WorkChoose("pickup", clinicWork).Any(p => p.Contains("Get beside")), "work: must go to the physical supply rack");
WorkAt(136, 37, 1);
Check(WorkChoose("pickup", clinicWork).Any(p => p.Contains("Get beside")), "work: supply reach checks the floor as well as X and Y");
WorkAt(136, 37);
worker.RightHand = "stone";
Check(WorkChoose("pickup", clinicWork).Any(p => p.Contains("Clear your right hand")), "work: supplies need a free right hand");
worker.RightHand = "";
string pickupVersion = WorkMenuVersion();
Check(WorkSend("pickup", clinicWork, pickupVersion).Any(p => p.Contains("patient chart in your right hand")) &&
      workGame.CarriedKg(worker) == 0.2, "work: collecting the chart physically occupies a hand and adds its weight");
Check(WorkSend("pickup", clinicWork, pickupVersion).Any(p => p.Contains("journal changed")) && workGame.CarriedKg(worker) == 0.2,
    "work: replaying supply pickup cannot duplicate it");
worker.Carrying.Add("stone");
MedicalSend(workLink, Protocol.TakeOut, ("item", "stone"), ("hand", "right"));
Check(worker.RightHand == "" && worker.Carrying.CountOf("stone") == 1 && workLink.DrainIncoming().Any(p => p.Contains("right hand is reserved")),
    "work: ordinary inventory cannot overwrite the held work supply");
workLink.Close();
workGame = LoadWorkGame();
workLink = new LoopbackLink(workGame);
Check(WorkSession(workLink).Authenticate(workCredentials, false), "work: player reconnects after a complete server restart");
worker = workGame.AllPlayers().Single();
Check(Math.Abs(workGame.CarriedKg(worker) - ((workGame.Items.KindOf("stone")?.Weight ?? 0) + 0.2)) < 1e-8,
    "work: held supply and assignment survive restart");
WorkAt(153, 36);
MedicalSend(workLink, Protocol.Use);
Check(workLink.DrainIncoming().Any(p => p.Contains("finishes her review")), "work: Space hands the chart to the doctor, who performs the review");
WorkAt(131, 37);
WorkChoose("pickup", clinicWork);
WorkAt(158, 36);
MedicalSend(workLink, Protocol.Use);
Check(workLink.DrainIncoming().Any(p => p.Contains("Mina drinks")), "work: helper uses patient water at the bedside");
WorkAt(141, 65);
WorkChoose("pickup", clinicWork);
WorkAt(158, 36);
Check(WorkChoose("step", clinicWork).Any(p => p.Contains("under the blanket")), "work: helper also applies a blanket through the accessible journal");
WorkAt(153, 36);
WorkChoose("step", clinicWork);
WorkAt(126, 36);
string workAccountFile = workGame.Accounts.PathFor("work_test")!;
File.Move(workAccountFile, workAccountFile + ".test-backup");
Directory.CreateDirectory(workAccountFile);
Check(WorkChoose("finish", clinicWork).Any(p => p.Contains("Nothing changed")) && worker.Money == 32,
    "work: disk failure rolls back both wages and completion");
Directory.Delete(workAccountFile);
File.Move(workAccountFile + ".test-backup", workAccountFile);
Check(WorkChoose("finish", clinicWork).Any(p => p.Contains("earned 20")) && worker.Money == 52,
    "work: retry after failed save pays once");
Check(WorkSend("ledger").Any(p => p.Contains("Lifetime wages: 32") && p.Contains("Hospital shifts completed: 1")) &&
      workGame.Accounts.Load("work_test", out var savedWork) && savedWork.Money == 52 && savedWork.WorkData.Length > 0,
    "work: earnings and career progression land in the same encrypted account");
var legacyWorker = new StoredAccount();
Check(legacyWorker.Deserialise(string.Join('|', new StoredAccount { Money = 51, Job = "mara,dirt,5,20" }.Serialise().Split('|').Take(27))) &&
      legacyWorker.WorkData == "" && legacyWorker.Money == 51 && legacyWorker.Job == "mara,dirt,5,20", "work: older account keeps money and its legacy job");
// The course shares the same save and wallet, but confers no permission until
// a real exam and two in-world visits have completed.
Check(WorkSend("doctor").Any(p => new[] { "doctor_arm", "doctor_leg", "doctor_round" }.All(p.Contains)),
    "study: all three shipped doctor cases validate");
Check(WorkChoose("accept", "doctor_arm").Any(p => p.Contains("university diploma first")), "study: doctor cases are locked before credentialing");
Check(WorkChoose("study_diploma", "").Any(p => p.Contains("not available")), "study: no direct request can create a diploma before passing");
Check(WorkChoose("study_borrow", "").Any(p => p.Contains("Get beside")), "study: the book must be borrowed at the library");
WorkAt(126, 4);
Check(WorkChoose("study_borrow", "").Any(p => p.Contains("Foundations of Human Anatomy")), "study: library loans the university textbook");
Check(WorkChoose("study_mark", "").Any(p => p.Contains("not available")), "study: cannot mark unread pages without opening them");
for (int page = 0; page < 4; page++)
{
    var opened = WorkSend("study_read");
    Check(opened.Any(p => p.Contains($"Page {page + 1}.")), $"study: next page {page + 1} is available in order");
    if (page == 0)
        Check(WorkChoose("study_mark", "").Any(p => p.Contains("Give the page time")), "study: immediate dismissal does not count as reading");
    workLink.Pump(240);
    Check(WorkChoose("study_mark", "").Any(p => p.Contains(page < 3 ? $"Pages read: {page + 1}" : "Book finished")),
        $"study: page {page + 1} registers only after the player opens it, waits and marks it");
}
Check(WorkChoose("study_answer", "1").Any(p => p.Contains("not available")), "study: must open the exam and see the question");
WorkSend("study_exam");
Check(WorkChoose("study_answer", "2").Any(p => p.Contains("incorrect")), "study: wrong answer fails this attempt");
int[] courseAnswers = [1, 0, 2, 0, 1, 2, 0, 1];
for (int q = 0; q < courseAnswers.Length; q++)
{
    Check(WorkSend("study_exam").Any(p => p.Contains($"Exam question {q + 1} of 8")), $"study: exam displays question {q + 1}");
    Check(WorkChoose("study_answer", courseAnswers[q].ToString()).Any(p => p.Contains(q == 7 ? "Exam passed" : "Correct")),
        $"study: server grades question {q + 1}");
}
Check(WorkChoose("study_diploma", "").Any(p => p.Contains("Get beside")), "study: passing the exam does not issue the paper remotely");
WorkAt(160, -17);
Check(WorkChoose("study_diploma", "").Any(p => p.Contains("hands you the paper diploma")), "study: registrar hands over a physical paper at university");
Check(WorkChoose("study_file", "").Any(p => p.Contains("Get beside")), "study: the credential remains locked while the diploma is in transit");
workLink.Close();
workGame = LoadWorkGame();
workLink = new LoopbackLink(workGame);
Check(WorkSession(workLink).Authenticate(workCredentials, false), "study: player can resume a diploma delivery after restart");
worker = workGame.AllPlayers().Single();
Check(WorkSend("study").Any(p => p.Contains("carrying your diploma")), "study: the paper is still held and the course is not repeated");
WorkAt(126, 36);
MedicalSend(workLink, Protocol.Use);
Check(workLink.DrainIncoming().Any(p => p.Contains("now qualified")), "study: Space physically hands the diploma to hospital reception and unlocks doctor work");
Check(WorkChoose("accept", "doctor_arm").Any(p => p.Contains("Assignment accepted")), "study: credentialed player can take a doctor case");
WorkAt(153, 36);
WorkChoose("step", "doctor_arm");
WorkAt(136, 37);
WorkChoose("pickup", "doctor_arm");
WorkAt(158, 36);
MedicalSend(workLink, Protocol.Use);
Check(workLink.DrainIncoming().Any(p => p.Contains("arm fracture")), "study: doctor obtains the finding by bringing the chart to the patient");
Check(WorkChoose("case_options", "doctor_arm").Any(p => p.Contains("arm splint") && p.Contains("case_choice")), "study: clinical decision uses an accessible choice menu");
Check(WorkChoose("step", "doctor_arm").Any(p => p.Contains("does not match")), "study: generic interaction cannot skip the case decision");
void ChooseCase(string choice)
{
    MedicalSend(workLink, Protocol.Job, ("op", "case_choice"), ("id", "doctor_arm"), ("revision", WorkMenuVersion()), ("choice", choice));
}
ChooseCase("0");
Check(workLink.DrainIncoming().Any(p => p.Contains("does not match")), "study: wrong in-game treatment choice does not advance");
ChooseCase("1");
Check(workLink.DrainIncoming().Any(p => p.Contains("order the matching")), "study: correct in-game treatment choice orders the item");
WorkAt(161, 59);
WorkChoose("pickup", "doctor_arm");
WorkAt(158, 36);
MedicalSend(workLink, Protocol.Use);
Check(workLink.DrainIncoming().Any(p => p.Contains("arm feels steadier")), "study: qualified player treats the patient with the actual carried item");
WorkAt(153, 36);
WorkChoose("step", "doctor_arm");
WorkAt(126, 36);
Check(WorkChoose("finish", "doctor_arm").Any(p => p.Contains("earned 35")) && worker.Money == 87,
    "study: paid doctor treatment shares the same wallet");
Check(WorkSend("ledger").Any(p => p.Contains("Doctor cases completed: 1")), "study: doctor career has separate progression");
MedicalSend(workLink, Protocol.Activity, ("op", "menu"));
Check(workLink.DrainIncoming().Any(p => p.Contains("park_report") && p.Contains("reading_swap") && p.Contains("market_orientation")),
    "activities: all three published Eastgate activities load from real map data");
workLink.Close();

// --- Proximity voices are per listener, not a global chat broadcast ---
string strollDir = Path.Combine(tmp, "stroll-cases");
Directory.CreateDirectory(Path.Combine(strollDir, "data"));
File.WriteAllText(Path.Combine(strollDir, "walk.map"), """
    general grass test street
    bounds 70 70 5
    spawn 0 3 0 0
    wall 0 -4 16 -4 0 5 brick test wall
    """);
File.WriteAllText(Path.Combine(strollDir, "data", "strolls.json"), """
    [{"leader":"walker_a","partner":"walker_b","stops":[{"x":15,"y":0},{"x":2,"y":0}],
    "conversations":[[{"speaker":0,"text":"So you wanted bread? There is some in my bag. I bought the round loaf early this morning at the market."},
                      {"speaker":1,"text":"Yes. We can share it later."}]]}]
    """);
void StrollNpc(string id, string display, int x, int y) => File.WriteAllText(Path.Combine(strollDir, id + ".json"),
    JsonSerializer.Serialize(new { id, name = display, at = new { x, y }, says = new { @default = "A little hello." } }));
StrollNpc("walker_a", "Walker A", 2, 0);
StrollNpc("walker_b", "Walker B", 1, 0);
StrollNpc("stationary", "Stationary NPC", 22, 17);
var strollGame = new GameServer();
strollGame.Load(Path.Combine(strollDir, "walk.map"), "server/items", strollDir, Path.Combine(strollDir, "players"), "npc-life-test", strollDir);
var strollNear = new LoopbackLink(strollGame);
var strollFar = new LoopbackLink(strollGame, peer: 2);
var strollSpeechRecorder = new TrackingSpeechSink();
var strollSpeech = new SpeechOutput(strollSpeechRecorder);
var strollSession = new GameSession(strollNear, strollSpeech, new WorldAudio(lib, new RecordingAudioBackend(), new MixerBank()), new Screens(strollSpeech));
Check(strollSession.Authenticate(new Credentials("stroll_near", "test-stroll-pass", "near@example.invalid", 1990, 1, 1), true) &&
      WorkSession(strollFar).Authenticate(new Credentials("stroll_far", "test-stroll-pass", "far@example.invalid", 1990, 1, 1), true),
    "npc life: two real listeners join");
var strollPlayer = strollGame.AllPlayers().Single(p => p.Name == "stroll_near");
var distantPlayer = strollGame.AllPlayers().Single(p => p.Name == "stroll_far");
var leadNpc = strollGame.Npcs.All.Single(n => n.Id == "walker_a");
var mateNpc = strollGame.Npcs.All.Single(n => n.Id == "walker_b");
strollGame.TeleportPlayer(strollPlayer, 11, 3, 0);
strollGame.TeleportPlayer(distantPlayer, 55, 30, 0);
var closeEar = new List<string>();
while (strollGame.Tick < 180)
{
    strollNear.Pump(6);
    closeEar.AddRange(strollNear.DrainIncoming());
}
Check(leadNpc.X > 9 && mateNpc.X > 9 && Math.Abs(leadNpc.X - mateNpc.X) <= 2, "npc life: both people actually walk in the same group");
var firstVoice = closeEar.FirstOrDefault(p => p.Contains("npc_ambient") && p.Contains("chatter") && p.Contains("wanted bread"));
Check(firstVoice is not null && firstVoice.Contains("Walker A") && firstVoice.Contains("nearby") && !firstVoice.Contains("early this morning"),
    "npc life: a nearby listener hears the first short part of a longer turn");
strollSpeech.InterruptForInput();
if (firstVoice is not null) strollSession.HandlePacket(firstVoice);
Check(strollSpeechRecorder.Spoken.LastOrDefault()?.StartsWith("Walker A nearby: So you wanted bread?", StringComparison.Ordinal) == true,
    "npc life: client reads the speaker and distance prefix with existing speech");
strollFar.Pump(0);
Check(!strollFar.DrainIncoming().Any(p => p.Contains("chatter")), "npc life: a listener far away receives no dialogue");
int beforeStops = strollSpeechRecorder.Stops;
strollGame.TeleportPlayer(strollPlayer, 55, 33, 0);
strollNear.Pump(12);
foreach (string delta in strollNear.DrainIncoming()) strollSession.HandlePacket(delta);
Check(strollSpeechRecorder.Stops == beforeStops + 1, "npc life: walking out of range cuts off the active ambient line");
strollGame.TeleportPlayer(strollPlayer, 5, -9, 0);
strollGame.TeleportPlayer(distantPlayer, 11, 17, 0);
strollNear.Pump(1200);
Check(!strollNear.DrainIncoming().Any(p => p.Contains("chatter")), "npc life: a wall blocks a nearby conversation");
strollFar.Pump(0);
Check(strollFar.DrainIncoming().Any(p => p.Contains("Walker B") && p.Contains("from a long way away") && p.Contains("share it")),
    "npc life: the partner answers audibly at the outer distance band");
strollGame.TeleportPlayer(strollPlayer, 22, 14, 0); strollPlayer.FacingDouble = 180;
strollNear.Pump(12);
Check(!strollNear.DrainIncoming().Any(p => p.Contains("Stationary NPC") && p.Contains("greeting")), "npc life: facing away does not solicit a greeting");
strollPlayer.FacingDouble = 0;
strollNear.Pump(12);
Check(strollNear.DrainIncoming().Any(p => p.Contains("Stationary NPC") && p.Contains("greeting") && p.Contains("did you need something")),
    "npc life: walking up face-on gets a greeting from an ordinary NPC");
strollNear.Pump(660);
Check(!strollNear.DrainIncoming().Any(p => p.Contains("Stationary NPC") && p.Contains("greeting")), "npc life: waiting nearby does not repeat the same greeting");
MedicalSend(strollNear, Protocol.Talk);
Check(strollNear.DrainIncoming().Any(p => p.Contains("spoke") && p.Contains("Stationary NPC") && p.Contains("nearby")),
    "npc life: direct conversation uses the same distance label");
strollNear.Close(); strollFar.Close();

// --- Owned pets use real item costs, pathing and the account save ---
string petDir = Path.Combine(tmp, "pet-cases");
Directory.CreateDirectory(Path.Combine(petDir, "data"));
File.WriteAllText(Path.Combine(petDir, "walk.map"), """
    general grass test garden
    bounds 42 42 5
    spawn 4 0 0 0
    wall 0 -3 0 3 0 4 brick a garden wall
    tile -15 -7 -13 -5 0 4 shallow garden fountain
    """);
File.WriteAllText(Path.Combine(petDir, "baker_nilo.json"), """
    {"id":"baker_nilo","name":"Nilo the baker","at":{"x":-13,"y":-10}}
    """);
File.WriteAllText(Path.Combine(petDir, "plaza_dog.json"), """
    {"id":"plaza_dog","name":"Milo the dog","at":{"x":4,"y":2},"animal":{"species":"dog","hunger":60,"thirst":63}}
    """);
File.WriteAllText(Path.Combine(petDir, "data", "pets.json"), """
    {"adoptable":["plaza_dog"],"home":{"label":"the garden pet nook","x":-9,"y":-4,"z":0,"approach":"Walk around the garden wall."}}
    """);
GameServer LoadPetWorld()
{
    var g = new GameServer();
    g.Load(Path.Combine(petDir, "walk.map"), "server/items", petDir, Path.Combine(petDir, "players"), "pet-test-key", petDir);
    return g;
}
var petGame = LoadPetWorld();
var petLink = new LoopbackLink(petGame);
var otherPetLink = new LoopbackLink(petGame, peer: 2);
var petCred = new Credentials("milo_friend", "test-pet-pass", "milo@example.invalid", 1990, 1, 1);
var strangerCred = new Credentials("pet_guest", "test-pet-pass", "guest@example.invalid", 1990, 1, 1);
Check(WorkSession(petLink).Authenticate(petCred, true) && WorkSession(otherPetLink).Authenticate(strangerCred, true), "pets: two players join an adoption world");
var petOwner = petGame.AllPlayers().Single(p => p.Name == petCred.Name);
var petGuest = petGame.AllPlayers().Single(p => p.Name == strangerCred.Name);
var milo = petGame.Npcs.All.Single(n => n.Id == "plaza_dog");
string[] PetSend(LoopbackLink link, string op, string id = "")
{
    MedicalSend(link, Protocol.Pet, ("op", op), ("id", id));
    return link.DrainIncoming().ToArray();
}
Check(PetSend(petLink, "menu").Any(p => p.Contains("Find Milo")), "pets: Alt+P lists only available dogs");
petGame.TeleportPlayer(petOwner, -9, -4, 0);
Check(PetSend(petLink, "adopt", milo.Id).Any(p => p.Contains("Get beside")), "pets: you must meet the dog to adopt it");
petGame.TeleportPlayer(petOwner, 4, 0, 0);
Check(PetSend(petLink, "adopt", milo.Id).Any(p => p.Contains("You adopt Milo")), "pets: in-person adoption assigns Milo to one owner");
Check(PetSend(otherPetLink, "adopt", milo.Id).Any(p => p.Contains("already has an owner")), "pets: a second player cannot claim the same dog");
Check(PetSend(petLink, "menu").Any(p => p.Contains("Play fetch") && p.Contains("Fill the home water bowl") && !p.Contains("Offer water now")),
    "pets: Alt+P has owned dog controls without direct watering");
petOwner.Carrying.Add("bread"); petOwner.RightHand = "water_bottle";
MedicalSend(petLink, Protocol.Animal, ("op", "feed"), ("id", milo.Id), ("item", "bread"), ("from", "bag"));
MedicalSend(petLink, Protocol.Animal, ("op", "water"), ("id", milo.Id), ("item", "water_bottle"), ("from", "right"));
Check(petOwner.Carrying.CountOf("bread") == 0 && petOwner.RightHand == "water_bottle" && milo.Animal!.Hunger < 35 && milo.Animal.Thirst > 50,
    "pets: food uses inventory, but the direct water command no longer works");
petGame.TeleportPlayer(petOwner, 4, -5, 0);
MedicalSend(petLink, Protocol.Animal, ("op", "survey"));
Check(petLink.DrainIncoming().Any(p => p.Contains(Protocol.AnimalSurvey) && p.Contains("Thirsty Milo")), "animals: A announces condition and relative position");
petGame.TeleportPlayer(petOwner, 5, -5, 0);
petLink.Pump(135);
Check(petLink.DrainIncoming().Any(p => p.Contains(Protocol.AnimalSurvey)), "animals: locator calls out again as the player walks");
MedicalSend(petLink, Protocol.Animal, ("op", "track_list"));
Check(petLink.DrainIncoming().Any(p => p.Contains("tracking_selection") && p.Contains("plaza_dog")), "animals: Shift+A opens an animal tracking picker");
MedicalSend(petLink, Protocol.Animal, ("op", "track"), ("id", milo.Id));
Check(petLink.DrainIncoming().Any(p => p.Contains(Protocol.Tracked) && p.Contains("Milo")), "animals: Enter selects the tracked moving animal");
petOwner.Carrying.Add("water_bottle");
var dogBeforeOffer = (milo.X, milo.Y);
if (milo.Within(petOwner.X, petOwner.Y, 1)) petGame.TeleportPlayer(petOwner, 5, -10, 0);
int bottleX = petOwner.X, bottleY = petOwner.Y;
MedicalSend(petLink, Protocol.Drop, ("item", "water_bottle"));
Check(petGame.Items.AtTile(bottleX, bottleY, 0)?.ItemKind == "water_bottle" && petOwner.Carrying.CountOf("water_bottle") == 0 &&
    (milo.X, milo.Y) == dogBeforeOffer, "pets: dropping a bottle leaves it in the world without teleporting the dog");
for (int i = 0; i < 80 && petGame.Items.AtTile(bottleX, bottleY, 0)?.ItemKind == "water_bottle"; i++) petLink.Pump(12);
Check(milo.Within(bottleX, bottleY, 1) && milo.Animal!.Thirst < 12 && petGame.Items.AtTile(bottleX, bottleY, 0)?.ItemKind == "opened_water_bottle",
    "pets: dog walks to the offered bottle and uses it once, leaving the opened container");
petOwner.Carrying.Add("mug"); petOwner.Carrying.Add("boiled_water");
MedicalSend(petLink, Protocol.Drop, ("item", "mug"), ("fill_mug", true));
Check(petOwner.Carrying.CountOf("mug") == 0 && petOwner.Carrying.CountOf("boiled_water") == 0, "pets: placing a filled mug requires and removes a real serving");
bool sawMugDrink = false;
for (int i = 0; i < 550 && !sawMugDrink; i++)
{
    petLink.Pump(8);
    sawMugDrink = milo.Animal!.Activity == "drinking from the water you set down";
}
Check(sawMugDrink && milo.Animal!.Thirst < 22 && petGame.Items.Loose.Any(i => i.ItemKind == "mug" && i.X == bottleX && i.Y == bottleY),
    "pets: dog drinks from the mug and leaves the empty mug behind");
petOwner.RightHand = "";
Check(PetSend(petLink, "pet").Any(p => p.Contains("Your bond grows")), "pets: attention raises the dog's bond");
petLink.Pump(450);
Check(PetSend(petLink, "groom").Any(p => p.Contains("need a dog brush")), "pets: grooming requires a brush");
petOwner.Carrying.Add("pet_brush");
Check(PetSend(petLink, "groom").Any(p => p.Contains("coat is cleaner")) && petOwner.Carrying.CountOf("pet_brush") == 1,
    "pets: grooming improves the coat without consuming the brush");
petOwner.Carrying.Add("ball"); petOwner.FacingDouble = 90;
Check(PetSend(petLink, "fetch").Any(p => p.Contains("chases it")) && petOwner.Carrying.CountOf("ball") == 0, "pets: fetch launches a real ball from your bag");
var fetchPackets = new List<string>();
for (int i = 0; i < 80 && petOwner.Carrying.CountOf("ball") == 0; i++)
{
    petLink.Pump(15); fetchPackets.AddRange(petLink.DrainIncoming());
}
Check(petOwner.Carrying.CountOf("ball") == 1 && fetchPackets.Any(p => p.Contains("brings your ball back")),
    "pets: the dog chases the ball, returns it and gets credit exactly once");
Check(PetSend(petLink, "stay").Any(p => p.Contains("sitting and staying")), "pets: the owner can make the dog sit and stay");
var stay = (milo.X, milo.Y);
petGame.TeleportPlayer(petOwner, -6, 0, 0);
petLink.Pump(100);
Check((milo.X, milo.Y) == stay, "pets: stay persists when its owner walks away");
petOwner.LeftHand = "whistle";
MedicalSend(petLink, Protocol.Use);
Check(petLink.DrainIncoming().Any(p => p.Contains("heard your whistle")), "pets: the owner's existing whistle overrides stay");
for (int i = 0; i < 100 && !milo.Within(petOwner.X, petOwner.Y, 2); i++) petLink.Pump(15);
Check(milo.X < 0 && milo.Within(petOwner.X, petOwner.Y, 2), "pets: follows the owner around a wall instead of teleporting");
Check(PetSend(petLink, "home").Any(p => p.Contains("going home")), "pets: owner can send the dog to its home nook");
for (int i = 0; i < 100 && !milo.Within(-9, -4, 2); i++) petLink.Pump(15);
Check(milo.Within(-9, -4, 2), "pets: dog walks to and rests at home");
petGame.TeleportPlayer(petOwner, -10, -4, 0);
petOwner.Carrying.Add("bread"); petOwner.Carrying.Add("water_bottle");
Check(PetSend(petLink, "food_bowl").Any(p => p.Contains("food dish")) && PetSend(petLink, "water_bowl").Any(p => p.Contains("water bowl")),
    "pets: stock both bowls at the home nook using inventory items");
double petThirstBefore = milo.Animal!.Thirst;
petLink.Pump(600);
Check(milo.Animal.Thirst > petThirstBefore, "pets: needs grow as time passes");
petLink.Pump(60 * 140);
Check(PetSend(petLink, "status").Any(p => p.Contains("Water bowl 0 of 4") && p.Contains("Fetches 1")),
    "pets: the dog drinks from its stocked bowl when it needs water");
petLink.Close(); otherPetLink.Close();
petGame = LoadPetWorld();
petLink = new LoopbackLink(petGame);
Check(WorkSession(petLink).Authenticate(petCred, false), "pets: owner reconnects after server restart");
milo = petGame.Npcs.All.Single(n => n.Id == "plaza_dog");
Check(milo.Within(-9, -4, 2) && PetSend(petLink, "status").Any(p => p.Contains("Fetches 1") && p.Contains("Milo")),
    "pets: ownership, home and career stats persist after restart");
Check(petGame.Accounts.Load(petCred.Name, out var petAccount) && petAccount.PetData.Length > 0 && petAccount.Inventory.Contains("ball,1"),
    "pets: save contains one ball and the encrypted pet record");
petOwner = petGame.AllPlayers().Single();
petGame.TeleportPlayer(petOwner, milo.X - 1, milo.Y, milo.Z);
Check(PetSend(petLink, "roam").Any(p => p.Contains("roaming nearby")), "pets: owner can let the dog roam around the area");
double hungerAtLogout = milo.Animal!.Hunger, thirstAtLogout = milo.Animal.Thirst;
petLink.Close();
var offlineKeeper = new LoopbackLink(petGame, peer: 2);
Check(WorkSession(offlineKeeper).Authenticate(strangerCred, false), "pets: another player can observe the dog while its owner is offline");
offlineKeeper.Pump(600);
Check(milo.Animal.Hunger > hungerAtLogout && milo.Animal.Thirst > thirstAtLogout, "pets: both needs increase with its owner offline");
bool drankAtFountain = false, ateWithBaker = false;
for (int i = 0; i < 2700 && !(drankAtFountain && ateWithBaker); i++)
{
    offlineKeeper.Pump(6);
    drankAtFountain |= milo.Animal.Activity == "drinking at the water" && milo.Within(-14, -6, 2);
    ateWithBaker |= milo.Animal.Activity == "eating food Nilo the baker shared" && milo.Within(-13, -10, 2);
}
Check(drankAtFountain && ateWithBaker && milo.Animal.Hunger < 70 && milo.Animal.Thirst < 60,
    "pets: a roaming dog walks to the fountain and the baker for care while its owner is offline");
offlineKeeper.Pump(1850); // flush the offline simulation, independently of owner login
Check(petGame.Accounts.Load(petCred.Name, out var offlineSave), "pets: offline pet state is recoverable from its owner's account");
var savedPet = System.Text.Json.Nodes.JsonNode.Parse(Convert.FromBase64String(offlineSave.PetData))!;
savedPet["Hunger"] = 10.0; savedPet["Thirst"] = 10.0;
savedPet["NeedsAt"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 90;
offlineSave.PetData = Convert.ToBase64String(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(savedPet));
Check(petGame.Accounts.Save(offlineSave), "pets: fixture records a real timestamp before simulated server downtime");
offlineKeeper.Close();
petGame = LoadPetWorld();
milo = petGame.Npcs.All.Single(n => n.Id == "plaza_dog");
Check(milo.Animal!.Hunger >= 35 && milo.Animal.Thirst >= 53, "pets: timestamped hunger and thirst carry forward across server downtime");
petLink = new LoopbackLink(petGame);
Check(WorkSession(petLink).Authenticate(petCred, false), "pets: owner can rejoin after leaving the dog to roam");
milo = petGame.Npcs.All.Single(n => n.Id == "plaza_dog");
petLink.Pump(60);
Check(!milo.Animal!.Activity.Contains("home"), "pets: the roaming order is durable across restarts");
petLink.Close();

// --- Weather: a short test calendar drives real movement, audio and saves ---
string weatherDir = Path.Combine(tmp, "weather-cases");
Directory.CreateDirectory(Path.Combine(weatherDir, "data"));
File.WriteAllText(Path.Combine(weatherDir, "world.map"), """
    general concrete a weather test yard
    bounds 50 50 5
    spawn 0 0 0 90
    tile 25 0 27 2 0 4 shallow an unchanged pond
    """);
File.WriteAllText(Path.Combine(weatherDir, "data", "weather.json"), """
    {"phaseTicks":240,"daysPerSeason":1,"seasons":[{"name":"Autumn","pattern":["rain","clear","wind","clear"]},{"name":"Winter","pattern":["snow","clear"]}],
     "roofs":[{"minX":-23,"maxX":-8,"minY":-4,"maxY":4,"roof":"metal"}],
     "lowSpots":[{"minX":3,"maxX":7,"minY":-2,"maxY":2,"maxZ":0}]}
    """);
GameServer LoadWeatherFixture()
{
    var g = new GameServer();
    g.Load(Path.Combine(weatherDir, "world.map"), "server/items", weatherDir, Path.Combine(weatherDir, "players"), "weather-test-key", weatherDir);
    return g;
}
var wetGame = LoadWeatherFixture();
var wetLink = new LoopbackLink(wetGame);
var wetCred = new Credentials("wet_walker", "test-weather-pass", "forecast@example.invalid", 1990, 1, 1);
Check(WorkSession(wetLink).Authenticate(wetCred, true), "weather: joins an active weather world");
var wetPlayer = wetGame.AllPlayers().Single();
string[] AskWeather()
{
    MedicalSend(wetLink, Protocol.WeatherAsk);
    return wetLink.DrainIncoming().ToArray();
}
Check(AskWeather().Any(p => p.Contains("Autumn. Rain") && p.Contains("outdoors") && p.Contains("Next forecast: clear skies")),
    "weather: F10 reports season, current weather, shelter and next forecast");
wetGame.TeleportPlayer(wetPlayer, -15, 0, 0);
wetLink.Pump(60);
Check(wetLink.DrainIncoming().Any(p => p.Contains("weather_state") && p.Contains("metal")) && wetPlayer.Wetness == 0,
    "weather: crossing under a roof changes the sound state without soaking the player");
wetGame.TeleportPlayer(wetPlayer, 0, 0, 0);
wetLink.Pump(60);
Check(wetPlayer.Wetness > 1.6, "weather: uncovered rain wets the player");
wetLink.DrainIncoming();
void RainWalk(bool run, int chunks)
{
    wetPlayer.FacingDouble = 90;
    for (int i = 0; i < chunks; i++)
    {
        MedicalSend(wetLink, Protocol.Move, ("forward", 1), ("running", run));
        wetLink.Pump(12);
    }
}
RainWalk(false, 6);
Check(wetPlayer.X is >= 3 and <= 7 && AskWeather().Any(p => p.Contains("standing in a puddle")) && wetPlayer.Health == 1000,
    "weather: water collects in the low ground and walking through is safe");
wetGame.TeleportPlayer(wetPlayer, 0, 0, 0);
wetLink.DrainIncoming();
RainWalk(true, 6);
var wetLog = wetLink.DrainIncoming();
Check(wetLog.Count(p => p.Contains("slip in the puddle")) == 1 && wetLog.Any(p => p.Contains("tiles/puddle/trip")),
    "weather: a real running crossing slips once and uses the existing puddle cue");
Check(AskWeather().Any(p => p.Contains("Clear skies") && p.Contains("standing in a puddle")), "weather: puddles persist after the rain stops");
wetLink.Pump(62);
Check(wetLink.DrainIncoming().Any(p => p.Contains("get back up")), "weather: the player recovers from the slip");
wetLink.Pump((int)(1040 - wetGame.Tick));
wetGame.TeleportPlayer(wetPlayer, 10, 6, 0);
Check(AskWeather().Any(p => p.Contains("Winter. Snowfall") && p.Contains("Snow is slowing")), "weather: the next season brings snow and covers outdoor pavement");
RainWalk(false, 3);
double snowWalk = wetPlayer.MoveSpeed;
wetGame.TeleportPlayer(wetPlayer, -20, 0, 0);
RainWalk(false, 3);
Check(snowWalk < 1.64 && wetPlayer.MoveSpeed >= 1.9, "weather: on-foot snow lowers actual physics speed, but roofed pavement does not");
wetGame.TeleportPlayer(wetPlayer, 25, 1, 0);
MedicalSend(wetLink, Protocol.Look);
Check(wetLink.DrainIncoming().Any(p => p.Contains("floor is shallow")), "weather: snow overlays never replace map water");
wetLink.Close();
wetGame = LoadWeatherFixture();
wetLink = new LoopbackLink(wetGame);
Check(WorkSession(wetLink).Authenticate(wetCred, false) && AskWeather().Any(p => p.Contains("Winter. Snowfall")),
    "weather: the calendar and current storm survive a full restart");
wetLink.Close();
var weatherDevice = new RecordingAudioBackend();
var weatherAudio = new WeatherAudio(new WorldAudio(realLib, weatherDevice, new MixerBank()));
Check(realLib.Has("ambiences/rain") && realLib.Has("ambiences/lightrain") && realLib.Has("ambiences/rainroof_owlstorm") &&
      realLib.Has("tiles/puddle/trip") && realLib.Has("tiles/snow"), "weather: all weather loops and cues resolve to shipped recordings");
weatherAudio.Set("rain", ""); weatherAudio.Step(25);
var openLoop = weatherDevice.StartedSounds.Single();
weatherAudio.Set("rain", "metal"); weatherAudio.Step(3);
var roofLoop = weatherDevice.StartedSounds.Last();
Check(openLoop.Loop && roofLoop.Loop && openLoop.Voice.IsPlaying && roofLoop.Voice.IsPlaying &&
      openLoop.Category == MixerCategory.Ambience && !openLoop.Entry.Contains("rainroof_owlstorm") && roofLoop.Entry.Contains("rainroof_owlstorm"),
    "weather: the approved roof rain crossfades while the unchanged outdoor rain fades down");
weatherAudio.Step(25);
Check(!openLoop.Voice.IsPlaying && roofLoop.Voice.IsPlaying, "weather: the old loop is released after crossfade");
weatherAudio.Set("drizzle", "metal"); weatherAudio.Step(25);
Check(weatherDevice.StartedSounds.Count == 2, "weather: changing rain intensity under a roof does not restart the loop");
weatherAudio.Set("clear", "metal"); weatherAudio.Step(25);
Check(!roofLoop.Voice.IsPlaying, "weather: clear skies close the rain loop");
weatherAudio.Set("snow", ""); weatherAudio.Step(25); weatherAudio.Clear();
Check(weatherDevice.StartedSounds.All(v => !v.Voice.IsPlaying), "weather: disconnect clears every weather layer");

// --- The private help desk and capability ranks ---
string deskDir = Path.Combine(tmp, "help-desk");
Directory.CreateDirectory(Path.Combine(deskDir, "data"));
Directory.CreateDirectory(Path.Combine(deskDir, "items"));
File.WriteAllText(Path.Combine(deskDir, "desk.map"), "general concrete the help desk\nbounds 35 30 5\nspawn 0 0 0 0\n");
File.WriteAllText(Path.Combine(deskDir, "admins.txt"), "desk_owner\n");
GameServer LoadDesk()
{
    var game = new GameServer { DevAccountsAreAdmin = false };
    game.Load(Path.Combine(deskDir, "desk.map"), Path.Combine(deskDir, "items"), deskDir, Path.Combine(deskDir, "players"), "ticket-test-key", deskDir);
    return game;
}
var deskGame = LoadDesk();
var deskRoot = new LoopbackLink(deskGame, 1);
var deskHelper = new LoopbackLink(deskGame, 2);
var deskPlayer = new LoopbackLink(deskGame, 3);
var deskOther = new LoopbackLink(deskGame, 4);
Credentials DeskCred(string name) => new(name, "test-desk-pass", name + "@example.invalid", 1990, 1, 1);
bool JoinDesk(LoopbackLink link, string name, bool create = true) => WorkSession(link).Authenticate(DeskCred(name), create);
Check(JoinDesk(deskRoot, "desk_owner") && JoinDesk(deskHelper, "desk_helper") && JoinDesk(deskPlayer, "desk_player") && JoinDesk(deskOther, "desk_other"),
    "tickets: staff and players join the real help desk fixture");
string[] Desk(LoopbackLink link, string op, int id = 0, string rev = "", string text = "", string topic = "", string rank = "", string name = "")
{
    MedicalSend(link, Protocol.Ticket, ("op", op), ("id", id), ("revision", rev), ("text", text), ("topic", topic), ("rank", rank), ("name", name));
    return link.DrainIncoming().ToArray();
}
Check(Desk(deskRoot, "menu").Any(p => p.Contains("Keystone") && p.Contains("Open staff ticket inbox")), "tickets: bootstrap administrator migrates to Keystone");
Check(Desk(deskPlayer, "set_rank", name:"desk_player", rank:"worldwright").Any(p => p.Contains("Only a Keystone")), "tickets: players cannot grant themselves capabilities");
Check(Desk(deskRoot, "set_rank", name:"desk_helper", rank:"wayfinder").Any(p => p.Contains("now Wayfinder")), "tickets: Keystone appoints a Wayfinder");
deskHelper.Pump(0);
Check(deskHelper.DrainIncoming().Any(p => p.Contains("staff_rank") && p.Contains("Wayfinder") && p.Contains("\"tickets\":true") && p.Contains("\"builder\":false")),
    "tickets: permission change arrives without reconnect and does not give editing power");
MedicalSend(deskHelper, Protocol.Build, ("op", "item"), ("name", "test_widget"));
Check(deskGame.Items.KindOf("test_widget") is null && deskHelper.DrainIncoming().Any(p => p.Contains("requires Worldwright")), "tickets: Wayfinder cannot edit content");
Check(Desk(deskPlayer, "create", topic:"Stuck desk drawer", text:"The private bug description goes here.").Any(p => p.Contains("Ticket 1 was filed")),
    "tickets: a player files an in-game ticket");
deskHelper.Pump(0);
Check(deskHelper.DrainIncoming().Any(p => p.Contains("New help ticket 1")), "tickets: online Wayfinder receives the incoming notice");
deskOther.Pump(0);
Check(!deskOther.DrainIncoming().Any(p => p.Contains("help ticket")), "tickets: tickets are never broadcast to players");
Check(Desk(deskOther, "inbox").Any(p => p.Contains("not available")) && Desk(deskOther, "read", 1).All(p => !p.Contains("private bug")),
    "tickets: another player cannot list or read someone else's tickets");
Check(Desk(deskHelper, "inbox").Any(p => p.Contains("Stuck desk drawer") && p.Contains("unclaimed")), "tickets: staff see a durable private inbox");
Check(Desk(deskHelper, "claim", 1, "1").Any(p => p.Contains("updated")), "tickets: authorized staff can claim a ticket");
Check(Desk(deskRoot, "close", 1, "1").Any(p => p.Contains("ticket changed")), "tickets: stale staff menus cannot overwrite newer ticket state");
deskPlayer.Close();
Check(Desk(deskHelper, "reply", 1, "2", "I checked the drawer and have a fix.").Any(p => p.Contains("updated")), "tickets: staff can reply while the reporter is offline");
Check(Desk(deskHelper, "close", 1, "3").Any(p => p.Contains("updated")) && Desk(deskHelper, "archive").Any(p => p.Contains("closed")),
    "tickets: closing moves it from the active inbox to the staff archive");
string encryptedDesk = File.ReadAllText(Path.Combine(deskDir, "players", "help-desk.dat"));
Check(!encryptedDesk.Contains("private bug") && !encryptedDesk.Contains("Stuck desk"), "tickets: help desk text is encrypted on disk");
deskRoot.Close(); deskHelper.Close(); deskOther.Close();
deskGame = LoadDesk();
deskRoot = new LoopbackLink(deskGame, 1); deskHelper = new LoopbackLink(deskGame, 2); deskPlayer = new LoopbackLink(deskGame, 3);
Check(JoinDesk(deskRoot, "desk_owner", false) && JoinDesk(deskHelper, "desk_helper", false) && JoinDesk(deskPlayer, "desk_player", false),
    "tickets: reporter and staff reconnect after restart");
Check(Desk(deskPlayer, "read", 1).Any(p => p.Contains("have a fix") && p.Contains("closed")), "tickets: offline reply and closing are saved across restart");
Check(Desk(deskPlayer, "reopen", 1, "4").Any(p => p.Contains("updated")) && Desk(deskHelper, "inbox").Any(p => p.Contains("unclaimed")),
    "tickets: a reporter can reopen a closed ticket into the staff queue");
Check(Desk(deskRoot, "set_rank", name:"desk_helper", rank:"worldwright").Any(p => p.Contains("now Worldwright")), "tickets: Keystone appoints a Worldwright");
MedicalSend(deskHelper, Protocol.Build, ("op", "item"), ("name", "test_widget"), ("display", "test widget"), ("weight", 0.25));
Check(deskGame.Items.KindOf("test_widget")?.DisplayName == "test widget", "tickets: Worldwright can use the live builder without signing in again");
Check(Desk(deskRoot, "set_rank", name:"desk_owner", rank:"normal").Any(p => p.Contains("cannot change")), "tickets: protected owner rank cannot be removed in-game");
Check(Desk(deskRoot, "set_rank", name:"desk_helper", rank:"normal").Any(p => p.Contains("now Player")) &&
    Desk(deskHelper, "inbox").Any(p => p.Contains("not available")), "tickets: demoting staff revokes access immediately");
deskRoot.Close(); deskHelper.Close(); deskPlayer.Close();

// --- Editing content during a live session is previewed and committed atomically ---
string liveDir = Path.Combine(tmp, "live-builder");
Directory.CreateDirectory(Path.Combine(liveDir, "items"));
Directory.CreateDirectory(Path.Combine(liveDir, "recipes"));
File.WriteAllText(Path.Combine(liveDir, "live.map"), "general concrete the live yard\nbounds 32 32 6\nspawn 2 2 0 0\n");
File.WriteAllText(Path.Combine(liveDir, "items", "test_stock.json"), """
    {"name":"test_stock","display":"old label","description":"an old description","class":"tool","weight":1,"flags":["throwable"]}
    """);
File.WriteAllText(Path.Combine(liveDir, "maker.json"), """
    {"id":"maker","name":"Maker","at":{"x":4,"y":4},"says":{"default":"An old line","gift":"Thanks"},"sells":{"test_stock":3}}
    """);
File.WriteAllText(Path.Combine(liveDir, "recipes", "test_stock.json"), """
    {"recipe":"test_stock","requires":{"test_stock":4},"makes":1}
    """);
var liveGame = new GameServer();
liveGame.Load(Path.Combine(liveDir, "live.map"), Path.Combine(liveDir, "items"), liveDir, Path.Combine(liveDir, "players"), "builder-test-key", liveDir);
var editLink = new LoopbackLink(liveGame);
Check(WorkSession(editLink).Authenticate(DeskCred("local_editor"), true), "live edit: a local builder joins without any stored staff role");
var livePlayer = liveGame.AllPlayers().Single();
string[] Live(string op, string kind = "", string id = "", params (string, object?)[] fields)
{
    MedicalSend(editLink, Protocol.LiveBuild, [("op", op), ("kind", kind), ("id", id), .. fields]);
    return editLink.DrainIncoming().ToArray();
}
string PreviewToken(string[] reply)
{
    var packet = reply.FirstOrDefault(s => s.Contains("builder_editor") && s.Contains("confirm"));
    if (packet is null) return "";
    using var document = JsonDocument.Parse(packet);
    return Packets.Str(document.RootElement, "token");
}
Check(Live("open", "item", "test_stock").Any(p => p.Contains("old label") && p.Contains("old description")), "live edit: editor loads exact live item fields");
string itemDraft = PreviewToken(Live("preview", "item", "test_stock", ("display", "new label"), ("description", "new description"), ("weight", 2.5)));
Check(itemDraft.Length > 0 && liveGame.Items.KindOf("test_stock")?.DisplayName == "old label", "live edit: preview changes neither disk nor running content");
Check(Live("apply", "", "", ("token", itemDraft)).Any(p => p.Contains("Applied live")) &&
    liveGame.Items.KindOf("test_stock") is { DisplayName: "new label", Weight: 2.5 } changed && changed.Has("throwable"),
    "live edit: applying updates live metadata and preserves existing behavior flags");
Check(Live("apply", "", "", ("token", itemDraft)).Any(p => p.Contains("preview expired")), "live edit: a used token cannot be replayed");
var maker = liveGame.Npcs.All.Single();
string talkDraft = PreviewToken(Live("preview", "npc", "maker", ("line", "This line is live."), ("greeting", "Welcome.")));
Check(Live("apply", "", "", ("token", talkDraft)).Any(p => p.Contains("Applied live")) && ReferenceEquals(maker, liveGame.Npcs.All.Single()) &&
    maker.Says["gift"] == "Thanks" && maker.Sells["test_stock"] == 3 && maker.Says["default"] == "This line is live.",
    "live edit: dialogue changes in place without resetting NPC identity, stock or other lines");
Check(Live("preview", "rules", "", ("thirst", -1.0), ("hunger", 6.0)).Any(p => p.Contains("0 to 120")), "live edit: invalid survival rates are rejected");
string ruleDraft = PreviewToken(Live("preview", "rules", "", ("thirst", 7.5), ("hunger", 6.0)));
Check(Live("apply", "", "", ("token", ruleDraft)).Any(p => p.Contains("Applied live")) && liveGame.ThirstPerMinute == 7.5 && liveGame.HungerPerMinute == 6,
    "live edit: server tuning takes effect without a restart");
Check(Live("preview", "map", "", ("statement", "wall 2 2 3 2 0 3 brick unsafe wall")).Any(p => p.Contains("obstruct")),
    "live edit: cannot build a wall on a player or the spawn point");
string placeDraft = PreviewToken(Live("preview", "map", "", ("statement", "item test_stock 10 5 0")));
Check(placeDraft.Length > 0 && !liveGame.Items.Loose.Any(), "live edit: previewing a placement does not spawn the item");
Check(Live("apply", "", "", ("token", placeDraft)).Any(p => p.Contains("Applied live")) && liveGame.Items.Loose.Single().X == 10,
    "live edit: approved placements immediately appear in the running world");
string signDraft = PreviewToken(Live("preview", "map", "", ("statement", "sign 5 5 5 5 0 1 Live guide")));
File.AppendAllText(Path.Combine(liveDir, "live.map"), "# externally saved change\n");
Check(Live("apply", "", "", ("token", signDraft)).Any(p => p.Contains("did not apply")) && !liveGame.Loader.Signs.Any(),
    "live edit: concurrent disk edit invalidates the preview without touching the running map");
string doorDraft = PreviewToken(Live("preview", "map", "", ("statement", "door 12 5 12 5 0 3 door2 the new door")));
Check(Live("apply", "", "", ("token", doorDraft)).Any(p => p.Contains("Applied live")) &&
    liveGame.Loader.Doors.Single().Doorway is not null && !liveGame.World.Passable(12, 5, 0), "live edit: a new door is immediately a real map collider and doorway");
liveGame.TeleportPlayer(livePlayer, 11, 5, 0);
MedicalSend(editLink, Protocol.Use);
Check(liveGame.World.Passable(12, 5, 0), "live edit: the newly built door opens with the normal game control");
editLink.Close();
var reopenedBuild = new GameServer();
reopenedBuild.Load(Path.Combine(liveDir, "live.map"), Path.Combine(liveDir, "items"), liveDir, Path.Combine(liveDir, "players"), "builder-test-key", liveDir);
Check(reopenedBuild.Items.KindOf("test_stock")?.DisplayName == "new label" && reopenedBuild.Items.Loose.Count == 1 &&
    reopenedBuild.Npcs.All.Single().Says["greet"] == "Welcome." && reopenedBuild.ThirstPerMinute == 7.5,
    "live edit: the same edited files load after restart");

// --- Server-side activities: live definition swaps, branching and a staff workshop ---
string activityDir = Path.Combine(tmp, "activity-cases");
Directory.CreateDirectory(Path.Combine(activityDir, "data"));
File.WriteAllText(Path.Combine(activityDir, "world.map"), "general concrete a test activity yard\nbounds 32 32 6\nspawn 1 1 0 0\n");
string activityFile = Path.Combine(activityDir, "data", "activities.json");
string ActivityFixture(string name, int wage) => $$"""
    [{"id":"test_route","title":"{{name}}","summary":"Make a route choice, then walk to the marker.","pay":{{wage}},"cooldownSeconds":45,
      "start":{"label":"the start post","x":1,"y":1,"z":0,"approach":"Walk to the start post."},"steps":[
      {"id":"choose_path","at":{"label":"the start post","x":1,"y":1,"z":0,"approach":"Walk to the start post."},"action":"Choose a path","result":"You choose.","choices":[
       {"label":"Go north","next":"north_post","result":"You face north."},{"label":"Go east","next":"east_post","result":"You face east."}]},
      {"id":"north_post","at":{"label":"the north post","x":1,"y":10,"z":0,"approach":"Follow the north path."},"action":"Check in north","result":"North marker reached.","next":"finish"},
      {"id":"east_post","at":{"label":"the east post","x":10,"y":1,"z":0,"approach":"Follow the east path."},"action":"Leave a book here","result":"East marker takes your book.","item":"book","next":"finish"}]}]
    """;
File.WriteAllText(activityFile, ActivityFixture("Old route", 8));
GameServer LoadActivityWorld()
{
    var game = new GameServer();
    game.Load(Path.Combine(activityDir, "world.map"), "server/items", activityDir, Path.Combine(activityDir, "players"), "activity-test-key", activityDir);
    return game;
}
var activityGame = LoadActivityWorld();
var activityA = new LoopbackLink(activityGame, 1);
var activityB = new LoopbackLink(activityGame, 2);
var activityStaff = new LoopbackLink(activityGame, 3);
Check(JoinDesk(activityA, "activity_first") && JoinDesk(activityB, "activity_second") && JoinDesk(activityStaff, "activity_builder"),
    "activities: two players and an editor join the running world");
var runnerA = activityGame.AllPlayers().Single(p => p.Name == "activity_first");
var runnerB = activityGame.AllPlayers().Single(p => p.Name == "activity_second");
var activeEditor = activityGame.AllPlayers().Single(p => p.Name == "activity_builder");
activityGame.TeleportPlayer(activeEditor, -4, -4, 0);
string[] ActivityPacket(LoopbackLink link, string op, string id = "", string rev = "", string choice = "", params (string, object?)[] values)
{
    MedicalSend(link, Protocol.Activity, [("op", op), ("id", id), ("revision", rev), ("choice", choice), .. values]);
    return link.DrainIncoming().ToArray();
}
(string Revision, string Choice) ActivityVersion(LoopbackLink link, string op = "menu", string id = "")
{
    using var info = JsonDocument.Parse(ActivityPacket(link, op, id).Single(p => p.Contains("activity_menu")));
    var menu = info.RootElement;
    var begin = menu.GetProperty("entries").EnumerateArray().FirstOrDefault(e => Packets.Str(e, "Op") == "start");
    return (Packets.Str(menu, "revision"), begin.ValueKind == JsonValueKind.Object ? Packets.Str(begin, "Choice") : "");
}
string[] Act(LoopbackLink link, string op, string id, string choice = "") => ActivityPacket(link, op, id, ActivityVersion(link).Revision, choice);
activityGame.TeleportPlayer(runnerA, 2, 1, 0);
var first = ActivityVersion(activityA, "details", "test_route");
Check(first.Choice.Length > 0 && ActivityPacket(activityA, "start", "test_route", first.Revision, first.Choice).Any(p => p.Contains("Started Old route")),
    "activities: starting records the route terms and exact player origin");
activityGame.TeleportPlayer(runnerA, 7, 9, 0);
var stale = ActivityVersion(activityB, "details", "test_route");
File.WriteAllText(activityFile, ActivityFixture("New longer route", 12));
activityA.Pump(180);
var returnedActivity = ActivityPacket(activityA, "menu");
Check(ActivityPacket(activityB, "menu").Any(p => p.Contains("New longer route")) && returnedActivity.Any(p => p.Contains("returned to where you started") &&
    p.Contains("4 coins in compensation") && p.Contains("attempt the updated route again")) &&
    (runnerA.X, runnerA.Y) == (2, 1) && runnerA.Money == 24,
    "activities: hot update returns the player to the exact origin, announces it and pays half the original reward");
activityA.Pump(360);
Check(runnerA.Money == 24, "activities: polling the new catalog again does not duplicate compensation");
var repeatActivity = ActivityVersion(activityA, "details", "test_route");
Check(ActivityPacket(activityA, "start", "test_route", repeatActivity.Revision, repeatActivity.Choice).Any(p => p.Contains("Started New longer route")),
    "activities: interrupted player can retry the new route immediately");
Check(ActivityPacket(activityB, "start", "test_route", stale.Revision, stale.Choice).Any(p => p.Contains("changed")),
    "activities: stale menus cannot start an updated contract without a fresh offer");
var second = ActivityVersion(activityB, "details", "test_route");
Check(ActivityPacket(activityB, "start", "test_route", second.Revision, second.Choice).Any(p => p.Contains("Started New longer route")),
    "activities: new player run uses the hot-swapped definition");
Check(ActivityPacket(activityA, "choices", "test_route").Any(p => p.Contains("Go north") && p.Contains("Go east")),
    "activities: engine sends player choices from the server data");
Act(activityA, "choose", "test_route", "0"); Act(activityB, "choose", "test_route", "1");
activityGame.TeleportPlayer(runnerA, 10, 1, 0);
Check(Act(activityA, "do", "test_route").Any(p => p.Contains("Get beside")) && runnerA.Money == 24,
    "activities: player cannot complete the other route's destination");
activityGame.TeleportPlayer(runnerA, 1, 10, 0); activityGame.TeleportPlayer(runnerB, 10, 1, 0);
string endVersion = ActivityVersion(activityA).Revision;
Check(ActivityPacket(activityA, "do", "test_route", endVersion).Any(p => p.Contains("North marker reached") && p.Contains("earned 12")) && runnerA.Money == 36,
    "activities: a retried run advances to its branch and pays the updated rate");
ActivityPacket(activityA, "do", "test_route", endVersion);
Check(runnerA.Money == 36, "activities: completion replay cannot pay twice");
Check(Act(activityB, "do", "test_route").Any(p => p.Contains("in your bag first")) && runnerB.Money == 20,
    "activities: an item hand-in requires a real item in the player's bag");
runnerB.Carrying.Add("book");
Check(Act(activityB, "do", "test_route").Any(p => p.Contains("earned 12")) && runnerB.Money == 32 && runnerB.Carrying.CountOf("book") == 0,
    "activities: new run consumes the item and pays the new rate atomically");
File.WriteAllText(activityFile, ActivityFixture("Broken catalog changed", 60));
activityA.Pump(180);
Check(ActivityPacket(activityB, "menu").Any(p => p.Contains("New longer route")) && activityGame.Log.Any(log => log.Contains("invalid catalog")),
    "activities: invalid external updates leave previously working content active");
runnerB.DevAdmin = false;
Check(ActivityPacket(activityB, "staff_menu").Any(p => p.Contains("requires Worldwright")), "activities: ordinary players cannot change server rules");
Check(ActivityPacket(activityStaff, "staff_new", "test_workshop", values:[("title_value", "A workshop route"), ("summary", "Walk to the meeting point."),
    ("pay", 4), ("cooldown", 60), ("label", "the editor start"), ("approach", "Walk to the editor start.")]).Any(p => p.Contains("Draft for")),
    "activities: a builder creates a draft from their actual in-game position");
activityGame.TeleportPlayer(activeEditor, -9, -4, 0);
Check(ActivityPacket(activityStaff, "staff_step", values:[("label", "the test finish"), ("approach", "Walk west from the editor start."),
    ("action_text", "Check in at the finish"), ("result", "The route is complete.")]).Any(p => p.Contains("1 objectives")),
    "activities: a builder adds a physical objective in game");
Check(!ActivityPacket(activityA, "menu").Any(p => p.Contains("A workshop route")), "activities: staff drafts do not affect other players");
var publishPreview = ActivityPacket(activityStaff, "staff_preview").Single(p => p.Contains("activity_editor") && p.Contains("confirm"));
string publishToken;
using (var approval = JsonDocument.Parse(publishPreview)) publishToken = Packets.Str(approval.RootElement, "token");
Check(ActivityPacket(activityStaff, "staff_publish", values:[("token", publishToken)]).Any(p => p.Contains("No restart needed")) &&
    ActivityPacket(activityA, "menu").Any(p => p.Contains("A workshop route")), "activities: staff applies the preview and connected players see the new activity immediately");
Check(ActivityPacket(activityStaff, "staff_publish", values:[("token", publishToken)]).All(p => !p.Contains("No restart needed")),
    "activities: publication token is one-use");
activityA.Close(); activityB.Close(); activityStaff.Close();
activityGame = LoadActivityWorld(); activityA = new LoopbackLink(activityGame, 1);
Check(JoinDesk(activityA, "activity_first", false) && ActivityPacket(activityA, "menu").Any(p => p.Contains("A workshop route")) &&
    ActivityPacket(activityA, "record").Any(p => p.Contains("Coins earned: 16")),
    "activities: the published catalog, compensation and earnings survive a restart");
activityA.Close();

// --- Developer policy switches, safe raw editor, and live key denial ---
string devDir = Path.Combine(tmp, "developer-desk");
Directory.CreateDirectory(Path.Combine(devDir, "data"));
File.WriteAllText(Path.Combine(devDir, "start.map"), "general concrete a developer test yard\nbounds 32 32 6\nspawn 1 1 0 0\n");
File.WriteAllText(Path.Combine(devDir, "dog.json"), """
    {"id":"dog","name":"Test dog","at":{"x":4,"y":1},"animal":{"species":"dog","hunger":12,"thirst":13}}
    """);
File.WriteAllText(Path.Combine(devDir, "person.json"), """
    {"id":"person","name":"Test person","at":{"x":1,"y":3},"says":{"default":"Hello."}}
    """);
File.WriteAllText(Path.Combine(devDir, "admins.txt"), "dev_keeper\n");
GameServer LoadDeveloperDesk()
{
    var game = new GameServer { DevAccountsAreAdmin = false };
    game.Load(Path.Combine(devDir, "start.map"), "server/items", devDir, Path.Combine(devDir, "players"), "developer-test-key", devDir);
    return game;
}
var devGame = LoadDeveloperDesk();
var devRoot = new LoopbackLink(devGame, 1);
var devUser = new LoopbackLink(devGame, 2);
var devGuest = new LoopbackLink(devGame, 3);
Check(JoinDesk(devRoot, "dev_keeper") && JoinDesk(devUser, "dev_builder") && JoinDesk(devGuest, "dev_guest"), "developer: operator and players join");
Check(Desk(devRoot, "set_rank", rank:"developer", name:"dev_builder").Any(p => p.Contains("now Developer")) &&
    devGame.CanEditWorld(devGame.AllPlayers().Single(p => p.Name == "dev_builder")), "developer: Keystone assigns Developer with world editing independent of Worldwright");
string[] Dev(LoopbackLink link, string op, params (string, object?)[] values)
{
    MedicalSend(link, Protocol.Developer, [("op", op), .. values]);
    return link.DrainIncoming().ToArray();
}
string PolicyRevision(string kind)
{
    using var parsed = JsonDocument.Parse(Dev(devUser, "list", ("kind", kind)).Single(p => p.Contains("developer_controls")));
    return Packets.Str(parsed.RootElement, "revision");
}
string[] SwitchControl(string kind, string id, bool enabled) => Dev(devUser, "set", ("kind", kind), ("id", id), ("enabled", enabled), ("revision", PolicyRevision(kind)));
Check(Dev(devGuest, "list", ("kind", "systems")).Any(p => p.Contains("requires Developer")), "developer: ordinary players cannot open operator controls");
Check(SwitchControl("systems", "animals", false).Any(p => p.Contains("disabled in the running world")), "developer: animals can be disabled live");
MedicalSend(devGuest, Protocol.Animal, ("op", "list"));
Check(!devGuest.DrainIncoming().Any(p => p.Contains("animal_menu")), "developer: disabled animal command has no outgoing reply");
SwitchControl("systems", "animals", true);
MedicalSend(devGuest, Protocol.Animal, ("op", "list"));
Check(devGuest.DrainIncoming().Any(p => p.Contains("Test dog")), "developer: enabling animals makes them reappear without reconnecting");
SwitchControl("systems", "npcs", false);
MedicalSend(devGuest, Protocol.Talk);
Check(devGuest.DrainIncoming().All(p => !p.Contains("Hello.")), "developer: disabled people do not speak");
SwitchControl("systems", "npcs", true);
MedicalSend(devGuest, Protocol.Talk);
Check(devGuest.DrainIncoming().Any(p => p.Contains("Test person") && p.Contains("Hello.")), "developer: people return and speak in the same session");
string lockRevision = PolicyRevision("keys");
Dev(devUser, "set", ("kind", "keys"), ("id", "L"), ("enabled", false), ("revision", lockRevision));
devGuest.Pump(0);
Check(devGuest.DrainIncoming().Any(p => p.Contains("developer_flags") && p.Contains("\"L\"")), "developer: connected clients receive the disabled binding policy");
MedicalSend(devGuest, Protocol.Look);
Check(!devGuest.DrainIncoming().Any(p => p.Contains("floor is")), "developer: blocked L drops its server command and doesn't send a response");
Check(Dev(devUser, "set", ("kind", "keys"), ("id", "L"), ("enabled", true), ("revision", lockRevision)).Any(p => p.Contains("Reopen")),
    "developer: stale operator switches cannot overwrite current policy");
Check(SwitchControl("keys", "Alt+D", false).Any(p => p.Contains("cannot be disabled")), "developer: recovery chord cannot be locked out");
SwitchControl("keys", "L", true);
MedicalSend(devGuest, Protocol.Look);
Check(devGuest.DrainIncoming().Any(p => p.Contains("floor is")), "developer: restored binding sends its server response again in the same session");
string mapDraft = PreviewToken(Dev(devUser, "file_create_map", ("kind", "map"), ("id", "east_annex"), ("label", "East Annex"), ("width", 22), ("height", 20)));
Check(mapDraft.Length > 0 && !File.Exists(Path.Combine(devDir, "east_annex.map")), "developer: new map is previewed without replacing the running map");
MedicalSend(devUser, Protocol.LiveBuild, ("op", "apply"), ("token", mapDraft));
Check(File.Exists(Path.Combine(devDir, "east_annex.map")) && devGame.World.GeneralZone == "a developer test yard", "developer: creating a map does not force players off their map");
Check(Dev(devUser, "file_read", ("kind", "npc"), ("id", "person"), ("line", 1)).Any(p => p.Contains("content_editor") && p.Contains("Hello.")),
    "developer: raw editor reads a selected authored JSON line");
string lineEdit = PreviewToken(Dev(devUser, "file_preview", ("kind", "npc"), ("id", "person"), ("line", 1),
    ("old", File.ReadAllLines(Path.Combine(devDir,"person.json"))[0]),
    ("text", "{\"id\":\"person\",\"name\":\"Test person\",\"at\":{\"x\":1,\"y\":3},\"says\":{\"default\":\"Edited live.\"}}")));
var npcBefore = devGame.Npcs.All.Single(n => n.Id == "person");
MedicalSend(devUser, Protocol.LiveBuild, ("op", "apply"), ("token", lineEdit));
Check(npcBefore.Says["default"] == "Edited live." && ReferenceEquals(npcBefore, devGame.Npcs.All.Single(n => n.Id == "person")),
    "developer: confirmed raw JSON updates live dialogue without replacing NPC identity");
SwitchControl("systems", "animals", false);
SwitchControl("keys", "L", false);
devRoot.Close(); devUser.Close(); devGuest.Close();
devGame = LoadDeveloperDesk(); devGuest = new LoopbackLink(devGame, 3);
Check(JoinDesk(devGuest, "dev_guest", false), "developer: player reconnects after host restart");
MedicalSend(devGuest, Protocol.Animal, ("op", "list")); MedicalSend(devGuest, Protocol.Look);
Check(devGuest.DrainIncoming().All(p => !p.Contains("animal_menu") && !p.Contains("floor is")), "developer: live policy is saved across host restarts");
devGuest.Close();

Console.WriteLine(failures == 0 ? "ALL TESTS PASSED" : $"{failures} FAILURE(S)");
return failures;

internal sealed class DisconnectableLink : IGameLink
{
    public bool Ready { get; set; } = true;
    public void SendPacket(string json, byte channel = Protocol.ChannelControl) { }
    public List<string> DrainIncoming() => new();
    public void Pump(int ticks) { }
    public void Close() => Ready = false;
}

internal sealed class TrackingSpeechSink : ISpeechSink
{
    public bool IsSpeaking { get; private set; }
    public int Stops { get; private set; }
    public List<string> Spoken { get; } = new();
    public void Speak(string text, bool interrupt) { Spoken.Add(text); IsSpeaking = true; }
    public void Stop() { Stops++; IsSpeaking = false; }
}
