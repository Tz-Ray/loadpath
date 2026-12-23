using Loadpath.Model;

namespace Loadpath.Steel;

/// <summary>
/// The inside of a cross-section, bounded by straight edges: the outer loop anticlockwise, holes clockwise. Integrals over it
/// are exact, by Green's theorem along the edges.
/// </summary>
internal sealed class Region
{
    /// <summary>Straight pieces per quarter circle: leaves the area of the quarter wrong by 7 parts in 10 000.</summary>
    private const int ArcPieces = 24;

    private readonly (double Y, double Z)[][] _loops;

    private Region((double Y, double Z)[][] loops)
    {
        _loops = loops;
        double first = 0, firstY = 0, firstZ = 0;
        (double y0, double z0) = loops[0][0];
        foreach (var (a, b) in Edges())
        {
            double cross = (a.Y - y0) * (b.Z - z0) - (b.Y - y0) * (a.Z - z0);
            first += cross / 2;
            firstY += cross * (a.Y + b.Y - 2 * y0) / 6;
            firstZ += cross * (a.Z + b.Z - 2 * z0) / 6;
        }

        Area = first;
        CentroidY = y0 + firstY / first;
        CentroidZ = z0 + firstZ / first;
        foreach (var (p, q) in Edges())
        {
            (double ay, double az) = (p.Y - CentroidY, p.Z - CentroidZ);
            (double by, double bz) = (q.Y - CentroidY, q.Z - CentroidZ);
            double cross = ay * bz - by * az;
            Iy += cross * (az * az + az * bz + bz * bz) / 12;
            Iz += cross * (ay * ay + ay * by + by * by) / 12;
            Iyz += cross * (ay * bz + 2 * ay * az + 2 * by * bz + by * az) / 24;
        }
    }

    public double Area { get; }

    public double CentroidY { get; }

    public double CentroidZ { get; }

    /// <summary>Integral of z² about the centroid; <see cref="Iz"/> is that of y² and <see cref="Iyz"/> that of yz.</summary>
    public double Iy { get; }

    public double Iz { get; }

    public double Iyz { get; }

    public IReadOnlyList<IReadOnlyList<(double Y, double Z)>> Loops => _loops;

    public static Region Of(SectionShape shape) => shape switch
    {
        IShape s => new([Rounded(
            (-s.Width / 2, 0, 0), (s.Width / 2, 0, 0), (s.Width / 2, s.Flange, 0), (s.Web / 2, s.Flange, s.Fillet),
            (s.Web / 2, s.Depth - s.Flange, s.Fillet), (s.Width / 2, s.Depth - s.Flange, 0), (s.Width / 2, s.Depth, 0),
            (-s.Width / 2, s.Depth, 0), (-s.Width / 2, s.Depth - s.Flange, 0), (-s.Web / 2, s.Depth - s.Flange, s.Fillet),
            (-s.Web / 2, s.Flange, s.Fillet), (-s.Width / 2, s.Flange, 0))]),
        ChannelShape s => new([Rounded(
            (0, 0, 0), (s.Width, 0, 0), (s.Width, s.Flange, 0), (s.Web, s.Flange, s.Fillet),
            (s.Web, s.Depth - s.Flange, s.Fillet), (s.Width, s.Depth - s.Flange, 0), (s.Width, s.Depth, 0), (0, s.Depth, 0))]),
        AngleShape s => new([Rounded(
            (0, 0, 0), (s.Width, 0, 0), (s.Width, s.Thickness, 0), (s.Thickness, s.Thickness, s.Fillet),
            (s.Thickness, s.Depth, 0), (0, s.Depth, 0))]),
        TeeShape s => new([Rounded(
            (-s.Web / 2, 0, 0), (s.Web / 2, 0, 0), (s.Web / 2, s.Depth - s.Flange, s.Fillet), (s.Width / 2, s.Depth - s.Flange, 0),
            (s.Width / 2, s.Depth, 0), (-s.Width / 2, s.Depth, 0), (-s.Width / 2, s.Depth - s.Flange, 0),
            (-s.Web / 2, s.Depth - s.Flange, s.Fillet))]),
        BoxShape s => new([
            Box(s.Width, s.Depth, s.OuterRadius),
            [.. Box(s.Width - 2 * s.Wall, s.Depth - 2 * s.Wall, Math.Max(0, s.OuterRadius - s.Wall)).Reverse()]]),
        RectangleShape s => new([Box(s.Width, s.Depth, 0)]),
        PipeShape s => new([
            Box(s.Diameter, s.Diameter, s.Diameter / 2),
            [.. Box(s.Diameter - 2 * s.Wall, s.Diameter - 2 * s.Wall, s.Diameter / 2 - s.Wall).Reverse()]]),
        RoundShape s => new([Box(s.Diameter, s.Diameter, s.Diameter / 2)]),
        OutlineShape s => new([Oriented(s.Points, 1), .. s.Holes.Select(hole => Oriented(hole, -1))]),
        _ => throw new ArgumentException($"unknown kind of section: {shape.GetType().Name}", nameof(shape)),
    };

    /// <summary>The same region turned about its centroid, clockwise by the angle, so that axes turned anticlockwise fit it.</summary>
    public Region Turned(double angle)
    {
        (double sin, double cos) = Math.SinCos(angle);
        return new([.. _loops.Select(loop => loop.Select(p =>
        {
            (double y, double z) = (p.Y - CentroidY, p.Z - CentroidZ);
            return (y * cos + z * sin, z * cos - y * sin);
        }).ToArray())]);
    }

    /// <summary>The region without the points that lie closer than the tolerance to the line between their neighbours.</summary>
    public Region Simplified(double tolerance) => new([.. _loops.Select(loop =>
    {
        var kept = new List<(double Y, double Z)> { loop[0] };
        for (int last = 0, next = 2; next <= loop.Length; next++)
        {
            if (Enumerable.Range(last + 1, next - last - 1).Any(i => Distance(loop[i], loop[last], loop[next % loop.Length]) > tolerance))
            {
                last = next - 1;
                kept.Add(loop[last]);
            }
        }

        return kept.ToArray();
    })]);

    /// <summary>Distance of a point from the piece of line between two others.</summary>
    public static double Distance((double Y, double Z) p, (double Y, double Z) a, (double Y, double Z) b)
    {
        (double y, double z) = (b.Y - a.Y, b.Z - a.Z);
        double square = y * y + z * z;
        double along = square == 0 ? 0 : Math.Clamp(((p.Y - a.Y) * y + (p.Z - a.Z) * z) / square, 0, 1);
        return Math.Sqrt(Math.Pow(p.Y - a.Y - along * y, 2) + Math.Pow(p.Z - a.Z - along * z, 2));
    }

    public OutlineShape ToOutline() => new(_loops[0], [.. _loops.Skip(1)]);

    /// <summary>Largest distances from the centroid along y and z.</summary>
    public (double Y, double Z) Reach()
        => (_loops[0].Max(p => Math.Abs(p.Y - CentroidY)), _loops[0].Max(p => Math.Abs(p.Z - CentroidZ)));

    /// <summary>Plastic moduli: the integrals of |z| and |y| measured from the lines that halve the area.</summary>
    public (double Zy, double Zz) PlasticModuli()
        => (PlasticModulus(p => p.Z - CentroidZ, p => p.Y), PlasticModulus(p => p.Y - CentroidY, p => -p.Z));

    private double PlasticModulus(Func<(double Y, double Z), double> height, Func<(double Y, double Z), double> across)
    {
        (double From, double To, double Width)[] edges =
            [.. Edges().Select(e => (height(e.A), height(e.B), across(e.B) - across(e.A)))];
        double low = edges.Min(e => e.From), high = edges.Max(e => e.From);
        for (int i = 0; i < 60; i++)
        {
            double middle = (low + high) / 2;
            (low, high) = Above(middle).Area > Area / 2 ? (middle, high) : (low, middle);
        }

        // The integral of |h - c| is twice that of the part above c, less that of h - c, which is -c times the area.
        double axis = (low + high) / 2;
        return 2 * Above(axis).FirstMoment + axis * Area;

        (double Area, double FirstMoment) Above(double c)
        {
            double area = 0, moment = 0;
            foreach (var (from, to, width) in edges)
            {
                (double a, double b) = (from - c, to - c);
                double inside = a >= 0 && b >= 0 ? 1 : a <= 0 && b <= 0 ? 0 : Math.Max(a, b) / Math.Abs(a - b);
                (a, b) = (Math.Max(a, 0), Math.Max(b, 0));
                area -= width * inside * (a + b) / 2;
                moment -= width * inside * (a * a + a * b + b * b) / 6;
            }

            return (area, moment);
        }
    }

    private IEnumerable<((double Y, double Z) A, (double Y, double Z) B)> Edges()
        => _loops.SelectMany(loop => loop.Select((p, i) => (p, loop[(i + 1) % loop.Length])));

    private static (double Y, double Z)[] Box(double width, double depth, double radius) => Rounded(
        (-width / 2, -depth / 2, radius), (width / 2, -depth / 2, radius), (width / 2, depth / 2, radius),
        (-width / 2, depth / 2, radius));

    /// <summary>A loop of straight edges with its corners rounded to the radius given with each.</summary>
    private static (double Y, double Z)[] Rounded(params (double Y, double Z, double Radius)[] corners)
    {
        var points = new List<(double Y, double Z)>();
        for (int i = 0; i < corners.Length; i++)
        {
            (double y, double z, double radius) = corners[i];
            if (radius <= 0)
            {
                points.Add((y, z));
                continue;
            }

            (double fromY, double fromZ) = Direction(corners[i], corners[(i + corners.Length - 1) % corners.Length]);
            (double toY, double toZ) = Direction(corners[i], corners[(i + 1) % corners.Length]);

            // All corners given a radius are right angles, so the centre is one radius along each edge.
            (double centreY, double centreZ) = (y + radius * (fromY + toY), z + radius * (fromZ + toZ));
            for (int k = 0; k <= ArcPieces; k++)
            {
                (double sin, double cos) = Math.SinCos(Math.PI / 2 * k / ArcPieces);
                points.Add((centreY - radius * (cos * toY + sin * fromY), centreZ - radius * (cos * toZ + sin * fromZ)));
            }
        }

        return [.. points];
    }

    private static (double Y, double Z) Direction((double Y, double Z, double) from, (double Y, double Z, double) to)
    {
        double length = Math.Sqrt(Math.Pow(to.Y - from.Y, 2) + Math.Pow(to.Z - from.Z, 2));
        return ((to.Y - from.Y) / length, (to.Z - from.Z) / length);
    }

    private static (double Y, double Z)[] Oriented(IReadOnlyList<(double Y, double Z)> points, int sign)
    {
        double twiceArea = points.Select((p, i) => (p, q: points[(i + 1) % points.Count]))
            .Sum(e => (e.p.Y - points[0].Y) * (e.q.Z - points[0].Z) - (e.q.Y - points[0].Y) * (e.p.Z - points[0].Z));
        return twiceArea * sign >= 0 ? [.. points] : [.. points.Reverse()];
    }
}
