namespace Loadpath.Loads;

/// <summary>A beam in plan, with the heights of its ends.</summary>
internal readonly record struct Rod(Point A, Point B, double HeightA, double HeightB)
{
    public Point Along(double t) => A + t * (B - A);

    public double Height(double t) => HeightA + t * (HeightB - HeightA);
}

/// <summary>
/// Finds bays that lack one beam. A floor there can still span from one of the beams beside the gap to the other. A beam that ends
/// free, such as a cantilever of a balcony, would have no purpose without that floor. Where all beams around the gap carry other
/// bays, it may as well be a recess in the outline of the building.
/// </summary>
internal sealed class OpenSides
{
    /// <summary>No usual floor spans farther than this many metres from beam to beam.</summary>
    public const double Widest = 12;

    /// <summary>Beams run alongside each other if the angle between them is less than ten degrees.</summary>
    private const double Alongside = 0.17;

    /// <summary>A floor lies on beams of about one height, in metres.</summary>
    private const double OneHeight = 0.3;

    private const double Touch = 1e-3;

    private readonly IReadOnlyList<Rod> rods;
    private readonly bool[] freeA, freeB;

    /// <param name="closed">The bays that beams close.</param>
    public OpenSides(IReadOnlyList<Rod> rods, IReadOnlyList<List<Edge>> closed)
    {
        this.rods = rods;
        freeA = [.. rods.Select((r, i) => IsFree(i, r.A))];
        freeB = [.. rods.Select((r, i) => IsFree(i, r.B))];
        foreach ((List<Edge> face, Point span) in With(closed, free: true))
        {
            // A floor that has nowhere to rest is not a floor.
            if (Math.Abs(Spreading.OneWay(face, span).Sum(s => (s.To - s.From) * (s.WidthFrom + s.WidthTo) / 2 * (face[s.Edge].B - face[s.Edge].A).Length) / PlanarGraph.Area(face) - 1) < 1e-6)
            {
                Bays.Add((face, span));
            }
        }
        List<List<Edge>> known = [.. closed, .. Bays.Select(b => b.Face)];
        Gaps = [.. With(known, free: false).Select(b => b.Face).Where(f => f.Count(e => e.Line < 0) == 1 && !known.Any(k => Floors.Contains(k, Floors.Centre(f))))];
    }

    /// <summary>Bays with a beam that ends free, and the direction in which their floor spans. The line of an open side is -1.</summary>
    public List<(List<Edge> Face, Point Span)> Bays { get; } = [];

    /// <summary>Other places with beams on all sides but one.</summary>
    public IReadOnlyList<List<Edge>> Gaps { get; }

    private bool IsFree(int rod, Point end) => !rods.Where((_, i) => i != rod).Any(r =>
    {
        Point along = r.B - r.A;
        double t = Math.Clamp((end - r.A).Dot(along) / along.Dot(along), 0, 1);
        return (r.A + t * along - end).Length <= Touch;
    });

    /// <summary>The areas that come about if lines are drawn from the ends of beams to the beams beside them.</summary>
    private IEnumerable<(List<Edge> Face, Point Span)> With(IReadOnlyList<List<Edge>> known, bool free)
    {
        List<(Point From, Point To, Point Span)> lines = [];
        for (int i = 0; i < rods.Count; i++)
        {
            foreach (bool atB in new[] { false, true })
            {
                if (free && !(atB ? freeB[i] : freeA[i]))
                {
                    continue;
                }
                foreach (int side in new[] { 1, -1 })
                {
                    if (Across(i, atB, side) is { } line
                        && !lines.Exists(l => (l.From - line.To).Length <= Touch && (l.To - line.From).Length <= Touch)
                        && !known.Any(f => Floors.Contains(f, 0.5 * (line.From + line.To))))
                    {
                        lines.Add(line);
                    }
                }
            }
        }
        if (lines.Count == 0)
        {
            yield break;
        }
        foreach (List<Edge> face in PlanarGraph.Faces([.. rods.Select(r => (r.A, r.B)), .. lines.Select(l => (l.From, l.To))]))
        {
            if (face.Exists(e => e.Line >= rods.Count))
            {
                Point span = lines[face.Find(e => e.Line >= rods.Count).Line - rods.Count].Span;
                yield return ([.. face.Select(e => e.Line < rods.Count ? e : e with { Line = -1 })], span);
            }
        }
    }

    /// <summary>
    /// The line from the end of a beam, square to it, to the next beam, if that one runs alongside. If the next beam ends free a little
    /// farther out, the line goes there.
    /// </summary>
    private (Point From, Point To, Point Span)? Across(int rod, bool atB, int side)
    {
        (Point from, Point end, double height) = atB ? (rods[rod].A, rods[rod].B, rods[rod].HeightB) : (rods[rod].B, rods[rod].A, rods[rod].HeightA);
        Point outwards = 1 / (end - from).Length * (end - from);
        Point sight = side * new Point(-outwards.Y, outwards.X);
        double nearest = Widest;
        (int Rod, double Distance)? found = null;
        for (int i = 0; i < rods.Count; i++)
        {
            if (i == rod)
            {
                continue;
            }
            Point a = rods[i].A - end, along = rods[i].B - rods[i].A;
            double cross = sight.Cross(along), distance;
            if (Math.Abs(cross) <= 1e-6 * along.Length)
            {
                (double near, double far) = (Math.Min(a.Dot(sight), (a + along).Dot(sight)), Math.Max(a.Dot(sight), (a + along).Dot(sight)));
                if (Math.Abs(a.Cross(sight)) > Touch || far <= Touch)
                {
                    continue;
                }
                if (near <= Touch)
                {
                    return null; // a beam is there already
                }
                distance = near;
            }
            else
            {
                double t = a.Cross(sight) / cross;
                distance = a.Cross(along) / cross;
                if (distance <= Touch || Math.Max(-t, t - 1) * along.Length > Touch)
                {
                    continue;
                }
                if (distance <= nearest + Touch && Math.Abs(outwards.Cross(along)) <= Alongside * along.Length && Math.Abs(rods[i].Height(t) - height) <= OneHeight)
                {
                    found = (i, distance);
                }
            }
            nearest = Math.Min(nearest, distance);
        }
        if (found is not { } hit || hit.Distance > nearest + Touch)
        {
            return null;
        }
        Point foot = end + hit.Distance * sight;
        Rod other = rods[hit.Rod];
        (Point tip, bool ends) = (other.B - other.A).Dot(outwards) > 0 ? (other.B, freeB[hit.Rod]) : (other.A, freeA[hit.Rod]);
        bool reaches = ends && (tip - foot).Length <= hit.Distance && !rods.Any(r => Cross(r, end, tip));
        return (end, reaches ? tip : foot, sight);
    }

    private static bool Cross(Rod rod, Point a, Point b)
    {
        (Point u, Point v) = (b - a, rod.B - rod.A);
        double cross = u.Cross(v), least = 1e-3;
        return Math.Abs(cross) > 1e-9 * u.Length * v.Length
            && (rod.A - a).Cross(v) / cross > least && (rod.A - a).Cross(v) / cross < 1 - least
            && (rod.A - a).Cross(u) / cross > least && (rod.A - a).Cross(u) / cross < 1 - least;
    }
}
