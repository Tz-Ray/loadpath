using Loadpath.Model;

namespace Loadpath.Cli;

/// <summary>A piece in a line, which may run against the line's direction.</summary>
internal readonly record struct Link(Member Piece, bool Turned)
{
    public string From => Turned ? Piece.End : Piece.Start;

    public string To => Turned ? Piece.Start : Piece.End;
}

/// <summary>
/// Members that go on from one into the next, straight and rigidly, like the parts of a spliced beam. They buckle and sag as one,
/// whatever number of parts they were drawn in.
/// </summary>
/// <param name="Nodes">One more than there are links.</param>
/// <param name="At">How far each node is from the start of the line.</param>
/// <param name="Side">A direction across the line: horizontal if the line lies, otherwise the first member's own y.</param>
/// <param name="Rise">The other direction across: upwards if the line lies, otherwise the first member's own z.</param>
/// <param name="Lies">Whether it is a beam or a rafter rather than a column.</param>
internal sealed record Line(IReadOnlyList<Link> Links, IReadOnlyList<string> Nodes, IReadOnlyList<double> At, Vec3 Side, Vec3 Rise, bool Lies)
{
    /// <summary>Lines that go on in directions less than 6 degrees apart are straight.</summary>
    private const double Straight = 0.995;

    /// <summary>Steeper than 45 degrees, a member stands.</summary>
    private const double Steep = 0.7;

    public double Length => At[^1];

    public static List<Line> Of(AnalysisModel model)
    {
        Dictionary<string, Vec3> at = model.Nodes.ToDictionary(n => n.Id, n => n.Position);
        Member[][] members = [.. model.Members.GroupBy(m => m.Source!).Select(g => g.ToArray())];
        Dictionary<(int Member, bool End), (int Member, bool End)> next = Splices(members, at);
        bool[] done = new bool[members.Length];
        List<Line> lines = [];
        for (int m = 0; m < members.Length; m++)
        {
            if (done[m])
            {
                continue;
            }
            // Back to where the line begins, then along it.
            (int Member, bool End) first = (m, false);
            while (next.TryGetValue(first, out (int Member, bool End) before) && before.Member != m)
            {
                first = (before.Member, !before.End);
            }
            List<Link> links = [];
            for ((int Member, bool End)? here = first; here is var (member, end) && !done[member]; here = next.TryGetValue((member, !end), out var after) ? after : null)
            {
                done[member] = true;
                links.AddRange(end ? members[member].Reverse().Select(p => new Link(p, true)) : members[member].Select(p => new Link(p, false)));
            }
            lines.Add(Along(links, at));
        }
        return lines;
    }

    private static Line Along(List<Link> links, Dictionary<string, Vec3> at)
    {
        List<double> places = [0];
        foreach (Link link in links)
        {
            places.Add(places[^1] + Axis(link.Piece, at).Length);
        }
        Vec3 along = links.Aggregate(Vec3.Zero, (sum, l) => sum + (l.Turned ? -1 : 1) * Axis(l.Piece, at)).Normalized();
        bool lies = Math.Abs(along.Z) < Steep;
        Vec3 side = lies ? Vec3.UnitZ.Cross(along).Normalized() : links[0].Piece.Up.Cross(along).Normalized();
        return new(links, [links[0].From, .. links.Select(l => l.To)], places, side, along.Cross(side), lies);
    }

    /// <summary>For each member end that goes on into another member: which end of which member that is.</summary>
    private static Dictionary<(int, bool), (int, bool)> Splices(Member[][] members, Dictionary<string, Vec3> at)
    {
        ILookup<string, (int Member, bool End, Vec3 Outward)> rigid = members.SelectMany((m, i) => new[]
        {
            (Node: m[0].Start, Release: m[0].StartRelease, Member: i, End: false, Outward: -Axis(m[0], at).Normalized()),
            (Node: m[^1].End, Release: m[^1].EndRelease, Member: i, End: true, Outward: Axis(m[^1], at).Normalized()),
        }).Where(e => (e.Release & Freedoms.Rotations) == 0).ToLookup(e => e.Node, e => (e.Member, e.End, e.Outward));
        Dictionary<(int, bool), (int, bool)> next = [];
        foreach (var node in rigid)
        {
            (int Member, bool End, Vec3 Outward)[] ends = [.. node];
            var pairs = ends.SelectMany((a, i) => ends.Skip(i + 1).Where(b => a.Member != b.Member).Select(b => (a, b, Turn: a.Outward.Dot(b.Outward))));
            foreach (var (a, b, _) in pairs.Where(p => p.Turn < -Straight).OrderBy(p => p.Turn))
            {
                if (!next.ContainsKey((a.Member, a.End)) && !next.ContainsKey((b.Member, b.End)))
                {
                    next[(a.Member, a.End)] = (b.Member, b.End);
                    next[(b.Member, b.End)] = (a.Member, a.End);
                }
            }
        }
        return next;
    }

    public static Vec3 Axis(Member m, IReadOnlyDictionary<string, Vec3> at) => at[m.End] + m.EndOffset - at[m.Start] - m.StartOffset;

    /// <summary>
    /// Which nodes hold a lying line up. The drawing does not tell: a post under a girder and a post on it look alike. The forces do.
    /// Under all gravity loads a support pushes up, while a load pushes down, and so does a neighbour that needs support itself.
    /// </summary>
    /// <param name="gravity">First-order results for the gravity loads, which are added up.</param>
    public bool[] Supports(IReadOnlyList<AnalysisResult> gravity, IReadOnlyDictionary<string, Vec3> at)
    {
        // What props a line with less than a tenth of the greatest support is more likely to lean on it.
        const double Share = 0.1;
        double[] up = new double[Nodes.Count];
        foreach (AnalysisResult load in gravity)
        {
            for (int i = 0; i < Links.Count; i++)
            {
                (Member piece, bool turned) = Links[i];
                IReadOnlyList<Station> stations = load.Members[piece.Id].Stations;
                Vec3 x = Axis(piece, at).Normalized();
                Vec3 y = piece.Up.Cross(x).Normalized();
                // The force inside is what the part towards the end does to the part towards the start.
                up[turned ? i + 1 : i] -= Upward(stations[0].Forces);
                up[turned ? i : i + 1] += Upward(stations[^1].Forces);

                double Upward(InnerForces f) => (f.N * x + f.Vy * y + f.Vz * x.Cross(y)).Z;
            }
        }
        double most = up.Max();
        return most > 0 ? [.. up.Select(u => u > Share * most)] : [.. up.Select((_, i) => i == 0 || i == up.Length - 1)];
    }
}
