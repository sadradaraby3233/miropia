using Android.App;
using Android.Content.PM;
using Android.Views;
using Android.Widget;
using OpenWorld.Client;
using OpenWorld.Engine.Audio;
using OpenWorld.Engine.Forms;
using OpenWorld.Engine.Input;
using OpenWorld.Engine.Timing;
using OpenWorld.Server;
using OpenWorld.Shared;
using System.Security.Cryptography;
using System.Text;

namespace OpenWorld.AndroidApp;

[Activity(Label = "Miropia", MainLauncher = true, Exported = true, Name = "game.miropia.client.MainActivity",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden)]
public sealed class MainActivity : Activity
{
    private readonly CancellationTokenSource _lifetime = new();
    private AndroidSpeech? _voice;
    private AndroidAudioFocus? _focus;
    private bool _resumed;
    private AndroidPresentation? _screens;
    private SettingsStore _settings = new();
    private readonly MixerBank _mix = new();
    private TextView? _caption;
    private volatile bool _playing;
    private string _lastCaption = "";
    private string FilesRoot => FilesDir!.AbsolutePath;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        VolumeControlStream = global::Android.Media.Stream.Music;
        _voice = new(this, Caption);
        _focus = new(this, allowed => _voice?.SetAudible(allowed));
        var speech = new SpeechOutput(_voice);
        _screens = new(this, speech, _lifetime.Token);
        _screens.AccessibilityChanged = blocked =>
        {
            if (blocked && !_screens.ModalOpen) _voice.Speak(AndroidPresentation.TalkBackPrompt, interrupt: true);
        };
        _voice.Speak(_screens.TouchExploration ? AndroidPresentation.TalkBackPrompt : "Starting Miropia.", interrupt: true);
        ShowHome();
        _ = Task.Run(() => RunClient(speech));
    }

    private void Caption(string text)
    {
        _lastCaption = text;
        if (_caption is not null) _caption.Text = text;
    }

    private void ShowHome()
    {
        var layout = _screens!.Column();
        layout.AddView(new TextView(this) { Text = "Miropia", TextSize = 30 });
        _caption = new TextView(this) { Text = _lastCaption.Length == 0 ? "Loading the game" : _lastCaption };
        layout.AddView(_caption);
        SetContentView(_screens.Scroll(layout));
    }

    private void ShowWorld()
    {
        var screens = _screens!;
        var layout = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var gestureArea = new FrameLayout(this);
        var surface = new TouchSurface(this, () => screens.TouchExploration, () => screens.WorldInputEpoch, screens.Input)
        { Text = _lastCaption };
        _caption = surface;
        gestureArea.AddView(surface, new FrameLayout.LayoutParams(-1, -1));
        var legends = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        foreach (string label in new[] { "Left hand", "Both hands", "Right hand" })
            legends.AddView(new TextView(this) { Text = label, TextSize = 14, Gravity = GravityFlags.Center },
                new LinearLayout.LayoutParams(0, screens.Dp(38), 1));
        gestureArea.AddView(legends, new FrameLayout.LayoutParams(-1, -2, GravityFlags.Top));
        layout.AddView(gestureArea, new LinearLayout.LayoutParams(-1, 0, 1));

        var controls = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        controls.AddView(screens.Button("Use", () => screens.Input(new(GameKey.Space))));
        controls.AddView(screens.Button("Pick up", () => screens.Input(new(GameKey.G))));
        controls.AddView(screens.Button("Inventory", () => screens.Input(new(GameKey.I))));
        controls.AddView(screens.Button("Actions", () => screens.Input(new(GameKey.None, OpenActions: true))));
        controls.AddView(screens.Button("Forward", () => screens.Input(new(GameKey.Up))));
        controls.AddView(screens.Button("Back up", () => screens.Input(new(GameKey.Down))));
        controls.AddView(screens.Button("Turn left", () => screens.Input(new(GameKey.None, WorldControl: WorldControl.TurnLeft))));
        controls.AddView(screens.Button("Turn right", () => screens.Input(new(GameKey.None, WorldControl: WorldControl.TurnRight))));
        var controlStrip = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        controlStrip.AddView(controls);
        layout.AddView(controlStrip, new LinearLayout.LayoutParams(-1, -2));
        SetContentView(layout);
    }

    private void RunClient(SpeechOutput speech)
    {
        var screens = _screens!;
        Action idle = static () => { };
        try
        {
            string settingsDir = Path.Combine(FilesRoot, "settings");
            using var settingsKey = new AndroidRecordProtection("settings", File.Exists(Path.Combine(settingsDir, "settings.json")));
            if (!_settings.Load(settingsDir, settingsKey))
                screens.Dlg("Settings could not be opened. Existing settings were kept.", idle);
            ApplySettings(speech);
            var package = new PackagedWorld(this);
            string soundsRoot = package.Sounds();
            var sounds = new SoundLibrary();
            sounds.Scan(soundsRoot);
            AndroidStereo? stereo = null;
            try { stereo = new AndroidStereo(soundsRoot, () => _focus?.Audible == true); }
            catch (Exception ex)
            {
                global::Android.Util.Log.Warn("Miropia", "Stereo output could not start: " + ex.GetType().Name);
                screens.Dlg("Stereo sound did not start. Check your audio output. You can still use speech.", idle);
            }
            using var output = stereo;
            var audio = new WorldAudio(sounds, (IAudioBackend?)stereo ?? new SilentAudioBackend(), _mix);
            screens.TypingFeedback = new ClientTypingFeedback(audio, speech, _settings);
            Action pumpAudio = audio.Pump;
            var menuMusic = new ClientMenuMusic(audio, _mix, _settings);
            screens.AdjustMenuMusic = menuMusic.Adjust;
            while (!_lifetime.IsCancellationRequested)
            {
                int choice;
                menuMusic.Enter();
                try { choice = screens.Choose("Miropia", ["Play offline", "Connect to a server", "How to play", "Settings", "Exit"], pumpAudio); }
                finally { menuMusic.Leave(); }
                switch (choice)
                {
                    case 0:
                        PlayOffline(package, speech, audio);
                        break;
                    case 1:
                        var endpoint = EndpointForm(speech);
                        if (endpoint is { } server)
                            RunWorld(new NetGameLink(server.Host, server.Port), speech, audio, $"online:{server.Host.ToLowerInvariant()}:{server.Port}", online: true);
                        break;
                    case 2:
                        screens.Dlg("Where you see the gesture area, swipe with one finger to move. With two fingers, swipe up to jump, left or right to turn, or down and hold to duck. Lift a finger to unduck. Tap the center to use, double-tap to pick up, two-finger tap for inventory, and hold and release for Actions. Tap the top left, right, or middle to hear your left, right, or both hands. In inventory, swipe up or down to browse, or with two fingers to jump to the first or last item. Swipe left or right to hold the item in that hand. Tap to repeat the item and double-tap to close. " +
                            "Turn off TalkBack to play. In menus, swipe up or down to browse, tap to hear the option and its position, double-tap to choose, or swipe left or right to jump to the top or bottom. Swipe with two fingers up or down to change music volume. With headphones you can hear which direction a sound comes from.", pumpAudio);
                        break;
                    case 3: Options(speech, pumpAudio); break;
                    default: RunOnUiThread(Finish); return;
                }
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            global::Android.Util.Log.Error("Miropia", ex.ToString());
            if (!_lifetime.IsCancellationRequested)
            {
                speech.Say("Miropia could not continue. Close and reopen the game to try again.", SpeechPriority.Critical);
                RunOnUiThread(() => new AlertDialog.Builder(this)!.SetTitle("Miropia could not continue")!
                    .SetMessage("Close and reopen the game to try again.")!.SetPositiveButton("Close", (_, _) => Finish())!.Show());
            }
        }
    }

    private void PlayOffline(PackagedWorld package, SpeechOutput speech, WorldAudio audio)
    {
        string root = package.Offline();
        string players = Path.Combine(root, "players");
        bool playersExist = Directory.Exists(players) && Directory.EnumerateFiles(players, "*.plinfo*").Any();
        using var accounts = new AndroidRecordProtection("offline-accounts", playersExist);
        using var tickets = new AndroidRecordProtection("offline-tickets", File.Exists(Path.Combine(players, "help-desk.dat")));
        using var game = new GameServer();
        var loaded = game.Load(Path.Combine(root, "map", "starting.map"), Path.Combine(root, "items"),
            Path.Combine(root, "npcs"), players, accounts, tickets, root);
        if (loaded.Problems.Count > 0)
            global::Android.Util.Log.Warn("Miropia", "Local world reported " + loaded.Problems.Count + " map warnings.");
        RunWorld(new LoopbackLink(game), speech, audio, "offline", online: false);
    }

    private (string Host, ushort Port)? EndpointForm(SpeechOutput speech)
    {
        var form = new AudioForm(speech) { Title = "Connect to a Miropia server" };
        string[] last = _settings.ServerAddress.Split('|', 2);
        var host = form.AddEdit("Server address", last[0] == "127.0.0.1" ? "" : last[0]);
        var port = form.AddEdit("UDP port", last.Length == 2 ? last[1] : Protocol.DefaultPort.ToString());
        var ok = form.AddButton("Connect", isDefault: true);
        form.AddButton("Cancel", isCancel: true);
        while (true)
        {
            _screens!.RunForm(form, static () => { });
            if (form.Pressed != ok) return null;
            string name = host.Text.Trim().TrimStart('[').TrimEnd(']');
            if (Uri.CheckHostName(name) == UriHostNameType.Unknown)
                form.Complain(host, "Type a hostname or IP address without a web address prefix.");
            else if (!ushort.TryParse(port.Text, out ushort n) || n == 0)
                form.Complain(port, "Type a port between 1 and 65535.");
            else
            {
                _settings.ServerAddress = name + "|" + n;
                _settings.Save();
                return (name, n);
            }
            form.ResetOutcome();
        }
    }

    private void RunWorld(IGameLink link, SpeechOutput speech, WorldAudio audio, string realm, bool online)
    {
        var screens = _screens!;
        try
        {
            if (online)
            {
                speech.Say("Connecting.");
                long deadline = Environment.TickCount64 + 8000;
                while (!link.Ready && Environment.TickCount64 < deadline)
                {
                    _lifetime.Token.ThrowIfCancellationRequested();
                    link.Pump(0);
                    Thread.Sleep(8);
                }
                if (!link.Ready) { screens.Dlg("Could not reach that server. Check the address and UDP port.", static () => { }); return; }
            }
            var profile = new SettingsStore();
            string profileName = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(realm)));
            string profileDir = Path.Combine(FilesRoot, "profiles", profileName);
            using var profileKey = new AndroidRecordProtection("profile-" + profileName, File.Exists(Path.Combine(profileDir, "settings.json")));
            if (!profile.Load(profileDir, profileKey))
                screens.Dlg("Saved sign-in could not be opened. The previous profile was kept.", audio.Pump);
            using var session = new GameSession(link, speech, audio, screens)
            {
                TurnStep = _settings.TurnDegrees, Sizing = _settings.Sizing, WeightUnits = _settings.Weight,
                BeaconsOn = _settings.PlayerBeacons, ChatChannel = _settings.ChatChannel,
            };
            session.ToggleKeyboardSounds = () => screens.TypingFeedback?.Toggle();
            session.AlternativeControls = () => WorldActions.Choose(screens, session.PumpOnce, () => session.InWorld, session.IsStaff);
            session.BeaconsChanged = on => { _settings.PlayerBeacons = on; _settings.Save(); };
            session.ChatChannelChanged = channel => { _settings.ChatChannel = channel; _settings.Save(); };
            Action pump = session.PumpOnce;
            var labels = new List<string> { "Sign in", "Create account" };
            if (profile.HasSavedSignIn) labels.Add("Continue as " + profile.LastAccount);
            int choice = screens.Choose(online ? "Online account" : "Offline account", labels, pump);
            if (choice < 0) return;
            if (choice == 2)
            {
                if (!session.AuthenticateSaved(profile.LastAccount, profile.SavedHash, profile.SavedSalt))
                {
                    screens.Dlg(session.AuthenticationFailure, pump);
                    return;
                }
            }
            else
            {
                var credentials = choice == 1 ? ClientAccountForms.Create(screens, speech, pump) :
                    ClientAccountForms.SignIn(screens, speech, pump, profile.LastAccount);
                if (credentials is null) return;
                if (!session.Authenticate(credentials, choice == 1))
                {
                    screens.Dlg(session.AuthenticationFailure, pump);
                    return;
                }
                profile.LastAccount = credentials.Name;
                profile.SavedSalt = session.AuthenticatedSalt;
                profile.SavedHash = session.AuthenticatedHash;
                profile.Save();
            }
            _playing = true;
            RunOnUiThread(ShowWorld);
            session.Run();
        }
        finally
        {
            link.Close();
            _playing = false;
            if (!_lifetime.IsCancellationRequested) RunOnUiThread(ShowHome);
        }
    }

    private void ApplySettings(SpeechOutput speech)
    {
        _mix.SetVolume(MixerCategory.Master, _settings.VolumeMaster);
        _mix.SetVolume(MixerCategory.Music, _settings.VolumeMusic);
        _mix.SetVolume(MixerCategory.Sfx, _settings.VolumeSfx);
        _mix.SetVolume(MixerCategory.Ambience, _settings.VolumeAmbience);
        _mix.SetVolume(MixerCategory.Ui, _settings.VolumeUi);
        _mix.SetVolume(MixerCategory.Speech, _settings.VolumeSpeech);
        if (_voice is not null) _voice.Volume = (float)Math.Pow(10, _mix.EffectiveDb(MixerCategory.Speech) / 20);
        speech.Verbosity = _settings.Verbosity;
    }

    private void Options(SpeechOutput speech, Action pump)
    {
        var form = new AudioForm(speech) { Title = "Settings" };
        var master = form.AddSlider("Master volume", -60, 0, _settings.VolumeMaster);
        var music = form.AddSlider("Music volume", -60, 0, _settings.VolumeMusic);
        var effects = form.AddSlider("Effects volume", -60, 0, _settings.VolumeSfx);
        var ambient = form.AddSlider("Ambience volume", -60, 0, _settings.VolumeAmbience);
        var voice = form.AddSlider("Speech volume", -60, 0, _settings.VolumeSpeech);
        var verbosity = form.AddList("Speech detail", ["Terse", "Normal", "Verbose"]);
        verbosity.SelectedIndex = (int)_settings.Verbosity;
        var angle = form.AddList("Turn angle", ["15 degrees", "45 degrees", "90 degrees"]);
        angle.SelectedIndex = _settings.TurnDegrees == 90 ? 2 : _settings.TurnDegrees == 15 ? 0 : 1;
        var save = form.AddButton("Save settings", isDefault: true);
        form.AddButton("Cancel", isCancel: true);
        _screens!.RunForm(form, pump);
        if (form.Pressed != save) return;
        _settings.VolumeMaster = master.Value; _settings.VolumeMusic = music.Value; _settings.VolumeSfx = effects.Value;
        _settings.VolumeAmbience = ambient.Value; _settings.VolumeSpeech = voice.Value;
        _settings.Verbosity = (Verbosity)verbosity.SelectedIndex;
        _settings.TurnDegrees = new[] { 15, 45, 90 }[angle.SelectedIndex];
        _settings.Save();
        ApplySettings(speech);
    }

    public override bool OnKeyDown(Keycode code, KeyEvent? e)
    {
        if (!_playing || _screens is not { ModalOpen: false } screens || e is null || code == Keycode.Back)
            return base.OnKeyDown(code, e);
        if (code == Keycode.F3 && !e.IsShiftPressed && !e.IsCtrlPressed && !e.IsAltPressed)
        {
            if (e.RepeatCount == 0 && !screens.TouchExploration) screens.RequestTypingToggle();
            return true;
        }
        var key = code switch
        {
            Keycode.DpadUp => GameKey.Up, Keycode.DpadDown => GameKey.Down, Keycode.DpadLeft => GameKey.Left,
            Keycode.DpadRight => GameKey.Right, Keycode.Enter or Keycode.DpadCenter => GameKey.Enter,
            Keycode.Space => GameKey.Space, Keycode.Escape => GameKey.Escape, Keycode.PageUp => GameKey.PageUp,
            Keycode.PageDown => GameKey.PageDown, Keycode.ForwardDel => GameKey.Delete,
            >= Keycode.A and <= Keycode.Z => (GameKey)((int)GameKey.A + code - Keycode.A),
            >= Keycode.F1 and <= Keycode.F12 => (GameKey)((int)GameKey.F1 + code - Keycode.F1),
            _ => GameKey.None
        };
        char typed = (char)e.UnicodeChar;
        if (key == GameKey.None && typed is not ('/' or '.' or '?')) return base.OnKeyDown(code, e);
        screens.Input(new(key, typed, e.IsShiftPressed, e.IsAltPressed, e.IsCtrlPressed));
        return true;
    }

    protected override void OnResume()
    {
        base.OnResume();
        _resumed = true;
        _focus?.Foreground(true);
        _screens?.RefreshAccessibility();
        _screens?.SetBackground(false);
    }

    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        // Some Android versions grant the request only after this initial
        // window callback. Do not abandon focus for an in-app dialog.
        if (_resumed && hasFocus) _focus?.Foreground(true);
    }

    protected override void OnPause()
    {
        _resumed = false;
        _screens?.SetBackground(true);
        _focus?.Foreground(false);
        base.OnPause();
    }

    protected override void OnDestroy()
    {
        _lifetime.Cancel();
        _screens?.Dispose();
        _focus?.Close();
        _voice?.Close();
        base.OnDestroy();
    }
}
