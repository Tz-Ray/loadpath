using Loadpath.Joining;
using Loadpath.Model;

namespace Loadpath.Cli;

/// <summary>How a frame moves when it should not: the shape in which it buckles, or the way a loose part goes under its loads.</summary>
/// <param name="Nodes">How each node moves and turns.</param>
/// <param name="Ends">How much each piece turns at its start and at its end, apart from turning about itself.</param>
internal sealed record Swing(IReadOnlyDictionary<string, Movement> Nodes, IReadOnlyDictionary<string, (Vec3 Start, Vec3 End)> Ends)
{
    public static Swing Of(BucklingMode mode, AnalysisModel model) => Of(model, mode.Shape.Nodes, (m, length) =>
    {
        IReadOnlyList<Vec3> v = mode.Shape.Members[m];
        double step = length / (v.Count - 1);
        return ((v[1] - v[0]) / step, (v[^1] - v[^2]) / step);
    });

    public static Swing Of(AnalysisResult result, AnalysisModel model) => Of(model, result.Nodes, (m, _) =>
    {
        IReadOnlyList<Station> s = result.Members[m].Stations;
        return (Slope(s[0], s[1]), Slope(s[^2], s[^1]));

        static Vec3 Slope(Station a, Station b) => (b.Displacement - a.Displacement) / (b.At - a.At);
    });

    private static Swing Of(AnalysisModel model, IReadOnlyDictionary<string, Movement> nodes, Func<string, double, (Vec3 Start, Vec3 End)> slopes)
    {
        Dictionary<string, Vec3> at = model.Nodes.ToDictionary(n => n.Id, n => n.Position);
        return new(nodes, model.Members.ToDictionary(m => m.Id, m =>
        {
            Vec3 along = at[m.End] + m.EndOffset - at[m.Start] - m.StartOffset;
            (Vec3 start, Vec3 end) = slopes(m.Id, along.Length);
            Vec3 x = along.Normalized();
            return (x.Cross(start), x.Cross(end));
        }));
    }
}

/// <summary>
/// Makes pinned joints rigid where the frame needs it: those in which the members turn most against each other as the frame goes.
/// Where several kinds of joint turn alike, beams to columns come first, then column bases, then beams to beams.
/// </summary>
internal sealed class Stiffener(ProjectJoints choices, PhysicalModel building)
{
    /// <summary>A joint counts if it turns at least this much of what the one that turns most does.</summary>
    private const double Share = 0.5;

    private static readonly FixityRule[] Order = [FixityRule.BeamToColumn, FixityRule.Base, FixityRule.BeamToBeam];

    private readonly Dictionary<string, PhysicalMember> physical = building.Members.ToDictionary(m => m.Id);

    private sealed record Hinge(JointDecision Joint, Member Piece, double Turn);

    /// <param name="swings">Unwanted movements, each to its own scale.</param>
    /// <param name="least">The smallest turn, in radians, that counts. Null for shapes without a scale, in which only the largest does.</param>
    /// <returns>The frame with stiffer joints, or null if no joint that may be made rigid would help.</returns>
    public JoinedModel? Stiffen(JoinedModel frame, IEnumerable<Swing> swings, double? least, string problem, List<Finding> findings)
    {
        ILookup<(string, string), JointDecision> open = frame.Decisions.Where(d => May(d.FixityRule) && IsPinned(frame, d)).ToLookup(d => (d.Member, d.Node));
        if (open.Count == 0)
        {
            return null;
        }
        List<Hinge> chosen = [.. swings.SelectMany(s => Hinges(frame, s, open, least))];
        FixityRule? first = Order.Cast<FixityRule?>().FirstOrDefault(rule => chosen.Any(h => h.Joint.FixityRule == rule));
        if (first is not FixityRule kind)
        {
            return null;
        }
        Hinge[] hinges = [.. chosen.Where(h => h.Joint.FixityRule == kind).DistinctBy(h => h.Joint)];
        string what = kind switch
        {
            FixityRule.BeamToColumn => "joints between beams and columns",
            FixityRule.Base => "column bases",
            _ => "joints between beams",
        };
        JointDecision worst = hinges.MaxBy(h => h.Turn)!.Joint;
        string where = string.Join(", ", hinges.Select(h => physical[h.Joint.Member].Storey ?? "no storey").Distinct().Take(3));
        findings.Add(new(Severity.Warning, "joints-made-rigid", worst.Member, $"{hinges.Length} {what} ({where}) are taken as rigid. Pinned, the part around {physical[worst.Member].Name} {problem}. The frame needs such joints there, or bracing or walls that the file does not show. If walls hold the floors, set joints.floorsHeld in the project file."));
        return Apply(frame, [.. hinges.Select(h => h.Joint)]);
    }

    private bool May(FixityRule rule) => rule switch
    {
        FixityRule.BeamToColumn => choices.BeamToColumn,
        FixityRule.Base => choices.ColumnBase,
        FixityRule.BeamToBeam => choices.BeamToBeam,
        _ => JointChoice.Pinned,
    } == JointChoice.Auto;

    private static bool IsPinned(JoinedModel frame, JointDecision d) =>
        d.FixityRule == FixityRule.Base && d.Rule == JointRule.Ground ? !IsFixed(frame, d.Node) : d.Fixity == Fixity.Pinned;

    /// <summary>The joints that let a part go. Parts that move independently of each other are looked at one by one.</summary>
    private static List<Hinge> Hinges(JoinedModel frame, Swing swing, ILookup<(string, string), JointDecision> open, double? least)
    {
        Dictionary<string, Vec3> positions = frame.Nodes.ToDictionary(n => n.Id, n => n.Position);
        List<Hinge> all = [];
        foreach (Member m in frame.Members.Where(m => swing.Ends.ContainsKey(m.Id)))
        {
            foreach ((string node, Vec3 turn) in new[] { (m.Start, swing.Ends[m.Id].Start), (m.End, swing.Ends[m.Id].End) })
            {
                foreach (JointDecision d in open[(m.Source!, node)])
                {
                    // The ground does not turn. Elsewhere the member turns against the node; twist is not released.
                    Vec3 other = d.Rule == JointRule.Ground ? Vec3.Zero : swing.Nodes[node].Rotation;
                    Vec3 x = (positions[m.End] + m.EndOffset - positions[m.Start] - m.StartOffset).Normalized();
                    all.Add(new(d, m, (turn - (other - other.Dot(x) * x)).Length));
                }
            }
        }

        Hinge[] byTurn = [.. all.OrderByDescending(h => h.Turn)];
        double enough = least ?? Share * (byTurn.Length > 0 ? byTurn[0].Turn : 0);
        ILookup<string, string> next = frame.Members.SelectMany(m => new[] { (m.Start, m.End), (m.End, m.Start) }).ToLookup(p => p.Item1, p => p.Item2);
        HashSet<string> seen = [];
        List<Hinge> chosen = [];
        foreach (Hinge top in byTurn.TakeWhile(h => h.Turn >= enough && h.Turn > 0))
        {
            if (seen.Contains(top.Joint.Node))
            {
                continue;
            }
            HashSet<string> part = Part(top.Joint.Node);
            chosen.AddRange(byTurn.Where(h => h.Turn >= Share * top.Turn && part.Contains(h.Joint.Node) && !seen.Contains(h.Joint.Node)));
            seen.UnionWith(part);
        }
        return chosen;

        // Everything that goes along with this node: its neighbours, and on from there as far as nodes move at least a tenth as much.
        HashSet<string> Part(string from)
        {
            double most = next[from].Append(from).Max(n => swing.Nodes[n].Translation.Length);
            HashSet<string> part = [from, .. next[from]];
            Queue<string> edge = new(part);
            while (edge.TryDequeue(out string? node))
            {
                foreach (string n in next[node])
                {
                    if (swing.Nodes[n].Translation.Length >= 0.1 * most && part.Add(n))
                    {
                        edge.Enqueue(n);
                    }
                }
            }
            return part;
        }
    }

    private static bool IsFixed(JoinedModel frame, string node) => frame.Nodes.First(n => n.Id == node).Fixed == Freedoms.All;

    private static JoinedModel Apply(JoinedModel frame, HashSet<JointDecision> ends)
    {
        // The base of a column that stands on a beam is a joint like any other. Only the ground can hold a node.
        HashSet<string> bases = [.. ends.Where(d => d.Rule == JointRule.Ground).Select(d => d.Node)];
        HashSet<(string Member, string Node)> joints = [.. ends.Where(d => d.Rule != JointRule.Ground).Select(d => (d.Member, d.Node))];
        return frame with
        {
            Nodes = [.. frame.Nodes.Select(n => bases.Contains(n.Id) ? n with { Fixed = Freedoms.All } : n)],
            Members =
            [
                .. frame.Members.Select(m => m with
                {
                    StartRelease = joints.Contains((m.Source!, m.Start)) ? Freedoms.None : m.StartRelease,
                    EndRelease = joints.Contains((m.Source!, m.End)) ? Freedoms.None : m.EndRelease,
                }),
            ],
            Decisions =
            [
                .. frame.Decisions.Select(d => ends.Contains(d)
                    ? d with { Fixity = Fixity.Rigid, Explanation = d.Explanation + (d.FixityRule == FixityRule.Base ? " The base is taken as rigid" : " The joint is taken as rigid") + ", because the frame would be loose otherwise." }
                    : d),
            ],
        };
    }
}
