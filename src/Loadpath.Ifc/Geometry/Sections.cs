using Loadpath.Model;

namespace Loadpath.Ifc;

/// <summary>Turns outlines into sections placed in space.</summary>
internal static class Sections
{
    /// <summary>A section from a bare outline: a standard shape if it is one, otherwise the outline about its centroid.</summary>
    /// <param name="plane">Where the outline is drawn.</param>
    public static PlacedSection FromOutline(Outline outline, Affine plane) =>
        ShapeRecogniser.Recognise(outline, new P2(0, 1)) is var (shape, up)
            ? Place(shape, up, outline, plane)
            : Bare(outline, plane);

    /// <summary>A section that stays an outline, whatever it looks like.</summary>
    public static PlacedSection Bare(Outline outline, Affine plane) => Place(ShapeOf(outline), new P2(0, 1), outline, plane);

    /// <summary>The outline as the model wants it: seen from its centroid.</summary>
    public static OutlineShape ShapeOf(Outline outline) =>
        new(About(outline.Centroid, outline.Outer), [.. outline.Holes.Select(hole => About(outline.Centroid, hole))]);

    public static PlacedSection Place(SectionShape shape, P2 up, Outline outline, Affine plane) =>
        new(Rounded(shape), plane.Point(outline.Centroid), plane.Direction(up), plane.Direction(up.Right),
            [.. outline.Outer.Select(p => plane.Direction(p - outline.Centroid))]);

    /// <summary>
    /// The same shape in whole nanometres, so that equal sections compare equal although units and coordinates left them with
    /// different rounding errors.
    /// </summary>
    private static SectionShape Rounded(SectionShape shape) => shape switch
    {
        IShape s => new IShape(Round(s.Depth), Round(s.Width), Round(s.Web), Round(s.Flange), Round(s.Fillet)),
        BoxShape s => new BoxShape(Round(s.Depth), Round(s.Width), Round(s.Wall), Round(s.OuterRadius)),
        PipeShape s => new PipeShape(Round(s.Diameter), Round(s.Wall)),
        RectangleShape s => new RectangleShape(Round(s.Depth), Round(s.Width)),
        RoundShape s => new RoundShape(Round(s.Diameter)),
        ChannelShape s => new ChannelShape(Round(s.Depth), Round(s.Width), Round(s.Web), Round(s.Flange), Round(s.Fillet)),
        AngleShape s => new AngleShape(Round(s.Depth), Round(s.Width), Round(s.Thickness), Round(s.Fillet)),
        TeeShape s => new TeeShape(Round(s.Depth), Round(s.Width), Round(s.Web), Round(s.Flange), Round(s.Fillet)),
        OutlineShape s => new OutlineShape(Round(s.Points), [.. s.Holes.Select(Round)]),
        _ => shape,
    };

    private static double Round(double metres) => Math.Round(metres, 9);

    private static IReadOnlyList<(double Y, double Z)> Round(IReadOnlyList<(double Y, double Z)> points) =>
        [.. points.Select(p => (Round(p.Y), Round(p.Z)))];

    private static IReadOnlyList<(double Y, double Z)> About(P2 centre, IReadOnlyList<P2> loop) =>
        [.. loop.Select(p => (p.X - centre.X, p.Y - centre.Y))];
}
