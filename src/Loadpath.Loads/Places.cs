using Loadpath.Model;

namespace Loadpath.Loads;

/// <summary>A stretch of a beam that no floor rests on, because it borders no bay.</summary>
/// <param name="Height">Mean height of its ends.</param>
/// <param name="Structure">A name for everything that hangs together with it.</param>
internal sealed record Idle(string Member, double Length, Point A, Point B, double Height, string Structure);

/// <summary>Idle beams near each other at one height. There may be a floor on them of which the file does not show enough.</summary>
/// <param name="Outline">The smallest convex area around them and around the heads of columns there that have no beam.</param>
internal sealed record Place(double Height, IReadOnlyList<Idle> Beams, IReadOnlyList<Point> Outline)
{
    /// <summary>What lies less than this apart in height, in metres, counts as one level.</summary>
    public const double SameLevel = 1;

    /// <param name="heads">Nodes without a beam.</param>
    public static List<Place> Of(IReadOnlyList<Idle> idle, IReadOnlyList<(Vec3 At, string Structure)> heads)
    {
        Sets<int> sets = new();
        for (int i = 0; i < idle.Count; i++)
        {
            for (int j = 0; j < i; j++)
            {
                if (idle[i].Structure == idle[j].Structure && Math.Abs(idle[i].Height - idle[j].Height) < SameLevel && Distance(idle[i], idle[j]) <= OpenSides.Widest)
                {
                    sets.Join(i, j);
                }
            }
        }
        return [.. Enumerable.Range(0, idle.Count).GroupBy(sets.Top).Select(g =>
        {
            Idle[] beams = [.. g.Select(i => idle[i])];
            double height = beams.Average(b => b.Height);
            IEnumerable<Point> posts = heads.Where(h => h.Structure == beams[0].Structure && Math.Abs(h.At.Z - height) < SameLevel).Select(h => Floors.Plan(h.At))
                .Where(p => beams.Any(b => Distance(p, b.A, b.B) <= OpenSides.Widest));
            return new Place(height, beams, Hull.Around([.. beams.SelectMany(b => new[] { b.A, b.B }), .. posts]));
        })];
    }

    /// <summary>Whether a point in plan is on one of the beams or between them.</summary>
    public bool Has(Point p) => Hull.Contains(Outline, p) || Beams.Any(b => Distance(p, b.A, b.B) < 0.5);

    // Of two stretches that do not cross, the nearest points include an end of one of them.
    private static double Distance(Idle a, Idle b) =>
        Math.Min(Math.Min(Distance(a.A, b.A, b.B), Distance(a.B, b.A, b.B)), Math.Min(Distance(b.A, a.A, a.B), Distance(b.B, a.A, a.B)));

    private static double Distance(Point p, Point a, Point b)
    {
        Point along = b - a;
        double t = along.Length == 0 ? 0 : Math.Clamp((p - a).Dot(along) / along.Dot(along), 0, 1);
        return (a + t * along - p).Length;
    }
}
