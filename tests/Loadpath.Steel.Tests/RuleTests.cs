using Loadpath.Model;
using static Loadpath.Steel.Tests.Kit;

namespace Loadpath.Steel.Tests;

/// <summary>The rules against theory, against a second calculation written in another way, and against common sense.</summary>
public class RuleTests
{
    private const double E = 200e9, G = 77.2e9, Fy = 355e6;

    private static SteelMember Member(SectionShape shape, double length) => new("m", Sections.Of("s", shape), Samples.S355, length);

    private static double Nominal(SteelMember member, string name, double n = 0, double mx = 0, double my = 0)
        => Lrfd(member, Uniform(member.Length, n, mx, my)).Named(name).Capacity!.Value / 0.9;

    /// <summary>
    /// The elastic moment at which a beam buckles sideways, from the differential equation: π/L·√(E·Iy·(G·J + π²·E·Cw/L²)).
    /// F2-4 is this formula rearranged, with the constant 0.078 standing for G/(π²·E) times 2.
    /// </summary>
    [Theory]
    [InlineData("rolled")]
    [InlineData("welded, compact")]
    [InlineData("channel")]
    public void Elastic_lateral_torsional_buckling_follows_theory(string shape)
    {
        foreach (double length in new[] { 15.0, 25, 40 })
        {
            SteelMember member = Member(Samples.Shapes[shape], length);
            Section s = member.Section;
            double theory = Math.PI / length * Math.Sqrt(E * s.Iz * (G * s.J + Math.Pow(Math.PI / length, 2) * E * s.Cw));
            Check check = Lrfd(member, Uniform(length, mx: 1000)).Named("Lateral");
            Assert.Equal("F2-3", check.Equation);
            Near(theory, check.Capacity!.Value / 0.9, 0.01);
        }
    }

    /// <summary>As above for tubes, where F7-11 rounds π·√(G/E) up to 2 and warping plays no part.</summary>
    [Fact]
    public void Elastic_lateral_torsional_buckling_of_a_flat_tube_follows_theory()
    {
        const double Length = 120;
        SteelMember member = Member(new BoxShape(0.4, 0.05, 0.008, 0.012), Length);
        double theory = Math.PI / Length * Math.Sqrt(E * member.Section.Iz * G * member.Section.J);
        Check check = Lrfd(member, Uniform(Length, mx: 1000)).Named("Lateral");
        Assert.Equal("F7-11", check.Equation);
        Near(theory, check.Capacity!.Value / 0.9, 0.03);
    }

    /// <summary>
    /// The least root of the general cubic for buckling with twisting, found by bisection, against E4-2 and E4-3.
    /// </summary>
    [Theory]
    [InlineData("welded, compact")]
    [InlineData("channel")]
    [InlineData("tee")]
    public void Torsional_buckling_solves_the_general_equation(string shape)
    {
        foreach (double length in new[] { 1.5, 4, 9 })
        {
            SteelMember member = Member(Samples.Shapes[shape], length);
            Section s = member.Section;
            (double xo, double yo) = Sections.ShearCentre(s.Shape!);
            double ro2 = xo * xo + yo * yo + (s.Iy + s.Iz) / s.Area, euler = Math.PI * Math.PI * E / (length * length);
            double fx = euler * s.Iy / s.Area, fy = euler * s.Iz / s.Area;
            double warping = s.Shape is TeeShape ? 0 : euler * s.Cw;
            double fz = (warping + G * s.J) / (s.Area * ro2);
            double Cubic(double f) => (f - fx) * (f - fy) * (f - fz) - f * f * (f - fy) * xo * xo / ro2 - f * f * (f - fx) * yo * yo / ro2;

            // The axis that does not take part gives a root of its own, which is not the one looked for.
            double partner = s.Shape is TeeShape ? fy : fx, high = Math.Min(partner, fz), low = 0;
            double Quadratic(double f) => Cubic(f) / (f - (s.Shape is TeeShape ? fx : fy));
            double sign = Math.Sign(Quadratic(1e-6 * high));
            for (int i = 0; i < 100; i++)
            {
                double middle = (low + high) / 2;
                (low, high) = Math.Sign(Quadratic(middle)) == sign ? (middle, high) : (low, middle);
            }

            MemberCheck result = Lrfd(member, Uniform(length, -1000));
            Near(low, result.Checks.Single(c => c.Clause.StartsWith("E4", StringComparison.Ordinal)).Steps.Single(p => p.Symbol == "Fet").Value, 1e-6);
        }
    }

    /// <summary>A welded girder with a web that is not compact (F4), worked out again in plain arithmetic.</summary>
    [Theory]
    [InlineData(3)]
    [InlineData(9)]
    [InlineData(25)]
    public void Girder_with_a_noncompact_web(double length)
    {
        const double D = 1.0, Bf = 0.4, Tw = 0.008, Tf = 0.016, H = D - 2 * Tf, Ho = D - Tf;
        SteelMember member = Member(new IShape(D, Bf, Tw, Tf), length);
        double root = Math.Sqrt(E / Fy);
        double ix = (Bf * D * D * D - (Bf - Tw) * H * H * H) / 12, sx = ix / (D / 2);
        double zx = Bf * Tf * Ho + Tw * H * H / 4;
        double shape = Math.Min(zx, 1.6 * sx) / sx, my = Fy * sx;
        double rpc = shape - (shape - 1) * (H / Tw / root - 3.76) / (5.70 - 3.76);
        double kc = Math.Clamp(4 / Math.Sqrt(H / Tw), 0.35, 0.76), lambda = Bf / 2 / Tf;
        double pf = 0.38 * root, rf = 0.95 * Math.Sqrt(kc * E / (0.7 * Fy));
        double part = (lambda - pf) / (rf - pf);
        Assert.InRange(part, 0, 1);
        double local = rpc * my * (1 - part) + 0.7 * my * part;

        // The effective radius is that of the compression flange with a sixth of the web.
        double rt = Math.Sqrt(Bf * Bf * Bf * Tf / 12 / (Bf * Tf + H * Tw / 6));
        double j = member.Section.J, x = j / (sx * Ho), strain = 0.7 * Fy / E;
        double lp = 1.1 * rt * root, lr = 1.95 * rt / strain * Math.Sqrt(x + Math.Sqrt(x * x + 6.76 * strain * strain));
        double sideways = length <= lp ? rpc * my
            : length <= lr ? rpc * my + (0.7 - rpc) * my * (length - lp) / (lr - lp)
            : sx * Math.PI * Math.PI * E * rt * rt / (length * length) * Math.Sqrt(1 + 0.078 * x * length * length / (rt * rt));

        MemberCheck result = Lrfd(member, Uniform(length, mx: 1000));
        Near(0.9 * rpc * my, result.Capacity("Yielding"), 1e-6);
        Near(0.9 * local, result.Capacity("Flange local"), 1e-6);
        Near(0.9 * sideways, result.Capacity("Lateral"), 1e-6);
        Assert.Equal(length < lp ? "F4-1" : length < lr ? "F4-2" : "F4-3", result.Named("Lateral").Equation);
    }

    /// <summary>
    /// A welded girder with a slender web (F5). Elastic buckling is that of the compression flange with a sixth of the web as a
    /// column of its own.
    /// </summary>
    [Theory]
    [InlineData(3)]
    [InlineData(8)]
    [InlineData(20)]
    public void Girder_with_a_slender_web(double length)
    {
        const double D = 1.5, Bf = 0.5, Tw = 0.008, Tf = 0.012, H = D - 2 * Tf;
        SteelMember member = Member(new IShape(D, Bf, Tw, Tf), length);
        double root = Math.Sqrt(E / Fy), sx = (Bf * D * D * D - (Bf - Tw) * H * H * H) / 6 / D;
        double aw = H * Tw / (Bf * Tf), rpg = 1 - aw / (1200 + 300 * aw) * (H / Tw - 5.7 * root);
        Assert.InRange(rpg, 0.5, 1);
        double column = Bf * Tf + H * Tw / 6, inertia = Bf * Bf * Bf * Tf / 12, euler = Math.PI * Math.PI * E * inertia / column / (length * length);
        double rt = Math.Sqrt(inertia / column), lp = 1.1 * rt * root, lr = Math.PI * rt * Math.Sqrt(E / (0.7 * Fy));
        double sideways = length <= lp ? Fy : length <= lr ? Fy * (1 - 0.3 * (length - lp) / (lr - lp)) : euler;
        double lambda = Bf / 2 / Tf;
        Assert.True(lambda > 0.95 * Math.Sqrt(0.35 * E / (0.7 * Fy)));
        double local = 0.9 * E * 0.35 / (lambda * lambda);

        MemberCheck result = Lrfd(member, Uniform(length, mx: 1000));
        Near(0.9 * rpg * Fy * sx, result.Capacity("Yielding"), 1e-6);
        Near(0.9 * rpg * local * sx, result.Capacity("Flange local"), 1e-6);
        Near(0.9 * rpg * sideways * sx, result.Capacity("Lateral"), 1e-6);
    }

    /// <summary>The effective section of a tube with a slender flange, put together from rectangles.</summary>
    [Fact]
    public void Tube_with_a_slender_flange_loses_a_strip_of_it()
    {
        const double D = 0.2, T = 0.004, Flat = D - 2 * T;
        SteelMember member = Member(new BoxShape(D, D, T), 3);
        double root = Math.Sqrt(E / Fy), be = 1.92 * T * root * (1 - 0.38 / (Flat / T) * root);
        (double Area, double At, double Height)[] parts =
        [
            (D * T, T / 2, T), (2 * T * Flat, D / 2, Flat), ((be + 2 * T) * T, D - T / 2, T),
        ];
        double area = parts.Sum(p => p.Area), centre = parts.Sum(p => p.Area * p.At) / area;
        double inertia = parts.Sum(p => p.Area * (p.Height * p.Height / 12 + Math.Pow(p.At - centre, 2)));
        Near(Fy * inertia / (D - centre), Nominal(member, "Flange local buckling", mx: 1000), 1e-6);
    }

    /// <summary>
    /// Columns of slender plates (E7), worked out again in plain arithmetic: for each plate its width, thickness, limit of slenderness
    /// over √(E/Fy), imperfection factor and number.
    /// </summary>
    public static TheoryData<SectionShape, double[][]> SlenderPlates => new()
    {
        // The limit of welded flanges is 0.64·√kc with kc at its least, 0.35.
        { new IShape(1.5, 0.5, 0.008, 0.012), [[0.25, 0.012, 0.378629, 0.22, 4], [1.476, 0.008, 1.49, 0.18, 1]] },
        { new IShape(0.6, 0.4, 0.005, 0.007, 0.01), [[0.2, 0.007, 0.56, 0.22, 4], [0.566, 0.005, 1.49, 0.18, 1]] },
        { new ChannelShape(0.4, 0.15, 0.005, 0.006, 0.01), [[0.15, 0.006, 0.56, 0.22, 2], [0.368, 0.005, 1.49, 0.18, 1]] },
        { new TeeShape(0.3, 0.4, 0.006, 0.007, 0.01), [[0.2, 0.007, 0.56, 0.22, 2], [0.3, 0.006, 0.75, 0.22, 1]] },
        { new BoxShape(0.5, 0.3, 0.005, 0.01), [[0.48, 0.005, 1.40, 0.20, 2], [0.28, 0.005, 1.40, 0.20, 2]] },
    };

    [Theory]
    [MemberData(nameof(SlenderPlates))]
    public void Columns_of_slender_plates(SectionShape shape, double[][] plates)
    {
        foreach (double length in new[] { 2.0, 8 })
        {
            SteelMember member = Member(shape, length);
            double fe = Math.PI * Math.PI * E * member.Section.Iy / member.Section.Area / (length * length);
            double fcr = Fy / fe <= 2.25 ? Math.Pow(0.658, Fy / fe) * Fy : 0.877 * fe;
            double effective = member.Section.Area;
            foreach (double[] plate in plates)
            {
                double c1 = plate[3], c2 = (1 - Math.Sqrt(1 - 4 * c1)) / 2 / c1, slenderness = plate[0] / plate[1], limit = plate[2] * Math.Sqrt(E / Fy);
                Assert.True(slenderness > limit * Math.Sqrt(Fy / fcr), "not slender enough to test anything");
                double part = c2 * limit / slenderness * Math.Sqrt(Fy / fcr);
                effective -= plate[4] * plate[0] * plate[1] * (1 - part + c1 * part * part);
            }

            Near(fcr * effective, Nominal(member, "buckling about x", -1000), 1e-5);
        }
    }

    /// <summary>
    /// The branches that no published example reaches, each worked out by hand with round slenderness values. With E = 200 GPa and
    /// Fy = 355 MPa, √(E/Fy) is 23.7356.
    /// </summary>
    [Fact]
    public void Branches_without_a_published_example()
    {
        const double Root = 23.7356, FyE = Fy / E;
        MemberCheck Of(SectionShape shape, double length, double n = 0, double mx = 0, double my = 0, double vy = 0, double vx = 0)
            => Lrfd(Member(shape, length), Uniform(length, n, mx, my, vy, vx));
        void Is(string equation, double nominal, MemberCheck result, string name, double factor = 0.9)
        {
            Check check = result.Named(name);
            Assert.Equal(equation, check.Equation);
            Near(factor * nominal, check.Capacity!.Value, 1e-5);
        }

        // Slender flange, λ = 25, web h/tw = 25: kc = 0.76.
        var thinFlange = new IShape(0.32, 0.5, 0.012, 0.01, 0);
        Section s = Sections.Of("s", thinFlange);
        Is("F3-2", 0.9 * E * 0.76 * s.Sy / 625, Of(thinFlange, 0.5, mx: 1e3), "Flange local");
        Is("F6-3", 0.69 * E / 625 * s.Sz, Of(thinFlange, 0.5, my: 1e3), "Flange local");

        // Shear across flanges of λ = 25: 1.10·√1.2·Root = 28.6, so no reduction; λ = 32 and 40 are beyond 28.6 and 35.6.
        Is("G6-1", 0.6 * Fy * 2 * 0.5 * 0.01, Of(thinFlange, 1, vx: 1e3), "along the flanges");
        Is("G6-1", 0.6 * Fy * 2 * 0.64 * 0.01 * 1.10 * Math.Sqrt(1.2) * Root / 32, Of(thinFlange with { Width = 0.64 }, 1, vx: 1e3), "along the flanges");
        Is("G6-1", 0.6 * Fy * 2 * 0.80 * 0.01 * 1.51 * 1.2 * Root * Root / 1600, Of(thinFlange with { Width = 0.80 }, 1, vx: 1e3), "along the flanges");

        // Web of h/tw = 100 in a welded shape, beyond 1.10·√5.34·Root = 60.3.
        Is("G2-1", 0.6 * Fy * 0.84 * 0.008 * 1.10 * Math.Sqrt(5.34) * Root / 100, Of(new IShape(0.84, 0.3, 0.008, 0.02), 3, vy: 1e3), "along the web");

        // Rolled shapes with φ = 1 up to 2.24·Root = 53.2 and φ = 0.9 beyond.
        Is("G2-1", 0.6 * Fy * 0.46 * 0.008, Of(new IShape(0.46, 0.3, 0.008, 0.02, 0.01), 3, vy: 1e3), "along the web", 1);
        Is("G2-1", 0.6 * Fy * 0.50 * 0.008, Of(new IShape(0.50, 0.3, 0.008, 0.02, 0.01), 3, vy: 1e3), "along the web");

        // Girders with h/tw = 122.5 (kc = 4/√122.5) and a slender flange, and with h/tw = 183.5 (kc = 0.35) and a noncompact one.
        var girder = new IShape(1.0, 0.5, 0.008, 0.010);
        Is("F4-14", 0.9 * E * 4 / Math.Sqrt(122.5) * Sections.Of("s", girder).Sy / 625, Of(girder, 0.5, mx: 1e3), "Flange local");
        var deepGirder = new IShape(1.5, 0.4, 0.008, 0.016);
        double part = (12.5 - 0.38 * Root) / (0.95 * Math.Sqrt(0.35 / 0.7) * Root - 0.38 * Root), aw = 1.468 * 0.008 / (0.4 * 0.016);
        double plateGirder = 1 - aw / (1200 + 300 * aw) * (183.5 - 5.7 * Root);
        Is("F5-7", plateGirder * Fy * (1 - 0.3 * part) * Sections.Of("s", deepGirder).Sy, Of(deepGirder, 0.5, mx: 1e3), "Flange local");

        // Tees with a stem of d/tw = 40 and a flange of λ = 32.
        Is("G3-1", 0.6 * Fy * 0.32 * 0.008 * 1.51 * 1.2 * Root * Root / 1600, Of(new TeeShape(0.32, 0.15, 0.008, 0.012), 1, vy: 1e3), "along the stem");
        Is("G6-1", 0.6 * Fy * 0.64 * 0.01 * 1.10 * Math.Sqrt(1.2) * Root / 32, Of(new TeeShape(0.3, 0.64, 0.012, 0.01), 1, vx: 1e3), "along the flange");

        // Stem of a tee, d/tw = 25.
        Is("G3-1", 0.6 * Fy * 0.2 * 0.008, Of(new TeeShape(0.2, 0.15, 0.008, 0.012), 1, vy: 1e3), "along the stem");

        // Tube with webs of h/t = 90 (noncompact, 57.4 to 135.3) and a compact flange of b/t = 25.
        var deep = new BoxShape(0.46, 0.135, 0.005);
        s = Sections.Of("s", deep);
        double mp = Fy * s.Zy, my = Fy * s.Sy;
        Is("F7-6", mp - (mp - my) * (0.305 * 90 / Root - 0.738), Of(deep, 0.5, mx: 1e3), "Web local");

        // Webs of h/t = 180, slender. aw = 2·180/25 is capped at 10.
        var deeper = new BoxShape(0.91, 0.135, 0.005);
        double rpg = 1 - 10.0 / 4200 * (180 - 5.7 * Root);
        Is("F7-7", rpg * Fy * Sections.Of("s", deeper).Sy, Of(deeper, 0.5, mx: 1e3), "Web local");

        // The same with a flange of b/t = 60, which buckles first: 0.9·4·E/λ² = 200 MPa. aw = 6.
        var thin = new BoxShape(0.91, 0.31, 0.005);
        rpg = 1 - 6.0 / 3000 * (180 - 5.7 * Root);
        Is("F7-8", rpg * 200e6 * Sections.Of("s", thin).Sy, Of(thin, 0.5, mx: 1e3), "Web local");

        // Pipe with D/t = 100: above 0.07 E/Fy = 39.4 and 0.11 E/Fy = 62.0, below 0.31 E/Fy = 174.6.
        var pipe = new PipeShape(0.5, 0.005);
        s = Sections.Of("s", pipe);
        Is("F8-2", (0.021 * E / 100 + Fy) * s.Sy, Of(pipe, 3, mx: 1e3), "local buckling");
        Check column = Of(pipe, 3, n: -1e3).Named("buckling about x");
        double fe = Math.PI * Math.PI * E * s.Iy / s.Area / 9;
        Assert.Equal("E7-1", column.Equation);
        Near(0.9 * Math.Pow(0.658, Fy / fe) * Fy * s.Area * (0.038 / FyE / 100 + 2.0 / 3), column.Capacity!.Value, 1e-9);

        // D/t = 200, where elastic buckling comes first.
        var thinPipe = new PipeShape(1, 0.005);
        s = Sections.Of("s", thinPipe);
        Is("F8-3", 0.33 * E / 200 * s.Sy, Of(thinPipe, 3, mx: 1e3), "local buckling");

        // Shear of a long pipe, 100 m: 1.60 E/(√(L/D)·λ^1.25) = 42.5 MPa, but 0.78 E/λ^1.5 = 55.2 MPa is more.
        Is("G5-1", 0.78 * E / Math.Pow(200, 1.5) * s.Area / 2, Of(thinPipe, 100, vy: 1e3), "Shear");
        // At 20 m the first is 95 MPa and counts, and at 3 m it is above 0.6 Fy.
        Is("G5-1", 1.60 * E / (Math.Sqrt(20) * Math.Pow(200, 1.25)) * s.Area / 2, Of(thinPipe, 20, vy: 1e3), "Shear");
        Is("G5-1", 0.6 * Fy * s.Area / 2, Of(thinPipe, 3, vy: 1e3), "Shear");

        // A long column buckles elastically, whatever its yield strength.
        var stocky = new PipeShape(0.5, 0.01);
        Is("E3-1", 0.877 * Math.PI * Math.PI * E * Sections.Of("s", stocky).Iy / 3600, Of(stocky, 60, n: -1e3), "buckling about x");
    }

    /// <summary>Limits of slenderness in tables B4.1a and B4.1b as multiples of √(E/Fy), for pipes of E/Fy.</summary>
    public static TheoryData<string, string, double> Limits => new()
    {
        { "rolled", "λpf", 0.38 }, { "rolled", "λrf", 1.0 }, { "rolled", "λpw", 3.76 }, { "rolled", "λrw", 5.70 },
        { "rolled", "λrfy", 1.0 }, { "rolled", "λrcf", 0.56 }, { "rolled", "λrcw", 1.49 }, { "rolled", "λvw", 2.24 },
        { "welded, slender web", "λrf", 0.95 * 0.70711 }, { "welded, slender web", "λrcf", 0.64 * 0.59161 },
        { "channel", "λpf", 0.38 }, { "channel", "λrf", 1.0 }, { "channel", "λrcf", 0.56 }, { "channel", "λrcw", 1.49 },
        { "tee", "λrcf", 0.56 }, { "tee", "λrcw", 0.75 },
        { "tube, compact", "λpf", 1.12 }, { "tube, compact", "λrf", 1.40 }, { "tube, compact", "λpw", 2.42 },
        { "tube, compact", "λrw", 5.70 }, { "tube, compact", "λrc", 1.40 },
        { "pipe, compact", "λp", 0.07 * 23.7356 }, { "pipe, compact", "λr", 0.31 * 23.7356 }, { "pipe, compact", "λrc", 0.11 * 23.7356 },
    };

    [Theory]
    [MemberData(nameof(Limits))]
    public void Limits_of_slenderness(string shape, string symbol, double factor)
        => Near(factor * 23.7356, Lrfd(Member(Samples.Shapes[shape], 3), Uniform(3, -1000, 1000, 1000, 1000, 1000)).Value(symbol), 1e-5);

    /// <summary>
    /// Where the rules stop: webs of I-shapes at h/tw = 260, at 0.40 E/Fy or at ten times the area of a flange (F13.2), webs of tubes
    /// at 260 as well, and pipes at D/t = 0.45 E/Fy.
    /// </summary>
    [Fact]
    public void Beyond_their_limits_the_rules_give_no_strength()
    {
        static bool Covered(SectionShape shape, double fy)
        {
            var member = new SteelMember("m", Sections.Of("s", shape), Samples.S355 with { Fy = fy }, 1);
            return Lrfd(member, Uniform(1, mx: 1000)).Checks.Single(c => c.Clause.StartsWith('F') && c.Name.StartsWith("Yielding", StringComparison.Ordinal)
                || c.Name is "Bending" or "Bending about x").Outcome != Outcome.NotChecked;
        }

        static IShape Girder(double slenderness, double width = 0.4) => new(slenderness * 0.008 + 0.04, width, 0.008, 0.02);
        Assert.Equal((true, false), (Covered(Girder(259), 250e6), Covered(Girder(261), 250e6)));
        Assert.Equal((true, false), (Covered(Girder(224), 355e6), Covered(Girder(227), 355e6)));
        double width = 200 * 0.008 * 0.008 / 0.02 / 10;
        Assert.Equal((true, false), (Covered(Girder(200, 1.01 * width), 355e6), Covered(Girder(200, 0.99 * width), 355e6)));
        static BoxShape Tube(double slenderness) => new((slenderness + 2) * 0.005, 0.3, 0.005);
        Assert.Equal((true, false), (Covered(Tube(259), 355e6), Covered(Tube(261), 355e6)));
        static PipeShape Pipe(double slenderness) => new(slenderness * 0.005, 0.005);
        Assert.Equal((true, false), (Covered(Pipe(0.45 * E / 355e6 * 0.99), 355e6), Covered(Pipe(0.45 * E / 355e6 * 1.01), 355e6)));
    }

    /// <summary>The factors for shear in the web of a rolled shape: 1.00 and 1.50 if stocky, otherwise 0.90 and 1.67.</summary>
    [Fact]
    public void Factors_for_shear_in_a_rolled_web()
    {
        double Factor(double slenderness, DesignMethod method)
        {
            SteelMember member = Member(new IShape(slenderness * 0.008 + 0.06, 0.3, 0.008, 0.02, 0.01), 3);
            double yielding = 0.6 * Fy * (slenderness * 0.008 + 0.06) * 0.008;
            return SteelChecks.Check(member, method, [Uniform(3, vy: 1000)]).Capacity("along the web") / yielding;
        }

        Assert.Equal(1, Factor(53, DesignMethod.Lrfd), 1e-9);
        Assert.Equal(1 / 1.5, Factor(53, DesignMethod.Asd), 1e-9);
        Assert.Equal(0.9, Factor(54, DesignMethod.Lrfd), 1e-9);
        Assert.Equal(1 / 1.67, Factor(54, DesignMethod.Asd), 1e-9);
    }

    /// <summary>The equation in use changes exactly where the specification says, even where the value hardly does.</summary>
    [Fact]
    public void Cases_change_at_their_borders()
    {
        static void Changes(string symbol, string before, string after, double border, Func<double, MemberCheck> at)
        {
            string? Equation(double x) => at(x).Checks.SelectMany(c => c.Steps).First(s => s.Symbol == symbol).Equation;
            Assert.Equal((before, after), (Equation(0.995 * border), Equation(1.005 * border)));
        }

        Section pipe = Sections.Of("p", Samples.Shapes["pipe, compact"]);
        double transition = Math.PI * Math.Sqrt(2.25 * E / Fy * pipe.Iy / pipe.Area);
        Changes("Fcrx", "E3-2", "E3-3", transition, length => Lrfd(Member(pipe.Shape!, length), Uniform(length, -1000)));

        // Tube walls in shear: kv = 5.
        double root = Math.Sqrt(5 * E / Fy);
        MemberCheck Wall(double slenderness) => Lrfd(Member(new BoxShape(slenderness * 0.005 + 0.01, 0.2, 0.005), 3), Uniform(3, vy: 1000));
        Changes("Cvy", "G2-9", "G2-10", 1.10 * root, Wall);
        Changes("Cvy", "G2-10", "G2-11", 1.37 * root, Wall);

        SteelMember tie = Member(pipe.Shape!, 3) with { EffectiveNetArea = pipe.Area };
        double available = 0.9 * Fy * pipe.Area;
        string? Interaction(double part) => Lrfd(tie, Uniform(3, part * available, 1000)).Named("Axial force").Equation;
        Assert.Equal(("H1-1b", "H1-1a"), (Interaction(0.199), Interaction(0.201)));
    }

    [Fact]
    public void Factors_for_tension()
    {
        SteelMember tie = Member(Samples.Shapes["rolled"], 3) with { EffectiveNetArea = 0.004 };
        Demand pull = Uniform(3, 1000);
        Near(0.90 * Fy * tie.Section.Area, Lrfd(tie, pull).Capacity("Yielding"), 1e-9);
        Near(Fy * tie.Section.Area / 1.67, Asd(tie, pull).Capacity("Yielding"), 1e-9);
        Near(0.75 * 490e6 * 0.004, Lrfd(tie, pull).Capacity("Rupture"), 1e-9);
        Near(490e6 * 0.004 / 2.00, Asd(tie, pull).Capacity("Rupture"), 1e-9);
    }

    [Fact]
    public void Interaction_of_tension_and_two_moments()
    {
        SteelMember member = Member(Samples.Shapes["rolled"], 2) with { EffectiveNetArea = 0.7 * Sections.Of("s", Samples.Shapes["rolled"]).Area };
        MemberCheck result = Lrfd(member, Uniform(2, 100e3, 20e3, 5e3), Uniform(2, 1000e3, 20e3, 5e3));
        double pc = Math.Min(result.Capacity("Yielding in tension"), result.Capacity("Rupture"));
        double moments = 20e3 / Math.Min(result.Capacity("Yielding, bending about x"), result.Capacity("Lateral"))
            + 5e3 / result.Capacity("bending about y");
        Check check = result.Named("Axial force and bending");
        Near(1000e3 / pc + 8.0 / 9 * moments, check.Ratio!.Value, 1e-9);
        Assert.Equal(("H1.2", "H1-1a"), (check.Clause, check.Equation));
        Near(100e3 / pc / 2 + moments, Lrfd(member, Uniform(2, 100e3, 20e3, 5e3)).Named("Axial force and bending").Ratio!.Value, 1e-9);
    }

    /// <summary>
    /// Torsional buckling can come first in a welded column with wide flanges even where all unbraced lengths are the same.
    /// </summary>
    [Fact]
    public void Welded_columns_are_always_checked_for_twisting()
    {
        SteelMember member = Member(new IShape(0.3, 0.4, 0.010, 0.012), 3);
        MemberCheck result = Lrfd(member, Uniform(3, -1000));
        Assert.True(result.Named("Torsional").Capacity < result.Named("buckling about y").Capacity);
        Assert.Equal(Outcome.NotRequired, Lrfd(Member(Samples.Shapes["rolled"], 3), Uniform(3, -1000)).Named("Torsional").Outcome);
    }

    private static void Continuous(string what, double border, double tolerance, Func<double, double> strength)
        => Near(strength(border * (1 - 1e-9)), strength(border * (1 + 1e-9)), tolerance);

    [Theory]
    [InlineData("rolled")]
    [InlineData("channel")]
    [InlineData("welded, noncompact web")]
    [InlineData("welded, slender web")]
    [InlineData("tube, compact")]
    public void Strength_has_no_jump_at_the_borders_of_lateral_torsional_buckling(string shape)
    {
        double Strength(double length) => Nominal(Member(Samples.Shapes[shape], length), "Lateral", mx: 1000);
        MemberCheck result = Lrfd(Member(Samples.Shapes[shape], 5), Uniform(5, mx: 1000));
        (double lp, double lr) = (result.Value("Lp"), result.Value("Lr"));
        Assert.True(lp < lr);
        Continuous("Lp", lp, 1e-6, Strength);
        // The rounded constants of the equations leave a step this small.
        Continuous("Lr", lr, 0.003, Strength);
    }

    [Theory]
    [InlineData("rolled")]
    [InlineData("tube, compact")]
    [InlineData("pipe, compact")]
    [InlineData("flat bar")]
    [InlineData("welded, slender web and flange")]
    public void Column_strength_has_no_jump_where_buckling_becomes_elastic(string shape)
    {
        Section s = Sections.Of("s", Samples.Shapes[shape]);
        double border = Math.PI * Math.Sqrt(2.25 * E / Fy) * Math.Sqrt(s.Iz / s.Area);
        Continuous("E3", border, 0.001, length => Nominal(Member(s.Shape!, length), "buckling about y", -1000));
    }

    /// <summary>Plates pass from one class to the next as they get thinner. Where the specification itself has a step it is noted.</summary>
    [Fact]
    public void Strength_has_no_jump_at_the_borders_of_the_classes()
    {
        double root = Math.Sqrt(E / Fy);
        double Bending(SectionShape shape, string axis)
            => Lrfd(Member(shape, 0.5), Uniform(0.5, mx: axis == "x" ? 1000 : 0, my: axis == "y" ? 1000 : 0))
            .Checks.Where(c => c.Clause.StartsWith('F') && c.Capacity > 0).Min(c => c.Capacity!.Value);
        double Column(SectionShape shape) => Lrfd(Member(shape, 0.5), Uniform(0.5, -1000)).Capacity("buckling");

        IShape Flange(double slenderness) => new(0.4, 2 * slenderness * 0.01, 0.012, 0.01, 0.01);
        Continuous("flange, compact", 0.38 * root, 1e-6, s => Bending(Flange(s), "x"));
        Continuous("flange about y, compact", 0.38 * root, 1e-6, s => Bending(Flange(s), "y"));
        Continuous("flange about y, slender", root, 0.02, s => Bending(Flange(s), "y"));

        IShape Web(double slenderness) => new(slenderness * 0.008 + 0.04, 0.25, 0.008, 0.02);
        Continuous("web, compact", 3.76 * root, 1e-6, s => Bending(Web(s), "x"));
        Continuous("web, slender", 5.70 * root, 1e-6, s => Bending(Web(s), "x"));

        BoxShape Wall(double slenderness) => new(0.1, slenderness * 0.004 + 0.008, 0.004);
        Continuous("wall, compact", 1.12 * root, 0.001, s => Bending(Wall(s), "x"));
        Continuous("wall, slender", 1.40 * root, 0.001, s => Bending(Wall(s), "x"));
        Continuous("wall in compression", 1.40 * root, 0.001, s => Column(Wall(s)));

        BoxShape Upright(double slenderness) => new(slenderness * 0.004 + 0.008, 0.1, 0.004);
        Continuous("upright wall, compact", 2.42 * root, 0.001, s => Bending(Upright(s), "x"));
        Continuous("upright wall, slender", 5.70 * root, 0.001, s => Bending(Upright(s), "x"));

        PipeShape Pipe(double slenderness) => new(slenderness * 0.005, 0.005);
        Continuous("pipe, compact", 0.07 * E / Fy, 0.02, s => Bending(Pipe(s), "x"));
        Continuous("pipe, slender", 0.31 * E / Fy, 0.005, s => Bending(Pipe(s), "x"));
        Continuous("pipe in compression", 0.11 * E / Fy, 1e-6, s => Column(Pipe(s)));
    }

    [Fact]
    public void Shear_strength_has_no_jump_at_its_borders()
    {
        double root = Math.Sqrt(E / Fy);
        double Upright(double slenderness)
            => Lrfd(Member(new BoxShape(slenderness * 0.004 + 0.008, 0.2, 0.004), 3), Uniform(3, vy: 1000)).Capacity("shear");
        Continuous("G2-9", 1.10 * Math.Sqrt(5) * root, 1e-6, Upright);
        Continuous("G2-10", 1.37 * Math.Sqrt(5) * root, 0.002, Upright);
        double Web(double slenderness)
            => Lrfd(Member(new IShape(slenderness * 0.008 + 0.04, 0.25, 0.008, 0.02), 3), Uniform(3, vy: 1000)).Capacity("shear");
        Continuous("G2-3", 1.10 * Math.Sqrt(5.34) * root, 1e-6, Web);
    }

    [Theory]
    [MemberData(nameof(Samples.Names), MemberType = typeof(Samples))]
    public void Longer_is_never_stronger(string shape)
    {
        Section section = Sections.Of("s", Samples.Shapes[shape]);
        var last = new Dictionary<string, double>();
        for (double length = 0.2; length < 60; length *= 1.15)
        {
            var member = new SteelMember("m", section, Samples.S355, length) { Cb = 1, Lz = 1.2 * length };
            foreach (Check check in Lrfd(member, Uniform(length, -1000, 1000, 1000, 1000, 1000)).Checks.Where(c => c.Ratio is not null))
            {
                if (check.Name != "Axial force and bending")
                {
                    double before = last.GetValueOrDefault(check.Name, double.PositiveInfinity);
                    Assert.True(check.Capacity <= before * 1.002, $"{check.Name} at {length:F2} m: {before} then {check.Capacity}");
                    last[check.Name] = check.Capacity!.Value;
                }
                else
                {
                    Assert.True(check.Ratio >= last.GetValueOrDefault(check.Name) * 0.998, $"{check.Name} at {length:F2} m");
                    last[check.Name] = check.Ratio!.Value;
                }
            }
        }

        Assert.NotEmpty(last);
    }

    /// <summary>Whatever the shape, there is an answer, and it is a number that makes sense.</summary>
    [Fact]
    public void Random_members_get_sensible_answers()
    {
        var random = new Random(360);
        for (int i = 0; i < 1500; i++)
        {
            SectionShape shape = Samples.Random(random);
            Section section = Sections.Of("s", shape);
            double fy = 200e6 + 500e6 * random.NextDouble(), length = 0.3 * Math.Pow(100, random.NextDouble());
            double Force() => (2 * random.NextDouble() - 1) * fy * section.Area * 0.2;
            double Moment(double modulus) => (2 * random.NextDouble() - 1) * fy * modulus * 0.4;
            (double m0, double m1, double m2) = (Moment(section.Sy), Moment(section.Sy), Moment(section.Sz));
            (double n, double vy, double vz) = (Force(), Force(), Force());
            double torque = random.Next(2) * random.NextDouble() * 0.5 * fy * section.J / Math.Sqrt(section.Area);
            var member = new SteelMember("m", section, new Material("s", E, G, 7850, fy, 1.3 * fy), length)
            {
                Kx = 0.5 + 2 * random.NextDouble(),
                Lz = length * (0.5 + random.NextDouble()),
                Braces = random.Next(2) == 0 ? [] : [length * random.NextDouble()],
                EffectiveNetArea = 0.8 * section.Area,
            };
            Demand demand = Varying(length, x => new InnerForces(n, vy, vz, torque * (1 - x), m0 + (m1 - m0) * x, m2 * x), 4);
            MemberCheck lrfd = Lrfd(member, demand), asd = Asd(member, demand);
            foreach (Check check in lrfd.Checks.Concat(asd.Checks))
            {
                string where = $"{shape}, Fy {fy:E3}, L {length:F2}: {check.Name} {check.Reason}";
                if (check.Outcome is Outcome.NotChecked or Outcome.NotRequired)
                {
                    Assert.True(check.Reason.Length > 0 && check.Ratio is null && check.Capacity is null && !check.Governs, where);
                }
                else
                {
                    Assert.True(check.Capacity > 0 && double.IsFinite(check.Capacity.Value), $"{where} {check.Capacity}");
                    Assert.True(check.Ratio >= 0 && double.IsFinite(check.Ratio.Value), $"{where} {check.Ratio}");
                    Assert.Equal(check.Ratio <= 1 ? Outcome.Passed : Outcome.Failed, check.Outcome);
                }
            }

            foreach ((Check a, Check b) in lrfd.Checks.Zip(asd.Checks).Where(pair => pair.First.Capacity is not null && pair.First.Unit != Unit.None))
            {
                // φ·Ω is 1.5, or 1.503 where the factors are 0.90 and 1.67.
                Assert.InRange(a.Capacity!.Value / b.Capacity!.Value, 1.4999, 1.5031);
            }
        }
    }
}
