using Loadpath.Model;

namespace Loadpath.Ifc;

/// <summary>
/// Finds the standard shape behind a bare outline. Many programs write a rolled section as a loop of lines and arcs, without
/// saying that it is an I. The dimensions are measured on the outline, the fillet is what makes the areas equal, and the
/// result counts only if the shape drawn from them lies on the outline.
/// </summary>
internal static class ShapeRecogniser
{
    /// <summary>More points than any rolled section has.</summary>
    private const int MaxPoints = 500;

    /// <summary>Fewest points for which a regular polygon is taken as a drawing of a circle.</summary>
    private const int FewestOnCircle = 12;

    /// <summary>
    /// Largest distance of a point from the shape, relative to its smaller side: enough to forgive rounded toes.
    /// </summary>
    private const double PointTolerance = 0.02;

    private const double AreaTolerance = 0.01;

    /// <summary>
    /// The shape and the direction of its depth, or null. Of several directions the one nearest to a wish is taken.
    /// </summary>
    public static (SectionShape Shape, P2 Up)? Recognise(Outline outline, P2 preferredUp)
    {
        if (outline.Outer.Count + outline.Holes.Sum(hole => hole.Count) > MaxPoints || outline.Holes.Count > 1)
        {
            return null;
        }

        if (Circular(outline) is SectionShape circular)
        {
            return (circular, preferredUp);
        }

        P2 along = outline.LongestEdge();
        P2[] directions = [along, along.Right, -along, -along.Right];
        foreach (P2 up in directions.OrderByDescending(d => Math.Round(d.Dot(preferredUp), 6)))
        {
            if (Seen(outline, up) is Outline seen
                && Candidates(seen).FirstOrDefault(shape => Fits(seen, shape)) is SectionShape found)
            {
                return (found, up);
            }
        }

        return null;
    }

    private static SectionShape? Circular(Outline outline)
    {
        if (Radius(outline.Outer) is not double outside)
        {
            return null;
        }

        if (outline.Holes.Count == 0)
        {
            return new RoundShape(2 * outside);
        }

        bool concentric = (Middle(outline.Holes[0]) - Middle(outline.Outer)).Length < 0.01 * outside;
        return concentric && Radius(outline.Holes[0]) is double inside ? new PipeShape(2 * outside, outside - inside) : null;
    }

    /// <summary>Radius of a loop whose points all lie on one circle, or null.</summary>
    private static double? Radius(IReadOnlyList<P2> loop)
    {
        P2 middle = Middle(loop);
        double largest = loop.Max(p => (p - middle).Length);
        double smallest = loop.Min(p => (p - middle).Length);
        bool round = loop.Count >= FewestOnCircle && smallest > 0.995 * largest
            && Math.Abs(Outline.SignedArea(loop)) > 0.95 * Math.PI * largest * largest;
        return round ? largest : null;
    }

    private static P2 Middle(IReadOnlyList<P2> loop) =>
        0.5 * new P2(loop.Min(p => p.X) + loop.Max(p => p.X), loop.Min(p => p.Y) + loop.Max(p => p.Y));

    /// <summary>The outline in axes where <paramref name="up"/> is y and the middle of the bounding box is the origin.</summary>
    private static Outline? Seen(Outline outline, P2 up)
    {
        Outline? turned = outline.Transformed(p => new P2(p.Dot(up.Right), p.Dot(up)));
        return turned?.Transformed(p => p - 0.5 * (turned.Min + turned.Max));
    }

    private static IEnumerable<SectionShape> Candidates(Outline seen)
    {
        double width = seen.Size.X;
        double depth = seen.Size.Y;
        if (seen.Holes.Count == 1)
        {
            if (Box(seen, width, depth) is SectionShape box)
            {
                yield return box;
            }

            yield break;
        }

        yield return new RectangleShape(depth, width);

        List<double> middle = Crossings(seen, 0.013 * depth, horizontal: true);
        List<double> rightSide = Crossings(seen, 0.47 * width, horizontal: false);
        List<double> low = Crossings(seen, -0.3 * depth, horizontal: true);
        List<double> high = Crossings(seen, 0.3 * depth, horizontal: true);
        List<double> right = Crossings(seen, 0.3 * width, horizontal: false);
        double left = -width / 2;
        double bottom = -depth / 2;

        if (middle.Count == 2 && rightSide.Count == 4)
        {
            double flange = (rightSide[1] - rightSide[0] + rightSide[3] - rightSide[2]) / 2;
            double webOfI = middle[1] - middle[0];
            double restOfI = seen.Area - 2 * width * flange - (depth - 2 * flange) * webOfI;
            if (Fillet(restOfI, 4, Math.Min((width - webOfI) / 2, depth / 2 - flange), seen) is double filletOfI)
            {
                yield return new IShape(depth, width, webOfI, flange, filletOfI);
            }

            double webOfU = middle[1] - left;
            double restOfU = seen.Area - 2 * width * flange - (depth - 2 * flange) * webOfU;
            if (Fillet(restOfU, 2, Math.Min(width - webOfU, depth / 2 - flange), seen) is double filletOfU)
            {
                yield return new ChannelShape(depth, width, webOfU, flange, filletOfU);
            }
        }

        if (low.Count == 2 && rightSide.Count == 2)
        {
            double flange = depth / 2 - rightSide[0];
            double web = low[1] - low[0];
            double rest = seen.Area - width * flange - (depth - flange) * web;
            if (Fillet(rest, 2, Math.Min((width - web) / 2, depth - flange), seen) is double fillet)
            {
                yield return new TeeShape(depth, width, web, flange, fillet);
            }
        }

        if (high.Count == 2 && right.Count == 2)
        {
            double thickness = (high[1] - left + right[1] - bottom) / 2;
            double rest = seen.Area - thickness * (width + depth - thickness);
            if (Fillet(rest, 1, Math.Min(width, depth) - thickness, seen) is double fillet)
            {
                yield return new AngleShape(depth, width, thickness, fillet);
            }
        }
    }

    private static BoxShape? Box(Outline seen, double width, double depth)
    {
        IReadOnlyList<P2> hole = seen.Holes[0];
        double side = (width - (hole.Max(p => p.X) - hole.Min(p => p.X))) / 2;
        double top = (depth - (hole.Max(p => p.Y) - hole.Min(p => p.Y))) / 2;
        double missing = width * depth - Outline.SignedArea(seen.Outer);
        return Math.Abs(side - top) < 0.02 * side && Fillet(missing, 4, Math.Min(width, depth) / 2, seen) is double radius
            ? new BoxShape(depth, width, (side + top) / 2, radius)
            : null;
    }

    /// <summary>
    /// The radius at which a number of quarter-round corners have the given area between arc and tip. Null if that does not
    /// fit in the space there is; 0 if the area is negligible.
    /// </summary>
    private static double? Fillet(double area, int corners, double space, Outline seen)
    {
        if (area < -AreaTolerance * seen.Area)
        {
            return null;
        }

        double radius = Math.Sqrt(Math.Max(area, 0) / corners / (1 - Math.PI / 4));
        return radius > space ? null : radius < 1e-3 * Math.Min(seen.Size.X, seen.Size.Y) ? 0 : radius;
    }

    private static bool Fits(Outline seen, SectionShape shape)
    {
        double tolerance = PointTolerance * Math.Min(seen.Size.X, seen.Size.Y);
        return ShapeOutline.Of(shape) is Outline ideal
            && ideal.Holes.Count == seen.Holes.Count
            && Math.Abs(ideal.Area - seen.Area) <= AreaTolerance * seen.Area
            && seen.Outer.All(p => Outline.Distance(ideal.Outer, p) <= tolerance)
            && seen.Holes.Zip(ideal.Holes).All(pair => pair.First.All(p => Outline.Distance(pair.Second, p) <= tolerance));
    }

    /// <summary>Where a horizontal or vertical line crosses the outside, in order.</summary>
    private static List<double> Crossings(Outline outline, double at, bool horizontal)
    {
        List<double> crossings = [];
        IReadOnlyList<P2> loop = outline.Outer;
        for (int i = 0, j = loop.Count - 1; i < loop.Count; j = i++)
        {
            (double acrossA, double alongA) = horizontal ? (loop[j].Y, loop[j].X) : (loop[j].X, loop[j].Y);
            (double acrossB, double alongB) = horizontal ? (loop[i].Y, loop[i].X) : (loop[i].X, loop[i].Y);
            if (acrossA > at != acrossB > at)
            {
                crossings.Add(alongA + (at - acrossA) / (acrossB - acrossA) * (alongB - alongA));
            }
        }

        crossings.Sort();
        return crossings;
    }
}
