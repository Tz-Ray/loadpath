using System.Globalization;
using Loadpath.Joining;
using Loadpath.Model;
using Loadpath.Steel;

namespace Loadpath.Cli;

/// <summary>What the command prints: enough to know whether to open the report.</summary>
internal static class Summary
{
    private const int Worst = 10;

    public static void Write(StudyResult s, TextWriter output)
    {
        JointDecision[] ends = [.. s.Joined.Decisions];
        Line($"{s.Title}: {s.Building.Members.Count} members, {ends.Count(d => d.Rule != JointRule.Loose)} of {ends.Length} member ends joined, {ends.Count(d => d.Rule != JointRule.Loose && d.Confidence < 0.5)} of them doubtful");
        if (s.Vibration.Count > 0)
        {
            Line($"Slowest vibration {s.Vibration[0].Frequency:0.00} Hz. {(s.Buckling.Count > 0 ? $"Buckles at {s.Buckling[0].Factor.ToString("0.0", CultureInfo.InvariantCulture)} times {s.BucklingUnder}." : "")}");
        }
        ILookup<Verdict, string> members = s.Verdicts.ToLookup(v => v.Value, v => v.Key);
        int hidden = Count(Verdict.AxialForceHidden);
        Line($"Members checked: {Count(Verdict.Passed)} passed, {Count(Verdict.Failed)} failed, {hidden + Count(Verdict.Partly)} not fully checked; {Count(Verdict.Unchecked)} not checked at all");
        if (hidden > 0)
        {
            Line($"{hidden} of those not fully checked passed all but one thing: a rigid floor hides the force along them. \"rigidFloors\": false in the project file shows it.");
        }
        if (Count(Verdict.Absent) > 0)
        {
            Line($"{Count(Verdict.Absent)} more could not be analysed.");
        }
        if (s.Building.Read > s.Building.Members.Count)
        {
            Line($"{s.Building.Read - s.Building.Members.Count} more could not be read.");
        }
        Dictionary<string, Run> runs = s.Runs.ToDictionary(r => r.Id);
        MemberCheck[] worst = [.. s.Checks.Where(c => c.Governing is not null).OrderByDescending(c => c.Governing!.Ratio).Take(Worst)];
        if (worst.Length > 0)
        {
            output.WriteLine();
            Line($"Highest ratios of demand to capacity:");
            foreach (MemberCheck check in worst)
            {
                Check g = check.Governing!;
                Run run = runs[check.Member];
                Line($"  {g.Ratio,6:0.00}  {run.Source.Name}  {g.Name} ({(g.Equation ?? g.Clause)}), {g.Combination}, {g.At:0.0} of {run.Length:0.0} m");
            }
        }
        output.WriteLine();
        foreach (var group in s.Building.Findings.Concat(s.Joined.Findings).Concat(s.Findings).GroupBy(f => (f.Severity, f.Code)).OrderByDescending(g => g.Key.Severity).ThenByDescending(g => g.Count()))
        {
            Line($"{group.Key.Severity,-8}{group.Count(),5}  {group.Key.Code}: {group.First().Message}");
        }

        int Count(Verdict verdict) => members[verdict].Count();

        void Line(FormattableString text) => output.WriteLine(text.ToString(CultureInfo.InvariantCulture));
    }
}
