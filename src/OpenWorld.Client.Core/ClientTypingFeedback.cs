using OpenWorld.Engine.Audio;
using OpenWorld.Engine.Forms;
using OpenWorld.Engine.Input;

namespace OpenWorld.Client;

/// <summary>One sound policy and one persisted F3 preference for all hosts.</summary>
public sealed class ClientTypingFeedback(WorldAudio audio, SpeechOutput speech, SettingsStore settings)
{
    public const string Strikes = "ui/keyboard/letter";
    public void Toggle()
    {
        settings.KeyboardSounds = !settings.KeyboardSounds;
        bool saved = settings.Save();
        speech.Say($"Keyboard sounds {(settings.KeyboardSounds ? "on" : "off")}." +
            (saved ? "" : " This change could not be saved."));
    }

    public void Strike(TouchKeyAction action)
    {
        if (!settings.KeyboardSounds || action == TouchKeyAction.ToggleSound) return;
        string logical = action switch
        {
            TouchKeyAction.Space => "ui/keyboard/space",
            TouchKeyAction.Enter => "ui/keyboard/enter",
            TouchKeyAction.Delete => "ui/keyboard/backspace",
            _ => Strikes
        };
        audio.PlayUi(logical, -9);
    }

    public void Physical(GameKey key, char typed, bool alt, bool control)
    {
        if (alt || control) return;
        if (key is GameKey.Space or GameKey.Enter or GameKey.Backspace or GameKey.Delete || (typed >= ' ' && !char.IsControl(typed)))
            Strike(key switch
            {
                GameKey.Space => TouchKeyAction.Space,
                GameKey.Enter => TouchKeyAction.Enter,
                GameKey.Backspace or GameKey.Delete => TouchKeyAction.Delete,
                _ => TouchKeyAction.Character
            });
    }
}
