namespace OpenWorld.Engine.World;

public enum SizingMetric { Metres = 0, Centimetres = 1, Feet = 2, CoordinateUnits = 3 }
public enum WeightMetric { Kilograms = 0, Pounds = 1 }

/// <summary>
/// Saying how big, how far and how heavy — in whatever the player
/// asked for. THE WORLD IS ALWAYS UNITS AND KILOGRAMS; this is only
/// how a number is spoken, and the conversion happens at the moment of
/// speaking and nowhere earlier. A preference that reached back into
/// the world model would be a second coordinate system only some
/// players have; here the model has one answer and the sentence has
/// several. (Design provenance: MIGRATION.md.)
/// </summary>
public static class Measure
{
    public const double InchesPerUnit = 19.685039; // 50 cm
    public const double PoundsPerKg = 2.2046226;

    public static readonly string[] SizingNames = { "Metres", "Centimetres", "Feet and inches", "Coordinate units" };
    public static readonly string[] WeightNames = { "Kilograms", "Pounds" };

    /// <summary>"3" not "3.0", "1.5" not "1.5000" — and small values
    /// keep a second place, because 0.02 kg to one place is "0
    /// kilograms", which is not imprecise but wrong.</summary>
    public static string TrimNumber(double v)
    {
        double magnitude = Math.Abs(v);
        double scale = magnitude < 1.0 ? 100.0 : 10.0;
        double scaled = Math.Floor(v * scale + 0.5);
        long whole = (long)(scaled / scale);
        long rest = (long)scaled - whole * (long)scale;
        if (rest < 0) rest = -rest;
        if (rest == 0) return whole.ToString();
        if (scale > 10.0 && rest < 10) return whole + ".0" + rest;
        if (scale > 10.0 && rest % 10 == 0) return whole + "." + (rest / 10);
        return whole + "." + rest;
    }

    private static string Plural(string value, string one, string many) =>
        value + " " + (value == "1" ? one : many);

    /// <summary>How far or how big, from whole world units.</summary>
    public static string SaySize(int units, SizingMetric metric)
    {
        switch (metric)
        {
            case SizingMetric.CoordinateUnits:
                return Plural(units.ToString(), "unit", "units");
            case SizingMetric.Centimetres:
                return Plural((units * 50).ToString(), "centimetre", "centimetres");
            case SizingMetric.Feet:
            {
                int total = (int)Math.Floor(Math.Abs(units) * InchesPerUnit + 0.5);
                int feet = total / 12, inches = total - feet * 12;
                string sign = units < 0 ? "minus " : "";
                if (feet == 0) return sign + Plural(inches.ToString(), "inch", "inches");
                if (inches == 0) return sign + Plural(feet.ToString(), "foot", "feet");
                return sign + Plural(feet.ToString(), "foot", "feet") + " " + Plural(inches.ToString(), "inch", "inches");
            }
            default:
                return Plural(TrimNumber(units * 0.5), "metre", "metres");
        }
    }

    public static string SayDistance(int units, SizingMetric metric) => SaySize(units, metric) + " away";

    /// <summary>Kilograms in, always; pounds exist only in this sentence.</summary>
    public static string SayWeight(double kg, WeightMetric metric) =>
        metric == WeightMetric.Pounds
            ? Plural(TrimNumber(kg * PoundsPerKg), "pound", "pounds")
            : Plural(TrimNumber(kg), "kilogram", "kilograms");
}
