using OpenWorld.Engine.Forms;
using OpenWorld.Engine.Input;

namespace OpenWorld.Client;

public sealed record Credentials(string Name, string Password, string Email, int BirthYear, int BirthMonth, int BirthDay);

public enum WorldControl { None, TouchForward, TouchBack, StepLeft, StepRight, TurnLeft, TurnRight, TouchJump, DuckStart, DuckEnd, CheckFacing }

public readonly record struct ClientInput(GameKey Key, char Typed = '\0', bool Shift = false, bool Alt = false, bool Control = false, bool OpenActions = false, bool ToggleKeyboardSounds = false, WorldControl WorldControl = WorldControl.None);

/// <summary>Input and screens presented on the session thread. Hosts with a UI
/// thread must marshal controls there and return their results here. Keep pumping
/// during every wait so forms don't stall the game or expire network state.</summary>
public enum InventoryHand { Left, Right }

public interface IClientPresentation
{
    bool PumpingScreen { get; }
    bool UsesNativeChoices => false;
    bool UsesWindowsWorldControls => false;
    bool UsesInventoryGestures => false;
    void BrowseInventory(Func<IReadOnlyList<string>> labels, Action<int, InventoryHand> equip, Action pump, Func<bool> keepOpen) { }
    bool TryRead(out ClientInput input);
    bool ReleaseInterruptedDuck() => false;
    void RunForm(AudioForm form, Action pump);
    void Dlg(string message, Action pump, string sound = "");
    string AskText(string title, string prompt, Action pump, string preset = "");
    int Choose(string title, List<string> labels, Action pump, int initialIndex = 0, Func<bool>? keepOpen = null);
    void PreviewChoices(string title, List<string> labels, Action pump, Func<int, bool> preview, Action stop, Func<bool>? keepOpen);
}
