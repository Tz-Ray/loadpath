using Loadpath.Model;
using Loadpath.Report.Tests.Excel;
using Loadpath.Steel;
using Cell = Loadpath.Report.Tests.Excel.Cell;

namespace Loadpath.Report.Tests;

/// <summary>Works out the written workbooks again with an interpreter that shares no code with the report.</summary>
public class RecalculationTests
{
    private const double Close = 1e-9;

    [Fact]
    public void Every_formula_of_the_building_gives_the_value_stored_with_it() => CompareAll(Workbook.Read(Samples.BuildingFile), 700);

    [Fact]
    public void Every_formula_of_all_kinds_of_members_gives_the_value_stored_with_it() => CompareAll(Workbook.Read(Samples.MembersFile), 8000);

    /// <summary>
    /// The heart of the matter: whoever changes a number in the workbook must get what the program would have calculated.
    /// </summary>
    [Theory]
    [InlineData("Fy", 0.95)]
    [InlineData("Fy", 1.04)]
    [InlineData("E", 0.97)]
    [InlineData("Zx", 1.1)]
    [InlineData("Ag", 0.98)]
    [InlineData("Lx", 1.2)]
    [InlineData("Ly", 0.9)]
    public void A_changed_input_gives_the_ratios_the_program_gives_for_it(string symbol, double times)
    {
        int compared = 0;
        int moved = 0;
        int withdrawn = 0;
        foreach (Samples.MemberCase one in Samples.Cases)
        {
            MemberCheck before = Samples.Check(one);
            MemberCheck after = Samples.Check(Changed(one, symbol, times));
            Workbook workbook = Samples.Read(Samples.Only(before));
            if (!workbook.Sheets.ContainsKey("Calculations") || Input(workbook, symbol) is not (string address, double value))
            {
                continue;
            }

            var calculator = new Calculator(workbook);
            calculator.Set("Calculations", address, value * times);
            foreach ((int row, Check old) in ChecksOf(workbook, before))
            {
                if (old.Ratio is null)
                {
                    continue;
                }

                string result = Assert.IsType<string>(calculator.Value("Calculations", row, 5));
                if (result == "Not checked")
                {
                    // Another class of section: the sheet says itself that it no longer holds.
                    withdrawn++;
                    continue;
                }

                Check now = Assert.Single(after.Checks, c => c.Name == old.Name && c.Clause == old.Clause);
                double ratio = Assert.IsType<double>(calculator.Value("Calculations", row, 4));
                Assert.True(now.Ratio is double expected && Near(expected, ratio),
                    $"{one.Member.Section.Shape}, {old.Name}: the program gives {now.Ratio}, the sheet {ratio}, before it was {old.Ratio}");
                Assert.Equal(now.Outcome == Outcome.Passed ? "Passed" : "Failed", result);
                Assert.Equal(now.Equation, calculator.Value("Calculations", row, 6));
                compared++;
                moved += Near(old.Ratio.Value, ratio) ? 0 : 1;
            }
        }

        Assert.True(compared > 100, $"only {compared} ratios compared");
        Assert.True(moved > 30, $"only {moved} ratios moved");
        Assert.True(withdrawn < compared / 4, $"{withdrawn} ratios withdrawn and {compared} compared");
    }

    [Fact]
    public void A_changed_yield_strength_reaches_the_summary()
    {
        Workbook workbook = Workbook.Read(Samples.BuildingFile);
        var calculator = new Calculator(workbook);
        double before = Assert.IsType<double>(calculator.Value("Summary", Row(workbook, "Summary", "Highest ratio"), 2));
        double failed = Assert.IsType<double>(calculator.Value("Summary", Row(workbook, "Summary", "Failed"), 2));
        foreach (((int row, int column), Cell cell) in workbook.Sheets["Calculations"])
        {
            if (column == 1 && cell.Value is "Fy" && workbook.Sheets["Calculations"][(row, 4)] is { Formula: null, Value: double value })
            {
                calculator.Set("Calculations", $"D{row}", value / 8);
            }
        }

        Assert.True(Assert.IsType<double>(calculator.Value("Summary", Row(workbook, "Summary", "Highest ratio"), 2)) > 2 * before);
        Assert.True(Assert.IsType<double>(calculator.Value("Summary", Row(workbook, "Summary", "Failed"), 2)) > failed
            || Assert.IsType<double>(calculator.Value("Summary", Row(workbook, "Summary", "Not checked"), 2)) > 0);
    }

    [Fact]
    public void Equation_numbers_follow_the_case_that_applies()
    {
        Samples.MemberCase one = Samples.Cases.First(c => c.Member.Section.Shape is IShape && c.Demand.Stations[0].Forces.N < 0);
        one = one with { Member = one.Member with { Lx = 2, Ly = 2, Lz = 2 } };
        Workbook workbook = Samples.Read(Samples.Only(Samples.Check(one)));
        var calculator = new Calculator(workbook);
        int critical = Row(workbook, "Calculations", "Fcry");
        Assert.Equal("E3-2", calculator.Value("Calculations", critical, 6));
        calculator.Set("Calculations", $"D{Row(workbook, "Calculations", "Ly")}", 40_000.0);
        Assert.Equal("E3-3", calculator.Value("Calculations", critical, 6));
    }

    [Fact]
    public void Only_given_numbers_are_plain_values_in_a_calculation()
    {
        Workbook workbook = Workbook.Read(Samples.MembersFile);
        int formulas = 0;
        foreach (((int row, int column), Cell cell) in workbook.Sheets["Calculations"].Where(c => c.Key.Column == 8 && c.Key.Row > 4))
        {
            if (cell.Value is null)
            {
                continue;
            }

            Assert.NotNull(cell.Formula);
            formulas++;
            Cell shown = workbook.Sheets["Calculations"][(row, 4)];
            Assert.Equal(workbook.Text("Calculations", row, 3) is "given" or "set by the specification", shown.Formula is null);
        }

        Assert.True(formulas > 1000);
    }

    internal static void CompareAll(Workbook workbook, int atLeast)
    {
        var calculator = new Calculator(workbook);
        int compared = 0;
        var wrong = new List<string>();
        foreach ((string sheet, SortedDictionary<(int Row, int Column), Cell> cells) in workbook.Sheets)
        {
            foreach (((int row, int column), Cell cell) in cells.Where(c => c.Value.Formula is not null))
            {
                object? value = calculator.Value(sheet, row, column);
                bool same = (value, cell.Value) switch
                {
                    (double a, double b) => Near(a, b),
                    (string a, string b) => a == b,
                    _ => false,
                };
                if (!same)
                {
                    wrong.Add($"{sheet} R{row}C{column}: ={cell.Formula} gives {value}, stored is {cell.Value}");
                }

                compared++;
            }
        }

        Assert.True(wrong.Count == 0, $"{wrong.Count} of {compared} differ:\n{string.Join("\n", wrong.Take(20))}");
        Assert.True(compared >= atLeast, $"only {compared} formulas compared");
    }

    private static bool Near(double a, double b) => Math.Abs(a - b) <= Close * Math.Max(Math.Abs(a), Math.Abs(b));

    /// <summary>The first row with this text in column A.</summary>
    private static int Row(Workbook workbook, string sheet, string text) =>
        workbook.Sheets[sheet].First(c => c.Key.Column == 1 && c.Value.Value is string s && s == text).Key.Row;

    private static (string Address, double Value)? Input(Workbook workbook, string symbol)
    {
        foreach (((int row, int column), Cell cell) in workbook.Sheets["Calculations"])
        {
            if (column == 1 && cell.Value is string s && s == symbol && workbook.Text("Calculations", row, 3) == "given")
            {
                return ($"D{row}", (double)workbook.Sheets["Calculations"][(row, 4)].Value!);
            }
        }

        return null;
    }

    /// <summary>The rows of the list of checks, which stand under the only heading "Clause".</summary>
    private static IEnumerable<(int Row, Check Check)> ChecksOf(Workbook workbook, MemberCheck member)
    {
        int first = Row(workbook, "Calculations", "Clause") + 1;
        for (int i = 0; i < member.Checks.Count; i++)
        {
            Assert.Equal(member.Checks[i].Name, workbook.Text("Calculations", first + i, 2));
            yield return (first + i, member.Checks[i]);
        }
    }

    private static Samples.MemberCase Changed(Samples.MemberCase one, string symbol, double times)
    {
        SteelMember m = one.Member;
        (Section s, Material steel) = (m.Section, m.Material);
        return one with
        {
            Member = symbol switch
            {
                "Fy" => m with { Material = steel with { Fy = steel.Fy * times } },
                "E" => m with { Material = steel with { E = steel.E * times } },
                "Zx" => m with { Section = s with { Zy = s.Zy * times } },
                "Ag" => m with { Section = s with { Area = s.Area * times } },
                "Lx" => m with { Lx = m.Lx * times },
                "Ly" => m with { Ly = m.Ly * times },
                _ => throw new ArgumentException(symbol),
            },
        };
    }
}
