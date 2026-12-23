using Loadpath.Model;
using Loadpath.Report.Xlsx;
using Loadpath.Steel;

namespace Loadpath.Report;

/// <summary>
/// Writes the calculation report: an Excel workbook in which the member checks are live formulas that can be followed line by line.
/// </summary>
public static class CalculationReport
{
    /// <summary>Writes the report. The same data and options always give the same bytes.</summary>
    /// <param name="stream">Written from its current position and left open. It does not have to be seekable.</param>
    /// <exception cref="ArgumentException">
    /// A result belongs to no load case or combination, a combination uses a load case that does not exist, or a load is on a
    /// member that does not exist.
    /// </exception>
    public static void Write(Stream stream, ReportData data, ReportOptions? options = null)
    {
        options ??= new ReportOptions();
        Validate(data, options);

        var index = new MemberIndex(data);
        (MemberCheck Check, MemberLabel Label)[] checks =
        [
            .. data.Checks.OrderByDescending(check => check.Outcome == Outcome.Failed)
                .ThenByDescending(check => check.Governing?.Ratio ?? double.NegativeInfinity)
                .Select(check => (check, index.Of(check.Member))),
        ];
        HashSet<string> seen = [.. data.Checks.Select(check => index.Source(check.Member))];
        MemberLabel[] unseen = [.. data.Building.Members.Where(member => !seen.Contains(member.Id)).Select(member => index.Of(member.Id))];
        bool[] inFull = [.. checks.Select((c, i) => c.Check.Governing is not null && (i < options.InFull || c.Check.Outcome == Outcome.Failed))];

        // What every check takes for granted is said once, on the first page.
        HashSet<string> common = [.. checks.Select(c => c.Check.Notes.AsEnumerable()).DefaultIfEmpty([]).Aggregate((a, b) => a.Intersect(b))];
        string[] notes = [.. data.Notes, .. checks.SelectMany(c => c.Check.Notes).Distinct().Where(common.Contains)];

        var calculations = new CalculationSheets([.. checks.Where((_, i) => inFull[i])], [.. checks.Where((_, i) => !inFull[i])], common, options.MostRows);
        var members = new MembersSheet(checks, unseen, calculations, options.MostRows);
        var joints = new JointsSheet(data.Joined, index, options);
        var loads = new LoadsSheet(data.Model, index, options.MostRows);
        var combinations = new CombinationsSheet(data.Model, loads);
        var reactions = new ReactionsSheet(data, index, options.MostRows);
        var findings = new FindingsSheet(data, index, options.MostRows);
        var summary = new SummarySheet(data, notes, members, joints, combinations, loads, reactions, findings);

        using var workbook = new WorkbookWriter(stream, new DocumentProperties(data.Title, data.Program, data.Date));
        string footer = $"{data.Title}. {data.Program}. Not a sealed design.";
        summary.Write(workbook, options, footer);
        members.Write(workbook, options, footer);
        calculations.Write(workbook, options, footer);
        joints.Write(workbook, options, footer);
        loads.Write(workbook, options, footer);
        combinations.Write(workbook, options, footer);
        reactions.Write(workbook, options, footer);
        findings.Write(workbook, options, footer);
        workbook.Finish();
    }

    private static void Validate(ReportData data, ReportOptions options)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(options.InFull);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MostRows, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.MostRows, 1_000_000);

        HashSet<string> cases = [.. data.Model.Cases.Select(c => c.Name)];
        HashSet<string> combinations = [.. data.Model.Combinations.Select(c => c.Name)];
        HashSet<string> members = [.. data.Model.Members.Select(m => m.Id)];
        foreach (Combination combination in data.Model.Combinations)
        {
            Require(combination.Factors.Keys.FirstOrDefault(name => !cases.Contains(name)),
                name => $"combination {combination.Name} uses load case {name}, which does not exist");
        }

        foreach (LoadCase load in data.Model.Cases)
        {
            Require(load.Loads.OfType<LineLoad>().Select(l => l.Member).FirstOrDefault(member => !members.Contains(member)),
                member => $"load case {load.Name} loads member {member}, which does not exist");
        }

        Require(data.Results.Select(r => r.Name).FirstOrDefault(name => !cases.Contains(name) && !combinations.Contains(name)),
            name => $"result {name} belongs to no load case or combination");

        void Require(string? wrong, Func<string, string> message)
        {
            if (wrong is not null)
            {
                throw new ArgumentException(message(wrong), nameof(data));
            }
        }
    }
}
