using Loadpath.Joining;
using Loadpath.Model;
using Loadpath.Report.Tests.Excel;
using Loadpath.Steel;

namespace Loadpath.Report.Tests;

/// <summary>Whether the report says what a reader has to know.</summary>
public class ReportTests
{
    private static readonly Workbook Building = Workbook.Read(Samples.BuildingFile);

    [Fact]
    public void Has_the_sheets_in_reading_order() => Assert.Equal(
        ["Summary", "Members", "Calculations", "Joints", "Loads", "Combinations", "Reactions", "Findings"], Building.SheetParts.Select(s => s.Name));

    [Fact]
    public void The_first_page_says_what_the_report_is_not() =>
        Assert.StartsWith("This is not a sealed design.", Building.Text("Summary", 4, 1), StringComparison.Ordinal);

    [Fact]
    public void Every_member_of_the_building_is_listed_worst_first()
    {
        ReportData data = Samples.Building;
        (int Row, string Id)[] rows = [.. Building.Sheets["Members"].Where(c => c.Key.Column == 13 && c.Key.Row > 4).Select(c => (c.Key.Row, (string)c.Value.Value!))];
        Assert.Equal(data.Checks.Count + 1, rows.Length); // the stray beam stands on nothing, so it was not analysed
        HashSet<string> sources = [.. rows.Select(r => data.Model.Members.FirstOrDefault(m => m.Id == r.Id)?.Source ?? r.Id)];
        Assert.Equal(data.Building.Members.Select(m => m.Id).Order(), sources.Order());

        double[] ratios = [.. rows.Select(r => Building.Sheets["Members"].GetValueOrDefault((r.Row, 6))?.Value).OfType<double>()];
        Assert.Equal(data.Checks.Count(c => c.Governing is not null), ratios.Length);
        Assert.Equal(ratios.OrderDescending(), ratios);
        Assert.Equal("Not checked", Building.Text("Members", rows[^1].Row, 7));
        Assert.Equal("Stray\uFFFD beam", Building.Text("Members", rows[^1].Row, 1));
    }

    [Fact]
    public void Counts_on_the_first_page_add_up()
    {
        double failed = Fact("Failed"), open = Fact("Not checked"), passed = Fact("Passed");
        Assert.Equal(Fact("Members"), failed + open + passed);
        Assert.Equal(Samples.Building.Checks.Count(c => c.Outcome == Outcome.Failed), failed);
        Assert.Equal(Samples.Building.Checks.Max(c => c.Governing!.Ratio), Fact("Highest ratio"));
    }

    [Fact]
    public void A_force_that_a_floor_hides_is_counted_and_explained()
    {
        const string Why = "the rigid floor hides the force along this beam";
        Samples.MemberCase sound = Samples.Cases.First(c => Samples.Check(c).Outcome == Outcome.Passed);
        MemberCheck passed = Samples.Check(sound);
        MemberCheck hidden = Samples.Check(sound with { Member = sound.Member with { Id = "hidden", AxialForceUnknown = Why } });
        Assert.True(hidden.PassedButForAxialForce);
        Workbook workbook = Samples.Read(Samples.Only(passed, hidden));
        int first = Enumerable.Range(1, 20).First(row => workbook.Text("Summary", row, 1) == "Not checked");
        Assert.Equal(1.0, workbook.Sheets["Summary"][(first, 2)].Value);
        Assert.Equal("- for the axial force only", workbook.Text("Summary", first + 1, 1));
        Assert.Equal(1.0, workbook.Sheets["Summary"][(first + 1, 2)].Value);
        Assert.Equal(1.0, workbook.Sheets["Summary"][(first + 2, 2)].Value);
        Assert.Contains(workbook.Sheets["Members"], cell => cell.Key.Column == 12 && cell.Value.Value is string text && text == $"Axial force: {Why}");
        Assert.Contains(workbook.Sheets.Where(s => s.Key.StartsWith("Calc", StringComparison.Ordinal)).SelectMany(s => s.Value.Values), cell => cell.Value is string text && text == Why);
        Assert.DoesNotContain(Building.Sheets["Summary"].Values, cell => cell.Value is string text && text.Contains("axial force only", StringComparison.Ordinal));
    }

    [Fact]
    public void Loads_and_reactions_balance_in_every_result()
    {
        Assert.Equal(0, Fact("Results out of balance"));
        int first = Row("Summary", "Case or combination") + 1;
        for (int i = 0; i < Samples.Building.Results.Count; i++)
        {
            Assert.Equal(Samples.Building.Results[i].Name, Building.Text("Summary", first + i, 1));
            Assert.Equal("Balanced", Building.Text("Summary", first + i, 12));
            Assert.Equal(0.0, Building.Sheets["Summary"][(first + i, 9)].Value);
        }

        // The wind case pushes with 18 kN on each of four nodes.
        Assert.Equal(72.0, (double)Building.Sheets["Summary"][(first + 2, 3)].Value!, 1e-9);
    }

    [Fact]
    public void A_reaction_that_is_missing_is_noticed()
    {
        ReportData data = Samples.Building;
        AnalysisResult first = data.Results[0];
        var fewer = new Dictionary<string, (Vec3, Vec3)>(first.Reactions);
        fewer.Remove(fewer.Keys.First());
        Workbook workbook = Samples.Read(data with { Results = [first with { Reactions = fewer }, .. data.Results.Skip(1)] });
        Assert.Equal(1.0, workbook.Sheets["Summary"][(Row("Summary", "Results out of balance"), 2)].Value);
        Assert.Equal("Not balanced", workbook.Text("Summary", Row("Summary", "Case or combination") + 1, 12));
    }

    [Fact]
    public void A_combination_without_a_result_is_named_on_the_first_page()
    {
        ReportData data = Samples.Building;
        Assert.DoesNotContain(Building.Sheets["Summary"].Values, c => c.Value is "Combinations without a result" or "No result");

        const string Missing = "1.2D + 1.6L";
        const string Reason = "The structure buckles under it.";
        Workbook workbook = Samples.Read(data with
        {
            Results = [.. data.Results.Where(r => r.Name != Missing)],
            Findings = [new(Severity.Error, "buckles", Missing, Reason)],
        });
        Assert.Equal(1.0, workbook.Sheets["Summary"][(Row(workbook, "Summary", "Combinations without a result"), 2)].Value);
        Assert.Equal(0.0, workbook.Sheets["Summary"][(Row(workbook, "Summary", "Results out of balance"), 2)].Value);
        (int Row, int Column) verdict = Assert.Single(workbook.Sheets["Summary"], c => c.Value.Value is "No result").Key;
        Assert.Equal(12, verdict.Column);
        Assert.Equal(Missing, workbook.Text("Summary", verdict.Row, 1));
        Assert.Equal(-3773.54, (double)workbook.Sheets["Summary"][(verdict.Row, 5)].Value!, 0.01);
        Assert.DoesNotContain(workbook.Sheets["Reactions"].Values, c => c.Value is Missing);
        int finding = Assert.Single(workbook.Sheets["Findings"], c => c.Value.Value is Reason).Key.Row;
        Assert.Equal(Missing, workbook.Text("Findings", finding, 3));
        RecalculationTests.CompareAll(workbook, 700);
    }

    [Fact]
    public void A_report_without_any_result_can_be_written()
    {
        ReportData data = Samples.Building with { Results = [], Checks = [] };
        Workbook workbook = Samples.Read(data);
        Assert.Equal(4.0, workbook.Sheets["Summary"][(Row(workbook, "Summary", "Combinations without a result"), 2)].Value);
        Assert.Equal(4, workbook.Sheets["Summary"].Count(c => c.Value.Value is "No result"));
        RecalculationTests.CompareAll(workbook, 20);
    }

    [Fact]
    public void Service_combinations_are_treated_like_the_others()
    {
        const string Service = "Service: D + L";
        ReportData data = Samples.Building;
        (AnalysisResult dead, AnalysisResult live) = (data.Results[0], data.Results[1]);
        AnalysisResult both = live with
        {
            Name = Service,
            Reactions = live.Reactions.ToDictionary(r => r.Key, r => (r.Value.Force + dead.Reactions[r.Key].Force, r.Value.Moment + dead.Reactions[r.Key].Moment)),
        };
        Samples.MemberCase one = Samples.Cases[0];
        MemberCheck check = SteelChecks.Check(one.Member, one.Method, [one.Demand], [one.Demand with { Name = Service }]);
        Workbook workbook = Samples.Read(data with
        {
            Model = data.Model with { Combinations = [.. data.Model.Combinations, new(Service, new Dictionary<string, double> { ["D"] = 1, ["L"] = 1 })] },
            Results = [.. data.Results, both],
            Checks = [.. data.Checks, check],
        }, new ReportOptions { InFull = int.MaxValue });
        int row = Assert.Single(workbook.Sheets["Summary"], c => c.Value.Value is Service).Key.Row;
        Assert.Equal("Balanced", workbook.Text("Summary", row, 12));
        Assert.Equal(-2647.95, (double)workbook.Sheets["Summary"][(row, 5)].Value!, 0.01);
        Assert.Contains(workbook.Sheets["Calculations"].Values, c => c.Value is string s && s.StartsWith(Service + ", at ", StringComparison.Ordinal));
        RecalculationTests.CompareAll(workbook, 700);
    }

    [Fact]
    public void All_failed_members_and_the_worst_others_are_shown_in_full()
    {
        MemberCheck[] checks = [.. Samples.Cases.Select(Samples.Check)];
        int failed = checks.Count(c => c.Outcome == Outcome.Failed);
        Assert.InRange(failed, 6, checks.Length - 5);
        foreach (int inFull in new[] { 0, 5, failed + 3 })
        {
            Workbook workbook = Samples.Read(Samples.Only(checks), new ReportOptions { InFull = inFull });
            int shown = workbook.Sheets["Members"].Count(c => c.Key.Column == 11 && c.Value.Value is "show");
            Assert.Equal(Math.Max(failed, inFull), shown);
            Assert.Equal(checks.Length - shown, workbook.Sheets["Members"].Count(c => c.Key.Column == 11 && c.Value.Value is "left out"));
            Assert.Equal(shown, workbook.Sheets["Calculations"].Count(c => c.Key.Column == 1 && c.Value.Value is "Clause"));

            // Those left out are listed at the end, each with its ratio.
            int list = workbook.Sheets["Calculations"].First(c => c.Value.Value is "Members not shown in full").Key.Row;
            Assert.Equal(checks.Length - shown, workbook.Sheets["Calculations"].Count(c => c.Key.Row > list && c.Key.Column == 1));
        }
    }

    [Fact]
    public void Every_step_of_every_check_has_a_line()
    {
        foreach (MemberCheck check in Samples.Cases.Take(14).Select(Samples.Check))
        {
            Workbook workbook = Samples.Read(Samples.Only(check));
            HashSet<string> lines = [.. workbook.Sheets["Calculations"].Where(c => c.Key.Column == 1 && c.Key.Row > 4)
                .Select(c => $"{c.Value.Value}|{workbook.Text("Calculations", c.Key.Row, 2)}")];
            Assert.All(check.Checks.SelectMany(c => c.Steps), step => Assert.Contains($"{step.Symbol}|{step.Meaning}", lines));
        }
    }

    [Fact]
    public void A_calculation_refers_only_to_lines_above_it()
    {
        Workbook workbook = Workbook.Read(Samples.MembersFile);
        foreach (((int row, int column), Cell cell) in workbook.Sheets["Calculations"].Where(c => c.Key.Column == 8 && c.Value.Formula is not null))
        {
            foreach (string address in cell.Formula!.Split(['+', '-', '*', '/', '^', '(', ')', ',', '<', '>', '=']).Where(t => t.Length > 1 && t[0] is 'H' or 'D' && char.IsAsciiDigit(t[^1])))
            {
                (int to, int at) = Workbook.Position(address);
                Assert.True(to < row || (to == row && at < column), $"row {row} refers to {address}");
            }
        }
    }

    [Fact]
    public void Doubtful_joints_come_first()
    {
        (string Look, double Confidence)[] rows = [.. Enumerable.Range(5, Samples.Building.Joined.Decisions.Count)
            .Select(row => (Building.Text("Joints", row, 1), (double)Building.Sheets["Joints"][(row, 7)].Value!))];
        int doubtful = rows.TakeWhile(r => r.Look.Length > 0).Count();
        Assert.True(doubtful >= 3);
        Assert.All(rows.Skip(doubtful), r => Assert.Equal("", r.Look));
        Assert.Equal(rows.Take(doubtful).Select(r => r.Confidence).Order(), rows.Take(doubtful).Select(r => r.Confidence));
        Assert.Equal(Fact("Member ends to look at"), doubtful);
        Assert.All(Samples.Building.Joined.Decisions.Where(d => d.Rule == JointRule.Loose), d =>
            Assert.Contains(Building.Sheets["Joints"], c => c.Key.Column == 8 && c.Value.Value is string s && s == d.Explanation));
    }

    [Fact]
    public void All_findings_are_listed_worst_first()
    {
        ReportData data = Samples.Building;
        string[] severities = [.. Building.Sheets["Findings"].Where(c => c.Key.Column == 1 && c.Key.Row > 4).Select(c => (string)c.Value.Value!)];
        Assert.Equal(data.Building.Findings.Count + data.Joined.Findings.Count + data.Findings.Count, severities.Length);
        Assert.Equal(severities.OrderDescending(Comparer<string>.Create((a, b) => Enum.Parse<Severity>(a).CompareTo(Enum.Parse<Severity>(b)))), severities);
    }

    [Fact]
    public void Long_tables_are_cut_and_say_so()
    {
        Workbook workbook = Samples.Read(Samples.Building, new ReportOptions { MostRows = 7 });
        Assert.Contains("Calculations 2", workbook.Sheets.Keys);
        foreach (string sheet in new[] { "Members", "Joints", "Loads", "Reactions" })
        {
            Assert.Contains(workbook.Sheets[sheet], c => c.Key.Row == 13 && c.Value.Value is string s && s.Contains("more rows were left out", StringComparison.Ordinal));
        }

        var calculator = new Calculator(workbook);
        Assert.All(workbook.Sheets.SelectMany(s => s.Value.Where(c => c.Value.Formula is not null).Select(c => (s.Key, c.Key, c.Value))), c =>
        {
            object? value = calculator.Value(c.Item1, c.Item2.Row, c.Item2.Column);
            Assert.True(value is double a && c.Item3.Value is double b ? Math.Abs(a - b) <= 1e-9 * Math.Abs(b) : Equals(value, c.Item3.Value));
        });
    }

    [Fact]
    public void Data_that_do_not_belong_together_are_refused()
    {
        ReportData data = Samples.Building;
        Assert.Throws<ArgumentException>(() => Samples.Written(data with { Results = [data.Results[0] with { Name = "unknown" }] }));
        Assert.Throws<ArgumentException>(() => Samples.Written(data with { Model = data.Model with { Cases = [] } }));
        Assert.Throws<ArgumentOutOfRangeException>(() => Samples.Written(data, new ReportOptions { MostRows = 0 }));
    }

    /// <summary>
    /// With LOADPATH_REPORT_SAMPLES naming a folder, leaves reports there for other programs to open:
    /// see scripts/check-report.sh.
    /// </summary>
    [Fact]
    public void Leaves_samples_if_asked()
    {
        if (Environment.GetEnvironmentVariable("LOADPATH_REPORT_SAMPLES") is not string folder)
        {
            return;
        }

        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "building.xlsx"), Samples.BuildingFile);
        File.WriteAllBytes(Path.Combine(folder, "members.xlsx"), Samples.MembersFile);
        File.WriteAllBytes(Path.Combine(folder, "parts.xlsx"), Samples.Written(PartsTests.Data()).File);
    }

    private static double Fact(string label) => Assert.IsType<double>(Building.Sheets["Summary"][(Row("Summary", label), 2)].Value);

    private static int Row(string sheet, string text) => Row(Building, sheet, text);

    private static int Row(Workbook workbook, string sheet, string text) => workbook.Sheets[sheet].First(c => c.Key.Column == 1 && c.Value.Value is string s && s == text).Key.Row;
}
