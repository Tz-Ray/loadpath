using Loadpath.Joining;
using Loadpath.Loads;
using Loadpath.Model;
using Loadpath.Steel;

namespace Loadpath.Cli;

/// <summary>Consecutive pieces of one physical member that are checked as one.</summary>
/// <param name="Id">The physical member's identifier if this is all of it, otherwise with "/first" or "/first-last".</param>
/// <param name="Pieces">In order. <paramref name="From"/> says how far each starts from the start of the run.</param>
/// <param name="Floored">Whether a floor rests on it all along.</param>
/// <param name="Free">The end that is joined to nothing, or null.</param>
internal sealed record Run(string Id, PhysicalMember Source, IReadOnlyList<Member> Pieces, IReadOnlyList<double> From, double Length, bool Floored, MemberEnd? Free)
{
    /// <summary>Where something keeps the member from moving along its local y, without the ends.</summary>
    public IReadOnlyList<double> HeldAlongY { get; init; } = [];

    public IReadOnlyList<double> HeldAlongZ { get; init; } = [];

    public IReadOnlyList<double> HeldFromTurning { get; init; } = [];

    public IReadOnlyList<Station> Stations(AnalysisResult result) =>
        [.. Pieces.SelectMany((p, i) => result.Members[p.Id].Stations.Select(s => s with { At = Math.Min(From[i] + s.At, Length) }))];
}

/// <summary>
/// Cuts members into runs that buckle by themselves. A member that joins another one holds it in the direction of its own axis:
/// a secondary beam keeps a girder from moving sideways but not from sagging, so the girder is one run. A column is cut at every
/// floor, where beams or the floor hold it in both directions.
/// </summary>
internal static class Runs
{
    /// <summary>A member at a flatter angle than 30 degrees to a direction holds in that direction.</summary>
    private const double Holds = 0.5;

    public static List<Run> Of(PhysicalModel building, JoinedModel joined, AnalysisModel model, IReadOnlyList<Level> levels)
    {
        Dictionary<string, PhysicalMember> physical = building.Members.ToDictionary(m => m.Id);
        Dictionary<string, Node> nodes = model.Nodes.ToDictionary(n => n.Id);
        ILookup<string, (string Source, Vec3 Axis)> at = model.Members
            .SelectMany(m => new[] { (Node: m.Start, m), (Node: m.End, m) }).ToLookup(p => p.Node, p => (p.m.Source!, Axis(p.m)));
        HashSet<string> plates = [.. model.Diaphragms.SelectMany(d => d.Nodes)];
        HashSet<string> floored = [.. levels.SelectMany(l => l.Bays).SelectMany(b => b.Shares).Select(s => s.Member)];
        HashSet<(string, MemberEnd)> loose = [.. joined.Decisions.Where(d => d.Rule == JointRule.Loose).Select(d => (d.Member, d.End))];

        List<Run> runs = [];
        foreach (IGrouping<string, Member> member in model.Members.GroupBy(m => m.Source!))
        {
            Member[] pieces = [.. member];
            Vec3 x = Axis(pieces[0]);
            Vec3 y = pieces[0].Up.Cross(x).Normalized();
            Vec3 z = x.Cross(y);
            int first = 0;
            List<double> from = [0];
            List<double> alongY = [], alongZ = [], turning = [];
            for (int i = 0; i < pieces.Length; i++)
            {
                double end = from[^1] + Length(pieces[i]);
                bool last = i == pieces.Length - 1;
                (bool holdsY, bool holdsZ, bool holdsTurning) = last ? (true, true, true) : Held(pieces[i].End);
                if (!holdsY || !holdsZ)
                {
                    from.Add(end);
                    AddIf(holdsY, alongY);
                    AddIf(holdsZ, alongZ);
                    AddIf(holdsTurning, turning);
                    continue;
                }
                string id = first == 0 && last ? member.Key : first == i ? pieces[i].Id : $"{member.Key}/{first + 1}-{i + 1}";
                MemberEnd? free = first == 0 && loose.Contains((member.Key, MemberEnd.Start)) ? MemberEnd.Start
                    : last && loose.Contains((member.Key, MemberEnd.End)) ? MemberEnd.End : null;
                Member[] own = pieces[first..(i + 1)];
                runs.Add(new(id, physical[member.Key], own, [.. from], end, own.All(p => floored.Contains(p.Id)), free)
                {
                    HeldAlongY = [.. alongY],
                    HeldAlongZ = [.. alongZ],
                    HeldFromTurning = [.. turning],
                });
                first = i + 1;
                from = [0];
                alongY.Clear();
                alongZ.Clear();
                turning.Clear();

                void AddIf(bool holds, List<double> places)
                {
                    if (holds)
                    {
                        places.Add(end);
                    }
                }
            }

            (bool Y, bool Z, bool Turning) Held(string node)
            {
                (bool byY, bool byZ, bool byTurning) = (false, false, false);
                foreach ((string source, Vec3 axis) in at[node])
                {
                    if (source != member.Key)
                    {
                        byY |= Math.Abs(axis.Dot(y)) > Holds;
                        byZ |= Math.Abs(axis.Dot(z)) > Holds;
                        byTurning |= Math.Abs(axis.Dot(x)) < Math.Sqrt(1 - Holds * Holds);
                    }
                }
                // A floor plate holds everything in it sideways, and so does the ground.
                bool sideways = plates.Contains(node) || nodes[node].Fixed.HasFlag(Freedoms.X | Freedoms.Y);
                bool up = nodes[node].Fixed.HasFlag(Freedoms.Z);
                return (byY || Holding(y), byZ || Holding(z), byTurning);

                bool Holding(Vec3 d) => (sideways && Math.Abs(d.Z) < Holds) || (up && Math.Abs(d.Z) > Holds);
            }
        }
        return runs;

        Vec3 Axis(Member m) => (nodes[m.End].Position + m.EndOffset - nodes[m.Start].Position - m.StartOffset).Normalized();

        double Length(Member m) => (nodes[m.End].Position + m.EndOffset - nodes[m.Start].Position - m.StartOffset).Length;
    }

    /// <summary>The longest stretch between points that are held, the ends included.</summary>
    public static double Longest(IReadOnlyList<double> held, double length)
    {
        double longest = 0, last = 0;
        foreach (double at in held.Append(length))
        {
            longest = Math.Max(longest, at - last);
            last = at;
        }
        return longest;
    }
}
