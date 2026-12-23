using Loadpath.Model;

namespace Loadpath.Ifc;

/// <summary>Reads the length and angle unit of the project.</summary>
internal static class Units
{
    private static readonly Dictionary<string, double> Prefixes = new()
    {
        ["EXA"] = 1e18,
        ["PETA"] = 1e15,
        ["TERA"] = 1e12,
        ["GIGA"] = 1e9,
        ["MEGA"] = 1e6,
        ["KILO"] = 1e3,
        ["HECTO"] = 1e2,
        ["DECA"] = 1e1,
        ["DECI"] =
            1e-1,
        ["CENTI"] = 1e-2,
        ["MILLI"] = 1e-3,
        ["MICRO"] = 1e-6,
        ["NANO"] = 1e-9,
        ["PICO"] = 1e-12,
        ["FEMTO"] = 1e-15,
        ["ATTO"] = 1e-18,
    };

    public static void Read(IfcData data)
    {
        IEnumerable<StepRecord> assigned = data.File.Records.Values
            .Where(record => record.Type == "IFCPROJECT")
            .Select(project => data.Follow(project[8]))
            .OfType<StepRecord>()
            .Take(1);
        List<StepRecord> units =
            [.. assigned.SelectMany(assignment => assignment[0].Items).Select(data.Follow).OfType<StepRecord>()];
        data.LengthUnit = Find(data, units, "LENGTHUNIT", "lengths are taken as metres");
        data.AngleUnit = Find(data, units, "PLANEANGLEUNIT", "angles are taken as radians");
    }

    private static double Find(IfcData data, List<StepRecord> units, string kind, string assumption)
    {
        double? size =
            units.Where(unit => unit[1].Enumeration == kind).Select(unit => Size(data, unit)).FirstOrDefault(s => s is not null);
        if (size is null)
        {
            bool matters = kind == "LENGTHUNIT";
            Severity severity = matters ? Severity.Warning : Severity.Note;
            data.Remarks.Add(new Remark(severity, "unit-missing", $"the project has no usable {kind}; {assumption}"));
        }

        return size ?? 1;
    }

    /// <summary>A unit in metres or radians, or null. A unit such as the foot is a number times another unit.</summary>
    private static double? Size(IfcData data, StepRecord? unit)
    {
        double factor = 1;
        for (int step = 0; step < IfcData.MaxDepth && unit is not null; step++)
        {
            if (unit.Type == "IFCSIUNIT")
            {
                string? prefix = unit[2].Enumeration;
                double size = factor * (prefix is null ? 1 : Prefixes.GetValueOrDefault(prefix, double.NaN));
                return size is > 1e-12 and < 1e12 ? size : null;
            }

            if (unit.Type is not ("IFCCONVERSIONBASEDUNIT" or "IFCCONVERSIONBASEDUNITWITHOFFSET")
                || data.Follow(unit[3]) is not StepRecord measure)
            {
                return null;
            }

            factor *= measure[0].Number ?? double.NaN;
            unit = data.Follow(measure[1]);
        }

        return null;
    }
}
