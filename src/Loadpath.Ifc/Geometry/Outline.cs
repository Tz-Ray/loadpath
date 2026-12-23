namespace Loadpath.Ifc;

/// <summary>The outline of a section with its holes. The outside runs counter-clockwise and holes run clockwise.</summary>
internal sealed class Outline
{
    /// <summary>Points closer than this, in metres, are one point.</summary>
    private const double SamePoint = 1e-7;

    private Outline(IReadOnlyList<P2> outer, IReadOnlyList<IReadOnlyList<P2>> holes)
    {
        Outer = outer;
        Holes = holes;
        double signedArea = SignedArea(outer) + holes.Sum(SignedArea);
        Area = signedArea;
        P2 reference = outer[0];
        P2 moment = new(0, 0);
        foreach (IReadOnlyList<P2> loop in holes.Prepend(outer))
        {
            moment += FirstMoment(loop, reference);
        }

        Centroid = reference + 1 / signedArea * moment;
        Min = new P2(outer.Min(p => p.X), outer.Min(p => p.Y));
        Max = new P2(outer.Max(p => p.X), outer.Max(p => p.Y));
    }

    public IReadOnlyList<P2> Outer { get; }

    public IReadOnlyList<IReadOnlyList<P2>> Holes { get; }

    /// <summary>Area without the holes.</summary>
    public double Area { get; }

    public P2 Centroid { get; }

    public P2 Min { get; }

    public P2 Max { get; }

    public P2 Size => Max - Min;

    /// <summary>Cleans the loops and puts them in order; null if nothing with an area is left.</summary>
    public static Outline? Create(IReadOnlyList<P2> outer, IReadOnlyList<IReadOnlyList<P2>> holes)
    {
        List<P2> outside = Oriented(Simplified(outer), 1);
        List<IReadOnlyList<P2>> inside = [.. holes.Select(hole => Oriented(Simplified(hole), -1)).Where(hole => hole.Count >= 3)];
        if (outside.Count < 3)
        {
            return null;
        }

        double area = SignedArea(outside) + inside.Sum(SignedArea);
        return area > SamePoint * SamePoint && double.IsFinite(area) ? new Outline(outside, inside) : null;
    }

    public Outline? Transformed(Func<P2, P2> map) =>
        Create([.. Outer.Select(map)], [.. Holes.Select(hole => (IReadOnlyList<P2>)[.. hole.Select(map)])]);

    /// <summary>Direction of the longest edge of the outside.</summary>
    public P2 LongestEdge()
    {
        P2 longest = new(0, 0);
        for (int i = 0, j = Outer.Count - 1; i < Outer.Count; j = i++)
        {
            P2 edge = Outer[i] - Outer[j];
            longest = edge.Length > longest.Length * (1 + 1e-9) ? edge : longest;
        }

        return 1 / longest.Length * longest;
    }

    /// <summary>How far the outside reaches along a direction.</summary>
    public double Extent(P2 direction) => Outer.Max(p => p.Dot(direction)) - Outer.Min(p => p.Dot(direction));

    /// <summary>Area of a loop: positive if it runs counter-clockwise.</summary>
    public static double SignedArea(IReadOnlyList<P2> loop)
    {
        double twice = 0;
        for (int i = 1; i + 1 < loop.Count; i++)
        {
            twice += (loop[i] - loop[0]).Cross(loop[i + 1] - loop[0]);
        }

        return twice / 2;
    }

    public static bool Contains(IReadOnlyList<P2> loop, P2 point)
    {
        bool inside = false;
        for (int i = 0, j = loop.Count - 1; i < loop.Count; j = i++)
        {
            P2 a = loop[i];
            P2 b = loop[j];
            if (a.Y > point.Y != b.Y > point.Y && point.X < a.X + (point.Y - a.Y) / (b.Y - a.Y) * (b.X - a.X))
            {
                inside = !inside;
            }
        }

        return inside;
    }

    public static double Distance(IReadOnlyList<P2> loop, P2 point)
    {
        double nearest = double.PositiveInfinity;
        for (int i = 0, j = loop.Count - 1; i < loop.Count; j = i++)
        {
            P2 edge = loop[i] - loop[j];
            double along = Math.Clamp((point - loop[j]).Dot(edge) / Math.Max(edge.Dot(edge), double.Epsilon), 0, 1);
            nearest = Math.Min(nearest, (point - loop[j] - along * edge).Length);
        }

        return nearest;
    }

    /// <summary>The smallest convex loop around some points, counter-clockwise.</summary>
    public static IReadOnlyList<P2> Hull(IEnumerable<P2> points)
    {
        List<P2> sorted = [.. points.Distinct().OrderBy(p => p.X).ThenBy(p => p.Y)];
        if (sorted.Count < 3)
        {
            return sorted;
        }

        List<P2> hull = [];
        AddChain(sorted, hull);
        sorted.Reverse();
        AddChain(sorted, hull);
        return hull;
    }

    private static void AddChain(List<P2> sorted, List<P2> hull)
    {
        int first = hull.Count;
        foreach (P2 point in sorted)
        {
            while (hull.Count >= first + 2 && (hull[^1] - hull[^2]).Cross(point - hull[^1]) <= 0)
            {
                hull.RemoveAt(hull.Count - 1);
            }

            hull.Add(point);
        }

        // The last point starts the next chain.
        hull.RemoveAt(hull.Count - 1);
    }

    private static P2 FirstMoment(IReadOnlyList<P2> loop, P2 reference)
    {
        P2 moment = new(0, 0);
        for (int i = 0, j = loop.Count - 1; i < loop.Count; j = i++)
        {
            P2 a = loop[j] - reference;
            P2 b = loop[i] - reference;
            moment += a.Cross(b) / 6 * (a + b);
        }

        return moment;
    }

    /// <summary>
    /// Drops repeated points and points in the middle of a straight line, or at the tip of a spike without area.
    /// </summary>
    private static List<P2> Simplified(IReadOnlyList<P2> loop)
    {
        List<P2> kept = [];
        foreach (P2 point in loop)
        {
            Append(kept, point);
        }

        // The seam: the first and last points were not yet judged with their neighbours across it.
        int start = 0;
        while (kept.Count - start >= 3)
        {
            if (IsRedundant(kept[^2], kept[^1], kept[start]))
            {
                kept.RemoveAt(kept.Count - 1);
            }
            else if (IsRedundant(kept[^1], kept[start], kept[start + 1]))
            {
                start++;
            }
            else
            {
                break;
            }
        }

        return kept[start..];
    }

    private static void Append(List<P2> kept, P2 point)
    {
        while (kept.Count >= 2 && IsRedundant(kept[^2], kept[^1], point))
        {
            kept.RemoveAt(kept.Count - 1);
        }

        if (kept.Count == 0 || (point - kept[^1]).Length > SamePoint)
        {
            kept.Add(point);
        }
    }

    private static bool IsRedundant(P2 before, P2 point, P2 after)
    {
        P2 incoming = point - before;
        P2 outgoing = after - point;
        double shorter = Math.Min(incoming.Length, outgoing.Length);
        return shorter <= SamePoint
            || Math.Abs(incoming.Cross(outgoing)) <= SamePoint * Math.Max(incoming.Length, outgoing.Length);
    }

    private static List<P2> Oriented(List<P2> loop, int sign)
    {
        if (SignedArea(loop) * sign < 0)
        {
            loop.Reverse();
        }

        return loop;
    }
}
