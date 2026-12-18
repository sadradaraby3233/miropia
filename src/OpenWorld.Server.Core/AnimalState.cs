namespace OpenWorld.Server;

public enum AnimalSpecies { Dog, Deer, Rabbit, Boar }

/// <summary>Live world state, not an entry in a player's account or hospital bill.</summary>
public sealed class AnimalState(AnimalSpecies species, int x, int y, double hunger, double thirst)
{
    public AnimalSpecies Species { get; } = species;
    public int HomeX { get; } = x;
    public int HomeY { get; } = y;
    public double Hunger { get; internal set; } = Math.Clamp(hunger, 0, 100);
    public double Thirst { get; internal set; } = Math.Clamp(thirst, 0, 100);
    public int Health { get; internal set; } = 100;
    public string Activity { get; internal set; } = "roaming";
    public bool CanDefend => Species is AnimalSpecies.Dog or AnimalSpecies.Boar;
    public ulong? AngryAt { get; internal set; }
    public ulong? CalledBy { get; internal set; }
    internal long UpsetUntil, CallUntil, NextDefendTick, NextMoveTick, NextNeedTick, RecoverAt, DrinkUntil;
    internal int DefensesLeft, PatrolIndex;
    internal long NextWaterSearch;
    internal (int X, int Y)? WaterTarget;
    internal (int X, int Y)? RetreatTarget;
    internal double Height => Species switch { AnimalSpecies.Rabbit => 0.32, AnimalSpecies.Dog => 0.65, AnimalSpecies.Boar => 0.85, _ => 1.3 };
    internal double Radius => Species == AnimalSpecies.Rabbit ? 0.13 : 0.22;
    internal double ThirstPerSecond => Species switch { AnimalSpecies.Dog => 0.85, AnimalSpecies.Boar => 0.72, AnimalSpecies.Deer => 0.62, _ => 0.55 };
    internal int WalkTicks => Species switch { AnimalSpecies.Rabbit => 13, AnimalSpecies.Deer => 14, AnimalSpecies.Dog => 15, _ => 20 };
    internal int DefenseDamage => Species == AnimalSpecies.Boar ? 70 : 40;
}
