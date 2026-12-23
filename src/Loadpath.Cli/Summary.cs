using System.Globalization;
using Loadpath.Joining;
using Loadpath.Model;
using Loadpath.Steel;

namespace Loadpath.Cli;

/// <summary>What the command prints: enough to know whether to open the report.</summary>
internal static class Summary
{
    private const int Worst = 10;

    private enum Verdict
    {
        Passed,
        Failed,
        Partly,
        Not,
    }

    private static Verdict Of(MemberCheck?[] parts) =>
        parts.Any(c => c?.Outcome == Outcome.Failed) ? Verdict.Failed
        : parts.All(c => c is null) ? Verdict.Not
        : parts.Any(c => c is null || c.Outcome == Outcome.NotChecked) ? Verdict.Partly
        : Verdict.Passed;

    public static void Write(StudyResult s, TextWriter output)
    {
        JointDecision[] ends = [.. s.Joined.Decisions];
        Line($"{s.Title}: {s.Building.Members.Count} members, {ends.Count(d => d.Rule != JointRule.Loose)} of {ends.Length} member ends joined, {ends.Count(d => d.Rule != JointRule.Loose && d.Confidence < 0.5)} of them doubtful");
        if (s.Vibration.Count > 0)
        {
            Line($"Slowest vibration {s.Vibration[0].Frequency:0.00} Hz. {(s.Buckling.Count > 0 ? $"Buckles at {s.Buckling[0].Factor.ToString("0.0", CultureInfo.InvariantCulture)} times {s.BucklingUnder}." : "")}");
        }
        // A column is checked storey by storey. It counts once, with the worst that was found.
        Dictionary<string, MemberCheck> checks = s.Checks.ToDictionary(c => c.Member);
        ILookup<Verdict, string> members = s.Runs.GroupBy(r => r.Source.Id).ToLookup(g => Of([.. g.Select(r => checks.GetValueOrDefault(r.Id))]), g => g.Key);
        Line($"Members checked: {Count(Verdict.Passed)} passed, {Count(Verdict.Failed)} failed, {Count(Verdict.Partly)} not fully checked; {Count(Verdict.Not)} not checked at all");
        int absent = s.Building.Members.Count - members.Sum(g => g.Count());
        if (absent > 0)
        {
            Line($"{absent} more could not be analysed.");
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
