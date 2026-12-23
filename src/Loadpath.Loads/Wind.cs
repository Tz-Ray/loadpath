using Loadpath.Model;

namespace Loadpath.Loads;

/// <summary>
/// Wind on the outline of a frame, as it is seen along the wind. The outline is cut into upright strips. In each of them the wall
/// between two levels gives half of its wind to either, and the lower half of the lowest storey goes to the ground directly. What a
/// level spans itself, such as the slope of a roof from the eaves to the ridge, it takes alone.
/// </summary>
/// <param name="Loads">On the nodes of each level, in proportion to their weight.</param>
/// <param name="Outline">Square metres that the wind meets.</param>
/// <param name="ToGround">Those of them whose wind the frame does not get.</param>
internal sealed record Wind(IReadOnlyList<Load> Loads, double Outline, double ToGround)
{
    private const double Tiny = 1e-6;

    /// <summary>The upper edge of something, seen along the wind. X is the place across the wind and Y the height.</summary>
    private readonly record struct Edge(Point From, Point To)
    {
        public double At(double x) => From.Y + (x - From.X) / (To.X - From.X) * (To.Y - From.Y);
    }

    /// <summary>A level as the wind sees it.</summary>
    /// <param name="Takers">The levels that take its wind: itself, or the two beside a gap.</param>
    /// <param name="Low">Its lowest beam. Below that the wall is shared with the next level.</param>
    /// <param name="Left">Its left end, as high as it is there.</param>
    /// <param name="Front">Where it begins along the wind.</param>
    /// <param name="Closed">Whether it has bays.</param>
    private sealed record Screen(int[] Takers, double Low, Point Left, Point Right, Edge[] Top, double Front, double Back, bool Closed);

    public static Wind Of(AnalysisModel frame, IReadOnlyList<Level> levels, Dictionary<string, double> dead, double pressure, Vec3 direction)
    {
        Dictionary<string, Vec3> at = frame.Nodes.ToDictionary(n => n.Id, n => n.Position);
        Dictionary<string, Member> members = frame.Members.ToDictionary(m => m.Id);
        Sets<string> structures = Floors.Structures(frame);
        Vec3 across = Vec3.UnitZ.Cross(direction);
        double[] area = new double[levels.Count];
        double outline = 0, toGround = 0;
        // What is not joined does not hold each other up, so each structure takes its own wind.
        foreach (IGrouping<string, int> structure in Enumerable.Range(0, levels.Count).GroupBy(i => structures.Top(levels[i].Nodes[0])))
        {
            double ground = frame.Nodes.Where(n => structures.Top(n.Id) == structure.Key).Min(n => n.Position.Z);
            int[] above = [.. structure.Where(i => levels[i].Elevation > ground + 0.5 && levels[i].Nodes.Any(dead.ContainsKey))];
            List<Screen> screens = [.. above.Select(See)];
            screens.AddRange(Between(screens, levels));
            foreach ((double x, double width, List<(Screen Screen, double High)> strip) in Strips(screens))
            {
                Share(strip, ground, width);
            }
        }

        List<Load> loads = [];
        foreach ((Level level, double taken) in levels.Zip(area).Where(l => l.Second > 0))
        {
            string[] free = [.. level.Nodes.Where(dead.ContainsKey)];
            double weight = free.Sum(n => dead[n]);
            loads.AddRange(free.Select(n => new NodeLoad(n, pressure * taken * dead[n] / weight * direction)));
        }
        return new(loads, outline, toGround);

        Point Seen(Vec3 p) => new(p.Dot(across), p.Z);

        Screen See(int index)
        {
            Level level = levels[index];
            Point[] nodes = [.. level.Nodes.Select(n => Seen(at[n]))];
            // Where beams enclose nothing, they still show how high the roof between them reaches.
            IEnumerable<IReadOnlyList<Point>> tops = level.Bays.Count == 0
                ? [Hull.Top(nodes)]
                : level.Bays.Select(b => Hull.Top(b.Corners.Zip(b.Heights, (c, z) => new Point(new Vec3(c.X, c.Y, 0).Dot(across), z))))
                    .Concat(level.Beams.Select(b => (IReadOnlyList<Point>)[.. new[] { Seen(at[members[b].Start]), Seen(at[members[b].End]) }.OrderBy(p => p.X)]));
            Edge[] top = [.. tops.SelectMany(t => t.Zip(t.Skip(1), (a, b) => new Edge(a, b))).Where(e => e.To.X - e.From.X > Tiny).Distinct()];
            double[] along = [.. level.Nodes.Select(n => at[n].Dot(direction))];
            return new([index], nodes.Min(p => p.Y), HighestAt(nodes.Min(p => p.X)), HighestAt(nodes.Max(p => p.X)), top, along.Min(), along.Max(), level.Bays.Count > 0);

            Point HighestAt(double x) => new(x, nodes.Where(p => Math.Abs(p.X - x) < 1e-3).Max(p => p.Y));
        }

        // Goes up a strip of wall from the ground.
        void Share(List<(Screen Screen, double High)> strip, double ground, double width)
        {
            double[] heights = [.. strip.SelectMany(s => new[] { s.Screen.Low, s.High }).Append(ground).Where(z => z >= ground).Distinct().Order()];
            for (int i = 0; i + 1 < heights.Length; i++)
            {
                double middle = (heights[i] + heights[i + 1]) / 2, piece = width * (heights[i + 1] - heights[i]);
                foreach (List<Screen> block in Blocks([.. strip.Where(s => s.High > middle).Select(s => s.Screen)]))
                {
                    outline += piece;
                    if (block.Exists(s => s.Low < middle))
                    {
                        Give([.. block.Where(s => s.Low < middle)], piece);
                        continue;
                    }
                    double next = block.Min(s => s.Low), front = block.Min(s => s.Front), back = block.Max(s => s.Back);
                    Give([.. block.Where(s => s.Low == next)], piece / 2);
                    (Screen Screen, double High)[] under = [.. strip.Where(s => s.High < middle && s.Screen.Front <= back && s.Screen.Back >= front)];
                    if (under.Length == 0)
                    {
                        toGround += piece / 2;
                    }
                    else
                    {
                        Give([.. under.Where(s => s.High == under.Max(u => u.High)).Select(s => s.Screen)], piece / 2);
                    }
                }
            }
        }

        void Give(Screen[] to, double piece)
        {
            foreach (Screen screen in to)
            {
                foreach (int taker in screen.Takers)
                {
                    area[taker] += piece / to.Length / screen.Takers.Length;
                }
            }
        }
    }

    /// <summary>
    /// Beams that enclose nothing are often what is left of a level of which the rest is missing. Between them and the next beams of the
    /// same height the wall goes on, unless they are too far apart to have been joined.
    /// </summary>
    private static List<Screen> Between(List<Screen> screens, IReadOnlyList<Level> levels)
    {
        List<Screen> added = [];
        Screen[] rising = [.. screens.OrderBy(s => levels[s.Takers[0]].Elevation)];
        for (int first = 0, i = 1; i <= rising.Length; i++)
        {
            if (i < rising.Length && levels[rising[i].Takers[0]].Elevation - levels[rising[first].Takers[0]].Elevation < Place.SameLevel)
            {
                continue;
            }
            Screen? last = null;
            foreach (Screen next in rising[first..i].OrderBy(s => s.Left.X))
            {
                if (last is not null && next.Left.X - last.Right.X is > Tiny and <= OpenSides.Widest && !(last.Closed && next.Closed))
                {
                    added.Add(new([last.Takers[0], next.Takers[0]], Math.Min(last.Low, next.Low), last.Right, next.Left, [new(last.Right, next.Left)],
                        Math.Min(last.Front, next.Front), Math.Max(last.Back, next.Back), false));
                }
                last = last is null || next.Right.X > last.Right.X ? next : last;
            }
            first = i;
        }
        return added;
    }

    /// <summary>Cuts the outline where one of its edges begins, ends or crosses another, so that a strip is as high on average as in its middle.</summary>
    private static IEnumerable<(double X, double Width, List<(Screen Screen, double High)> Strip)> Strips(List<Screen> screens)
    {
        double[] places = [.. screens.SelectMany(s => s.Top).SelectMany(e => new[] { e.From.X, e.To.X }).Distinct().Order()];
        for (int i = 0; i + 1 < places.Length; i++)
        {
            (double left, double right) = (places[i], places[i + 1]);
            double middle = (left + right) / 2;
            if (right - left <= Tiny)
            {
                continue;
            }
            List<(Screen Screen, Edge[] Edges)> here = [.. screens.Where(s => s.Left.X < middle && middle < s.Right.X)
                .Select(s => (s, Highest(s.Top.Where(e => e.From.X < middle && middle < e.To.X), left, right))).Where(s => s.Item2.Length > 0)];
            (double AtLeft, double AtRight)[] lines = [.. here.SelectMany(h => h.Edges.Select(e => (e.At(left), e.At(right))).Append((h.Screen.Low, h.Screen.Low))).Distinct()];
            List<double> cuts = [left, right];
            for (int a = 0; a < lines.Length; a++)
            {
                for (int b = 0; b < a; b++)
                {
                    (double before, double after) = (lines[a].AtLeft - lines[b].AtLeft, lines[a].AtRight - lines[b].AtRight);
                    if (before * after < 0)
                    {
                        cuts.Add(left + before / (before - after) * (right - left));
                    }
                }
            }
            cuts.Sort();
            for (int c = 0; c + 1 < cuts.Count; c++)
            {
                double x = (cuts[c] + cuts[c + 1]) / 2;
                if (cuts[c + 1] - cuts[c] > 0)
                {
                    yield return (x, cuts[c + 1] - cuts[c], [.. here.Select(h => (h.Screen, h.Edges.Max(e => e.At(x))))]);
                }
            }
        }

        // Of many frames behind each other only the highest are seen.
        static Edge[] Highest(IEnumerable<Edge> edges, double left, double right)
        {
            List<Edge> seen = [];
            foreach (Edge e in edges.OrderByDescending(e => e.At(left)).ThenByDescending(e => e.At(right)))
            {
                if (seen.Count == 0 || e.At(right) > seen[^1].At(right))
                {
                    seen.Add(e);
                }
            }
            return [.. seen];
        }
    }

    /// <summary>
    /// Parts of a building that stand behind each other. Towers on a common floor do not shelter each other. Levels without bays do not
    /// count by themselves, or every rafter would.
    /// </summary>
    private static List<List<Screen>> Blocks(List<Screen> screens)
    {
        List<List<Screen>> blocks = [];
        double back = double.NegativeInfinity;
        foreach (Screen s in screens.Where(s => s.Closed).OrderBy(s => s.Front))
        {
            if (blocks.Count == 0 || s.Front > back + Place.SameLevel)
            {
                blocks.Add([]);
            }
            blocks[^1].Add(s);
            back = Math.Max(back, s.Back);
        }
        Screen[] loose = [.. screens.Where(s => !s.Closed)];
        if (blocks.Count == 0 && loose.Length > 0)
        {
            blocks.Add([.. loose]);
        }
        else
        {
            foreach (Screen s in loose)
            {
                double centre = (s.Front + s.Back) / 2;
                blocks.MinBy(b => Math.Max(b.Min(t => t.Front) - centre, centre - b.Max(t => t.Back)))!.Add(s);
            }
        }
        return blocks;
    }
}
