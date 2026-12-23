using System.Globalization;

namespace Loadpath.Steel;

/// <summary>What a number in a calculation measures. Values are always held in the SI unit named here.</summary>
public enum Unit
{
    None,
    Metre,
    SquareMetre,
    CubicMetre,
    Metre4,
    Metre6,
    Newton,
    NewtonMetre,
    Pascal,
}

public static class Units
{
    /// <summary>The unit people read this quantity in, and how many of it make one SI unit.</summary>
    public static (string Name, double PerSi) Display(this Unit unit) => unit switch
    {
        Unit.Metre => ("mm", 1e3),
        Unit.SquareMetre => ("mm²", 1e6),
        Unit.CubicMetre => ("cm³", 1e6),
        Unit.Metre4 => ("cm⁴", 1e8),
        Unit.Metre6 => ("cm⁶", 1e12),
        Unit.Newton => ("kN", 1e-3),
        Unit.NewtonMetre => ("kN·m", 1e-3),
        Unit.Pascal => ("MPa", 1e-6),
        _ => ("", 1),
    };

    /// <summary>A value given in SI, written to four figures in its display unit.</summary>
    public static string Format(this Unit unit, double value)
    {
        (string name, double perSi) = unit.Display();
        double shown = value * perSi;
        string number = shown.ToString(Math.Abs(shown) >= 1000 ? "F0" : "G4", CultureInfo.InvariantCulture);
        return name.Length == 0 ? number : $"{number} {name}";
    }
}
