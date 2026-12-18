namespace OpenWorld.AndroidApp;

internal enum MenuGesture { Previous, Next, First, Last, Repeat, Select, Louder, Quieter, Back, ToggleKeyboardSound, EquipLeft, EquipRight }

internal static class MenuGestureMapping
{
    internal static MenuGesture Horizontal(bool inventory, bool left) =>
        inventory ? (left ? MenuGesture.EquipLeft : MenuGesture.EquipRight) : (left ? MenuGesture.First : MenuGesture.Last);
    internal static MenuGesture PairVertical(bool inventory, bool up) =>
        inventory ? (up ? MenuGesture.First : MenuGesture.Last) : (up ? MenuGesture.Louder : MenuGesture.Quieter);
    internal static MenuGesture DoubleTap(bool inventory) => inventory ? MenuGesture.Back : MenuGesture.Select;
}
