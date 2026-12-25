namespace Loadpath.Loads;

public enum Span
{
    /// <summary>One way across long bays, two ways in others.</summary>
    Auto,

    /// <summary>The floor spans the shorter way and rests on the beams at both ends of that span, like steel deck.</summary>
    OneWay,

    /// <summary>Every point of the floor rests on the nearest beam, like a concrete slab.</summary>
    TwoWay,
}

/// <summary>A width of floor resting on part of an edge, in metres, varying linearly.</summary>
/// <param name="From">Share of the edge's length from its start.</param>
internal readonly record struct Strip(int Edge, double From, double To, double WidthFrom, double WidthTo);

/// <summary>
/// Decides how much floor each edge of a bay carries. The widths are exact, not sampled. An edge with line -1 is an open side without a beam.
/// The edges of bays inside it follow its own, clockwise.
/// </summary>
internal static class Spreading
{
    /// <summary>Bays longer than this many times their width span one way.</summary>
    private const double LongBay = 1.5;

    public static (Span Span, List<Strip> Strips) Spread(IReadOnlyList<Edge> bay, Span wish)
    {
        (Point along, double longer, double shorter) = Box(bay);
        bool oneWay = wish switch
        {
            Span.OneWay => true,
            Span.TwoWay => !IsConvex(bay), // the nearest beam is only easily found in a convex bay
            _ => longer > LongBay * shorter || !IsConvex(bay),
        };
        return oneWay ? (Span.OneWay, OneWay(bay, new Point(-along.Y, along.X))) : (Span.TwoWay, TwoWay(bay));
    }

    /// <summary>The narrowest rectangle around the bay: the direction of its long side, and its sides.</summary>
    private static (Point Along, double Longer, double Shorter) Box(IReadOnlyList<Edge> bay)
    {
        (Point Along, double Longer, double Shorter) best = (default, 0, double.PositiveInfinity);
        foreach (Edge e in bay)
        {
            Point u = 1 / (e.B - e.A).Length * (e.B - e.A);
            double[] along = [.. bay.Select(f => f.A.Dot(u))];
            double[] across = [.. bay.Select(f => u.Cross(f.A))];
            (double l, double w) = (along.Max() - along.Min(), across.Max() - across.Min());
            (Point direction, double longer, double shorter) = l >= w ? (u, l, w) : (new Point(-u.Y, u.X), w, l);
            if (shorter < best.Shorter * (1 - 1e-9))
            {
                best = (direction, longer, shorter);
            }
        }
        return best;
    }

    private static bool IsConvex(IReadOnlyList<Edge> bay)
    {
        for (int i = 0; i < bay.Count; i++)
        {
            Point u = bay[i].B - bay[i].A;
            Edge next = bay[(i + 1) % bay.Count];
            Point v = next.B - next.A;
            if (u.Cross(v) < -1e-3 * u.Length * v.Length)
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// Cuts the bay into slices along the span between the levels of its corners. In each slice the span has fixed edges at its
    /// ends and a length that varies linearly. Half of it rests on either, or all of it on one if the other is an open side.
    /// </summary>
    internal static List<Strip> OneWay(IReadOnlyList<Edge> bay, Point span)
    {
        double[] levels = [.. bay.Select(e => span.Cross(e.A)).Order()];
        double size = levels[^1] - levels[0];
        List<Strip> strips = [];
        for (int i = 0; i + 1 < levels.Length; i++)
        {
            (double low, double high) = (levels[i], levels[i + 1]);
            if (high - low <= 1e-9 * size)
            {
                continue;
            }
            double middle = (low + high) / 2;
            List<(int Edge, double Low, double High)> crossed = [];
            for (int e = 0; e < bay.Count; e++)
            {
                (double a, double b) = (span.Cross(bay[e].A), span.Cross(bay[e].B));
                if (Math.Min(a, b) < middle && middle < Math.Max(a, b))
                {
                    crossed.Add((e, Along(bay[e], a, b, low), Along(bay[e], a, b, high)));
                }
            }
            crossed.Sort((x, y) => (x.Low + x.High).CompareTo(y.Low + y.High));
            for (int k = 0; k + 1 < crossed.Count; k += 2)
            {
                (int near, double nearLow, double nearHigh) = crossed[k];
                (int far, double farLow, double farHigh) = crossed[k + 1];
                bool open = bay[near].Line < 0 || bay[far].Line < 0;
                foreach (int edge in new[] { near, far }.Where(e => bay[e].Line >= 0))
                {
                    Add(edge, low, high, (farLow - nearLow) / (open ? 1 : 2), (farHigh - nearHigh) / (open ? 1 : 2));
                }
            }
        }
        return strips;

        double Along(Edge e, double a, double b, double level) => (e.A + (level - a) / (b - a) * (e.B - e.A)).Dot(span);

        void Add(int edge, double low, double high, double widthLow, double widthHigh)
        {
            Edge e = bay[edge];
            (double a, double b) = (span.Cross(e.A), span.Cross(e.B));
            double slant = Math.Abs(b - a) / (e.B - e.A).Length; // an edge at an angle has more length per slice
            Strip strip = new(edge, Math.Clamp((low - a) / (b - a), 0, 1), Math.Clamp((high - a) / (b - a), 0, 1), slant * widthLow, slant * widthHigh);
            strips.Add(strip.From < strip.To ? strip : new Strip(edge, strip.To, strip.From, strip.WidthTo, strip.WidthFrom));
        }
    }

    /// <summary>
    /// Going inwards from a point on an edge, the floor belongs to that edge until another edge is as near. For each other edge
    /// that distance varies linearly along this one, so the width is the lowest of some straight lines.
    /// </summary>
    private static List<Strip> TwoWay(IReadOnlyList<Edge> bay)
    {
        List<Strip> strips = [];
        Point[] inwards = [.. bay.Select(e => 1 / (e.B - e.A).Length * new Point(e.A.Y - e.B.Y, e.B.X - e.A.X))];
        for (int e = 0; e < bay.Count; e++)
        {
            List<(double AtStart, double AtEnd)> limits = [];
            for (int f = 0; f < bay.Count; f++)
            {
                double closing = 1 - inwards[e].Dot(inwards[f]);
                if (closing > 1e-9)
                {
                    limits.Add(((bay[e].A - bay[f].A).Dot(inwards[f]) / closing, (bay[e].B - bay[f].A).Dot(inwards[f]) / closing));
                }
            }
            double at = 0;
            (double AtStart, double AtEnd) now = limits.OrderBy(l => l.AtStart).ThenBy(l => l.AtEnd).First();
            while (true)
            {
                // The next line to come below the present one.
                double next = 1;
                (double AtStart, double AtEnd) then = now;
                foreach ((double AtStart, double AtEnd) l in limits)
                {
                    double gap = l.AtStart - now.AtStart;
                    double closing = now.AtEnd - now.AtStart - (l.AtEnd - l.AtStart);
                    if (closing > 1e-12)
                    {
                        double t = gap / closing;
                        if (t > at + 1e-12 && (t < next - 1e-12 || t < next + 1e-12 && l.AtEnd - l.AtStart < then.AtEnd - then.AtStart))
                        {
                            (next, then) = (Math.Min(t, 1), l);
                        }
                    }
                }
                strips.Add(new Strip(e, at, next, Math.Max(0, Width(now, at)), Math.Max(0, Width(now, next))));
                if (next >= 1)
                {
                    break;
                }
                (at, now) = (next, then);
            }
        }
        return strips;

        static double Width((double AtStart, double AtEnd) line, double t) => line.AtStart + t * (line.AtEnd - line.AtStart);
    }
}
