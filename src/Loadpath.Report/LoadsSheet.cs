using Loadpath.Model;
using Loadpath.Report.Xlsx;

namespace Loadpath.Report;

/// <summary>
/// Every load, with the force it adds up to. The sums of the cases are taken from the loads as they were given, not from the
/// analysis, so that comparing them with the reactions is a real check.
/// </summary>
internal sealed class LoadsSheet
{
    public const string Name = "Loads";

    /// <summary>Standard gravity, the same as in the analysis.</summary>
    private const double Gravity = 9.80665;

    private const int From = 4;
    private const int To = 5;
    private const int AtFrom = 6;
    private const int AtTo = 9;
    private const int Resultant = 12;
    private const int Moment = 15;

    private static readonly Table Table = new(Name,
        "In global axes, Z up. Distances are from the start of the member; line loads are per metre of member and vary evenly between two points.",
        [
            new("Load case", 14, Look.Strong), new("Kind", 13, Look.Text), new("Acts on", 26, Look.Text),
            new("From, m", 9, Look.Metres), new("To, m", 9, Look.Metres),
            new("Start X, kN/m", 10, Look.Force), new("Start Y, kN/m", 10, Look.Force), new("Start Z, kN/m", 10, Look.Force),
            new("End X, kN/m", 10, Look.Force), new("End Y, kN/m", 10, Look.Force), new("End Z, kN/m", 10, Look.Force),
            new("Sum X, kN", 11, Look.Force), new("Sum Y, kN", 11, Look.Force), new("Sum Z, kN", 11, Look.Force),
            new("Moment X, kN·m", 11, Look.Force), new("Moment Y, kN·m", 11, Look.Force), new("Moment Z, kN·m", 11, Look.Force),
            new("Remark", 40, Look.Text), new("Identifier", 28, Look.Muted),
        ]);

    private readonly List<Line> _lines = [];
    private readonly Dictionary<string, (int From, int Count)> _cases = [];
    private readonly int _shown;

    public LoadsSheet(AnalysisModel model, MemberIndex index, int mostRows)
    {
        Dictionary<string, Vec3> at = model.Nodes.ToDictionary(node => node.Id, node => node.Position);
        Dictionary<string, Member> members = model.Members.ToDictionary(member => member.Id);
        double weight = model.Members.Sum(member => Length(member) * member.Section.Area * member.Material.Density * Gravity);
        foreach (LoadCase load in model.Cases)
        {
            int before = _lines.Count;
            if (load.SelfWeight != 0)
            {
                _lines.Add(new(load.Name, "Own weight", "all members", "")
                {
                    Force = 1e-3 * new Vec3(0, 0, -load.SelfWeight * weight),
                    Remark = FormattableString.Invariant($"{load.SelfWeight:0.###} times the weight of the members analysed"),
                });
            }

            _lines.AddRange(load.Loads.Select(item => LineOf(load.Name, item)));
            _cases.Add(load.Name, (before, _lines.Count - before));
        }

        _shown = Math.Min(_lines.Count, mostRows);

        double Length(Member member) => (at[member.End] + member.EndOffset - at[member.Start] - member.StartOffset).Length;

        Line LineOf(string name, Load load)
        {
            switch (load)
            {
                case NodeLoad n:
                    return new(name, "Node load", $"node {n.Node}", n.Node) { Force = 1e-3 * n.Force, Moment = 1e-3 * n.Moment };
                case SupportMovement s:
                    return new(name, "Settlement", $"node {s.Node}", s.Node) { Remark = Words.Movement(s) };
                case PointLoad p:
                    return new(name, "Point load", index.Name(p.Member), p.Member) { From = p.At, Force = 1e-3 * p.Force, Moment = 1e-3 * p.Moment };
                case LineLoad l:
                    double end = double.IsPositiveInfinity(l.To) ? Length(members[l.Member]) : l.To;
                    return new(name, "Line load", index.Name(l.Member), l.Member) { From = l.From, To = end, Start = 1e-3 * l.AtFrom, End = 1e-3 * l.AtTo };
                default:
                    throw new NotSupportedException($"no words for a load of type {load.GetType().Name}");
            }
        }
    }

    public int Count(string load) => _cases[load].Count;

    /// <summary>Sum of all forces of a case, in kilonewtons.</summary>
    public Vec3 Total(string load)
    {
        (int from, int count) = _cases[load];
        return _lines.GetRange(from, count).Aggregate(Vec3.Zero, (sum, line) => sum + (line.Resultant ?? Vec3.Zero));
    }

    /// <summary>A formula for one component of <see cref="Total"/>, or null if some of its loads are not on the sheet.</summary>
    public string? TotalFormula(string load, int axis)
    {
        (int from, int count) = _cases[load];
        int column = Resultant + axis;
        return count == 0 || from + count > _shown ? null
            : $"SUM({Address.On(Name, Address.Range(column, Table.FirstRow + from, column, Table.FirstRow + from + count - 1))})";
    }

    public void Write(WorkbookWriter workbook, ReportOptions options, string footer) => workbook.Sheet(Table.Options(options, footer), sheet =>
    {
        Table.Start(sheet);
        foreach (Line line in _lines.Take(_shown))
        {
            sheet.NextRow();
            sheet.Write(1, line.Case, Look.Text);
            sheet.Write(2, line.Kind, Look.Text);
            sheet.Write(3, line.On, Look.Text);
            sheet.WriteOptional(From, line.From, Look.Metres);
            sheet.WriteOptional(To, line.To, Look.Metres);
            WriteVector(sheet, AtFrom, line.Start);
            WriteVector(sheet, AtTo, line.End);
            if (line.Start is null)
            {
                WriteVector(sheet, Resultant, line.Force);
            }
            else
            {
                double[] sum = Components(line.Resultant ?? Vec3.Zero);
                for (int axis = 0; axis < 3; axis++)
                {
                    string mean = $"({Address.Cell(AtFrom + axis, sheet.Row)}+{Address.Cell(AtTo + axis, sheet.Row)})/2";
                    sheet.Formula(Resultant + axis, $"{mean}*({Address.Cell(To, sheet.Row)}-{Address.Cell(From, sheet.Row)})", sum[axis], Look.Force);
                }
            }

            WriteVector(sheet, Moment, line.Moment);
            sheet.Write(18, line.Remark, Look.Text);
            sheet.Write(19, line.Id, Look.Muted);
        }

        Table.End(sheet, _shown, _lines.Count - _shown);
    });

    private static double[] Components(Vec3 vector) => [vector.X, vector.Y, vector.Z];

    private static void WriteVector(SheetWriter sheet, int column, Vec3? vector)
    {
        if (vector is Vec3 v)
        {
            sheet.Write(column, v.X, Look.Force);
            sheet.Write(column + 1, v.Y, Look.Force);
            sheet.Write(column + 2, v.Z, Look.Force);
        }
    }

    /// <summary>One load in kilonewtons and metres.</summary>
    private sealed record Line(string Case, string Kind, string On, string Id)
    {
        public double? From { get; init; }

        public double? To { get; init; }

        public Vec3? Start { get; init; }

        public Vec3? End { get; init; }

        public Vec3? Force { get; init; }

        public Vec3? Moment { get; init; }

        public string Remark { get; init; } = "";

        public Vec3? Resultant => Start is Vec3 a && End is Vec3 b ? (To!.Value - From!.Value) * ((a + b) / 2) : Force;
    }
}
