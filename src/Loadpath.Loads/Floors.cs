using Loadpath.Model;

namespace Loadpath.Loads;

/// <summary>
/// Floor that a stretch of a member carries. A pressure times the width is a line load per metre of member.
/// </summary>
/// <param name="From">Distance from the start of the member.</param>
public sealed record Share(string Member, double From, double To, double WidthFrom, double WidthTo);

/// <summary>An area enclosed by beams.</summary>
/// <param name="Corners">In plan, anticlockwise.</param>
/// <param name="Area">In plan, square metres, without other bays that lie inside it.</param>
/// <param name="Span">How its load was spread; never Auto.</param>
/// <param name="IsRoof">Whether nothing lies above it.</param>
/// <param name="IsOpening">Whether it was left empty on request.</param>
/// <param name="Shares">Also of the beams around bays that lie inside it, for its floor ends there.</param>
public sealed record Bay(IReadOnlyList<Point> Corners, double Area, Span Span, bool IsRoof, bool IsOpening, IReadOnlyList<Share> Shares)
{
    /// <summary>Of the corners.</summary>
    public IReadOnlyList<double> Heights { get; init; } = [];

    /// <summary>Whether a beam is missing on one side, so that the floor has to span between the beams beside the gap.</summary>
    public bool IsOpen { get; init; }
}

/// <summary>Beams that hang together, with the bays between them.</summary>
/// <param name="Elevation">Mean height of its nodes.</param>
/// <param name="IsFlat">Whether it is level enough to act as a rigid plate.</param>
public sealed record Level(string Name, double Elevation, bool IsFlat, IReadOnlyList<string> Nodes, IReadOnlyList<Bay> Bays)
{
    public IReadOnlyList<string> Beams { get; init; } = [];

    /// <summary>Beams that slope too much for the level to act as a rigid plate.</summary>
    internal IReadOnlyList<string> Steep { get; init; } = [];

    /// <summary>What no floor rests on, except where the project says that there is none.</summary>
    internal IReadOnlyList<Idle> Idle { get; init; } = [];

    /// <summary>Areas in square metres that got no floor although there are beams on all sides but one. They may be recesses in the outline.</summary>
    internal IReadOnlyList<(double Area, IReadOnlyList<string> Beams)> Gaps { get; init; } = [];
}

/// <summary>Finds the floors of a frame. Building files often have no usable slabs, but the beams give the bays away.</summary>
public static class Floors
{
    /// <param name="isBeam">Which members can carry a floor.</param>
    /// <param name="storey">Name of the storey a member belongs to, or null.</param>
    /// <param name="openings">
    /// Points in bays without a floor, such as stairs and shafts, or beside beams that carry none. Z picks the level, within a metre.
    /// Where one bay lies inside another, the inner one is meant.
    /// </param>
    /// <returns>Lowest first. Levels without a bay are included, and sloping beams that lead from one level to another are left out.</returns>
    public static IReadOnlyList<Level> Find(
        AnalysisModel frame, Func<Member, bool> isBeam, Func<Member, string?> storey, Span span, IReadOnlyList<Vec3> openings)
    {
        Dictionary<string, Vec3> at = frame.Nodes.ToDictionary(n => n.Id, n => n.Position);
        Sets<string> structures = Structures(frame);
        Member[] beams = [.. frame.Members.Where(m => isBeam(m) && PlanLength(m) > 0.1 * (at[m.End] - at[m.Start]).Length)];
        Draft[] found = [.. Layers.Of(frame, beams, at).Select(group => new Draft(group, at)).OrderBy(d => d.Elevation)];

        // Beams that stand free inside a bay close bays of their own there, whose floor is not that of the bay around them.
        (Draft Level, Face Face)[] faces = [.. found.SelectMany(d => d.Faces.Select(f => (d, f)))];
        ILookup<Face?, (Draft Level, Face Face)> inside = faces.ToLookup(i => faces.Select(o => o.Face).Where(o => Surrounds(o, i.Face)).MinBy(o => o.Area));

        Idle[][] idle = [.. found.Select(d => d.Idle().Select(i => new Idle(
            d.Beams[i.Rod].Id, (i.To - i.From) * Length(d.Beams[i.Rod]), d.Rods[i.Rod].Along(i.From), d.Rods[i.Rod].Along(i.To),
            d.Rods[i.Rod].Height((i.From + i.To) / 2), structures.Top(d.Beams[i.Rod].Start))).ToArray())];
        HashSet<string> carrying = [.. beams.SelectMany(m => new[] { m.Start, m.End })];
        List<Place> places = Place.Of([.. idle.SelectMany(i => i)], Heads(frame, carrying, structures));
        Vec3[] elsewhere = [.. openings.Where(o => !faces.Any(f => IsIn(o, f.Face)))];
        HashSet<Idle> meant = [.. places.Where(p => elsewhere.Any(o => Math.Abs(o.Z - p.Height) < Place.SameLevel && p.Has(Plan(o)))).SelectMany(p => p.Beams)];
        HashSet<string> around = [.. found.SelectMany(d => d.Gaps.Where(f => openings.Any(o => IsIn(o, f))).SelectMany(d.Around))];
        return [.. found.Select((d, i) => ToLevel(d) with { Idle = [.. idle[i].Where(b => !meant.Contains(b) && !around.Contains(b.Member))] })];

        double PlanLength(Member m) => (Plan(at[m.End]) - Plan(at[m.Start])).Length;

        double Length(Member m) => (at[m.End] + m.EndOffset - at[m.Start] - m.StartOffset).Length;

        Level ToLevel(Draft level)
        {
            string[] nodes = [.. level.Beams.SelectMany(m => new[] { m.Start, m.End }).Distinct().Order(StringComparer.Ordinal)];
            string[] steep = [.. level.Beams.Where(m => Math.Abs(at[m.End].Z - at[m.Start].Z) > 0.02 * PlanLength(m)).Select(m => m.Id)];
            bool flat = steep.Length == 0 && nodes.Max(n => at[n].Z) - nodes.Min(n => at[n].Z) < 1;
            string name = level.Beams.Select(storey).OfType<string>().GroupBy(s => s).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
                .FirstOrDefault()?.Key ?? FormattableString.Invariant($"Level {level.Elevation:+0.00;-0.00}");
            List<Bay> bays = [.. level.Closed.Select(f => ToBay(f, level, null, !IsBelowSomething(f, level)))];
            // A balcony has nothing above it, but it is a floor like the one it hangs on.
            HashSet<int> floored = [.. level.Closed.Zip(bays).Where(p => !p.Second.IsRoof).SelectMany(p => p.First.Edges).Select(e => e.Line)];
            foreach ((Face face, Point across) in level.Open)
            {
                bool roof = !IsBelowSomething(face, level) && !face.Edges.Exists(e => floored.Contains(e.Line));
                bays.Add(ToBay(face, level, across, roof) with { IsOpen = true });
            }
            return new Level(name, level.Elevation, flat, nodes, bays)
            {
                Beams = [.. level.Beams.Select(m => m.Id)],
                Steep = steep,
                Gaps = [.. level.Gaps.Where(f => !openings.Any(o => IsIn(o, f))).Select(f => (f.Area, level.Around(f)))],
            };
        }

        // Beams above it that enclose nothing show as well that it is not the roof.
        bool IsBelowSomething(Face face, Draft level)
        {
            Point centre = Centre(face.Edges);
            return found.Any(d => d != level && d.Faces.Any(f => f.Heights.Max() > face.Height + Place.SameLevel && Contains(f.Edges, centre)))
                || places.Any(p => p.Height > face.Height + Place.SameLevel && Hull.Contains(p.Outline, centre));
        }

        Bay ToBay(Face face, Draft level, Point? across, bool roof)
        {
            bool opening = openings.Any(o => IsIn(o, face) && !faces.Any(f => f.Face.Area < (1 - 1e-6) * face.Area && IsIn(o, f.Face)));
            (Draft Level, Edge Edge)[] sides =
            [
                .. face.Edges.Select(e => (level, e)),
                .. inside[face].SelectMany(i => Enumerable.Reverse(i.Face.Edges).Select(e => (i.Level, new Edge(e.Line, e.To, e.From, e.B, e.A)))),
            ];
            Edge[] edges = [.. sides.Select(s => s.Edge)];
            (Span used, List<Strip> strips) = across is Point direction ? (Span.OneWay, Spreading.OneWay(edges, direction)) : Spreading.Spread(edges, span);
            List<Share> shares = [];
            foreach (Strip s in opening ? [] : strips)
            {
                Edge e = edges[s.Edge];
                Member m = sides[s.Edge].Level.Beams[e.Line];
                double length = Length(m);
                double from = e.From + s.From * (e.To - e.From);
                double to = e.From + s.To * (e.To - e.From);
                double slope = PlanLength(m) / length; // the load of a metre in plan rests on more than a metre of a sloping beam
                shares.Add(from < to
                    ? new Share(m.Id, from * length, to * length, slope * s.WidthFrom, slope * s.WidthTo)
                    : new Share(m.Id, to * length, from * length, slope * s.WidthTo, slope * s.WidthFrom));
            }
            return new Bay([.. face.Edges.Select(e => e.A)], face.Area - inside[face].Sum(i => i.Face.Area), used, roof, opening, shares) { Heights = face.Heights };
        }

        static bool IsIn(Vec3 opening, Face face) => Math.Abs(opening.Z - face.Height) < Place.SameLevel && Contains(face.Edges, Plan(opening));
    }

    /// <summary>Whether one lies inside the other on the same level. It may touch the edge, for within a millimetre nothing is joined.</summary>
    private static bool Surrounds(Face outer, Face inner)
    {
        if (inner.Area >= outer.Area || Math.Abs(inner.Height - outer.Height) > Layers.Storey)
        {
            return false;
        }
        Point centre = Centre(inner.Edges);
        Point[] corners = [.. inner.Edges.Select(e => e.A + 2e-3 / (centre - e.A).Length * (centre - e.A))];
        return corners.All(c => Contains(outer.Edges, c))
            && !corners.Where((a, i) => outer.Edges.Exists(e => Cross(a, corners[(i + 1) % corners.Length], e))).Any();

        static bool Cross(Point a, Point b, Edge e) =>
            (b - a).Cross(e.A - a) > 0 != (b - a).Cross(e.B - a) > 0 && (e.B - e.A).Cross(a - e.A) > 0 != (e.B - e.A).Cross(b - e.A) > 0;
    }

    /// <summary>Nodes that hang together through members, whatever kind they are.</summary>
    internal static Sets<string> Structures(AnalysisModel frame)
    {
        Sets<string> structures = new();
        foreach (Member m in frame.Members)
        {
            structures.Join(m.Start, m.End);
        }
        return structures;
    }

    /// <summary>Nodes above the ground without a beam.</summary>
    internal static List<(Vec3 At, string Structure)> Heads(AnalysisModel frame, HashSet<string> carrying, Sets<string> structures) =>
        [.. frame.Nodes.Where(n => !carrying.Contains(n.Id) && n.Fixed == Freedoms.None).Select(n => (n.Position, structures.Top(n.Id)))];

    internal static Point Plan(Vec3 v) => new(v.X, v.Y);

    internal static Point Centre(List<Edge> face)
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

    internal static bool Contains(List<Edge> face, Point p)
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

    /// <summary>An area between beams, before anything is known about what lies above it.</summary>
    /// <param name="Heights">Of the corners at which the edges start.</param>
    private sealed record Face(List<Edge> Edges, double[] Heights)
    {
        public double Area { get; } = PlanarGraph.Area(Edges);

        public double Height { get; } = Heights.Average();
    }

    /// <summary>The beams of a level and the areas between them.</summary>
    private sealed class Draft
    {
        public Draft(List<Member> beams, Dictionary<string, Vec3> at)
        {
            Beams = beams;
            Elevation = beams.SelectMany(m => new[] { m.Start, m.End }).Distinct().Average(n => at[n].Z);
            Rods = [.. beams.Select(m => new Rod(Plan(at[m.Start]), Plan(at[m.End]), at[m.Start].Z, at[m.End].Z))];
            List<List<Edge>> closed = PlanarGraph.Faces([.. Rods.Select(r => (r.A, r.B))]);
            OpenSides open = new(Rods, closed);
            Closed = [.. closed.Select(ToFace)];
            Open = [.. open.Bays.Select(b => (ToFace(b.Face), b.Span))];
            Gaps = [.. open.Gaps.Select(ToFace)];
        }

        public List<Member> Beams { get; }

        public double Elevation { get; }

        public Rod[] Rods { get; }

        public Face[] Closed { get; }

        public (Face Face, Point Span)[] Open { get; }

        public Face[] Gaps { get; }

        /// <summary>The beams on its edge.</summary>
        public IReadOnlyList<string> Around(Face face) => [.. face.Edges.Where(e => e.Line >= 0).Select(e => Beams[e.Line].Id).Distinct()];

        public IEnumerable<Face> Faces => Closed.Concat(Open.Select(o => o.Face));

        /// <summary>The stretches of its beams that border no bay, from 0 at the start of the beam to 1 at its end.</summary>
        public IEnumerable<(int Rod, double From, double To)> Idle()
        {
            ILookup<int, (double From, double To)> used = Faces.SelectMany(f => f.Edges).ToLookup(e => e.Line, e => (Math.Min(e.From, e.To), Math.Max(e.From, e.To)));
            for (int i = 0; i < Rods.Length; i++)
            {
                double least = 0.1 / (Rods[i].B - Rods[i].A).Length, last = 0; // shorter ones are where members are drawn past each other
                foreach ((double from, double to) in used[i].Order().Append((1, 1)))
                {
                    if (from - last > least)
                    {
                        yield return (i, last, from);
                    }
                    last = Math.Max(last, to);
                }
            }
        }

        private Face ToFace(List<Edge> edges)
        {
            double[] heights = new double[edges.Count];
            for (int i = 0; i < edges.Count; i++)
            {
                // An open side has no height of its own, but the edge before it ends there.
                Edge before = edges[(i + edges.Count - 1) % edges.Count];
                heights[i] = edges[i].Line >= 0 ? Rods[edges[i].Line].Height(edges[i].From) : before.Line >= 0 ? Rods[before.Line].Height(before.To) : double.NaN;
            }
            double mean = heights.Where(h => !double.IsNaN(h)).Average();
            return new(edges, [.. heights.Select(h => double.IsNaN(h) ? mean : h)]);
        }
    }
}
