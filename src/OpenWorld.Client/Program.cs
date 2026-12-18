using OpenWorld.Backends;
using OpenWorld.Client;
using OpenWorld.Engine.Audio;
using OpenWorld.Engine.Input;
using OpenWorld.Engine.Menus;
using OpenWorld.Engine.Timing;
using OpenWorld.Engine.Security;
using OpenWorld.Server;
using OpenWorld.Shared;

// OpenWorld C# client — Phase 4 (see MIGRATION.md).
// Speech: Prism (the player's own screen reader) by default, the OS
// voice via the process fallback. Use --text for console-only output or
// --speech-and-text for both. Sound: FMOD if available, otherwise the stereo output. Menus are
// flat; forms speak like a screen reader ("Account name, edit, blank")
// and only appear where several fields belong together. Every screen
// pumps the world — nothing here blocks the connection.

#if MIROPIA_WINDOWS_WINDOW
bool noConsole = true;
#else
bool noConsole = false;
#endif

// Retain the console launch for other platforms and explicit dev builds.
if (!noConsole && !Console.IsOutputRedirected)
{
    try { Console.Title = GameBrand.Title; }
    catch (Exception ex) when (ex is IOException or PlatformNotSupportedException) { }
}

string? startupTrace = Environment.GetEnvironmentVariable("MIROPIA_QA_WINDOW_TRACE");
void TraceWindow(string stage)
{
    if (string.IsNullOrEmpty(startupTrace)) return;
    try { File.AppendAllText(startupTrace, stage + Environment.NewLine); }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
}

SdlDesktopInput? sdlInput = null;
if (noConsole || args.Contains("--sdl-window"))
{
    try { sdlInput = new SdlDesktopInput(GameBrand.Title); TraceWindow("sdl-created"); }
    catch (Exception ex) when (ex is InvalidOperationException or DllNotFoundException or BadImageFormatException
        or EntryPointNotFoundException or TypeInitializationException)
    {
        TraceWindow("sdl-startup-error");
        string error = "The SDL game window could not open: " + ex.GetBaseException().Message;
        if (noConsole && OperatingSystem.IsWindows()) WindowsStartupError.Show(GameBrand.Title, error);
        else Console.Error.WriteLine(error);
        Environment.ExitCode = 1;
        return;
    }
}
using var ownedWindow = sdlInput;
IDesktopInput desktopInput = sdlInput is null ? new ConsoleDesktopInput() : sdlInput;
bool textOnly = !noConsole && args.Contains("--text");
ISpeechSink sink = DesktopSpeechRouting.Select(noConsole ? [] : args,
    () => PrismSpeechSink.CreateDefault(noConsole ? null : Console.WriteLine), new ConsoleSpeechSink());
using var ownedSpeech = sink as IDisposable;
TraceWindow("speech-initialized");
var speech = new SpeechOutput(sink);
var input = new InputModeStack();
var screens = new Screens(speech, desktopInput);
var settings = new SettingsStore();
settings.Load(AppContext.BaseDirectory);
TraceWindow("settings-loaded");
if (settings.KeyMismatch)
    speech.Say("Your saved settings could not be opened with this key, so defaults are in use and nothing was overwritten.", SpeechPriority.Critical);
if (settings.ImportedLegacy)
    speech.Say("Your old settings were imported.", SpeechPriority.Response);
screens.EchoCharacters = settings.EchoCharacters;
speech.Verbosity = settings.Verbosity;
var menu = new Menu(speech, input);
var clock = TickClock.FromStopwatch();

string FindUp(string relative)
{
    foreach (string start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
    {
        var dir = new DirectoryInfo(start);
        for (int i = 0; i < 9 && dir is not null; i++, dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, relative);
            if (File.Exists(candidate) || Directory.Exists(candidate)) return candidate;
        }
    }
    return relative;
}

var library = new SoundLibrary();
string soundsRoot = new[] { "client/sounds", "sounds", FindUp("client/sounds") }.FirstOrDefault(Directory.Exists) ?? "";
if (soundsRoot.Length > 0) library.Scan(soundsRoot);
string vaultPath = FindUp("sounds.owv");
string vaultPass = Environment.GetEnvironmentVariable("OWV_PASSPHRASE") ?? "";
if (library.Size == 0 && vaultPass.Length > 0 && File.Exists(vaultPath))
{
    try { foreach (string entry in SoundVault.ListEntries(vaultPath, vaultPass)) library.AddPackEntry(entry); }
    catch (Exception ex) { Console.WriteLine("Sound vault could not be opened: " + ex.Message); }
}
using var fmod = new FmodBackend();
using var stereo = fmod.Available ? null : new StereoBackend(soundsRoot);
IAudioBackend backend = fmod.Available ? fmod : stereo is { Available: true } ? stereo : new SilentAudioBackend();
if (stereo is { Available: true })
    Console.WriteLine("FMOD unavailable; using stereo sound (no HRTF)." +
        (soundsRoot.Length == 0 ? " Stereo output requires loose Ogg Vorbis or WAV sound files." : ""));
else if (stereo is not null)
    Console.WriteLine($"FMOD and stereo sound are unavailable ({stereo.UnavailableReason}); speech is still enabled.");
TraceWindow("audio-initialized");
var mixers = new MixerBank();
mixers.SetVolume(MixerCategory.Master, settings.VolumeMaster);
mixers.SetVolume(MixerCategory.Music, settings.VolumeMusic);
mixers.SetVolume(MixerCategory.Sfx, settings.VolumeSfx);
mixers.SetVolume(MixerCategory.Ambience, settings.VolumeAmbience);
mixers.SetVolume(MixerCategory.Ui, settings.VolumeUi);
var audio = new WorldAudio(library, backend, mixers);
var keyboardFeedback = new ClientTypingFeedback(audio, speech, settings);
screens.TypingFeedback = keyboardFeedback;
if (sdlInput is not null) sdlInput.ToggleKeyboardSounds = keyboardFeedback.Toggle;
else ConsoleKeys.ToggleKeyboardSounds = keyboardFeedback.Toggle;
var menuMusic = new ClientMenuMusic(audio, mixers, settings);
audio.Hrtf = settings.Hrtf;
if (library.Size == 0)
    speech.Say("No sounds were found. The game cannot run properly without them.", SpeechPriority.Critical);

void PumpAudio() { sdlInput?.PumpEvents(); if (clock.Advance() > 0) audio.Pump(); }
void PumpNothing() { PumpAudio(); Thread.Sleep(5); }

// Run a flat menu with the world pumping underneath; returns item id or "".
string RunMenu(string intro, (string Text, string Id)[] items, bool pollUpdate = false, bool mainMenu = false)
{
    if (mainMenu) menuMusic.Enter();
    var m = new Menu(speech, input) { Wrap = settings.MenuWrap, FirstLetterNavigation = settings.MenuFirstLetterNav, RepeatBoundaryItems = settings.MenuRepeatBoundary };
    input.Push(InputMode.Menu);
    m.Reset(intro);
    foreach (var (text, id) in items) m.Add(text, id);
    m.AnnounceIntro();
    if (mainMenu) TraceWindow("title-ready");
    try
    {
        while (true)
        {
            PumpAudio();
            if (pollUpdate) CollectUpdate(announce: true);
            if (desktopInput.TryRead(out var raw))
            {
                speech.InterruptForInput();
                var (key, _, typed, _, _, _) = raw;
                switch (key)
                {
                    case GameKey.Down: m.MoveNext(); audio.PlayUi("ui/menuclick"); break;
                    case GameKey.Up: m.MovePrevious(); audio.PlayUi("ui/menuclick"); break;
                    case GameKey.Space: m.RepeatFocusedWithPosition(); break;
                    case GameKey.PageUp when mainMenu:
                    case GameKey.PageDown when mainMenu:
                        speech.Say(menuMusic.Adjust(key == GameKey.PageUp)); break;
                    case GameKey.Enter: audio.PlayUi("ui/menuenter"); return m.SelectedId;
                    case GameKey.Escape: return "";
                    default: if (typed >= ' ') m.JumpToLetter(typed); break;
                }
            }
            else Thread.Sleep(5);
        }
    }
    finally { input.Pop(); if (mainMenu) menuMusic.Leave(); }
}

void TestSpeakers()
{
    speech.Say("Testing speakers: left, centre, right.", SpeechPriority.Response);
    void Pause(int milliseconds)
    {
        long until = Environment.TickCount64 + milliseconds;
        while (Environment.TickCount64 < until) PumpNothing();
    }
    Pause(textOnly ? 700 : 1800); // Separate the three cues from the menu-enter sound and announcement.
    foreach (double pan in new[] { -1.0, 0.0, 1.0 })
    {
        audio.PlayUi("ui/menuclick", 0.0, pan);
        Pause(600);
    }
}

void Play(IGameLink link, Action pumpLink, bool local)
{
    try
    {
        if (!local)
        {
            long deadline = Environment.TickCount64 + 8000;
            while (!link.Ready && Environment.TickCount64 < deadline) { link.Pump(0); PumpNothing(); }
            if (!link.Ready)
            {
                speech.Say("Could not reach the server. Check the address and that the server is running.", SpeechPriority.Critical);
                return;
            }
        }
        var items = new List<(string, string)>();
        if (settings.HasSavedSignIn) items.Add(($"Continue as {settings.LastAccount}", "saved"));
        items.Add(("Sign in", "signin")); items.Add(("Create account", "create")); items.Add(("Back", "back"));
        string choice = RunMenu("Play. How do you want to sign in?", items.ToArray());
        if (choice is "" or "back") return;
        using var session = new GameSession(link, speech, audio, screens) { TurnStep = settings.TurnDegrees, Sizing = settings.Sizing, WeightUnits = settings.Weight, BeaconsOn = settings.PlayerBeacons, ChatChannel = settings.ChatChannel };
        session.BeaconsChanged = on => { settings.PlayerBeacons = on; settings.Save(); };
        session.ChatChannelChanged = channel => { settings.ChatChannel = channel; settings.Save(); };
        bool signedIn;
        if (choice == "saved")
        {
            signedIn = session.AuthenticateSaved(settings.LastAccount, settings.SavedHash, settings.SavedSalt);
            if (!signedIn) return;
        }
        else
        {
            bool create = choice == "create";
            Credentials? creds = create ? screens.CreateAccountForm(pumpLink) : screens.SignInForm(pumpLink, settings.LastAccount);
            if (creds is null) { speech.Say("Cancelled.", SpeechPriority.Response); return; }
            signedIn = session.Authenticate(creds, create);
            if (signedIn)
            {
                settings.LastAccount = creds.Name;
                settings.SavedSalt = session.AuthenticatedSalt;
                settings.SavedHash = session.AuthenticatedHash;
                settings.Save();
            }
        }
        if (signedIn) session.Run();
    }
    finally { link.Close(); }
}

void PlayOnline()
{
    string address = "127.0.0.1";
    ushort port = Protocol.DefaultPort;
    int at = Array.IndexOf(args, "--server");
    if (at >= 0 && at + 1 < args.Length)
    {
        string[] parts = args[at + 1].Split(':');
        address = parts[0];
        if (parts.Length > 1 && ushort.TryParse(parts[1], out ushort p)) port = p;
    }
    var link = new NetGameLink(address, port);
    Play(link, () => { link.Pump(0); PumpNothing(); }, local: false);
}

void PlayLocal()
{
    string key = Environment.GetEnvironmentVariable("OPENWORLD_DATA_KEY") ?? "openworld-local-key";
    var game = new GameServer();
    var result = game.Load(
        FindUp("server/map/starting.map"), FindUp("server/items"), FindUp("server/npcs"),
        FindUp("server/players"), key, FindUp("server"));
    foreach (string problem in result.Problems) Console.Error.WriteLine("map problem: " + problem);
    var link = new LoopbackLink(game);
    var localClock = TickClock.FromStopwatch();
    Play(link, () => { link.Pump(localClock.Advance()); PumpAudio(); }, local: true);
}

Task<ReleaseUpdates.CheckResult>? updateCheck = null;
CancellationTokenSource? updateCancel = null;
ReleaseUpdates.PreparedUpdate? stagedUpdate = null;
bool installStaged = false;
bool manualUpdateCheck = false;

void StartUpdate(bool manual)
{
    if (updateCheck is not null) return;
    manualUpdateCheck = manual;
    updateCancel = new CancellationTokenSource();
    // The menu stays usable while metadata and the installer are read.
    updateCheck = ReleaseUpdates.CheckAndStageAsync(updateCancel.Token);
}

void CollectUpdate(bool announce)
{
    if (updateCheck is not { IsCompleted: true }) return;
    ReleaseUpdates.CheckResult result = updateCheck.GetAwaiter().GetResult();
    bool manual = manualUpdateCheck;
    updateCheck = null;
    updateCancel?.Dispose();
    updateCancel = null;
    if (result.Update is not null)
    {
        stagedUpdate?.Dispose();
        stagedUpdate = result.Update;
        installStaged = settings.AutomaticUpdates;
    }
    if (announce && (manual || result.Update is not null)) speech.Say(result.Message, SpeechPriority.Response);
}

void UpdateMenu()
{
    if (ReleaseUpdates.InstallBlocker() is { } blocker)
    { screens.Dlg(blocker, PumpNothing); return; }
    var options = new List<(string Text, string Id)>();
    if (stagedUpdate is not null) options.Add((installStaged ? "Cancel the update on exit" : "Install the verified update when I exit", "stage"));
    options.Add(("Check for an update now", "check"));
    options.Add((settings.AutomaticUpdates ? "Turn automatic updates off" : "Turn automatic updates on", "toggle"));
    string act = RunMenu($"Updates. Installed version {ReleaseUpdates.InstalledVersion}.", options.ToArray());
    if (act == "stage")
    {
        installStaged = !installStaged;
        speech.Say(installStaged ? "The verified update will install on exit." : "The update will not install on exit.", SpeechPriority.Response);
    }
    else if (act == "check")
    {
        StartUpdate(manual: true);
        manualUpdateCheck = true;
        speech.Say("Checking for a newer version. You can keep playing.", SpeechPriority.Response);
    }
    else if (act == "toggle")
    {
        if (!settings.AutomaticUpdates && RunMenu("Allow the game to download verified updates and install them when you exit?", [("No", "no"), ("Yes, enable updates", "yes")]) != "yes") return;
        settings.AutomaticUpdates = !settings.AutomaticUpdates;
        if (!settings.Save())
        {
            settings.AutomaticUpdates = !settings.AutomaticUpdates;
            speech.Say("The update setting could not be saved.", SpeechPriority.Response);
            return;
        }
        installStaged = settings.AutomaticUpdates && stagedUpdate is not null;
        if (settings.AutomaticUpdates) StartUpdate(manual: false);
        speech.Say(settings.AutomaticUpdates ? "Automatic updates are on." : "Automatic updates are off.", SpeechPriority.Response);
    }
}

if (settings.AutomaticUpdates) StartUpdate(manual: false);
try { sdlInput?.Show(); RunTitle(); }
catch (SdlWindowClosedException)
{
    TraceWindow("window-close-received");
    ExitClient(announceInstallerError: false);
    TraceWindow("window-close-handled");
}

void ExitClient(bool announceInstallerError)
{
    CollectUpdate(announce: false);
    updateCancel?.Cancel();
    if (stagedUpdate is not null)
    {
        using (stagedUpdate)
            if (installStaged && !stagedUpdate.StartInstaller() && announceInstallerError)
                screens.Dlg("The verified installer could not start. The installed game was not changed.", PumpNothing);
        stagedUpdate = null;
    }
}

void RunTitle()
{
    while (true)
    {
        string choice = RunMenu($"{GameBrand.Title} Main menu.",
            [("Play online", "online"), ("Play on this computer", "local"), ("Options", "options"),
             ("Changelog", "changelog"), ("Updates", "updates"), ("Test speakers", "speakers"), ("Learn the sounds", "learn-sounds"), ("Exit", "exit")],
            pollUpdate: true, mainMenu: true);
        switch (choice)
        {
            case "exit": case "":
                ExitClient(announceInstallerError: true);
                return;
            case "updates": UpdateMenu(); break;
            case "speakers": TestSpeakers(); break;
            case "learn-sounds": LearnSounds.Open(screens, audio, PumpNothing); break;
            case "online": PlayOnline(); break;
            case "local": PlayLocal(); break;
            case "options":
                if (screens.OptionsForm(settings, PumpNothing))
                {
                    speech.Verbosity = settings.Verbosity;
                    audio.Hrtf = settings.Hrtf;
                    mixers.SetVolume(MixerCategory.Music, settings.VolumeMusic);
                    mixers.SetVolume(MixerCategory.Sfx, settings.VolumeSfx);
                }
                break;
            case "changelog":
            {
                string bundled = Path.Combine(AppContext.BaseDirectory, "changelog.txt");
                string path = File.Exists(bundled) ? bundled : FindUp("dist/changelog.txt");
                string text = File.Exists(path) ? File.ReadAllText(path) : "The changelog could not be found.";
                int cut = text.IndexOf("\nVersion ", StringComparison.Ordinal);
                if (cut > 0) text = text[..cut];
                screens.Dlg(text.Replace("\r", "").Trim(), PumpNothing);
                break;
            }
        }
    }
}

internal sealed class ConsoleSpeechSink : ISpeechSink
{
    public bool IsSpeaking => false;
    public void Speak(string text, bool interrupt) => Console.WriteLine(text);
    public void Stop() { }
}
