using Loadpath.Model;
using static Loadpath.Steel.Tests.Kit;

namespace Loadpath.Steel.Tests;

public class SectionTests
{
    private const double Mm = 1e-3;
    private const double Cm2 = 1e-4;
    private const double Cm3 = 1e-6;
    private const double Cm4 = 1e-8;
    private const double Dm6 = 1e-6;

    /// <summary>
    /// Values of the manufacturer's tables: https://orangebook.arcelormittal.com/node/16 for HE shapes (h, b, tw, tf, r in mm; A in
    /// cm², I in cm⁴, W in cm³, warping constant in dm⁶).
    /// </summary>
    [Theory]
    [InlineData(200, 200, 9, 15, 18, 78.1, 5700, 570, 642, 2000, 200, 306, 59.7, 0.171)]
    [InlineData(300, 300, 11, 19, 27, 149, 25200, 1680, 1870, 8560, 571, 870, 189, 1.69)]
    [InlineData(290, 300, 8.5, 14, 27, 112, 18300, 1260, 1380, 6310, 421, 641, 87.8, 1.20)]
    [InlineData(600, 300, 15.5, 30, 27, 270, 171000, 5700, 6420, 13500, 902, 1390, 677, 11.0)]
    public void Rolled_shapes_match_the_tables(
        double h, double b, double tw, double tf, double r,
        double a, double iy, double wy, double wply, double iz, double wz, double wplz, double it, double iw)
    {
        Section s = Sections.Of("HE", new IShape(h * Mm, b * Mm, tw * Mm, tf * Mm, r * Mm));
        // The tables give three figures.
        Near(a * Cm2, s.Area, 0.006);
        Near(iy * Cm4, s.Iy, 0.006);
        Near(wy * Cm3, s.Sy, 0.006);
        Near(wply * Cm3, s.Zy, 0.006);
        Near(iz * Cm4, s.Iz, 0.006);
        Near(wz * Cm3, s.Sz, 0.006);
        Near(wplz * Cm3, s.Zz, 0.006);
        Near(it * Cm4, s.J, 0.006);
        Near(iw * Dm6, s.Cw, 0.01);
    }

    /// <summary>
    /// UPE channels of https://orangebook.arcelormittal.com/node/253. The moduli about z that it prints for UPE 200 are 1.7 %
    /// above what the printed dimensions give; <see cref="Moduli_of_a_channel_by_slices"/> finds the values used here. The warping
    /// constant for thin walls is 4 to 5 % above the table; the finite elements of this project agree with it within 3 %.
    /// </summary>
    [Theory]
    [InlineData(200, 80, 6, 11, 13, 29.0, 1910, 191, 220, 187, 35.0, 63.3, 8.89, 0.0110)]
    [InlineData(300, 100, 9.5, 15, 15, 56.6, 7820, 522, 613, 538, 76, 137, 31.5, 0.0727)]
    public void Channels_match_the_tables(
        double h, double b, double tw, double tf, double r,
        double a, double iy, double wy, double wply, double iz, double wz, double wplz, double it, double iw)
    {
        Section s = Sections.Of("UPE", new ChannelShape(h * Mm, b * Mm, tw * Mm, tf * Mm, r * Mm));
        Near(a * Cm2, s.Area, 0.006);
        Near(iy * Cm4, s.Iy, 0.006);
        Near(wy * Cm3, s.Sy, 0.006);
        Near(wply * Cm3, s.Zy, 0.006);
        Near(iz * Cm4, s.Iz, 0.006);
        Near(wz * Cm3, s.Sz, 0.02);
        Near(wplz * Cm3, s.Zz, 0.02);
        Near(it * Cm4, s.J, 0.006);
        Near(iw * Dm6, s.Cw, 0.06);
    }

    /// <summary>The UPE 200 cut into 80 000 slices parallel to its web.</summary>
    [Fact]
    public void Moduli_of_a_channel_by_slices()
    {
        const double H = 200, B = 80, Tw = 6, Tf = 11, R = 13, Slice = 0.001;
        static double Height(double y)
        {
            double fromFillet = Math.Max(0, Tw + R - y);
            return y < Tw ? H : 2 * (Tf + R - Math.Sqrt(R * R - fromFillet * fromFillet));
        }

        (double At, double Area)[] slices =
            [.. Enumerable.Range(0, (int)(B / Slice)).Select(i => (i + 0.5) * Slice).Select(y => (y, Height(y) * Slice))];
        double area = slices.Sum(s => s.Area), centre = slices.Sum(s => s.At * s.Area) / area, sofar = 0;
        double half = slices.First(s => (sofar += s.Area) >= area / 2).At;
        Section channel = Sections.Of("UPE 200", new ChannelShape(H * Mm, B * Mm, Tw * Mm, Tf * Mm, R * Mm));
        Near(slices.Sum(s => Math.Abs(s.At - half) * s.Area) * 1e-9, channel.Zz, 1e-3);
        Near(slices.Sum(s => Math.Pow(s.At - centre, 2) * s.Area) / (B - centre) * 1e-9, channel.Sz, 1e-3);
    }

    [Fact]
    public void Round_bar_and_pipe_follow_the_closed_formulas()
    {
        const double D = 0.2, T = 0.01, Bore = D - 2 * T;
        Section bar = Sections.Of("bar", new RoundShape(D)), pipe = Sections.Of("pipe", new PipeShape(D, T));
        Near(Math.PI * D * D / 4, bar.Area, 1e-12);
        Near(Math.PI * Math.Pow(D, 4) / 64, bar.Iy, 1e-12);
        Near(Math.PI * Math.Pow(D, 4) / 32, bar.J, 1e-12);
        Near(Math.Pow(D, 3) / 6, bar.Zz, 1e-12);
        Near(Math.PI * (D * D - Bore * Bore) / 4, pipe.Area, 1e-12);
        Near(Math.PI * (Math.Pow(D, 4) - Math.Pow(Bore, 4)) / 64, pipe.Iz, 1e-12);
        Near(Math.PI * (Math.Pow(D, 4) - Math.Pow(Bore, 4)) / 32, pipe.J, 1e-12);
        Near((Math.Pow(D, 3) - Math.Pow(Bore, 3)) / 6, pipe.Zy, 1e-12);
    }

    /// <summary>Torsion constant b·t³ times a factor that Timoshenko and Goodier tabulate: 0.1406, 0.229, 0.281, 0.312.</summary>
    [Theory]
    [InlineData(1, 0.1406)]
    [InlineData(2, 0.229)]
    [InlineData(4, 0.281)]
    [InlineData(10, 0.312)]
    public void Rectangle_twists_as_theory_says(double ratio, double factor)
    {
        Section s = Sections.Of("flat", new RectangleShape(ratio * 0.03, 0.03));
        Near(factor * ratio * Math.Pow(0.03, 4), s.J, 0.003);
        Near(ratio * ratio * Math.Pow(0.03, 3) / 4, s.Zy, 1e-12);
        Near(5.0 / 6 * s.Area, s.ShearZ, 1e-9);
    }

    public static TheoryData<SectionShape> Shapes =>
    [
        new IShape(0.3, 0.15, 0.007, 0.011, 0.015),
        new ChannelShape(0.2, 0.08, 0.006, 0.011, 0.013),
        new TeeShape(0.15, 0.15, 0.007, 0.011, 0.015),
        new BoxShape(0.2, 0.1, 0.006),
        new RectangleShape(0.1, 0.04),
    ];

    /// <summary>The same outline once by its formulas and once as a polygon with arcs of short straight pieces.</summary>
    [Theory]
    [MemberData(nameof(Shapes))]
    public void Formula_and_polygon_agree(SectionShape shape)
    {
        Section formula = Sections.Of("formula", shape), polygon = Sections.Of("polygon", Sections.Outline(shape));
        Near(polygon.Area, formula.Area, 1e-3);
        Near(polygon.Iy, formula.Iy, 1e-3);
        Near(polygon.Iz, formula.Iz, 1e-3);
        Near(polygon.Sy, formula.Sy, 1e-3);
        Near(polygon.Sz, formula.Sz, 1e-3);
        Near(polygon.Zy, formula.Zy, 1e-3);
        Near(polygon.Zz, formula.Zz, 1e-3);
        Near(polygon.J, formula.J, 0.02);
        Near(polygon.ShearY, formula.ShearY, 0.16);
        Near(polygon.ShearZ, formula.ShearZ, 0.11);
        if (formula.Cw > 0)
        {
            Near(polygon.Cw, formula.Cw, 0.03);
        }
    }

    /// <summary>Torsion of an equilateral triangle: √3/80 times the fourth power of its side.</summary>
    [Fact]
    public void Triangle_twists_as_theory_says()
    {
        const double Side = 0.1;
        Section s = Sections.Of("triangle", new OutlineShape([(0, 0), (Side, 0), (Side / 2, Side * Math.Sqrt(3) / 2)], []));
        Near(Math.Sqrt(3) / 80 * Math.Pow(Side, 4), s.J, 1e-3);
        Near(s.Iy, s.Iz, 1e-9);
    }

    [Fact]
    public void Direction_and_start_of_an_outline_do_not_matter()
    {
        (double, double)[] points = [(0, 0), (0.1, 0), (0.1, 0.02), (0.02, 0.02), (0.02, 0.15), (0, 0.15)];
        Section a = Sections.Of("a", new OutlineShape(points, []));
        Section b = Sections.Of("b", new OutlineShape([.. points.Reverse()], []));
        Section c = Sections.Of("c", new OutlineShape([.. points.Skip(2).Concat(points.Take(2)).Select(p => (p.Item1 + 5, p.Item2 - 3))], []));
        foreach (Section other in new[] { b, c })
        {
            Near(a.Area, other.Area, 1e-9);
            Near(a.Iy, other.Iy, 1e-9);
            Near(a.Zz, other.Zz, 1e-6);
            Near(a.J, other.J, 1e-2);
        }
    }

    /// <summary>
    /// ISO 657-1 gives 280 and 73.0 cm⁴ for an angle of 100x100x10 mm. Its tables round the toes, which this model cannot, so the
    /// values here are up to 3 % higher.
    /// </summary>
    [Fact]
    public void Equal_angle_has_its_principal_axes_at_45_degrees()
    {
        var angle = new AngleShape(0.1, 0.1, 0.01, 0.012);
        PrincipalSection principal = Sections.Principal("L100x10", angle);
        Assert.Equal(45, Math.Abs(principal.Rotation) * 180 / Math.PI, 6);
        Near(280 * Cm4, Math.Max(principal.Section.Iy, principal.Section.Iz), 0.03);
        Near(73.0 * Cm4, Math.Min(principal.Section.Iy, principal.Section.Iz), 0.03);
        Section upright = Sections.Of("L100x10", angle);
        Near(upright.Iy + upright.Iz, principal.Section.Iy + principal.Section.Iz, 1e-9);
        Assert.IsType<OutlineShape>(principal.Section.Shape);
    }

    [Fact]
    public void Symmetric_shapes_are_not_turned()
        => Assert.Equal(0, Sections.Principal("I", new IShape(0.3, 0.15, 0.007, 0.011, 0.015)).Rotation, 9);

    /// <summary>
    /// The shear centre of a thin channel lies 3b²tf/(6b tf + h tw) behind the web, b and h between centre lines.
    /// </summary>
    [Fact]
    public void Shear_centre_of_a_channel_is_behind_its_web()
    {
        const double H = 0.2, B = 0.08, Tw = 0.002, Tf = 0.002;
        var shape = new ChannelShape(H, B, Tw, Tf);
        double b = B - Tw / 2, h = H - Tf, e = 3 * b * b * Tf / (6 * b * Tf + h * Tw);
        double fromBack = Sections.Outline(shape).Points.Min(p => p.Y);
        OutlineShape outline = Sections.Outline(shape);
        double centroid = CentroidY(outline);
        Assert.Equal(fromBack + Tw / 2 - e, centroid + Sections.ShearCentre(shape).Y, 5e-4);
        Assert.Equal(0, Sections.ShearCentre(shape).Z, 1e-9);
    }

    private static double CentroidY(OutlineShape outline)
    {
        double area = 0, moment = 0;
        for (int i = 0; i < outline.Points.Count; i++)
        {
            ((double y0, double z0), (double y1, double z1)) = (outline.Points[i], outline.Points[(i + 1) % outline.Points.Count]);
            double cross = y0 * z1 - y1 * z0;
            area += cross / 2;
            moment += cross * (y0 + y1) / 6;
        }

        return moment / area;
    }

    public static TheoryData<SectionShape> Nonsense =>
    [
        new IShape(0.3, 0.15, 0.2, 0.011),
        new IShape(0.02, 0.15, 0.007, 0.011),
        new IShape(double.NaN, 0.15, 0.007, 0.011),
        new BoxShape(0.1, 0.1, 0.06),
        new PipeShape(0.1, 0.06),
        new RectangleShape(-0.1, 0.1),
        new RoundShape(0),
        new ChannelShape(0.2, 0.08, 0.09, 0.011),
        new AngleShape(0.1, 0.1, 0.11),
        new TeeShape(0.1, 0.1, 0.01, 0.12),
        new OutlineShape([(0, 0), (1, 0)], []),
    ];

    [Theory]
    [MemberData(nameof(Nonsense))]
    public void Impossible_dimensions_are_refused(SectionShape shape)
        => Assert.Throws<ArgumentException>(() => Sections.Of("bad", shape));
}
