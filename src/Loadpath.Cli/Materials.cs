using System.Globalization;
using System.Text.RegularExpressions;
using Loadpath.Model;

namespace Loadpath.Cli;

/// <param name="Guessed">Whether its strength was made up because nothing says what it is.</param>
internal sealed record MaterialChoice(Material Material, MaterialKind Kind, bool Guessed);

/// <summary>Finds out what a member is made of from the name in the building file, which is all that most files have.</summary>
internal sealed partial class Materials(IReadOnlyList<ProjectMaterial> rules)
{
    private const double Mega = 1e6;
    private const double Giga = 1e9;

    /// <summary>
    /// Yield and tensile strength in MPa. American grades from their ASTM standards. European ones from table 3.1 of EN 1993-1-1
    /// for thicknesses up to 40 mm.
    /// </summary>
    private static readonly (string Grade, double Fy, double Fu)[] Grades =
    [
        ("A992", 345, 450), ("A572", 345, 450), ("A913", 345, 450), ("A500", 317, 400), ("A1085", 345, 450), ("A53", 240, 415), ("A36", 250, 400),
        ("S235", 235, 360), ("S275", 275, 430), ("S355", 355, 490), ("S450", 440, 550),
    ];

    private readonly Dictionary<string, MaterialChoice> known = [];

    public MaterialChoice Of(string? name)
    {
        string key = name?.Trim() ?? "";
        if (!known.TryGetValue(key, out MaterialChoice? choice))
        {
            known[key] = choice = Choose(key);
        }
        return choice;
    }

    private MaterialChoice Choose(string name)
    {
        string shown = name.Length == 0 ? "steel (assumed)" : name;
        ProjectMaterial? rule = rules.FirstOrDefault(r => name.Contains(r.Match, StringComparison.OrdinalIgnoreCase));
        MaterialKind kind = rule?.Kind ?? Kind(name);
        (double e, double nu, double density) = kind switch
        {
            MaterialKind.Concrete => (28, 0.2, 2400.0),
            MaterialKind.Timber => (11, 7.0, 500),
            MaterialKind.Other => (70, 0.33, 2700),
            _ => (200, 200 / 77.2 / 2 - 1, 7850), // G = 77.2 GPa, as in AISC 360
        };
        e = (rule?.StiffnessGPa ?? e) * Giga;
        (double fy, double fu, bool guessed) = (0.0, 0.0, false);
        if (kind == MaterialKind.Steel)
        {
            (fy, fu, guessed) = rule?.FyMPa is double given ? (given, rule.FuMPa ?? 0, false) : Strength(name);
            fu = rule?.FuMPa ?? fu;
        }
        return new(new Material(shown, e, e / (2 * (1 + nu)), rule?.DensityKgPerM3 ?? density, fy * Mega, fu * Mega), kind, guessed);
    }

    private static MaterialKind Kind(string name) =>
        Concrete().IsMatch(name) ? MaterialKind.Concrete
        : Timber().IsMatch(name) ? MaterialKind.Timber
        : Aluminium().IsMatch(name) ? MaterialKind.Other
        : MaterialKind.Steel;

    private static (double Fy, double Fu, bool Guessed) Strength(string name)
    {
        foreach ((string grade, double fy, double fu) in Grades)
        {
            if (Regex.IsMatch(name, $"(?<![A-Z0-9]){grade}(?![0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                return (fy, fu, false);
            }
        }
        if (Stated().Match(name) is { Success: true } match)
        {
            double fy = double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            return (fy, fy switch { 345 => 450, 250 => 400, _ => 0 }, false);
        }
        return (235, 360, true);
    }

    [GeneratedRegex("concrete|beton|béton|hormig|\\bC\\d\\d/\\d\\d\\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Concrete();

    [GeneratedRegex("wood|timber|lumber|holz|glulam|\\bGL\\d\\d|\\bLVL\\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Timber();

    [GeneratedRegex("alumin", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Aluminium();

    /// <summary>"Metal - Steel - 345 MPa" and the like.</summary>
    [GeneratedRegex("(?<![0-9.])([1-9][0-9]{2})\\s*(?:MPa|N/mm)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Stated();
}
