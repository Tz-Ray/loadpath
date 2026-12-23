using Loadpath.Model;

namespace Loadpath.Joining;

/// <summary>A drawn member as a box around its section, swept along a straight axis.</summary>
internal sealed class Body
{
    /// <summary>Shorter members have no direction worth using.</summary>
    public const double MinLength = 1e-3;

    /// <summary>Keeps tolerances above zero for sections without usable dimensions.</summary>
    private const double SmallestHalf = 0.005;

    private readonly Vec3 toCentre;

    public Body(PhysicalMember source, int index)
    {
        Source = source;
        Index = index;
        Vec3 along = source.End - source.Start;
        Length = along.Length;
        U = along / Length;
        W = Across(source.Up) ?? Across(Vec3.UnitZ) ?? Across(Vec3.UnitX)!.Value;
        V = W.Cross(U);

        Extent box = Extent.Of(source.Shape);
        HalfV = Math.Max(SmallestHalf, (box.HighY - box.LowY) / 2);
        HalfW = Math.Max(SmallestHalf, (box.HighZ - box.LowZ) / 2);
        toCentre = (box.HighY + box.LowY) / 2 * V + (box.HighZ + box.LowZ) / 2 * W;
    }

    public PhysicalMember Source { get; }

    /// <summary>Position in the order of identifiers.</summary>
    public int Index { get; }

    public string Id => Source.Id;

    public MemberRole Role => Source.Role;

    public double Length { get; }

    public Vec3 U { get; }

    public Vec3 V { get; }

    public Vec3 W { get; }

    public double HalfV { get; }

    public double HalfW { get; }

    /// <summary>The larger of depth and width.</summary>
    public double Size => 2 * Math.Max(HalfV, HalfW);

    /// <summary>Columns carry beams, and beams carry braces.</summary>
    public int Rank => Role switch { MemberRole.Column => 2, MemberRole.Beam => 1, _ => 0 };

    /// <summary>Point on the centroid axis.</summary>
    public Vec3 Axis(double at) => Source.Start + at * U;

    /// <summary>Point on the centre line of the box, which differs from the axis for angles, channels and tees.</summary>
    public Vec3 Centre(double at) => Axis(at) + toCentre;

    public double AtEnd(int end) => end == 0 ? 0 : Length;

    public Vec3 Outward(int end) => end == 0 ? -U : U;

    /// <summary>Half the section's extent in a direction.</summary>
    public double HalfAlong(Vec3 direction) => HalfV * Math.Abs(V.Dot(direction)) + HalfW * Math.Abs(W.Dot(direction));

    /// <summary>Position along this axis nearest to a point.</summary>
    public double Project(Vec3 point) => (point - Source.Start).Dot(U);

    /// <summary>How far the file's own reference axis runs on past the drawn end; 0 if there is none.</summary>
    public double AxisBeyond(int end)
    {
        if (Source.AxisStart is not { } a || Source.AxisEnd is not { } b)
            return 0;
        double first = Project(a), second = Project(b);
        double beyond = end == 0 ? -Math.Min(first, second) : Math.Max(first, second) - Length;
        return double.IsFinite(beyond) ? Math.Max(0, beyond) : 0;
    }

    public Box Bounds()
    {
        Vec3 a = Centre(0), b = Centre(Length);
        Vec3 half = new(HalfAlong(Vec3.UnitX), HalfAlong(Vec3.UnitY), HalfAlong(Vec3.UnitZ));
        return Box.Around(a, b).Grow(half);
    }

    private Vec3? Across(Vec3 up)
    {
        Vec3 across = up - up.Dot(U) * U;
        return across.Length > 1e-6 * up.Length ? across.Normalized() : null;
    }

    private readonly record struct Extent(double LowY, double HighY, double LowZ, double HighZ)
    {
        public static Extent Of(SectionShape shape) => shape switch
        {
            IShape s => Centred(s.Width, s.Depth),
            BoxShape s => Centred(s.Width, s.Depth),
            RectangleShape s => Centred(s.Width, s.Depth),
            PipeShape s => Centred(s.Diameter, s.Diameter),
            RoundShape s => Centred(s.Diameter, s.Diameter),
            ChannelShape s => Around(
                s.Width, s.Depth,
                Mean((s.Depth * s.Web, s.Web / 2), (2 * (s.Width - s.Web) * s.Flange, (s.Width + s.Web) / 2)),
                s.Depth / 2),
            AngleShape s => Around(
                s.Width, s.Depth,
                Mean((s.Depth * s.Thickness, s.Thickness / 2),
                    ((s.Width - s.Thickness) * s.Thickness, (s.Width + s.Thickness) / 2)),
                Mean((s.Depth * s.Thickness, s.Depth / 2), ((s.Width - s.Thickness) * s.Thickness, s.Thickness / 2))),
            TeeShape s => Around(
                s.Width, s.Depth,
                s.Width / 2,
                Mean((s.Width * s.Flange, s.Depth - s.Flange / 2), ((s.Depth - s.Flange) * s.Web, (s.Depth - s.Flange) / 2))),
            OutlineShape { Points.Count: > 0 } s => OfOutline(s.Points),
            _ => default,
        };

        private static Extent Centred(double width, double depth) => Around(width, depth, width / 2, depth / 2);

        private static Extent Around(double width, double depth, double y, double z) =>
            double.IsFinite(width + depth + y + z) ? new(-y, width - y, -z, depth - z) : default;

        private static double Mean(params ReadOnlySpan<(double Area, double At)> parts)
        {
            double area = 0, moment = 0;
            foreach ((double a, double at) in parts)
            {
                area += a;
                moment += a * at;
            }

            return moment / area;
        }

        private static Extent OfOutline(IReadOnlyList<(double Y, double Z)> points)
        {
            double lowY = points.Min(p => p.Y), highY = points.Max(p => p.Y);
            double lowZ = points.Min(p => p.Z), highZ = points.Max(p => p.Z);
            double area = 0, y = 0, z = 0;
            for (int i = 0; i < points.Count; i++)
            {
                // Relative to a corner, so that an outline far from its origin loses no digits.
                (double y0, double z0) = (points[i].Y - lowY, points[i].Z - lowZ);
                (double y1, double z1) = (points[(i + 1) % points.Count].Y - lowY, points[(i + 1) % points.Count].Z - lowZ);
                double cross = y0 * z1 - y1 * z0;
                area += cross / 2;
                y += (y0 + y1) * cross / 6;
                z += (z0 + z1) * cross / 6;
            }

            return Around(highY - lowY, highZ - lowZ, y / area, z / area);
        }
    }
}
