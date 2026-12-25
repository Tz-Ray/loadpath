using System.Globalization;
using System.Text.RegularExpressions;
using Loadpath.Model;

namespace Loadpath.Cli;

/// <param name="Guess">What its strength was taken from because its name leaves that open; null if it does not.</param>
internal sealed record MaterialChoice(Material Material, MaterialKind Kind, string? Guess)
{
    public bool Guessed => Guess is not null;
}

/// <summary>Finds out what a member is made of from the name in the building file, which is all that most files have.</summary>
internal sealed partial class Materials(IReadOnlyList<ProjectMaterial> rules)
{
    private const double Mega = 1e6;
    private const double Giga = 1e9;

    /// <summary>
    /// Names that say it all, with yield and tensile strength in MPa. American grades from their ASTM standards. European ones from
    /// table 3.1 of EN 1993-1-1 for thicknesses up to 40 mm.
    /// </summary>
    private static readonly (string Name, double Fy, double Fu)[] Single =
    [
        ("A992", 345, 450), ("A1085", 345, 450), ("A36", 250, 400),
        ("S235", 235, 360), ("S275", 275, 430), ("S355", 355, 490), ("S450", 440, 550),
    ];

    /// <summary>
    /// Standards that have grades, by the name of the grade: a yield strength in ksi, which files also give in MPa, or a letter. A500
    /// has two rows for grades whose round tubes are weaker than the others. Its edition of 2021 made some of them stronger, but
    /// no file says which edition it means, so these are the older and lower values, which AISC 360-16 refers to.
    /// </summary>
    private static readonly (string Standard, string Grade, Form Form, double Fy, double Fu)[] Graded =
    [
        ("A572", "42", Form.Any, 290, 415), ("A572", "50", Form.Any, 345, 450), ("A572", "55", Form.Any, 380, 485), ("A572", "60", Form.Any, 415, 520),
        ("A572", "65", Form.Any, 450, 550),
        ("A913", "50", Form.Any, 345, 450), ("A913", "60", Form.Any, 415, 520), ("A913", "65", Form.Any, 450, 550), ("A913", "70", Form.Any, 485, 620),
        ("A500", "A", Form.Round, 230, 310), ("A500", "A", Form.Box, 270, 310), ("A500", "B", Form.Round, 290, 400), ("A500", "B", Form.Box, 315, 400),
        ("A500", "C", Form.Round, 315, 425), ("A500", "C", Form.Box, 345, 425), ("A500", "D", Form.Any, 250, 400),
        ("A53", "A", Form.Any, 205, 330), ("A53", "B", Form.Any, 240, 415),
    ];

    private readonly Dictionary<(string, Form), MaterialChoice> known = [];

    /// <summary>What the strength of a tube depends on. For a member it is <see cref="Any"/> if it is neither.</summary>
    private enum Form
    {
        Any,
        Round,
        Box,
    }

    /// <param name="shape">Of the member: round tubes of some grades are weaker than square ones.</param>
    public MaterialChoice Of(string? name, SectionShape shape)
    {
        (string Name, Form Form) key = (name?.Trim() ?? "", shape switch { PipeShape => Form.Round, BoxShape => Form.Box, _ => Form.Any });
        if (!known.TryGetValue(key, out MaterialChoice? choice))
        {
            known[key] = choice = Choose(key.Name, key.Form);
        }
        return choice;
    }

    private MaterialChoice Choose(string name, Form form)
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
        (double fy, double fu, string? guess) = (0.0, 0.0, null);
        if (kind == MaterialKind.Steel)
        {
            (fy, fu, guess) = rule?.FyMPa is double given ? (given, rule.FuMPa ?? 0, null) : Strength(name, form);
            fu = rule?.FuMPa ?? fu;
        }
        return new(new Material(shown, e, e / (2 * (1 + nu)), rule?.DensityKgPerM3 ?? density, fy * Mega, fu * Mega), kind, guess);
    }

    private static MaterialKind Kind(string name) =>
        Concrete().IsMatch(name) ? MaterialKind.Concrete
        : Timber().IsMatch(name) ? MaterialKind.Timber
        : Aluminium().IsMatch(name) ? MaterialKind.Other
        : MaterialKind.Steel;

    private static (double Fy, double Fu, string? Guess) Strength(string name, Form form)
    {
        foreach ((string only, double fy, double fu) in Single)
        {
            if (After(only) is not null)
            {
                return (fy, fu, null);
            }
        }
        foreach (string standard in Graded.Select(g => g.Standard).Distinct())
        {
            if (After(standard) is string rest)
            {
                return Within(standard, rest);
            }
        }
        // Where a name gives the tensile strength as well, the lower one is where it yields.
        double[] stated = [.. Stated().Matches(name).Select(m => double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).Distinct().Order()];
        if (stated is [double lowest, .. double[] others])
        {
            return (lowest, lowest switch { 345 => 450, 250 => 400, _ => 0 }, others.Length == 0 ? null : "steel of the lowest strength it names");
        }
        return (235, 360, "S235, the weakest common grade");

        // What follows a name in the text, or null if it is not there.
        string? After(string wanted) =>
            Regex.Match(name, $"(?<![A-Z0-9]){wanted}(?![0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) is { Success: true } found
                ? name[(found.Index + found.Length)..] : null;

        (double, double, string?) Within(string standard, string rest)
        {
            var all = Graded.Where(g => g.Standard == standard && (form == Form.Any || g.Form == Form.Any || g.Form == form)).ToArray();
            // "Gr. 50" anywhere is surer than a bare 50, which may be something else.
            string[] said = [.. Marked().Matches(name).SelectMany(m => m.Groups.Values.Skip(1)).Where(g => g.Success).Select(g => g.Value)];
            if (said.Length == 0)
            {
                said = [.. Bare().Matches(rest).Select(m => m.Value)];
            }
            var meant = all.Where(g => said.Any(s => s.Equals(g.Grade, StringComparison.OrdinalIgnoreCase) || s == g.Fy.ToString(CultureInfo.InvariantCulture))).ToArray();
            string shape = form == Form.Any && meant.Any(g => g.Form != Form.Any) ? "for the weaker shape of tube" : "";
            if (meant.Select(g => g.Grade).Distinct().Count() == 1 && shape.Length == 0)
            {
                return (meant[0].Fy, meant[0].Fu, null);
            }
            var possible = meant.Length > 0 ? meant : all;
            string which = meant.Length == 0 ? $"the weakest grade of {standard}" : $"grade {string.Join(" or ", meant.Select(g => g.Grade).Distinct())} of {standard}";
            return (possible.Min(g => g.Fy), possible.Min(g => g.Fu), $"{which} {shape}".TrimEnd());
        }
    }

    /// <summary>"Gr. 50", "Grade B" or "GR B/C". Longer words and numbers are not grades.</summary>
    [GeneratedRegex("(?<![A-Z])GR(?:ADE)?[\\s.:_-]*([A-D]|[0-9]{2,3})(?![A-Z0-9])(?:\\s*[/&,]\\s*([A-D]|[0-9]{2,3})(?![A-Z0-9]))?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Marked();

    /// <summary>A letter or a number by itself, as in "A572-50" or "A500 B".</summary>
    [GeneratedRegex("(?<![A-Z0-9.])(?:[A-D]|[0-9]{2,3})(?![A-Z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Bare();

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
