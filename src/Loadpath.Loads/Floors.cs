using Loadpath.Model;

namespace Loadpath.Loads;

/// <summary>
/// Floor that a stretch of a member carries. A pressure times the width is a line load per metre of member.
/// </summary>
/// <param name="From">Distance from the start of the member.</param>
public sealed record Share(string Member, double From, double To, double WidthFrom, double WidthTo);

/// <summary>An area enclosed by beams.</summary>
/// <param name="Corners">In plan, anticlockwise.</param>
/// <param name="Area">In plan, square metres.</param>
/// <param name="Span">How its load was spread; never Auto.</param>
/// <param name="IsRoof">Whether nothing lies above it.</param>
/// <param name="IsOpening">Whether it was left empty on request.</param>
public sealed record Bay(IReadOnlyList<Point> Corners, double Area, Span Span, bool IsRoof, bool IsOpening, IReadOnlyList<Share> Shares);

/// <summary>Beams that hang together, with the bays between them.</summary>
/// <param name="Elevation">Mean height of its nodes.</param>
/// <param name="IsFlat">Whether it is level enough to act as a rigid plate.</param>
public sealed record Level(string Name, double Elevation, bool IsFlat, IReadOnlyList<string> Nodes, IReadOnlyList<Bay> Bays);

/// <summary>Finds the floors of a frame. Building files often have no usable slabs, but the beams give the bays away.</summary>
public static class Floors
{
    /// <param name="isBeam">Which members can carry a floor.</param>
    /// <param name="storey">Name of the storey a member belongs to, or null.</param>
    /// <param name="openings">Points in bays without a floor, such as stairs and shafts. Z picks the level, within a metre.</param>
    /// <returns>Lowest first. Levels without a bay are included.</returns>
    public static IReadOnlyList<Level> Find(
        AnalysisModel frame, Func<Member, bool> isBeam, Func<Member, string?> storey, Span span, IReadOnlyList<Vec3> openings)
    {
        Dictionary<string, Vec3> at = frame.Nodes.ToDictionary(n => n.Id, n => n.Position);
        Member[] beams = [.. frame.Members.Where(m => isBeam(m) && PlanLength(m) > 0.1 * (at[m.End] - at[m.Start]).Length)];
        List<(List<Member> Beams, double Elevation, List<List<Edge>> Faces)> found = [];
        foreach (List<Member> group in Connected(beams))
        {
            double elevation = group.SelectMany(m => new[] { m.Start, m.End }).Distinct().Average(n => at[n].Z);
            found.Add((group, elevation, PlanarGraph.Faces([.. group.Select(m => (Plan(at[m.Start]), Plan(at[m.End])))])));
        }
        found.Sort((a, b) => a.Elevation.CompareTo(b.Elevation));
        return [.. found.Select(ToLevel)];

        double PlanLength(Member m) => (Plan(at[m.End]) - Plan(at[m.Start])).Length;

        Level ToLevel((List<Member> Beams, double Elevation, List<List<Edge>> Faces) level)
        {
            string[] nodes = [.. level.Beams.SelectMany(m => new[] { m.Start, m.End }).Distinct().Order(StringComparer.Ordinal)];
            bool flat = level.Beams.All(m => Math.Abs(at[m.End].Z - at[m.Start].Z) <= 0.02 * PlanLength(m))
                && nodes.Max(n => at[n].Z) - nodes.Min(n => at[n].Z) < 1;
            string name = level.Beams.Select(storey).OfType<string>().GroupBy(s => s).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
                .FirstOrDefault()?.Key ?? FormattableString.Invariant($"Level {level.Elevation:+0.00;-0.00}");
            return new Level(name, level.Elevation, flat, nodes, [.. level.Faces.Select(f => ToBay(f, level.Beams, level.Elevation))]);
        }

        Bay ToBay(List<Edge> face, List<Member> members, double elevation)
        {
            (Span used, List<Strip> strips) = Spreading.Spread(face, span);
            Point centre = Centre(face);
            bool roof = !found.Any(l => l.Elevation > elevation + 1 && l.Faces.Any(f => Contains(f, centre)));
            bool opening = openings.Any(o => Math.Abs(o.Z - elevation) < 1 && Contains(face, new Point(o.X, o.Y)));
            List<Share> shares = [];
            foreach (Strip s in opening ? [] : strips)
            {
                Edge e = face[s.Edge];
                Member m = members[e.Line];
                double length = (at[m.End] + m.EndOffset - at[m.Start] - m.StartOffset).Length;
                double from = e.From + s.From * (e.To - e.From);
                double to = e.From + s.To * (e.To - e.From);
                double slope = PlanLength(m) / length; // the load of a metre in plan rests on more than a metre of a sloping beam
                shares.Add(from < to
                    ? new Share(m.Id, from * length, to * length, slope * s.WidthFrom, slope * s.WidthTo)
                    : new Share(m.Id, to * length, from * length, slope * s.WidthTo, slope * s.WidthFrom));
            }
            return new Bay([.. face.Select(e => e.A)], PlanarGraph.Area(face), used, roof, opening, shares);
        }
    }

    internal static Point Plan(Vec3 v) => new(v.X, v.Y);

    private static Point Centre(List<Edge> face)
    {
        double sum = 0;
        Point centre = default;
        Point origin = face[0].A;
        foreach (Edge e in face)
        {
            (Point a, Point b) = (e.A - origin, e.B - origin);
            double part = a.Cross(b);
            sum += part;
            centre += part / 3 * (a + b);
        }
        return origin + 1 / sum * centre;
    }

    private static bool Contains(List<Edge> face, Point p)
    {
        bool inside = false;
        foreach (Edge e in face)
        {
            if (e.A.Y > p.Y != e.B.Y > p.Y && p.X < e.A.X + (p.Y - e.A.Y) / (e.B.Y - e.A.Y) * (e.B.X - e.A.X))
            {
                inside = !inside;
            }
        }
        return inside;
    }

    private static IEnumerable<List<Member>> Connected(Member[] members)
    {
        Dictionary<string, string> above = [];
        foreach (Member m in members)
        {
            above[Top(m.Start)] = Top(m.End);
        }
        return members.GroupBy(m => Top(m.Start)).Select(g => g.ToList());

        string Top(string node)
        {
            while (above.TryGetValue(node, out string? next) && next != node)
            {
                node = next;
            }
            return node;
        }
    }
}
