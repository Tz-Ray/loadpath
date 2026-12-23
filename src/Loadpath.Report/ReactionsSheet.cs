using Loadpath.Joining;
using Loadpath.Model;
using Loadpath.Report.Xlsx;

namespace Loadpath.Report;

/// <summary>What the ground does to each support, in every load case and combination.</summary>
internal sealed class ReactionsSheet
{
    public const string Name = "Reactions";

    private const int FirstForce = 8;

    private static readonly Table Table = new(Name, "Forces and moments the ground puts on the structure, in global axes, Z up.",
        [
            new("Case or combination", 30, Look.Strong), new("Analysis", 13, Look.Text), new("Node", 8, Look.Text), new("Under", 26, Look.Text),
            new("At X, m", 10, Look.Metres), new("At Y, m", 10, Look.Metres), new("At Z, m", 10, Look.Metres),
            new("Force X, kN", 11, Look.Force), new("Force Y, kN", 11, Look.Force), new("Force Z, kN", 11, Look.Force),
            new("Moment X, kN·m", 11, Look.Force), new("Moment Y, kN·m", 11, Look.Force), new("Moment Z, kN·m", 11, Look.Force),
        ]);

    private readonly List<(AnalysisResult Result, Node Node, Vec3 Force, Vec3 Moment)> _lines = [];
    private readonly List<(int From, int Count)> _results = [];
    private readonly Dictionary<string, string> _standing;
    private readonly int _shown;

    public ReactionsSheet(ReportData data, MemberIndex index, int mostRows)
    {
        _standing = data.Joined.Decisions.Where(d => d.Rule == JointRule.Ground).GroupBy(d => d.Node)
            .ToDictionary(g => g.Key, g => string.Join(", ", g.Select(d => index.Name(d.Member)).Distinct()));
        foreach (AnalysisResult result in data.Results)
        {
            int before = _lines.Count;
            foreach (Node node in data.Model.Nodes)
            {
                if (result.Reactions.TryGetValue(node.Id, out (Vec3 Force, Vec3 Moment) reaction))
                {
                    _lines.Add((result, node, Clean(reaction.Force), Clean(reaction.Moment)));
                }
            }

            _results.Add((before, _lines.Count - before));
        }

        _shown = Math.Min(_lines.Count, mostRows);
    }

    /// <summary>Sum of all reactions in a result, in kilonewtons.</summary>
    /// <param name="result">Its place in the list of results.</param>
    public Vec3 Total(int result) =>
        _lines.GetRange(_results[result].From, _results[result].Count).Aggregate(Vec3.Zero, (sum, line) => sum + line.Force);

    /// <summary>A formula for one component of <see cref="Total"/>, or null if some of its reactions are not on the sheet.</summary>
    public string? TotalFormula(int result, int axis)
    {
        (int from, int count) = _results[result];
        int column = FirstForce + axis;
        return count == 0 || from + count > _shown ? null
            : $"SUM({Address.On(Name, Address.Range(column, Table.FirstRow + from, column, Table.FirstRow + from + count - 1))})";
    }

    public void Write(WorkbookWriter workbook, ReportOptions options, string footer) => workbook.Sheet(Table.Options(options, footer), sheet =>
    {
        Table.Start(sheet);
        foreach ((AnalysisResult result, Node node, Vec3 force, Vec3 moment) in _lines.Take(_shown))
        {
            sheet.NextRow();
            sheet.Write(1, result.Name, Look.Text);
            sheet.Write(2, result.SecondOrder ? "second order" : "first order", Look.Text);
            sheet.Write(3, node.Id, Look.Text);
            sheet.Write(4, _standing.GetValueOrDefault(node.Id, ""), Look.Text);
            double[] numbers = [node.Position.X, node.Position.Y, node.Position.Z, force.X, force.Y, force.Z, moment.X, moment.Y, moment.Z];
            for (int i = 0; i < numbers.Length; i++)
            {
                sheet.Write(5 + i, numbers[i], i < 3 ? Look.Metres : Look.Force);
            }
        }

        Table.End(sheet, _shown, _lines.Count - _shown);
    });

    /// <summary>In kilonewtons. What is less than a millinewton is a rounding error of the analysis and becomes 0.</summary>
    private static Vec3 Clean(Vec3 force)
    {
        return new(Component(force.X), Component(force.Y), Component(force.Z));

        static double Component(double newtons) => Math.Abs(newtons) < 1e-3 ? 0 : newtons / 1e3;
    }
}
