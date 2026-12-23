namespace Loadpath.Loads;

/// <summary>The smallest convex area around points.</summary>
internal static class Hull
{
    /// <returns>Its corners, anticlockwise. Two or fewer if the points lie on a line.</returns>
    public static List<Point> Around(IEnumerable<Point> points)
    {
        Point[] sorted = [.. points.Distinct().OrderBy(p => p.X).ThenBy(p => p.Y)];
        if (sorted.Length < 3)
        {
            return [.. sorted];
        }
        List<Point> under = Chain(sorted), over = Chain([.. sorted.Reverse()]);
        return [.. under.SkipLast(1), .. over.SkipLast(1)];
    }

    /// <summary>Its upper side, from the lowest X to the highest.</summary>
    public static List<Point> Top(IEnumerable<Point> points)
    {
        Point[] highest = [.. points.GroupBy(p => p.X).Select(g => new Point(g.Key, g.Max(p => p.Y))).OrderByDescending(p => p.X)];
        List<Point> chain = Chain(highest);
        chain.Reverse();
        return chain;
    }

    public static double Area(IReadOnlyList<Point> corners)
    {
        double sum = 0;
        for (int i = 1; i + 1 < corners.Count; i++)
        {
            sum += (corners[i] - corners[0]).Cross(corners[i + 1] - corners[0]);
        }
        return sum / 2;
    }

    /// <summary>Whether a point lies inside or on the edge.</summary>
    public static bool Contains(IReadOnlyList<Point> corners, Point p)
    {
        for (int i = 0; i < corners.Count; i++)
        {
            Point side = corners[(i + 1) % corners.Count] - corners[i];
            if (side.Cross(p - corners[i]) < -1e-3 * side.Length)
            {
                return false;
            }
        }
        return corners.Count > 2;
    }

    /// <summary>Goes along points and leaves out those at which the way does not turn left.</summary>
    private static List<Point> Chain(IReadOnlyList<Point> points)
    {
        List<Point> chain = [];
        foreach (Point p in points)
        {
            while (chain.Count > 1 && (chain[^1] - chain[^2]).Cross(p - chain[^2]) <= 0)
            {
                chain.RemoveAt(chain.Count - 1);
            }
            chain.Add(p);
        }
        return chain;
    }
}
