namespace Loadpath.Loads;

/// <summary>A point in plan, in metres.</summary>
public readonly record struct Point(double X, double Y)
{
    public static Point operator +(Point a, Point b) => new(a.X + b.X, a.Y + b.Y);

    public static Point operator -(Point a, Point b) => new(a.X - b.X, a.Y - b.Y);

    public static Point operator *(double s, Point a) => new(s * a.X, s * a.Y);

    public double Length => Math.Sqrt(X * X + Y * Y);

    public double Dot(Point b) => X * b.X + Y * b.Y;

    /// <summary>Positive if b lies to the left of this.</summary>
    public double Cross(Point b) => X * b.Y - Y * b.X;
}

/// <summary>Part of a line on the edge of a bay, in the direction in which the bay lies to its left.</summary>
/// <param name="Line">Index of the line it is part of.</param>
/// <param name="From">Where the part begins along the line, from 0 at the line's start to 1 at its end.</param>
/// <param name="To">Where it ends; smaller than From if the edge runs against the line.</param>
internal readonly record struct Edge(int Line, double From, double To, Point A, Point B);

/// <summary>
/// Finds the areas that lines enclose. Lines are cut where they cross or touch, and then every area is walked around by
/// always turning as far left as possible.
/// </summary>
internal static class PlanarGraph
{
    private const double Touch = 1e-3;

    /// <returns>The edges of each area, anticlockwise. Lines that end inside an area are not part of its edge.</returns>
    public static List<List<Edge>> Faces(IReadOnlyList<(Point A, Point B)> lines)
    {
        List<Point> points = [];
        List<(int Line, double From, double To, int A, int B)> pieces = Cut(lines, points);

        // Half-edge 2k runs along piece k, half-edge 2k + 1 back.
        List<int>[] leaving = [.. points.Select(_ => new List<int>())];
        for (int k = 0; k < pieces.Count; k++)
        {
            leaving[pieces[k].A].Add(2 * k);
            leaving[pieces[k].B].Add(2 * k + 1);
        }
        int[] place = new int[2 * pieces.Count];
        foreach (List<int> around in leaving)
        {
            // Lines on top of each other have the same direction. Seen from the other end their order must be the opposite.
            around.Sort((g, h) =>
            {
                int byAngle = Angle(g).CompareTo(Angle(h));
                return byAngle != 0 ? byAngle : Side(g).CompareTo(Side(h));
            });
            for (int i = 0; i < around.Count; i++)
            {
                place[around[i]] = i;
            }
        }

        List<List<Edge>> faces = [];
        bool[] used = new bool[2 * pieces.Count];
        for (int first = 0; first < used.Length; first++)
        {
            if (used[first])
            {
                continue;
            }
            List<int> walk = [];
            for (int h = first; !used[h]; h = Next(h))
            {
                used[h] = true;
                walk.Add(h);
            }
            RemoveSpikes(walk);
            List<Edge> face = [.. walk.Select(ToEdge)];
            if (Area(face) > Touch * Touch)
            {
                faces.Add(face);
            }
        }
        return faces;

        int From(int h) => h % 2 == 0 ? pieces[h / 2].A : pieces[h / 2].B;

        int To(int h) => From(h ^ 1);

        double Angle(int h)
        {
            // Measured from the end with the lower number, so that both ends of a line agree to the last bit.
            (int low, int high) = (Math.Min(From(h), To(h)), Math.Max(From(h), To(h)));
            Point d = points[high] - points[low];
            double angle = Math.Atan2(d.Y, d.X);
            return From(h) == low ? angle : angle > 0 ? angle - Math.PI : angle + Math.PI;
        }

        int Side(int h) => From(h) < To(h) ? h / 2 : -h / 2;

        // Arriving at a point, the next edge clockwise from the way back keeps the area to the left.
        int Next(int h)
        {
            List<int> around = leaving[To(h)];
            return around[(place[h ^ 1] + around.Count - 1) % around.Count];
        }

        Edge ToEdge(int h)
        {
            (int line, double from, double to, _, _) = pieces[h / 2];
            return h % 2 == 0 ? new Edge(line, from, to, points[From(h)], points[To(h)]) : new Edge(line, to, from, points[From(h)], points[To(h)]);
        }
    }

    public static double Area(IReadOnlyList<Edge> face) => face.Sum(e => e.A.Cross(e.B)) / 2;

    /// <summary>Takes out lines that the walk follows to their end and back.</summary>
    private static void RemoveSpikes(List<int> walk)
    {
        for (int i = 0; walk.Count > 0 && i < walk.Count;)
        {
            int next = (i + 1) % walk.Count;
            if (walk[i] == (walk[next] ^ 1))
            {
                walk.RemoveAt(Math.Max(i, next));
                walk.RemoveAt(Math.Min(i, next));
                i = Math.Max(0, Math.Min(i, next) - 1);
            }
            else
            {
                i++;
            }
        }
    }

    private static List<(int Line, double From, double To, int A, int B)> Cut(IReadOnlyList<(Point A, Point B)> lines, List<Point> points)
    {
        SortedSet<double>[] cuts = [.. lines.Select(_ => new SortedSet<double> { 0, 1 })];
        int[] byX = [.. Enumerable.Range(0, lines.Count).OrderBy(i => Math.Min(lines[i].A.X, lines[i].B.X))];
        for (int n = 0; n < byX.Length; n++)
        {
            double reach = Math.Max(lines[byX[n]].A.X, lines[byX[n]].B.X) + Touch;
            for (int m = n + 1; m < byX.Length && Math.Min(lines[byX[m]].A.X, lines[byX[m]].B.X) <= reach; m++)
            {
                Meet(byX[n], byX[m]);
            }
        }

        Dictionary<(long, long), List<int>> grid = [];
        List<(int, double, double, int, int)> pieces = [];
        for (int i = 0; i < lines.Count; i++)
        {
            double previous = 0;
            int from = Find(lines[i].A);
            foreach (double t in cuts[i].Skip(1))
            {
                int to = Find(At(i, t));
                if (to != from)
                {
                    pieces.Add((i, previous, t, from, to));
                    (previous, from) = (t, to);
                }
            }
        }
        return pieces;

        Point At(int line, double t) => lines[line].A + t * (lines[line].B - lines[line].A);

        void Meet(int i, int j)
        {
            (Point a, Point b) = lines[i];
            (Point c, Point d) = lines[j];
            Near(i, c);
            Near(i, d);
            Near(j, a);
            Near(j, b);
            Point u = b - a;
            Point v = d - c;
            double cross = u.Cross(v);
            if (Math.Abs(cross) > 1e-9 * u.Length * v.Length)
            {
                double s = (c - a).Cross(v) / cross;
                double t = (c - a).Cross(u) / cross;
                if (s is > 0 and < 1 && t is > 0 and < 1)
                {
                    cuts[i].Add(s);
                    cuts[j].Add(t);
                }
            }
        }

        void Near(int line, Point p)
        {
            (Point a, Point b) = lines[line];
            Point u = b - a;
            double t = (p - a).Dot(u) / u.Dot(u);
            if (t is > 0 and < 1 && (At(line, t) - p).Length <= Touch)
            {
                cuts[line].Add(t);
            }
        }

        // The number of the point at p, a new one unless there is one within reach.
        int Find(Point p)
        {
            (long x, long y) = ((long)Math.Floor(p.X / Touch), (long)Math.Floor(p.Y / Touch));
            for (long dx = -1; dx <= 1; dx++)
            {
                for (long dy = -1; dy <= 1; dy++)
                {
                    foreach (int k in grid.GetValueOrDefault((x + dx, y + dy)) ?? [])
                    {
                        if ((points[k] - p).Length <= Touch)
                        {
                            return k;
                        }
                    }
                }
            }
            if (!grid.TryGetValue((x, y), out List<int>? here))
            {
                grid.Add((x, y), here = []);
            }
            here.Add(points.Count);
            points.Add(p);
            return points.Count - 1;
        }
    }
}
