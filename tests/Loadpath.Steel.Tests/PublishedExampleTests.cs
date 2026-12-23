using Loadpath.Model;
using static Loadpath.Steel.Tests.Kit;

namespace Loadpath.Steel.Tests;

/// <summary>
/// Results of worked examples that others have published, for LRFD and ASD. Section properties are those of the source, so that
/// these tests are about the rules alone. "STAAD" stands for the verification pages of STAAD.Pro, whose addresses all begin with
/// https://docs.bentley.com/LiveContent/web/; many of them quote the results of the AISC design examples beside their own.
/// </summary>
public class PublishedExampleTests
{
    private const double Rounded = 0.01;

    private static (double Lrfd, double Asd) Both(SteelMember member, Demand demand, string name)
        => (Lrfd(member, demand).Capacity(name), Asd(member, demand).Capacity(name));

    private static void Matches((double Lrfd, double Asd) actual, double lrfd, double asd, double unit, double tolerance = Rounded)
    {
        Near(lrfd * unit, actual.Lrfd, tolerance);
        Near(asd * unit, actual.Asd, tolerance);
    }

    private static readonly IShape W14x90 = new(14.0 * Inch, 14.5 * Inch, 0.440 * Inch, 0.710 * Inch, 0.6 * Inch);

    /// <summary>W14x90, 30 ft long, held at mid-height against y: design examples E.1 and E.4, numbers in docs/research.md 7.2.</summary>
    [Fact]
    public void Column_with_flexural_and_torsional_buckling()
    {
        Section section = With(W14x90, 26.5, 999, 362, j: 4.06, cw: 15930);
        var member = new SteelMember("c", section, Grade(50), 30 * Foot) { Ly = 15 * Foot };
        MemberCheck result = Lrfd(member, Uniform(member.Length, -100 * Kip));
        Near(927.5 * Kip, result.Named("buckling about x").Capacity!.Value, Rounded);
        Near(1003 * Kip, result.Named("buckling about y").Capacity!.Value, Rounded);
        Near(837.0 * Kip, result.Named("torsional").Capacity!.Value, Rounded);
        Assert.Equal("E4-2", result.Named("torsional").Steps.Single(s => s.Symbol == "Fet").Equation);
    }

    /// <summary>W14x120 of 65 ksi steel, docs/research.md 7.2: 865 kip by AISC, 857.8 by STAAD.</summary>
    [Fact]
    public void Column_of_high_strength_steel()
    {
        var shape = new IShape(14.5 * Inch, 14.7 * Inch, 0.590 * Inch, 0.940 * Inch, 0.6 * Inch);
        // Lc/r = 96.14 about y.
        double iy = 35.3 * Math.Pow(30 * 12 / 96.14, 2);
        var member = new SteelMember("c", With(shape, 35.3, 1380, iy), Grade(65), 30 * Foot);
        Near(865 * Kip, Lrfd(member, Uniform(member.Length, -Kip)).Capacity("about y"), Rounded);
    }

    /// <summary>Welded column with a slender web, example E.2: STAAD.Pro%20Help-v2024, "AISC 360-16 Built Up Column E.2".</summary>
    [Fact]
    public void Column_with_a_slender_web()
    {
        var shape = new IShape(17 * Inch, 8 * Inch, 0.25 * Inch, 1 * Inch);
        var member = new SteelMember("c", Sections.Of("plates", shape), Grade(50), 15 * Foot);
        Near(19.75 * Inch2, member.Section.Area, 1e-9);
        Near(1096 * Inch4, member.Section.Iy, 0.001);
        Near(85.35 * Inch4, member.Section.Iz, 0.001);
        Matches(Both(member, Uniform(member.Length, -Kip), "about y"), 500, 332, Kip);
        Assert.Equal("E7-1", Lrfd(member, Uniform(member.Length, -Kip)).Named("buckling about y").Equation);
    }

    private static readonly IShape W18x50 = new(18.0 * Inch, 7.50 * Inch, 0.355 * Inch, 0.570 * Inch, 0.4 * Inch);

    /// <summary>W18x50 held all along its flange, docs/research.md 7.2.</summary>
    [Fact]
    public void Beam_with_full_plastic_strength()
    {
        var member = new SteelMember("b", With(W18x50, 14.7, 800, 40.1, 88.9, 101, j: 1.24, cw: 3044), Grade(50), 35 * Foot);
        Matches(Both(member, Uniform(member.Length, mx: KipFoot), "Yielding"), 378.8, 252.0, KipFoot);
    }

    /// <summary>The same beam braced at its third points, docs/research.md 7.2.</summary>
    [Fact]
    public void Beam_that_buckles_sideways_between_braces()
    {
        double length = 35 * Foot;
        var member = new SteelMember("b", With(W18x50, 14.7, 800, 40.1, 88.9, 101, j: 1.24, cw: 3044), Grade(50), length)
        {
            Braces = [length / 3, 2 * length / 3],
        };
        Demand load = Varying(length, x => new InnerForces(0, 0, 0, 0, 4 * x * (1 - x) * 266 * KipFoot, 0), 60);
        MemberCheck result = Lrfd(member, load);
        Near(1.01, result.Value("Cb"), Rounded);
        Near(69.9 * Inch, result.Value("Lp"), Rounded);
        Near(203 * Inch, result.Value("Lr"), Rounded);
        Matches(Both(member, load, "Lateral"), 304.7, 202.7, KipFoot);
        Assert.Equal("F2-2", result.Named("Lateral").Equation);
    }

    /// <summary>W14x99 with axial force and moments about both axes, example H.1, docs/research.md 7.2.</summary>
    [Fact]
    public void Beam_column()
    {
        var shape = new IShape(14.2 * Inch, 14.6 * Inch, 0.485 * Inch, 0.780 * Inch, 0.6 * Inch);
        double iy = 29.1 * 3.71 * 3.71;
        var member = new SteelMember("bc", With(shape, 29.1, 1110, iy, 157, 173, 55.2, 83.6, 5.37, 18000), Grade(50), 14 * Foot);
        MemberCheck lrfd = Lrfd(member, Uniform(member.Length, -400 * Kip, 250 * KipFoot, 80 * KipFoot));
        MemberCheck asd = Asd(member, Uniform(member.Length, -267 * Kip, 167 * KipFoot, 53.3 * KipFoot));
        Near(1130 * Kip, lrfd.Capacity("buckling about y"), Rounded);
        Near(751 * Kip, asd.Capacity("buckling about y"), Rounded);
        Near(642 * KipFoot, lrfd.Capacity("Lateral"), Rounded);
        Near(428 * KipFoot, asd.Capacity("Lateral"), Rounded);
        Near(311 * KipFoot, lrfd.Capacity("bending about y"), Rounded);
        Near(207 * KipFoot, asd.Capacity("bending about y"), Rounded);
        Near(0.929, lrfd.Named("Axial force and bending").Ratio!.Value, Rounded);
        Near(0.931, asd.Named("Axial force and bending").Ratio!.Value, Rounded);
        Assert.Equal("H1-1a", lrfd.Named("Axial force and bending").Equation);
    }

    /// <summary>W21x48, whose flange is not compact, example F.3: STAAD.Pro%20Help-v16/en, GUID-5889D07E.</summary>
    [Fact]
    public void Beam_with_a_noncompact_flange()
    {
        var shape = new IShape(20.6 * Inch, 8.14 * Inch, 0.350 * Inch, 0.430 * Inch, 0.5 * Inch);
        var member = new SteelMember("b", With(shape, 14.1, 959, 38.7, 93.0, 107, 9.509, 14.9), Grade(50), 40 * Foot);
        Demand demand = Uniform(member.Length, mx: KipFoot, my: KipFoot);
        Matches(Both(member, demand, "Flange local buckling, bending about x"), 397.7, 264.6, KipFoot);
        Near(0.9 * 61.362 * KipFoot, Lrfd(member, demand).Capacity("Flange local buckling, bending about y"), Rounded);
        Near(0.9 * 62.083 * KipFoot, Lrfd(member, demand).Capacity("Yielding, bending about y"), Rounded);
    }

    /// <summary>W12x58 bent about its weak axis, example F.5: STAAD.Pro%20Help-v16/en, GUID-5889D07B.</summary>
    [Fact]
    public void Beam_bent_about_its_weak_axis()
    {
        var shape = new IShape(12.2 * Inch, 10.0 * Inch, 0.360 * Inch, 0.640 * Inch, 0.6 * Inch);
        var member = new SteelMember("b", With(shape, 17.0, 475, 107, 78.0, 86.4, 21.4, 32.5), Grade(50), 15 * Foot);
        Matches(Both(member, Uniform(member.Length, my: KipFoot), "about y"), 121.9, 81.09, KipFoot);
    }

    /// <summary>W21x48 in shear both ways: STAAD.Pro%20Help-v2024, "AISC 360-16 Shear Weak Axis".</summary>
    [Fact]
    public void Shear_along_flanges_and_web()
    {
        var shape = new IShape(20.6 * Inch, 8.14 * Inch, 0.350 * Inch, 0.430 * Inch, 0.5 * Inch);
        var member = new SteelMember("b", Sections.Of("W21x48", shape), Grade(50), 20 * Foot);
        Demand demand = Uniform(member.Length, vy: Kip, vx: Kip);
        Matches(Both(member, demand, "along the flanges"), 189, 125.8, Kip);
        Matches(Both(member, demand, "along the web"), 216.3, 144.2, Kip);
    }

    private static SteelMember C15x50 => new("c",
        With(new ChannelShape(15.0 * Inch, 3.72 * Inch, 0.716 * Inch, 0.650 * Inch, 0.5 * Inch), 14.7, 404, 11.0, 53.8, 68.5, 3.77, 8.14, 2.65, 492),
        Grade(36), 180 * Inch)
    {
        Braces = [60 * Inch, 120 * Inch],
    };

    /// <summary>C15x50 with everything at once: STAAD.Pro%20Help-v21/en, GUID-EF4087A4.</summary>
    [Fact]
    public void Channel()
    {
        MemberCheck result = Lrfd(C15x50, Uniform(C15x50.Length, -Kip, KipFoot, KipFoot, Kip, Kip));
        Near(447.6 * Kip, result.Named("buckling about x").Capacity!.Value, Rounded);
        Near(76.70 * Kip, result.Named("buckling about y").Capacity!.Value, Rounded);
        Near(76.80 * Ksi, result.Value("Fez"), Rounded);
        Near(389.3 * Kip, result.Named("flexural-torsional").Capacity!.Value, Rounded);
        Near(185.0 * KipFoot, result.Named("Yielding, bending about x").Capacity!.Value, Rounded);
        Near(177.7 * KipFoot, result.Named("Lateral").Capacity!.Value, Rounded);
        Near(16.29 * KipFoot, result.Named("bending about y").Capacity!.Value, Rounded);
        Near(208.8 * Kip, result.Named("along the web").Capacity!.Value, Rounded);
        Near(94.01 * Kip, result.Named("along the flanges").Capacity!.Value, Rounded);
        Near(43.21 * Inch, result.Value("Lp"), Rounded);
        Near(234.9 * Inch, result.Value("Lr"), Rounded);
        Near(1.077, result.Value("c"), Rounded);
        Near(476.3 * Kip, Lrfd(C15x50, Uniform(C15x50.Length, Kip)).Capacity("Yielding in tension"), Rounded);
    }

    /// <summary>C15x33.9 braced every 5 ft, example F.2: STAAD.Pro%20Help-v16/ja, GUID-A90CED96.</summary>
    [Fact]
    public void Channel_that_buckles_sideways()
    {
        var shape = new ChannelShape(15.0 * Inch, 3.40 * Inch, 0.400 * Inch, 0.650 * Inch, 0.5 * Inch);
        var member = new SteelMember("c", With(shape, 10.0, 315, 8.07, 42.0, 50.8, j: 1.01, cw: 355.5), Grade(36), 5 * Foot) { Cb = 1 };
        Demand demand = Uniform(member.Length, mx: KipFoot);
        Matches(Both(member, demand, "Lateral"), 131, 86.8, KipFoot);
        Near(3.7395 * Foot, Lrfd(member, demand).Value("Lp"), Rounded);
        Near(14.489 * Foot, Lrfd(member, demand).Value("Lr"), Rounded);
    }

    /// <summary>WT7x34 as a column, https://sdcverifier.com/benchmarks/example-e-7-wt-compression-member-without-slender-elements/.</summary>
    [Fact]
    public void Tee_column()
    {
        var shape = new TeeShape(7.02 * Inch, 10.0 * Inch, 0.415 * Inch, 0.720 * Inch, 0.6 * Inch);
        var member = new SteelMember("t", With(shape, 10.0, 32.6, 60.7, j: 1.50), Grade(50), 20 * Foot);
        MemberCheck result = Lrfd(member, Uniform(member.Length, -Kip));
        Near(128 * Kip, result.Capacity("buckling"), Rounded);
        Near(128 * Kip, result.Named("buckling about x").Capacity!.Value, Rounded);
    }

    private static BoxShape Tube(double depth, double width, double wall, double corner)
        => new(depth * Inch, width * Inch, wall * Inch, corner * Inch);

    /// <summary>
    /// HSS8x8x3/16 with a slender flange, example F.8B: STAAD.Pro%20Help-v21/en, GUID-5889D07A. AISC gives 45.4 and 30.2 kip·ft
    /// from a rounder calculation, STAAD 46.28 and 30.79.
    /// </summary>
    [Fact]
    public void Square_tube_with_slender_walls()
    {
        Section section = With(Tube(8, 8, 0.174, 1.5 * 0.174), 5.37, 54.4, 54.4, 13.6, 15.7, 13.6, 15.7, 84.5);
        var member = new SteelMember("b", section, Grade(50), 21 * Foot);
        Demand demand = Uniform(member.Length, -Kip, KipFoot);
        Matches(Both(member, demand, "Flange local buckling, bending about x"), 46.28, 30.79, KipFoot);
        Near(6.33 * Inch, Lrfd(member, demand).Value("bex"), Rounded);
        Near(0.9 * 168.40 * Kip, Lrfd(member, demand).Named("buckling about y").Capacity!.Value, Rounded);
        Near(0.9 * 78.07 * Kip, Lrfd(member, Uniform(member.Length, vy: Kip)).Capacity("shear"), Rounded);
    }

    /// <summary>HSS10x6x3/16 with a noncompact flange, example F.7: STAAD.Pro%20Help-v15/ja, GUID-5889D079.</summary>
    [Fact]
    public void Rectangular_tube_with_a_noncompact_flange()
    {
        Section section = With(Tube(10, 6, 0.174, 1.5 * 0.174), 5.37, 74.6, 34.1, 14.92, 18.0, 11.37, 12.7, 73.8);
        var member = new SteelMember("b", section, Grade(50), 21 * Foot) { Cb = 1.14 };
        Demand demand = Uniform(member.Length, -Kip, KipFoot, KipFoot);
        MemberCheck result = Lrfd(member, demand);
        Matches(Both(member, demand, "Flange local buckling, bending about x"), 59.8, 39.8, KipFoot);
        Near(17.511 * Foot, result.Value("Lp"), Rounded);
        Near(464.32 * Foot, result.Value("Lr"), Rounded);
        Near(0.9 * 37.476 * KipFoot, result.Capacity("Flange local buckling, bending about y"), Rounded);
        Near(0.9 * 169.38 * Kip, result.Named("buckling about x").Capacity!.Value, Rounded);
        Near(0.9 * 123.59 * Kip, result.Named("buckling about y").Capacity!.Value, Rounded);
    }

    /// <summary>Box of 8x8x0.30 in with sharp corners: STAAD.Pro%20Help-v21/en, GUID-EE9966E9.</summary>
    [Fact]
    public void Box_with_axial_force_and_bending()
    {
        var member = new SteelMember("b", With(Tube(8, 8, 0.30, 0), 9.24, 91.45, 91.45, 22.86, 26.69, 22.86, 26.69), Grade(50), 60 * Inch);
        Demand demand = Uniform(member.Length, -11.80 * Kip, 599.6 * KipInch);
        Matches(Both(member, demand, "buckling about x"), 404.9, 269.4, Kip);
        Matches(Both(member, demand, "Yielding, bending about x"), 1201, 799.2, KipInch);
        Near(0.514, Lrfd(member, demand).Named("Axial force and bending").Ratio!.Value, Rounded);
        Near(0.772, Asd(member, demand).Named("Axial force and bending").Ratio!.Value, Rounded);
    }

    /// <summary>Pipe of 10 in by 0.25 in: STAAD.Pro%20Help-v21/en, GUID-2F31F8EC.</summary>
    [Fact]
    public void Pipe_with_axial_force_bending_and_shear()
    {
        var shape = new PipeShape(10 * Inch, 0.25 * Inch);
        var member = new SteelMember("p", With(shape, 7.66, 91.05, 91.05, 18.21, 23.77, 18.21, 23.77), Grade(50), 60 * Inch);
        Demand demand = Uniform(member.Length, -11.75 * Kip, 599.6 * KipInch, vy: Kip);
        Matches(Both(member, demand, "buckling about x"), 337.0, 224.3, Kip);
        Matches(Both(member, demand, ", bending"), 1070, 711.7, KipInch);
        Matches(Both(member, demand, "shear"), 103.4, 68.78, Kip);
        Near(0.578, Lrfd(member, demand).Named("Axial force and bending").Ratio!.Value, Rounded);
        Near(0.869, Asd(member, demand).Named("Axial force and bending").Ratio!.Value, Rounded);
        Assert.Equal("H1-1b", Lrfd(member, demand).Named("Axial force and bending").Equation);
    }

    /// <summary>Pipe 10 Std as a column, example E.11: STAAD.Pro%20Help-v21/ja, GUID-5889D084 (221 and 147 kip by AISC).</summary>
    [Fact]
    public void Pipe_column()
    {
        var shape = new PipeShape(10.8 * Inch, 0.340 * Inch);
        var member = new SteelMember("p", With(shape, 11.5, 151, 151), Grade(35), 30 * Foot) { Ly = 15 * Foot };
        Matches(Both(member, Uniform(member.Length, -Kip), "buckling about x"), 218.6, 145.4, Kip);
    }

    /// <summary>Pipe 8 x-Strong as a beam, example F.9: STAAD.Pro%20Help-v2025.0.1, "AISC 360-16 Pipe F.9".</summary>
    [Fact]
    public void Pipe_beam()
    {
        var shape = new PipeShape(8.63 * Inch, 0.466 * Inch);
        var member = new SteelMember("p", With(shape, 11.9, 100, 100, 23.1, 31.0, 23.1, 31.0), Grade(35), 16 * Foot);
        Matches(Both(member, Uniform(member.Length, mx: KipFoot), "Yielding"), 81.38, 54.14, KipFoot);
    }
}
