using Loadpath.Model;

namespace Loadpath.Ifc;

/// <summary>A section somewhere in space, before it is known from which side the member will look at it.</summary>
/// <param name="Up">Direction of the shape's depth.</param>
/// <param name="Side">Direction in which the shape's positive y points.</param>
/// <param name="Rim">Points of the outline as seen from the centroid.</param>
internal sealed record PlacedSection(SectionShape Shape, Vec3 Centroid, Vec3 Up, Vec3 Side, IReadOnlyList<Vec3> Rim);

/// <summary>A straight member with one section, in some coordinate system.</summary>
/// <param name="Rim">Points of the outline as seen from the centroid.</param>
internal sealed record Straight(Vec3 Start, Vec3 End, Vec3 Up, SectionShape Shape, double Area, IReadOnlyList<Vec3> Rim)
{
    public double Length => (End - Start).Length;

    /// <summary>
    /// Null if the shape is the real section. Otherwise it is only an envelope, and this is the volume of material divided by the
    /// length, or 0 if that is not known.
    /// </summary>
    public double? Openwork { get; init; }

    /// <summary>What was cut from the body. The axis already ends where a cut that is an end goes through it.</summary>
    public IReadOnlyList<(Cut Cut, bool IsEnd)> Cuts { get; init; } = [];

    /// <summary>Puts a section on an axis.</summary>
    /// <remarks>
    /// The model fixes the positive y of a section by its axis and its up direction. A profile that was mirrored, or that is
    /// extruded backwards, has it on the other side and must be described anew.
    /// </remarks>
    public static Straight Create(Vec3 start, Vec3 end, PlacedSection section, double area)
    {
        (SectionShape shape, Vec3 up) = section.Up.Cross(end - start).Dot(section.Side) >= 0
            ? (section.Shape, section.Up)
            : Mirrored(section.Shape, section.Up, section.Side);
        return new Straight(start, end, up, shape, area, section.Rim);
    }

    /// <summary>Moves the member by a transformation that keeps its shape.</summary>
    public Straight Moved(Affine by)
    {
        // Mirroring turns right-handed axes into left-handed ones, so the section is put on its axis again.
        Vec3 side = Up.Cross(End - Start).Normalized();
        var section =
            new PlacedSection(Shape, by.Point(Start), by.Direction(Up), by.Direction(side), [.. Rim.Select(by.Direction)]);
        return Create(by.Point(Start), by.Point(End), section, Area) with
        {
            Openwork = Openwork,
            Cuts = [.. Cuts.Select(c => (c.Cut.Moved(by), c.IsEnd))],
        };
    }

    private static (SectionShape Shape, Vec3 Up) Mirrored(SectionShape shape, Vec3 up, Vec3 side) => shape switch
    {
        ChannelShape => (shape, -up),
        AngleShape angle => (angle with { Depth = angle.Width, Width = angle.Depth }, side),
        OutlineShape outline => (new OutlineShape(Flipped(outline.Points), [.. outline.Holes.Select(Flipped)]), up),
        _ => (shape, up),
    };

    private static IReadOnlyList<(double Y, double Z)> Flipped(IReadOnlyList<(double Y, double Z)> points) =>
        [.. points.Reverse().Select(p => (-p.Y, p.Z))];
}
