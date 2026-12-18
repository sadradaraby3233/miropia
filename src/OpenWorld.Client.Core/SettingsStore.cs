using System.Text.Json;
using OpenWorld.Engine.Audio;
using OpenWorld.Engine.World;
using OpenWorld.Engine.Security;
using OpenWorld.Engine.Storage;

namespace OpenWorld.Client;

/// <summary>
/// Player preferences, per machine (never per character — characters
/// live on the server). Phase 5 cut-over:
///  - written ONLY as AES-256-GCM (SecureStore) over JSON;
///  - a legacy key=value file (settings-legacy.txt, the shape a player
///    could export from the old settings screen) is imported once and
///    renamed .migrated — the old store is never written again;
///  - a settings file that exists but does not open (wrong key) is
///    reported via KeyMismatch instead of being silently treated as a
///    first run and overwritten — that was the old "it forgot my
///    account" bug shape.
///
/// The encryption key comes from OPENWORLD_DATA_KEY when set; otherwise
/// a random per-machine key is generated into settings.key beside the
/// settings. That file is obfuscation-grade protection (anyone with
/// the folder has both halves) and is documented as such; the genuinely
/// sensitive thing stored here is only a password *hash* + salt for the
/// saved sign-in, never a password — a leak costs the game account's
/// sign-in shortcut, not a reusable password.
/// </summary>
public sealed class SettingsStore
{
    public int TurnDegrees = 45;
    public bool TurnWhileWalking;
    public bool ConfirmOnExit = true;
    public bool AutomaticUpdates;
    public bool UseScreenReader = true;
    public Verbosity Verbosity = Verbosity.Normal;
    public string LastAccount = "";
    public string SavedHash = "", SavedSalt = "";
    public bool PlayerBeacons;
    public string ChatChannel = "english";
    public bool MenuWrap = true, MenuFirstLetterNav = true, MenuRepeatBoundary;
    public double VolumeMaster, VolumeSpeech, VolumeSfx, VolumeAmbience = -10, VolumeMusic = -15, VolumeUi;
    public bool Hrtf = true;
    public bool EchoCharacters = true;
    public bool KeyboardSounds = true;
    public SizingMetric Sizing = SizingMetric.Metres;
    public WeightMetric Weight = WeightMetric.Kilograms;
    public string ServerAddress = "127.0.0.1";

    public bool HasSavedSignIn => LastAccount.Length > 0 && SavedHash.Length > 0 && SavedSalt.Length > 0;
    public void ForgetSignIn() { SavedHash = ""; SavedSalt = ""; }
    public bool KeyMismatch { get; private set; }
    public bool ImportedLegacy { get; private set; }

    private string _path = "";
    private IRecordProtection? _records;

    private string KeyFor(string dir)
    {
        string env = Environment.GetEnvironmentVariable("OPENWORLD_DATA_KEY") ?? "";
        if (env.Length > 0) return env;
        string keyPath = Path.Combine(dir, "settings.key");
        if (File.Exists(keyPath)) return File.ReadAllText(keyPath).Trim();
        string generated = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        File.WriteAllText(keyPath, generated);
        return generated;
    }

    public bool Load(string dir, IRecordProtection? protection = null)
    {
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, "settings.json");
        _records = protection ?? new PassphraseRecordProtection(KeyFor(dir));
        if (File.Exists(_path))
        {
            string plain = _records.Decode(File.ReadAllText(_path).Trim());
            if (plain.Length == 0) { KeyMismatch = true; return false; }
            try { Apply(JsonDocument.Parse(plain).RootElement); } catch (Exception) { KeyMismatch = true; return false; }
            return true;
        }
        string legacy = Path.Combine(dir, "settings-legacy.txt");
        if (File.Exists(legacy))
        {
            ImportLegacy(legacy);
            if (!Save()) return false; // leave the original import source available on a failed write
            ImportedLegacy = true;
            try { File.Move(legacy, legacy + ".migrated", overwrite: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return true;
        }
        return true; // first run: defaults
    }

    private void ImportLegacy(string path)
    {
        foreach (string line in File.ReadAllLines(path))
        {
            string[] kv = line.Split('=', 2);
            if (kv.Length != 2) continue;
            string k = kv[0].Trim(), v = kv[1].Trim();
            switch (k)
            {
                case "turn_degrees": if (int.TryParse(v, out int td)) TurnDegrees = td; break;
                case "turn_while_walking": TurnWhileWalking = v == "true"; break;
                case "confirm_on_exit": ConfirmOnExit = v == "true"; break;
                case "use_screen_reader": UseScreenReader = v == "true"; break;
                case "last_account": LastAccount = v; break;
                case "saved_hash": SavedHash = v; break;
                case "saved_salt": SavedSalt = v; break;
                case "chat_channel": ChatChannel = v; break;
                case "menu_wrap": MenuWrap = v == "true"; break;
                case "menu_first_letter_nav": MenuFirstLetterNav = v == "true"; break;
                case "volume_music": if (double.TryParse(v, System.Globalization.CultureInfo.InvariantCulture, out double vm)) VolumeMusic = vm; break;
                case "volume_sfx": if (double.TryParse(v, System.Globalization.CultureInfo.InvariantCulture, out double vs)) VolumeSfx = vs; break;
                case "hrtf": Hrtf = v == "true"; break;
                case "sizing_metric": if (int.TryParse(v, out int sm)) Sizing = (SizingMetric)sm; break;
                case "weight_metric": if (int.TryParse(v, out int wm)) Weight = (WeightMetric)wm; break;
            }
        }
    }

    private void Apply(JsonElement r)
    {
        TurnDegrees = Get(r, "turnDegrees", TurnDegrees);
        TurnWhileWalking = Get(r, "turnWhileWalking", TurnWhileWalking);
        ConfirmOnExit = Get(r, "confirmOnExit", ConfirmOnExit);
        AutomaticUpdates = Get(r, "automaticUpdates", AutomaticUpdates);
        UseScreenReader = Get(r, "useScreenReader", UseScreenReader);
        if (r.TryGetProperty("verbosity", out JsonElement vb) && vb.TryGetInt32(out int vi)) Verbosity = (Verbosity)vi;
        LastAccount = Get(r, "lastAccount", LastAccount);
        SavedHash = Get(r, "savedHash", SavedHash);
        SavedSalt = Get(r, "savedSalt", SavedSalt);
        PlayerBeacons = Get(r, "playerBeacons", PlayerBeacons);
        ChatChannel = Get(r, "chatChannel", ChatChannel);
        MenuWrap = Get(r, "menuWrap", MenuWrap);
        MenuFirstLetterNav = Get(r, "menuFirstLetterNav", MenuFirstLetterNav);
        MenuRepeatBoundary = Get(r, "menuRepeatBoundary", MenuRepeatBoundary);
        VolumeMaster = Get(r, "volumeMaster", VolumeMaster);
        VolumeMusic = Get(r, "volumeMusic", VolumeMusic);
        VolumeSfx = Get(r, "volumeSfx", VolumeSfx);
        VolumeAmbience = Get(r, "volumeAmbience", VolumeAmbience);
        VolumeUi = Get(r, "volumeUi", VolumeUi);
        Hrtf = Get(r, "hrtf", Hrtf);
        EchoCharacters = Get(r, "echoCharacters", EchoCharacters);
        KeyboardSounds = Get(r, "keyboardSounds", KeyboardSounds);
        if (r.TryGetProperty("sizing", out JsonElement sz) && sz.TryGetInt32(out int szi)) Sizing = (SizingMetric)szi;
        if (r.TryGetProperty("weight", out JsonElement wt) && wt.TryGetInt32(out int wti)) Weight = (WeightMetric)wti;
        ServerAddress = Get(r, "serverAddress", ServerAddress);
    }

    private static int Get(JsonElement r, string n, int d) => r.TryGetProperty(n, out JsonElement v) && v.TryGetInt32(out int i) ? i : d;
    private static bool Get(JsonElement r, string n, bool d) => r.TryGetProperty(n, out JsonElement v) && (v.ValueKind is JsonValueKind.True or JsonValueKind.False) ? v.GetBoolean() : d;
    private static double Get(JsonElement r, string n, double d) => r.TryGetProperty(n, out JsonElement v) && v.TryGetDouble(out double x) ? x : d;
    private static string Get(JsonElement r, string n, string d) => r.TryGetProperty(n, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? d : d;

    public bool Save()
    {
        if (_path.Length == 0 || _records is null || KeyMismatch) return false;
        string json = JsonSerializer.Serialize(new
        {
            turnDegrees = TurnDegrees, turnWhileWalking = TurnWhileWalking, confirmOnExit = ConfirmOnExit, automaticUpdates = AutomaticUpdates,
            useScreenReader = UseScreenReader, verbosity = (int)Verbosity, lastAccount = LastAccount,
            savedHash = SavedHash, savedSalt = SavedSalt, playerBeacons = PlayerBeacons, chatChannel = ChatChannel,
            menuWrap = MenuWrap, menuFirstLetterNav = MenuFirstLetterNav, menuRepeatBoundary = MenuRepeatBoundary,
            volumeMaster = VolumeMaster, volumeMusic = VolumeMusic, volumeSfx = VolumeSfx,
            volumeAmbience = VolumeAmbience, volumeUi = VolumeUi, hrtf = Hrtf,
            echoCharacters = EchoCharacters, keyboardSounds = KeyboardSounds, serverAddress = ServerAddress, sizing = (int)Sizing, weight = (int)Weight
        });
        string blob;
        try { blob = _records.Encode(json); }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or PlatformNotSupportedException)
        { return false; }
        if (blob.Length == 0) return false;
        return AtomicTextFile.TryWrite(_path, blob);
    }
}
