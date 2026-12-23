using System.Globalization;
using Loadpath.Joining.Tests.Measuring;

namespace Loadpath.Joining.Tests;

/// <summary>
/// How often joining is right on generated buildings. Seeds have three uses that must not be mixed: the rules were tuned on 1 to
/// 30, the tables in docs/joining.md come from 100 seeds that no rule was ever changed for, and the thresholds use a third set.
/// </summary>
public class AccuracyTests(ITestOutputHelper output)
{
    private static readonly IEnumerable<int> Reported = Enumerable.Range(100_001, 100), Guarded = Enumerable.Range(200_001, 5);

    private static readonly double[] Levels = [0, 0.005, 0.01, 0.02, 0.04];

    /// <param name="perfect">Whether a clean drawing must be joined without a single mistake.</param>
    /// <param name="connections">Least F1 of the connections with errors of 20 mm.</param>
    /// <param name="joints">Likewise for whole joints.</param>
    [Theory]
    [InlineData("Regular floors", true, 0.99, 0.98)]
    [InlineData("Irregular floors", true, 0.99, 0.98)]
    [InlineData("Braced frames", true, 0.99, 0.98)]
    [InlineData("Transfers and mezzanines", true, 0.99, 0.98)]
    [InlineData("Sheds", true, 0.985, 0.95)]
    [InlineData("Truss halls", true, 0.99, 0.98)]
    [InlineData("Close neighbours", false, 0.99, 0.98)]
    public void Accuracy_does_not_get_worse(string family, bool perfect, double connections, double joints)
    {
        Action<Sketch> draw = Buildings.Families.Single(f => f.Name == family).Draw;
        Measurement clean = Measurement.Of(draw, Guarded, new(0)), sloppy = Measurement.Of(draw, Guarded, new(0.02));

        output.WriteLine($"clean {Summary(clean)}\nsloppy {Summary(sloppy)}");
        output.WriteLine(string.Join('\n', clean.Mistakes.Concat(sloppy.Mistakes).Take(20)));
        Assert.True(clean.Mistakes.Count == 0 || !perfect);
        Assert.True(sloppy.Connections.F1 >= connections);
        Assert.True(sloppy.Joints.F1 >= joints);
        Assert.True(sloppy.Bases.F1 >= 0.99);
    }

    [Fact]
    public void Joining_beats_one_tolerance_for_all_buildings_even_if_that_is_chosen_afterwards()
    {
        Measurement m = Buildings.Families.Select(f => Measurement.Of(f.Draw, Guarded.Take(2), new(0.01) { WithBaseline = true }))
            .Aggregate((a, b) => a + b);

        Assert.True(m.Connections.F1 > m.Best(snapToAxes: true).Connections.F1 + 0.01, Summary(m));
        Assert.True(m.Joints.F1 > m.Best(snapToAxes: true).Joints.F1 + 0.02, Summary(m));
    }

    /// <summary>Prints the tables in docs/joining.md. Takes minutes.</summary>
    [Fact(Explicit = true)]
    public void Report()
    {
        var byLevel = Levels.ToDictionary(s => s, s =>
            Buildings.Families.ToDictionary(f => f.Name, f => Measurement.Of(f.Draw, Reported, new(s) { WithBaseline = true })));
        var total = byLevel.ToDictionary(l => l.Key, l => l.Value.Values.Aggregate((a, b) => a + b));

        string[] measured = ["precision", "recall", "joints", "bases", "best merging", "best snapping", "its joints"];
        Table("All families", ["error", "members", "connections", .. measured],
            total.Select(l => (string[])[
                Millimetres(l.Key), Text($"{l.Value.Members}"), Text($"{l.Value.Connections.Right + l.Value.Connections.Missed}"),
                .. Row(l.Value)]));

        Table("By family, F1 of connections, ours / best snapping", ["family", .. Levels.Select(Millimetres)],
            Buildings.Families.Select(f => (string[])[f.Name, .. Levels.Select(s =>
                $"{Percent(byLevel[s][f.Name].Connections.F1)} / {Percent(byLevel[s][f.Name].Best(true).Connections.F1)}")]));

        Table("Snapping with a given tolerance, F1 of connections", ["error", .. Baseline.Tolerances.Select(Millimetres)],
            Levels.Select(s => (string[])[Millimetres(s), .. Baseline.Tolerances.Select(t => Percent(total[s].Snapping(t)))]));

        Table("By roles, precision / recall", ["roles", .. Levels.Select(Millimetres)],
            total[0].ByRoles.Keys.Select(r => (string[])[r, .. Levels.Select(s =>
                $"{Percent(total[s].ByRoles[r].Precision)} / {Percent(total[s].ByRoles[r].Recall)}")]));

        Table("Pairs that must stay apart but were joined", ["family", .. Levels.Select(Millimetres)],
            Buildings.Families.Where(f => byLevel[0][f.Name].Strangers.All > 0).Select(f => (string[])[
                f.Name, .. Levels.Select(s => byLevel[s][f.Name].Strangers).Select(s => Text($"{s.Joined} of {s.All}"))]));

        Table("Share of decisions that were right, by confidence", ["confidence", .. Levels.Select(Millimetres)],
            Enumerable.Range(0, 10).Select(i => (string[])[
                Text($"{i / 10.0:0.0}-{(i + 1) / 10.0:0.0}"), .. Levels.Select(s => Share(total[s].ByConfidence[i]))]));

        Table("Slack, precision / recall", ["slack", "0 mm", "20 mm", "40 mm"],
            new[] { 0.5, 0.75, 1, 1.5, 2 }.Select(slack => (string[])[
                Text($"{slack}"), .. new[] { 0, 0.02, 0.04 }.Select(s => All(new(s) { Slack = slack }))
                    .Select(m => $"{Percent(m.Connections.Precision)} / {Percent(m.Connections.Recall)}")]));

        Table("Drawn to the working points", ["error", .. measured],
            Levels.Select(s => (string[])[Millimetres(s), .. Row(All(new(s) { CutBack = false, WithBaseline = true }))]));

        static Measurement All(Setting setting) =>
            Buildings.Families.Select(f => Measurement.Of(f.Draw, Reported, setting)).Aggregate((a, b) => a + b);
        static string At((double Tolerance, Tally Connections, Tally Joints) best) =>
            Text($"{Percent(best.Connections.F1)} at {1000 * best.Tolerance:0} mm");
        static string[] Row(Measurement m) =>
        [
            Percent(m.Connections.Precision), Percent(m.Connections.Recall), Percent(m.Joints.F1), Percent(m.Bases.F1),
            At(m.Best(snapToAxes: false)), At(m.Best(snapToAxes: true)), Percent(m.Best(snapToAxes: true).Joints.F1),
        ];
        static string Share((int Right, int All) bin) =>
            bin.All == 0 ? "-" : Text($"{Percent((double)bin.Right / bin.All)} of {bin.All}");
    }

    private void Table(string title, string[] head, IEnumerable<string[]> rows)
    {
        output.WriteLine($"\n{title}\n");
        output.WriteLine($"| {string.Join(" | ", head)} |\n|{string.Concat(Enumerable.Repeat(" --- |", head.Length))}");
        foreach (string[] row in rows)
            output.WriteLine($"| {string.Join(" | ", row)} |");
    }

    private static string Summary(Measurement m) =>
        $"connections {Percent(m.Connections.F1)}, joints {Percent(m.Joints.F1)}, bases {Percent(m.Bases.F1)}";

    private static string Millimetres(double metres) => Text($"{1000 * metres:0} mm");

    private static string Percent(double part) => Text($"{100 * part:0.00}");

    private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
