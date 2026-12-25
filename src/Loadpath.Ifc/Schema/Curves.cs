using Loadpath.Model;

namespace Loadpath.Ifc;

/// <summary>Turns curves into points. Arcs become short chords whose ends lie on the arc.</summary>
internal sealed class Curves(IfcData data, Placements placements)
{
    /// <summary>Ends of consecutive pieces further apart than this, in metres, are worth a remark.</summary>
    private const double Gap = 1e-3;

    /// <summary>How much work a point is worth; curves that repeat each other fill the memory before they take long.</summary>
    private const int PointCost = 20;

    /// <summary>The points of a closed curve in a plane, without repeating the first.</summary>
    public IReadOnlyList<P2> Loop(StepRecord curve)
    {
        IReadOnlyList<Vec3> points = Points(curve);
        if (points.Count > 1 && (points[^1] - points[0]).Length > Gap)
        {
            data.Remarks.Warn("outline-open", $"{IfcData.Name(curve)} should be closed; it was closed with a straight line");
        }

        return [.. points.Select(p => new P2(p.X, p.Y))];
    }

    /// <summary>The points of a curve in metres, from its start to its end.</summary>
    public IReadOnlyList<Vec3> Points(StepRecord curve)
    {
        IReadOnlyList<Vec3> points = data.Once<IReadOnlyList<Vec3>>("curve", curve, Read);
        data.Spend(PointCost * (long)points.Count);
        return points;
    }

    /// <summary>Points on an edge between its two ends. Only arcs have any; other curved edges are taken as straight.</summary>
    public IReadOnlyList<Vec3> Between(StepRecord curve, Vec3 start, Vec3 end, bool sameSense)
    {
        if (curve.Type is not ("IFCCIRCLE" or "IFCELLIPSE"))
        {
            if (curve.Type != "IFCLINE" && (curve.Type != "IFCPOLYLINE" || curve[0].Items.Count > 2))
            {
                data.Remarks.Differs("curved-edge", $"edges along {curve.Type} are taken as straight");
            }

            return [];
        }

        Affine conic = Conic(curve);
        double from = Angle(conic, start);
        double to = Angle(conic, end);
        List<Vec3> arc = sameSense ? Arc(conic, from, Turn(to - from)) : Arc(conic, from, -Turn(from - to));
        data.Spend(arc.Count);
        return arc[1..^1];
    }

    private IReadOnlyList<Vec3> Read(StepRecord curve) => curve.Type switch
    {
        "IFCPOLYLINE" => [.. curve[0].Items.Select(point => data.Point(Part(curve, point)))],
        "IFCCOMPOSITECURVE" or "IFC2DCOMPOSITECURVE" or "IFCBOUNDARYCURVE" or "IFCOUTERBOUNDARYCURVE" => Composite(curve),
        "IFCTRIMMEDCURVE" => Trimmed(curve),
        "IFCINDEXEDPOLYCURVE" => Indexed(curve),
        "IFCCIRCLE" or "IFCELLIPSE" => Arc(Conic(curve), 0, 2 * Math.PI),
        _ => throw new Unreadable("curve-unsupported", $"{IfcData.Name(curve)} is not a kind of curve that can be read"),
    };

    private StepRecord Part(StepRecord owner, StepValue value) => data.Follow(value)
        ?? throw new Unreadable("missing-part", $"{IfcData.Name(owner)} refers to a record that is not in the file");

    private List<Vec3> Composite(StepRecord curve)
    {
        List<Vec3> points = [];
        foreach (StepValue item in curve[0].Items)
        {
            StepRecord segment = Part(curve, item);
            if (segment.Type is not ("IFCCOMPOSITECURVESEGMENT" or "IFCREPARAMETRISEDCOMPOSITECURVESEGMENT"))
            {
                throw new Unreadable("curve-unsupported", $"{IfcData.Name(segment)} is not a kind of segment that can be read");
            }

            IEnumerable<Vec3> piece = Points(data.Require(segment, 2));
            if (!IfcData.Flag(segment, 1))
            {
                piece = piece.Reverse();
            }

            Join(curve, points, [.. piece]);
        }

        return points;
    }

    /// <summary>Adds a piece at the end of a curve, turned round if only its other end fits.</summary>
    private void Join(StepRecord curve, List<Vec3> points, List<Vec3> piece)
    {
        data.Spend(piece.Count);
        if (points.Count > 0 && piece.Count > 0 && (piece[0] - points[^1]).Length > Gap)
        {
            if ((piece[^1] - points[^1]).Length <= Gap)
            {
                piece.Reverse();
                data.Remarks.Note("curve-turned", $"a segment of {IfcData.Name(curve)} runs the wrong way and was turned round");
            }
            else
            {
                data.Remarks.Warn(
                    "curve-gap",
                    $"the segments of {IfcData.Name(curve)} do not meet; the gap was closed with a straight line");
            }
        }

        points.AddRange(piece);
    }

    private List<Vec3> Trimmed(StepRecord curve)
    {
        StepRecord basis = data.Require(curve, 0);
        bool preferPoint = curve[4].Enumeration == "CARTESIAN";
        if (basis.Type == "IFCLINE")
        {
            return [OnLine(curve, basis, curve[1], preferPoint), OnLine(curve, basis, curve[2], preferPoint)];
        }

        if (basis.Type is not ("IFCCIRCLE" or "IFCELLIPSE"))
        {
            throw new Unreadable(
                "curve-unsupported",
                $"{IfcData.Name(curve)} is a part of {IfcData.Name(basis)}, which cannot be read");
        }

        Affine conic = Conic(basis);
        double from = OnConic(curve, conic, curve[1], preferPoint);
        double to = OnConic(curve, conic, curve[2], preferPoint);
        return IfcData.Flag(curve, 3) ? Arc(conic, from, Turn(to - from)) : Arc(conic, from, -Turn(from - to));
    }

    private Vec3 OnLine(StepRecord curve, StepRecord line, StepValue trim, bool preferPoint)
    {
        (Vec3? point, double? parameter) = Trim(curve, trim);
        if (point is Vec3 given && (preferPoint || parameter is null))
        {
            return given;
        }

        // The parameter counts in lengths of the vector, which is itself a length.
        StepRecord vector = data.Require(line, 1);
        Vec3 direction = IfcData.Direction(data.Require(vector, 0));
        return data.Point(data.Require(line, 0)) + parameter!.Value * data.Length(vector, 1) * direction;
    }

    /// <summary>The angle of a trimming point, seen from the middle of a circle or ellipse.</summary>
    private double OnConic(StepRecord curve, Affine conic, StepValue trim, bool preferPoint)
    {
        (Vec3? point, double? parameter) = Trim(curve, trim);
        if (point is Vec3 given && (preferPoint || parameter is null))
        {
            return Angle(conic, given);
        }

        return parameter!.Value * data.AngleUnit;
    }

    private static double Angle(Affine conic, Vec3 point)
    {
        Vec3 arm = point - conic.Origin;
        return Math.Atan2(arm.Dot(conic.Y) / conic.Y.Dot(conic.Y), arm.Dot(conic.X) / conic.X.Dot(conic.X));
    }

    private (Vec3? Point, double? Parameter) Trim(StepRecord curve, StepValue trim)
    {
        Vec3? point = trim.Items.Select(data.Follow).OfType<StepRecord>().Select(p => (Vec3?)data.Point(p)).FirstOrDefault();
        double? stated = trim.Items.Select(item => item.Number).FirstOrDefault(number => number is not null);
        double? parameter = stated is double number ? IfcData.Sane(curve, number) : null;
        return point is null && parameter is null
            ? throw new Unreadable("missing-part", $"{IfcData.Name(curve)} does not say where it starts or ends")
            : (point, parameter);
    }

    /// <summary>An angle between nothing and a full turn; no turn at all means all the way round.</summary>
    private static double Turn(double angle)
    {
        double turn = Math.IEEERemainder(angle, 2 * Math.PI);
        return turn < 1e-9 ? turn + 2 * Math.PI : turn;
    }

    /// <summary>A circle or ellipse as axes whose lengths are the radii.</summary>
    private Affine Conic(StepRecord conic)
    {
        Affine axes = placements.Axes(data.Require(conic, 0));
        double radiusX = data.Size(conic, 1);
        double radiusY = conic.Type == "IFCELLIPSE" ? data.Size(conic, 2) : radiusX;
        return axes with { X = radiusX * axes.X, Y = radiusY * axes.Y };
    }

    private static List<Vec3> Arc(Affine conic, double from, double turn)
    {
        int steps = Math.Max(1, (int)Math.Ceiling(Math.Abs(turn) / ShapeOutline.ArcStep - 1e-6));
        return [.. Enumerable.Range(0, steps + 1).Select(i => from + turn * i / steps)
            .Select(angle => conic.Point(new P2(Math.Cos(angle), Math.Sin(angle))))];
    }

    /// <summary>A list of points with, optionally, straight and curved runs between them given by point numbers from 1.</summary>
    private List<Vec3> Indexed(StepRecord curve)
    {
        StepRecord list = data.Require(curve, 0);
        List<Vec3> points = [.. list[0].Items.Select(item => data.LengthUnit * IfcData.Coordinates(list, item))];
        data.Spend(points.Count);
        if (curve[1].Items.Count == 0)
        {
            return points;
        }

        List<Vec3> path = [];
        foreach (StepValue segment in curve[1].Items)
        {
            List<Vec3> run = [.. segment.Items.Select(index => At(curve, points, index))];
            Join(curve, path, segment.TypeName == "IFCARCINDEX" && run.Count == 3 ? Through(run[0], run[1], run[2]) : run);
        }

        return path;
    }

    private static Vec3 At(StepRecord curve, List<Vec3> points, StepValue index) =>
        index.Whole is long number && number >= 1 && number <= points.Count
            ? points[(int)number - 1]
            : throw new Unreadable("missing-part", $"{IfcData.Name(curve)} refers to a point that is not in its list");

    /// <summary>The arc through three points; a straight line if they lie on one.</summary>
    private static List<Vec3> Through(Vec3 a, Vec3 b, Vec3 c)
    {
        Vec3 ab = b - a;
        Vec3 ac = c - a;
        Vec3 normal = ab.Cross(ac);
        double size = normal.Dot(normal);
        if (size <= 1e-18 * ab.Dot(ab) * ac.Dot(ac) || size == 0)
        {
            return [a, b, c];
        }

        Vec3 toCentre = (ac.Dot(ac) * normal.Cross(ab) + ab.Dot(ab) * ac.Cross(normal)) / (2 * size);
        Vec3 x = -toCentre;
        var circle = new Affine(a + toCentre, x, normal.Normalized().Cross(x), normal);
        Vec3 last = c - circle.Origin;
        return Arc(circle, 0, Turn(Math.Atan2(last.Dot(circle.Y), last.Dot(circle.X))));
    }
}
