using Loadpath.Model;

namespace Loadpath.Ifc;

/// <summary>A corner of an outline before rounding.</summary>
internal readonly record struct Corner(double X, double Y, double Radius = 0);

/// <summary>
/// Draws the outline of a shape: x is the shape's y, y its z, and the middle of the bounding box is the origin.
/// </summary>
internal static class ShapeOutline
{
    /// <summary>Arcs become chords of this angle. A full circle loses 0.13 % of its area.</summary>
    public const double ArcStep = Math.PI / 36;

    public static Outline? Of(SectionShape shape) => shape switch
    {
        BoxShape s => Outline.Create(
            Rounded(Corners(s)),
            [Rounded(Rectangle(s.Depth - 2 * s.Wall, s.Width - 2 * s.Wall, Math.Max(s.OuterRadius - s.Wall, 0)))]),
        PipeShape s =>
            Outline.Create(Ellipse(s.Diameter / 2, s.Diameter / 2), [Ellipse(s.Diameter / 2 - s.Wall, s.Diameter / 2 - s.Wall)]),
        RoundShape s => Outline.Create(Ellipse(s.Diameter / 2, s.Diameter / 2), []),
        OutlineShape s => Outline.Create(Points(s.Points), [.. s.Holes.Select(Points)]),
        _ => Polygon(Corners(shape)),
    };

    /// <summary>The corners of the outside, for shapes made of straight edges and fillets.</summary>
    public static Corner[] Corners(SectionShape shape) => shape switch
    {
        IShape s => UnequalI(s.Depth, s.Web, s.Width, s.Flange, s.Fillet, s.Width, s.Flange, s.Fillet),
        BoxShape s => Rectangle(s.Depth, s.Width, s.OuterRadius),
        RectangleShape s => Rectangle(s.Depth, s.Width, 0),
        ChannelShape s => Channel(s),
        AngleShape s => Angle(s),
        TeeShape s => Tee(s),
        _ => [],
    };

    /// <summary>Whether every edge is long enough for the arcs at its ends. All corners have to be right angles.</summary>
    public static bool HasRoomForArcs(IReadOnlyList<Corner> corners)
    {
        for (int i = 0, j = corners.Count - 1; i < corners.Count; j = i++)
        {
            double length = new P2(corners[i].X - corners[j].X, corners[i].Y - corners[j].Y).Length;
            if (Math.Max(corners[i].Radius, 0) + Math.Max(corners[j].Radius, 0) > length + 1e-9)
            {
                return false;
            }
        }

        return true;
    }

    public static Outline? Polygon(IReadOnlyList<Corner> corners) => Outline.Create(Rounded(corners), []);

    public static Corner[] Rectangle(double depth, double width, double radius)
    {
        double x = width / 2;
        double y = depth / 2;
        return [new(-x, -y, radius), new(x, -y, radius), new(x, y, radius), new(-x, y, radius)];
    }

    /// <summary>An I-shape whose flanges may differ; the bottom flange comes first.</summary>
    public static Corner[] UnequalI(
        double depth, double web, double width1, double flange1, double fillet1, double width2, double flange2, double fillet2)
    {
        double y = depth / 2;
        double t = web / 2;
        return
        [
            new(-width1 / 2, -y), new(width1 / 2, -y), new(width1 / 2, flange1 - y), new(t, flange1 - y, fillet1),
            new(t, y - flange2, fillet2), new(width2 / 2, y - flange2), new(width2 / 2, y), new(-width2 / 2, y),
            new(-width2 / 2, y - flange2), new(-t, y - flange2, fillet2), new(-t, flange1 - y, fillet1),
            new(-width1 / 2, flange1 - y),
        ];
    }

    /// <summary>A Z-shape: the top flange points to negative x and the bottom flange to positive x.</summary>
    public static Corner[] Zed(double depth, double flangeWidth, double web, double flange, double fillet, double edgeRadius)
    {
        double x = flangeWidth - web / 2;
        double y = depth / 2;
        double t = web / 2;
        return
        [
            new(-t, -y), new(x, -y), new(x, flange - y, edgeRadius), new(t, flange - y, fillet),
            new(t, y), new(-x, y), new(-x, y - flange, edgeRadius), new(-t, y - flange, fillet),
        ];
    }

    /// <summary>A channel with lips, bent from sheet, open towards positive x.</summary>
    public static Corner[] LippedChannel(double depth, double width, double wall, double lip, double innerRadius)
    {
        double x = width / 2;
        double y = depth / 2;
        double outer = innerRadius > 0 ? innerRadius + wall : 0;
        return
        [
            new(-x, -y, outer), new(x, -y, outer), new(x, lip - y), new(x - wall, lip - y), new(x - wall, wall - y, innerRadius),
            new(wall - x, wall - y, innerRadius), new(wall - x, y - wall, innerRadius), new(x - wall, y - wall, innerRadius),
            new(x - wall, y - lip), new(x, y - lip), new(x, y, outer), new(-x, y, outer),
        ];
    }

    public static P2[] Ellipse(double radiusX, double radiusY)
    {
        int count = (int)Math.Round(2 * Math.PI / ArcStep);
        IEnumerable<double> angles = Enumerable.Range(0, count).Select(i => i * ArcStep);
        return [.. angles.Select(angle => new P2(radiusX * Math.Cos(angle), radiusY * Math.Sin(angle)))];
    }

    /// <summary>Replaces each corner that has a radius by an arc that touches both of its edges.</summary>
    public static List<P2> Rounded(IReadOnlyList<Corner> corners)
    {
        List<P2> points = [];
        for (int i = 0; i < corners.Count; i++)
        {
            Corner corner = corners[i];
            var tip = new P2(corner.X, corner.Y);
            if (corner.Radius <= 0)
            {
                points.Add(tip);
                continue;
            }

            Corner previous = corners[(i + corners.Count - 1) % corners.Count];
            Corner following = corners[(i + 1) % corners.Count];
            P2 back = Unit(new P2(previous.X, previous.Y) - tip);
            P2 forward = Unit(new P2(following.X, following.Y) - tip);
            double turn = Math.PI - Math.Acos(Math.Clamp(back.Dot(forward), -1, 1));
            P2 start = tip + corner.Radius * Math.Tan(turn / 2) * back;
            double side = back.Cross(forward) > 0 ? -1 : 1;
            P2 centre = start + side * corner.Radius * back.Right;
            int steps = Math.Max(1, (int)Math.Ceiling(turn / ArcStep - 1e-9));
            for (int step = 0; step <= steps; step++)
            {
                points.Add(centre + Turned(start - centre, side * turn * step / steps));
            }
        }

        return points;
    }

    private static Corner[] Channel(ChannelShape s)
    {
        double x = s.Width / 2;
        double y = s.Depth / 2;
        return
        [
            new(-x, -y), new(x, -y), new(x, s.Flange - y), new(s.Web - x, s.Flange - y, s.Fillet),
            new(s.Web - x, y - s.Flange, s.Fillet), new(x, y - s.Flange), new(x, y), new(-x, y),
        ];
    }

    private static Corner[] Angle(AngleShape s)
    {
        double x = s.Width / 2;
        double y = s.Depth / 2;
        double t = s.Thickness;
        return [new(-x, -y), new(x, -y), new(x, t - y), new(t - x, t - y, s.Fillet), new(t - x, y), new(-x, y)];
    }

    private static Corner[] Tee(TeeShape s)
    {
        double x = s.Width / 2;
        double y = s.Depth / 2;
        double t = s.Web / 2;
        return
        [
            new(-t, -y), new(t, -y), new(t, y - s.Flange, s.Fillet), new(x, y - s.Flange),
            new(x, y), new(-x, y), new(-x, y - s.Flange), new(-t, y - s.Flange, s.Fillet),
        ];
    }

    private static P2[] Points(IReadOnlyList<(double Y, double Z)> points) => [.. points.Select(p => new P2(p.Y, p.Z))];

    private static P2 Unit(P2 v) => 1 / Math.Max(v.Length, double.Epsilon) * v;

    private static P2 Turned(P2 v, double angle)
    {
        (double sin, double cos) = Math.SinCos(angle);
        return new P2(cos * v.X - sin * v.Y, sin * v.X + cos * v.Y);
    }
}
