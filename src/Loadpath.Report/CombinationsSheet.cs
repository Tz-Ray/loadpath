using Loadpath.Model;
using Loadpath.Report.Xlsx;

namespace Loadpath.Report;

/// <summary>The load cases side by side with their sums, and below them the combinations with their factors and sums.</summary>
internal sealed class CombinationsSheet(AnalysisModel model, LoadsSheet loads)
{
    public const string Name = "Combinations";

    private const int HeadingRow = 4;
    private const int FirstTotal = HeadingRow + 1;
    private const int OwnWeight = FirstTotal + 3;
    private const int LoadCount = OwnWeight + 1;
    private const int FirstCombination = LoadCount + 3;
    private const int FirstSum = 2;
    private const int FirstCase = FirstSum + 3;

    private static readonly string[] Axes = ["X", "Y", "Z"];

    private readonly Dictionary<string, int> _cases = model.Cases.Select((c, i) => (c.Name, i)).ToDictionary(c => c.Name, c => c.i);
    private readonly Dictionary<string, int> _combinations = model.Combinations.Select((c, i) => (c.Name, i)).ToDictionary(c => c.Name, c => c.i);

    /// <summary>The cell with one component of everything that acts in a load case.</summary>
    public string CaseTotal(string name, int axis) => Address.On(Name, Address.Cell(FirstCase + _cases[name], FirstTotal + axis));

    public string CombinationTotal(string name, int axis) =>
        Address.On(Name, Address.Cell(FirstSum + axis, FirstCombination + _combinations[name]));

    /// <summary>Everything that acts in a combination, in kilonewtons.</summary>
    public Vec3 Total(string name) => model.Combinations[_combinations[name]].Factors
        .OrderBy(factor => _cases[factor.Key])
        .Aggregate(Vec3.Zero, (sum, factor) => sum + factor.Value * loads.Total(factor.Key));

    public void Write(WorkbookWriter workbook, ReportOptions options, string footer)
    {
        int longest = model.Combinations.Select(c => c.Name.Length).DefaultIfEmpty(0).Max();
        double[] widths = [Math.Clamp(longest + 3, 30, 60), 12, 12, 12, .. model.Cases.Select(c => Math.Clamp(c.Name.Length + 3, 12, 24))];
        var sheetOptions = new SheetOptions(Name, widths) { FrozenRows = HeadingRow, FrozenColumns = 1, Paper = options.Paper, Footer = footer };
        workbook.Sheet(sheetOptions, Write);
    }

    private void Write(SheetWriter sheet)
    {
        sheet.WriteTitle(Name, "Each combination is the sum of the load cases times the factors in its row. The sums are those of all forces, in global axes.");
        sheet.GoTo(HeadingRow);
        sheet.Write(1, "", Look.ColumnHeading);
        for (int axis = 0; axis < 3; axis++)
        {
            sheet.Write(FirstSum + axis, $"Sum {Axes[axis]}, kN", Look.HeadingFor(Look.Force));
        }

        for (int i = 0; i < model.Cases.Count; i++)
        {
            sheet.Write(FirstCase + i, model.Cases[i].Name, Look.HeadingFor(Look.Force));
        }

        Vec3[] totals = [.. model.Cases.Select(c => loads.Total(c.Name))];
        for (int axis = 0; axis < 3; axis++)
        {
            sheet.GoTo(FirstTotal + axis);
            sheet.Write(1, $"Sum of the load case, {Axes[axis]}, kN", Look.Text);
            for (int i = 0; i < model.Cases.Count; i++)
            {
                double total = Component(totals[i], axis);
                if (loads.TotalFormula(model.Cases[i].Name, axis) is string formula)
                {
                    sheet.Formula(FirstCase + i, formula, total, Look.Force);
                }
                else
                {
                    sheet.Write(FirstCase + i, total, Look.Force);
                }
            }
        }

        sheet.GoTo(OwnWeight);
        sheet.Write(1, "Own weight of members, times", Look.Text);
        for (int i = 0; i < model.Cases.Count; i++)
        {
            sheet.WriteOptional(FirstCase + i, model.Cases[i].SelfWeight == 0 ? null : model.Cases[i].SelfWeight, Look.Factor);
        }

        sheet.GoTo(LoadCount);
        sheet.Write(1, "Entries in the Loads sheet", Look.Text);
        for (int i = 0; i < model.Cases.Count; i++)
        {
            sheet.Write(FirstCase + i, loads.Count(model.Cases[i].Name), Look.Whole);
        }

        sheet.GoTo(FirstCombination - 1);
        sheet.Write(1, model.Combinations.Count > 0 ? "Combinations and their factors" : "There are no combinations.", Look.Subheading);
        foreach (Combination combination in model.Combinations)
        {
            sheet.NextRow();
            WriteCombination(sheet, combination);
        }
    }

    private void WriteCombination(SheetWriter sheet, Combination combination)
    {
        sheet.Write(1, combination.Name, Look.Strong);
        int lastCase = FirstCase + model.Cases.Count - 1;
        Vec3 total = Total(combination.Name);
        for (int axis = 0; axis < 3 && model.Cases.Count > 0; axis++)
        {
            string sums = Address.Fixed(FirstCase, FirstTotal + axis, lastCase, FirstTotal + axis);
            string factors = Address.Range(FirstCase, sheet.Row, lastCase, sheet.Row);
            sheet.Formula(FirstSum + axis, $"SUMPRODUCT({sums},{factors})", Component(total, axis), Look.Force);
        }

        foreach ((string name, double factor) in combination.Factors.OrderBy(factor => _cases[factor.Key]))
        {
            sheet.Write(FirstCase + _cases[name], factor, Look.Factor);
        }
    }

    private static double Component(Vec3 vector, int axis) => axis switch
    {
        0 => vector.X,
        1 => vector.Y,
        _ => vector.Z,
    };
}
