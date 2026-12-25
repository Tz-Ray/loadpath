using Loadpath.Model;
using Loadpath.Steel;

namespace Loadpath.Cli.Tests;

/// <summary>
/// What holds a member, and over which length it is checked. In all cases the grade is S355 and E = 200 GPa, and the numbers in the
/// comments were worked out by hand.
/// </summary>
public class SupportTests
{
    private static readonly SectionShape Ipe200 = new IShape(0.2, 0.1, 0.0056, 0.0085, 0.012);
    private static readonly SectionShape Ipe300 = new IShape(0.3, 0.15, 0.0071, 0.0107, 0.015);
    private static readonly SectionShape Ipe450 = new IShape(0.45, 0.19, 0.0094, 0.0146, 0.021);
    private static readonly SectionShape Heb140 = new IShape(0.14, 0.14, 0.007, 0.012, 0.012);
    private static readonly SectionShape Heb200 = new IShape(0.2, 0.2, 0.009, 0.015, 0.018);
    private static readonly SectionShape Heb300 = new IShape(0.3, 0.3, 0.011, 0.019, 0.027);
    private static readonly SectionShape Huge = new IShape(1, 0.3, 0.019, 0.036, 0.03);
    private static readonly SectionShape Tube = new PipeShape(0.1683, 0.008);

    private const double E = 200e9;

    private static Project Loaded(double floorDead = 0, double floorLive = 0, double roofDead = 0, double roofLive = 0) => new()
    {
        Loads = new() { FloorDeadKPa = floorDead, FloorLiveKPa = floorLive, RoofDeadKPa = roofDead, RoofLiveKPa = roofLive, WindKPa = 0, Span = Loads.Span.OneWay },
    };

    /// <summary>Collects members; columns have their flanges facing along Y, so that they are weak along X.</summary>
    private sealed class Frame
    {
        private readonly List<PhysicalMember> members = [];

        public Frame Column(string id, SectionShape shape, double x, double y, params double[] levels) => Parts(id, MemberRole.Column, shape, Vec3.UnitY, [.. levels.Select(z => new Vec3(x, y, z))]);

        /// <summary>A beam through these points, in one part between each two of them.</summary>
        public Frame Beam(string id, SectionShape shape, params (double X, double Y, double Z)[] points) => Parts(id, MemberRole.Beam, shape, Vec3.UnitZ, [.. points.Select(p => new Vec3(p.X, p.Y, p.Z))]);

        public Frame Brace(string id, (double X, double Y, double Z) from, (double X, double Y, double Z) to, SectionShape? shape = null) =>
            Parts(id, MemberRole.Brace, shape ?? Tube, from.X == to.X ? Vec3.UnitX : Vec3.UnitY, [new(from.X, from.Y, from.Z), new(to.X, to.Y, to.Z)]);

        private Frame Parts(string id, MemberRole role, SectionShape shape, Vec3 up, Vec3[] points)
        {
            for (int i = 1; i < points.Length; i++)
            {
                string name = points.Length == 2 ? id : $"{id}{(char)('a' + i - 1)}";
                members.Add(new(name, name, role, points[i - 1], points[i], up, shape, "S355", null, null, null, []));
            }
            return this;
        }

        /// <summary>Also writes the data of the page, which has to find one check for every piece of a member.</summary>
        public StudyResult Study(Project project)
        {
            StudyResult study = Cli.Study.Run(new("test.ifc", "IFC4", members, members.Count, []), project);
            Assert.NotEmpty(ViewerData.Json(study));
            return study;
        }
    }

    /// <summary>Four columns under a roof of beams that are far too strong, held by braces in three sides. Along y = 0 there are none.</summary>
    private static Frame Table(SectionShape shape, double size, double[] front, double height)
    {
        Frame frame = new Frame().Column("A", shape, 0, 0, front).Column("B", shape, size, 0, front).Column("C", shape, 0, size, 0, height).Column("D", shape, size, size, 0, height)
            .Beam("front", Huge, (0, 0, height), (size, 0, height)).Beam("back", Huge, (0, size, height), (size, size, height))
            .Beam("left", Huge, (0, 0, height), (0, size, height)).Beam("right", Huge, (size, 0, height), (size, size, height));
        return frame.Brace("X", (0, size, 0), (size, size, height)).Brace("Y", (0, 0, 0), (0, size, height)).Brace("Z", (size, 0, 0), (size, size, height));
    }

    /// <summary>
    /// Case a. A girder without a floor carries a post, on which the roof rests. The post is pinned at both ends, so it keeps the girder
    /// neither from moving sideways nor from twisting.
    /// </summary>
    [Fact]
    public void A_pinned_post_is_no_brace_for_the_girder_it_stands_on()
    {
        const double Length = 12, Depth = 4;
        Frame frame = new Frame().Beam("G", Ipe450, (0, 0, 4), (Length, 0, 4)).Column("post", Heb140, Length / 2, 0, 4, 7);
        foreach (double y in new[] { 0, Depth })
        {
            frame.Column($"L{y}", Heb300, 0, y, 0, 7).Column($"R{y}", Heb300, Length, y, 0, 7);
            frame.Beam($"P{y}", Ipe300, (0, y, 7), (Length / 2, y, 7)).Beam($"Q{y}", Ipe300, (Length / 2, y, 7), (Length, y, 7));
        }
        frame.Column("far", Heb140, Length / 2, Depth, 0, 7);
        foreach (double x in new[] { 0, Length / 2, Length })
        {
            frame.Beam($"T{x}", Ipe300, (x, 0, 7), (x, Depth, 7));
        }
        frame.Brace("X", (0, Depth, 0), (Length / 2, Depth, 7)).Brace("Y", (0, 0, 0), (0, Depth, 7)).Brace("Z", (Length, 0, 0), (Length, Depth, 7));
        StudyResult study = frame.Study(Loaded(roofDead: 2.2, roofLive: 2));

        Run girder = Assert.Single(study.Runs, r => r.Source.Id == "G");
        Assert.Equal((12.0, 0, 0), (girder.Length, girder.HeldAlongY.Count, girder.Braces.Count));
        // Lb = 12 m, Iz = 1676 cm4, J = 66.9 cm4, Cw = 791 000 cm6: Mcr = Cb pi/L sqrt(E Iz G J + (pi E/L)^2 Iz Cw) = Cb 119.7 kNm,
        // and with a point load in the middle and some own weight Cb is 1.316 or little less: phi Mn = 0.9 x 157.5 = 142 kNm.
        Check twisting = Twisting(study, "G");
        Assert.InRange(twisting.Capacity!.Value, 139e3, 144e3);
        // 1.2 x 2.2 + 1.6 x 2.0 = 5.84 kPa on 6 x 2 m are 70 kN at the post, and 5 kN come from the weight of beams and post: 75 x 12/4 = 225 kNm.
        // The girder's own weight adds 1.2 x 0.76 x 12^2/8 = 16 kNm: 1.7 times as much as it can bear.
        Assert.InRange(twisting.Demand!.Value, 236e3, 246e3);
        Assert.Equal(Outcome.Failed, twisting.Outcome);
        Assert.Contains(study.Findings, f => f.Code == "joint-is-no-brace" && f.Subject == "G");
    }

    /// <summary>Case b. The same post on a girder that a floor holds sideways: it is a load all the same, and the girder sags over 10 m.</summary>
    [Fact]
    public void A_post_that_stands_on_a_girder_is_no_support()
    {
        Frame frame = new Frame().Column("post", Heb140, 5, 0, 4, 7).Column("far", Heb140, 5, 3, 0, 4, 7);
        foreach (double y in new[] { 0, 3 })
        {
            frame.Column($"L{y}", Heb300, 0, y, 0, 7).Column($"R{y}", Heb300, 10, y, 0, 7);
            frame.Beam($"G{y}", Ipe450, (0, y, 4), (10, y, 4)).Beam($"P{y}", Ipe300, (0, y, 7), (5, y, 7)).Beam($"Q{y}", Ipe300, (5, y, 7), (10, y, 7));
        }
        foreach (double x in new[] { 0, 5, 10 })
        {
            frame.Beam($"T{x}", Ipe300, (x, 0, 7), (x, 3, 7)).Beam($"F{x}", Ipe300, (x, 0, 4), (x, 3, 4));
        }
        frame.Brace("X", (0, 3, 0), (5, 3, 4)).Brace("X2", (0, 3, 4), (5, 3, 7)).Brace("Y", (0, 0, 0), (0, 3, 4)).Brace("Y2", (0, 0, 4), (0, 3, 7)).Brace("Z", (10, 0, 0), (10, 3, 4)).Brace("Z2", (10, 0, 4), (10, 3, 7));
        StudyResult study = frame.Study(Loaded(floorDead: 1, floorLive: 2, roofDead: 8, roofLive: 9.5));

        Run girder = Assert.Single(study.Runs, r => r.Source.Id == "G0");
        Assert.Equal(10, girder.Length, 1e-9);
        Check total = Sag(study, "G0");
        Assert.Equal(10.0 / 240, total.Capacity!.Value, 1e-9);
        // D + Lr. The post brings 17.5 kPa from 1.5 x 5 m, 131 kN, and 3 kN of weight: P L^3/(48 E I) = 41.4 mm. The floor's 1 kPa on 1.5 m
        // and the girder's own 0.76 kN/m add 5 q L^4/(384 E I) = 4.4 mm, and shear about 1.5 mm. L/240 is 41.7 mm.
        AnalysisResult service = study.Results.First(r => r.Name == total.Combination);
        double middle = service.Nodes[study.Model.Members.First(m => m.Source == "G0").End].Translation.Z;
        double ends = study.Model.Members.Where(m => m.Source is "L0" or "R0").Select(m => m.End).Distinct().Where(n => Math.Abs(study.Model.Nodes.First(q => q.Id == n).Position.Z - 4) < 0.01)
            .Average(n => service.Nodes[n].Translation.Z);
        Assert.Equal(ends - middle, total.Demand!.Value, 1e-4);
        Assert.InRange(total.Demand.Value, 0.0458, 0.0485);
        Assert.Equal(Outcome.Failed, total.Outcome);
    }

    /// <summary>
    /// Case c. A roof beam with 9 kN/m and its own 0.42 kN/m sags by 5 q L^4/(384 E I) = 73.4 mm, and a little more from shear, which is
    /// 1.78 times L/240. It must not matter that it is spliced, nor where or how often.
    /// </summary>
    [Theory]
    [InlineData(new double[] { 0, 10 })]
    [InlineData(new double[] { 0, 5, 10 })]
    [InlineData(new double[] { 0, 3, 7, 10 })]
    [InlineData(new double[] { 10, 5, 0 })]
    public void Splices_do_not_shorten_a_beam(double[] points)
    {
        foreach (bool floors in new[] { true, false })
        {
            StudyResult study = Roof(points).Study(Loaded(roofDead: 1.5, roofLive: 1.5) with { Design = new() { FloorsHoldBeams = floors } });
            MemberCheck[] parts = [.. study.Checks.Where(c => c.Member.StartsWith("S3", StringComparison.Ordinal))];
            Assert.Equal(points.Length - 1, parts.Length);
            Check sag = parts.Select(p => Sag(p)).MaxBy(c => c.Ratio)!;
            Assert.InRange(sag.Demand!.Value / sag.Capacity!.Value, 1.77, 1.79);
            Assert.All(study.Runs.Where(r => r.Source.Id.StartsWith("S3", StringComparison.Ordinal)), r => Assert.Equal((10, 10), (Math.Round(r.Length, 9), Math.Round(r.LengthAlongY, 9))));
            if (!floors)
            {
                // Lb = 10 m, Iz = 603.8 cm4, J = 20.1 cm4, Cw = 126 000 cm6, Cb = 1.136: phi Mn = 47.1 kNm, not 128.
                Assert.InRange(parts.Max(p => Twisting(p).Capacity!.Value), 46e3, 48e3);
                Assert.Contains(parts, p => Twisting(p).Outcome == Outcome.Failed);
            }
        }

        static Frame Roof(double[] points)
        {
            Frame frame = new();
            foreach (double y in new[] { 0, 3, 6, 9 })
            {
                frame.Column($"L{y}", Heb200, 0, y, 0, 4).Column($"R{y}", Heb200, 10, y, 0, 4).Beam($"S{y}", Ipe300, [.. points.Select(x => (x, y, 4.0))]);
            }
            foreach (double x in new[] { 0, 10 })
            {
                foreach (double y in new[] { 0, 3, 6 })
                {
                    frame.Beam($"E{x}{y}", Ipe300, (x, y, 4), (x, y + 3, 4));
                }
                frame.Brace($"Y{x}", (x, 0, 0), (x, 3, 4));
            }
            return frame.Brace("X", (0, 0, 0), (10, 0, 4)).Brace("X2", (0, 9, 0), (10, 9, 4));
        }
    }

    /// <summary>
    /// Case d. HEB200, 4 m: L/r = 400/5.07 = 79, Fe = 316 MPa, Fcr = 0.658^(355/316) 355 = 222 MPa, phi Pn = 0.9 x 222 x 78.1 cm2 = 1560 kN.
    /// Spliced at half height it was 2219 kN. (Much more load would not do for this test: from about 1800 kN on, the frame is unstable with the
    /// stiffness that chapter C leaves to a column so full of compression.)
    /// </summary>
    [Fact]
    public void Splices_do_not_shorten_a_column()
    {
        // 1.2 x 50 + 1.6 x 50 = 140 kPa on a quarter of 6.8 x 6.8 m, and a little for the weight of the beams
        foreach (double[] levels in new double[][] { [0, 4], [0, 2, 4], [0, 1, 2.5, 4] })
        {
            StudyResult study = Table(Heb200, 6.8, levels, 4).Study(Loaded(roofDead: 50, roofLive: 50));
            Assert.Empty(study.Unstable);
            foreach (MemberCheck part in study.Checks.Where(c => c.Member.StartsWith('A')))
            {
                Check buckling = Weak(part);
                Assert.InRange(buckling.Capacity!.Value, 1550e3, 1570e3);
                Assert.InRange(buckling.Demand!.Value, 1618e3, 1700e3);
                Assert.Equal(Outcome.Failed, part.Outcome);
            }
        }
    }

    /// <summary>
    /// Case e. HEB300, 6 m: L/r = 600/7.58 = 79, Fe = 315 MPa, phi Pn = 0.9 x 222 x 149 cm2 = 2970 kN; over 3 m it would be 4230 kN. A
    /// strut between two columns that are both free to bow sideways holds neither, however lightly they are loaded, and however many
    /// there are.
    /// </summary>
    [Theory]
    [InlineData(100, false, DesignMethod.Lrfd)]
    [InlineData(20, false, DesignMethod.Lrfd)]
    [InlineData(100, true, DesignMethod.Lrfd)]
    [InlineData(20, true, DesignMethod.Lrfd)]
    [InlineData(60, false, DesignMethod.Asd)]
    public void Columns_that_lean_on_each_other_are_not_braced(double pressure, bool rigid, DesignMethod method)
    {
        Frame frame = Table(Heb300, 10, [0, 6], 6).Beam("strut", Ipe200, (0, 0, 3), (10, 0, 3));
        Project project = Loaded(roofDead: pressure / 2, roofLive: pressure / 2);
        StudyResult study = frame.Study(project with { Joints = new() { BeamToColumn = rigid ? JointChoice.Rigid : JointChoice.Auto }, Method = method });
        foreach (string column in new[] { "A", "B" })
        {
            Run run = Assert.Single(study.Runs, r => r.Source.Id == column);
            Assert.Empty(run.HeldAlongY);
            Assert.Empty(run.HeldAlongZ);
            // With rigid joints the frame decides, in which beams that are far too strong hold the upper end. That is K = 0.7 at the best, and
            // 1/sqrt(0.8) times that for the softer frame of chapter C: 4.7 m or 3580 kN. The strut has hardly any part in it.
            double strength = Weak(study, column).Capacity!.Value * (method == DesignMethod.Asd ? 1.67 * 0.9 : 1);
            Assert.InRange(strength, 2950e3, rigid ? 3700e3 : 2990e3);
        }
    }

    /// <summary>A row of five, each strutted to the next. The other four are stiffer together than one, but they need help as well.</summary>
    [Fact]
    public void Many_loose_columns_hold_each_other_no_better_than_two()
    {
        Frame frame = new();
        for (int i = 0; i < 5; i++)
        {
            frame.Column($"A{i}", Heb300, 5 * i, 0, 0, 6).Column($"B{i}", Heb300, 5 * i, 8, 0, 6).Beam($"T{i}", Huge, (5 * i, 0, 6), (5 * i, 8, 6));
            if (i > 0)
            {
                frame.Beam($"P{i}", Huge, (5 * i - 5, 0, 6), (5 * i, 0, 6)).Beam($"Q{i}", Huge, (5 * i - 5, 8, 6), (5 * i, 8, 6)).Beam($"S{i}", Ipe200, (5 * i - 5, 0, 3), (5 * i, 0, 3));
            }
        }
        frame.Brace("X", (0, 8, 0), (5, 8, 6)).Brace("Y", (0, 0, 0), (0, 8, 6)).Brace("Z", (20, 0, 0), (20, 8, 6));
        StudyResult study = frame.Study(Loaded(roofDead: 15, roofLive: 15));
        Assert.All(study.Runs.Where(r => r.Source.Id.StartsWith('A')), r => Assert.Equal((6.0, 0), (r.Length, r.HeldAlongY.Count)));
    }

    /// <summary>
    /// The same columns with the strut going on to a braced bay. Its diagonals end where the strut does, so nothing there has to bend.
    /// Two diagonals of 40 cm2 and 4.24 m at 45 degrees: 2 x E A/L cos^2 = 1.9e8 N/m. Needed for P = 2070 kN: 8/3 x P (1/3 + 1/3) for each
    /// of three columns, 1.1e7 N/m together. ASD allows Pn/1.67 instead of 0.9 Pn. Braces that are only just stiff enough are in the next test.
    /// </summary>
    [Theory]
    [InlineData(DesignMethod.Lrfd, 1)]
    [InlineData(DesignMethod.Asd, 1 / (1.67 * 0.9))]
    public void A_strut_to_a_braced_bay_holds_a_column(DesignMethod method, double allowed)
    {
        StudyResult study = Strutted(Tube, method);
        foreach (string column in new[] { "A", "B" })
        {
            Run run = Assert.Single(study.Runs, r => r.Source.Id == column);
            Assert.Equal(3, Assert.Single(run.HeldAlongY), 0.05);
            Assert.Empty(run.HeldAlongZ); // the strut does nothing for the other direction
            // Over 3 m about the weak axis phi Pn = 4230 kN. So the strong axis decides now, over 6 m: L/r = 46, 0.9 x 302 x 149 cm2 = 4055 kN.
            Check[] buckling = [.. Of(study, column).Checks.Where(c => c.Clause.StartsWith("E3", StringComparison.Ordinal)).OrderBy(c => c.Capacity)];
            Assert.InRange(buckling[0].Capacity!.Value / allowed, 4030e3, 4080e3);
            Assert.InRange(buckling[1].Capacity!.Value / allowed, 4200e3, 4260e3);
        }
    }

    /// <summary>
    /// The same with thin tubes for the two diagonals. ASD asks for 4 instead of 8/3 times what is needed at the least, for smaller forces, so it
    /// comes to nearly the same area: between 2.8 and 2.9 cm2 in LRFD and between 3.0 and 3.1 cm2 in ASD.
    /// </summary>
    [Theory]
    [InlineData(DesignMethod.Lrfd, 2.7, false)]
    [InlineData(DesignMethod.Lrfd, 3, true)]
    [InlineData(DesignMethod.Asd, 1.5, false)]
    [InlineData(DesignMethod.Asd, 2.9, false)]
    [InlineData(DesignMethod.Asd, 3.2, true)]
    public void Braces_have_to_be_stiff_enough_by_either_method(DesignMethod method, double area, bool hold)
    {
        StudyResult study = Strutted(new PipeShape(0.1683, 1e-4 * area / (Math.PI * 0.1683)), method);
        Assert.Equal(hold ? 1 : 0, Assert.Single(study.Runs, r => r.Source.Id == "A").HeldAlongY.Count);
    }

    private static StudyResult Strutted(SectionShape diagonal, DesignMethod method) =>
        Table(Heb300, 10, [0, 6], 6).Beam("strut", Ipe200, (0, 0, 3), (10, 0, 3)).Column("end", Heb300, 13, 0, 0, 6).Beam("on", Ipe200, (10, 0, 3), (13, 0, 3))
            .Beam("top", Ipe300, (10, 0, 6), (13, 0, 6)).Brace("low", (10, 0, 0), (13, 0, 3), diagonal).Brace("high", (13, 0, 3), (10, 0, 6), diagonal)
            .Study(Loaded(roofDead: 48, roofLive: 48) with { Method = method });

    /// <summary>Case f. Two cantilevers of 3 m carry an edge beam at their tips. It lies on them and does not hold them up.</summary>
    [Fact]
    public void An_edge_beam_does_not_hold_up_the_cantilevers_that_carry_it()
    {
        Frame frame = new Frame().Column("A", Heb300, 0, 0, 0, 3).Column("B", Heb300, 0, 8, 0, 3).Beam("back", Ipe300, (0, 0, 3), (0, 8, 3))
            .Beam("K1", Ipe300, (0, 0, 3), (3, 0, 3)).Beam("K2", Ipe300, (0, 8, 3), (3, 8, 3)).Beam("edge", Ipe450, (3, 0, 3), (3, 8, 3));
        StudyResult study = frame.Study(Loaded(roofDead: 5, roofLive: 5) with { Joints = new() { ColumnBase = JointChoice.Rigid } });
        Check sag = Sag(study, "K1");
        Assert.Equal(3.0 / 120, sag.Capacity!.Value, 1e-9);
        // Half of the bay rests on the edge beam: 10 kPa x 1.5 x 4 m = 60 kN at each tip, and 3 kN of its own weight.
        // 63 000 x 3^3/(3 E I) = 34 mm with I = 8356 cm4. The column bends about its weak axis with 191 kNm, I = 8563 cm4, and turns by
        // 191 000 x 3/(E I) = 33.4 mrad at its top: 100 mm at the tip. With 1 mm from shear that is 135 mm.
        Assert.InRange(sag.Demand!.Value, 0.133, 0.138);
        Assert.Equal(Outcome.Failed, sag.Outcome);
        Assert.Equal(DeflectionOf(study, sag, "K1"), sag.Demand.Value, 1e-6);

        static double DeflectionOf(StudyResult study, Check sag, string member)
        {
            IReadOnlyList<Station> s = study.Results.First(r => r.Name == sag.Combination).Members[member].Stations;
            return (s[^1].Displacement - s[0].Displacement).Length;
        }
    }

    /// <summary>
    /// Two rafters that lean on each other. Neither holds up the ridge, so each is measured over its length and as much again, which is the
    /// whole width. Against its own chord a rafter hardly bends.
    /// </summary>
    [Fact]
    public void Rafters_do_not_hold_up_their_own_ridge()
    {
        Frame frame = new();
        foreach (double y in new[] { 0, 6 })
        {
            frame.Column($"L{y}", Heb200, 0, y, 0, 4).Column($"R{y}", Heb200, 12, y, 0, 4).Beam($"P{y}", Ipe300, (0, y, 4), (6, y, 5.5)).Beam($"Q{y}", Ipe300, (6, y, 5.5), (12, y, 4));
        }
        frame.Beam("ridge", Ipe200, (6, 0, 5.5), (6, 6, 5.5)).Beam("eave1", Ipe200, (0, 0, 4), (0, 6, 4)).Beam("eave2", Ipe200, (12, 0, 4), (12, 6, 4));
        StudyResult study = frame.Study(Loaded(roofDead: 1, roofLive: 1) with { Joints = new() { BeamToColumn = JointChoice.Rigid, ColumnBase = JointChoice.Rigid } });
        double length = Math.Sqrt(36 + 2.25);
        foreach (string rafter in new[] { "P0", "Q0" })
        {
            Check sag = Sag(study, rafter);
            Assert.Equal(2 * length / 240, sag.Capacity!.Value, 1e-6);
            Member piece = study.Model.Members.Single(m => m.Source == rafter);
            AnalysisResult service = study.Results.First(r => r.Name == sag.Combination);
            double ridge = Math.Abs(service.Nodes[piece.Start].Translation.Z - service.Nodes[piece.End].Translation.Z);
            Assert.InRange(sag.Demand!.Value, ridge, 1.3 * ridge);
            Assert.True(ridge > 0.01, $"the ridge sags by {ridge} m");

            // Nothing holds the ridge sideways either. With a held ridge the rafter is strong enough, over twice its length it is not.
            Check twisting = Twisting(Of(study, rafter));
            Assert.Equal(Outcome.Passed, twisting.Outcome);
            Check end = Assert.Single(Of(study, rafter).Checks, c => c.Name == "Hold of the ends");
            Assert.Equal((Outcome.NotChecked, null), (end.Outcome, end.Ratio));
            Assert.Contains("Lateral-torsional buckling 2.3", end.Reason, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Rafters that dip to a valley which nothing holds. With a held valley compression decides (H1.1), and a rafter passes. Over twice its
    /// length it would fail, but then the wind that lifts the roof decides, which puts it in tension (H1.2). It is the same check all the same.
    /// </summary>
    [Fact]
    public void A_failure_without_the_hold_counts_whichever_equation_shows_it()
    {
        Frame frame = new();
        foreach (double y in new[] { 0, 4 })
        {
            frame.Column($"L{y}", Heb200, 0, y, 0, 3).Column($"R{y}", Heb200, 6, y, 0, 4).Beam($"P{y}", Ipe200, (0, y, 3), (3, y, 2.3)).Beam($"Q{y}", Ipe200, (3, y, 2.3), (6, y, 4));
        }
        frame.Beam("valley", Ipe200, (3, 0, 2.3), (3, 4, 2.3)).Beam("eave1", Ipe200, (0, 0, 3), (0, 4, 3)).Beam("eave2", Ipe200, (6, 0, 4), (6, 4, 4));
        Project project = Loaded(roofDead: 0.7, roofLive: 0.7) with { Joints = new() { BeamToColumn = JointChoice.Rigid, ColumnBase = JointChoice.Rigid } };
        StudyResult study = frame.Study(project with { Loads = project.Loads with { WindKPa = 2.2 } });
        MemberCheck rafter = Of(study, "Q0");
        Check held = Assert.Single(rafter.Checks, c => c.Name == "Axial force and bending");
        Assert.Equal(("H1.1", Outcome.Passed), (held.Clause, held.Outcome));
        Check end = Assert.Single(rafter.Checks, c => c.Name == "Hold of the ends");
        Assert.Equal(Outcome.NotChecked, end.Outcome);
        Assert.Contains("Axial force and bending 1.16", end.Reason, StringComparison.Ordinal);
        Assert.False(study.AllPassed);
    }

    /// <summary>Secondary beams hold a girder sideways if a floor holds them, but not if they only tie it to another loose girder.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Secondary_beams_hold_a_girder_only_if_something_holds_them(bool floor)
    {
        Frame frame = new Frame().Column("A", Heb300, 0, 0, 0, 4).Column("B", Heb300, 9, 0, 0, 4).Column("C", Heb300, 0, 6, 0, 4).Column("D", Heb300, 9, 6, 0, 4)
            .Beam("G0", Ipe450, (0, 0, 4), (9, 0, 4)).Beam("G6", Ipe450, (0, 6, 4), (9, 6, 4));
        foreach (double x in new[] { 0, 3, 6, 9 })
        {
            frame.Beam($"S{x}", Ipe300, (x, 0, 4), (x, 6, 4));
        }
        frame.Brace("X", (0, 0, 0), (9, 0, 4)).Brace("X2", (0, 6, 0), (9, 6, 4)).Brace("Y", (0, 0, 0), (0, 6, 4)).Brace("Y2", (9, 0, 0), (9, 6, 4));
        Project project = Loaded(roofDead: 3, roofLive: 3);
        StudyResult study = frame.Study(project with { Loads = project.Loads with { RigidFloors = floor } });
        Run girder = Assert.Single(study.Runs, r => r.Source.Id == "G0");
        Assert.Equal(9, girder.Length, 1e-9);
        Assert.Empty(girder.HeldAlongZ);
        Assert.Equal(floor ? [3.0, 6.0] : [], girder.Braces.Select(b => Math.Round(b, 2)));
    }

    /// <summary>
    /// Two storeys of 4 m with rigid joints both ways and no braces. Nothing holds the floor, for the frame sways, but with fixed ends a
    /// column over both storeys buckles at 4 pi^2 E I/(8 m)^2, the same as a pinned one of 4 m. With 0.8 of the stiffness and beams that
    /// give a little it is a bit longer, and less so because the upper storey carries less. With pinned joints the floor does
    /// nothing, and only this last effect remains: with half of the load above, 1/sqrt(0.8 x 1/0.75) = 0.97 times 8 m, with less still less.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Columns_in_a_frame_buckle_as_the_frame_does(bool rigid)
    {
        Frame frame = new();
        foreach (double x in new[] { 0, 6 })
        {
            foreach (double y in new[] { 0, 6 })
            {
                frame.Column($"C{x}{y}", Heb300, x, y, 0, 8);
            }
        }
        foreach (double z in new[] { 4, 8 })
        {
            foreach (double at in new[] { 0, 6 })
            {
                frame.Beam($"X{at}{z}", Ipe450, (0, at, z), (6, at, z)).Beam($"Y{at}{z}", Ipe450, (at, 0, z), (at, 6, z));
            }
        }
        Project project = Loaded(floorDead: 4, floorLive: 3, roofDead: 3, roofLive: 1) with
        {
            Joints = new() { BeamToColumn = rigid ? JointChoice.Rigid : JointChoice.Pinned, ColumnBase = JointChoice.Rigid },
        };
        StudyResult study = frame.Study(project);
        Run column = Assert.Single(study.Runs, r => r.Source.Id == "C00");
        Assert.InRange(column.LengthAlongY, rigid ? 4 : 7, rigid ? 4.5 : 8);
        Assert.InRange(column.LengthAlongZ, rigid ? 4 : 7, rigid ? 6 : 8);
    }

    /// <summary>Three storeys with pinned joints and braces on all sides: every floor is held, with or without rigid plates.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Braced_frames_hold_their_columns_at_every_floor(bool plates)
    {
        Frame frame = new();
        foreach (double x in new[] { 0, 6 })
        {
            foreach (double y in new[] { 0, 6 })
            {
                frame.Column($"C{x}{y}", Heb200, x, y, 0, 12);
            }
        }
        for (int z = 0; z < 12; z += 4)
        {
            foreach (double at in new[] { 0, 6 })
            {
                frame.Beam($"X{at}{z}", Ipe300, (0, at, z + 4), (6, at, z + 4)).Beam($"Y{at}{z}", Ipe300, (at, 0, z + 4), (at, 6, z + 4));
                frame.Brace($"BX{at}{z}", (0, at, z), (6, at, z + 4)).Brace($"BY{at}{z}", (at, 0, z), (at, 6, z + 4));
            }
        }
        Project project = Loaded(floorDead: 4, floorLive: 3, roofDead: 3, roofLive: 1);
        StudyResult study = frame.Study(project with { Loads = project.Loads with { RigidFloors = plates } });
        Run[] columns = [.. study.Runs.Where(r => r.Source.Role == MemberRole.Column)];
        Assert.Equal(12, columns.Length);
        Assert.All(columns, r => Assert.Equal(4, r.Length, 1e-9));
    }

    /// <summary>
    /// A girder over three columns. They keep it from rolling over there, so its unbraced length is a span and not all of it, although
    /// nothing else holds it sideways between them.
    /// </summary>
    [Fact]
    public void Columns_keep_a_girder_from_rolling_over()
    {
        Frame frame = new();
        foreach (double x in new[] { 0, 8, 16 })
        {
            foreach (double y in new[] { 0, 6 })
            {
                frame.Column($"C{x}{y}", Heb300, x, y, 0, 8);
            }
            foreach (double z in new[] { 4, 8 })
            {
                frame.Beam($"S{x}{z}", Ipe300, (x, 0, z), (x, 6, z)).Brace($"Y{x}{z}", (x, 0, z - 4), (x, 6, z));
            }
        }
        foreach (double z in new[] { 4, 8 })
        {
            foreach (double y in new[] { 0, 6 })
            {
                frame.Beam($"G{y}{z}", Ipe450, (0, y, z), (16, y, z));
            }
        }
        Project project = Loaded(floorDead: 2, floorLive: 2, roofDead: 2, roofLive: 1) with { Joints = new() { BeamToColumn = JointChoice.Rigid } };
        StudyResult study = frame.Study(project with { Loads = project.Loads with { RigidFloors = false } });
        Assert.Equal([8.0, 8.0], study.Runs.Where(r => r.Source.Id == "G04").Select(r => Math.Round(r.Length, 9)));
    }

    /// <summary>
    /// A narrow girder runs over a slender column in its middle, pinned to it, and nothing else meets it there. The column stiffens the
    /// girder against rolling over by its own bending: 2 x 3 E I/(4 m) with I = 1509 cm4 are 4.5e6 N m/rad. By (A-6-11) that has to be 2.4 L M^2/(E Iz)
    /// at least, with L = 16 m and Iz = 247 cm4, and 1/0.75 times as much in LRFD or 3 times in ASD: enough up to M = 209 or 139 kNm. Over
    /// its two spans of 8 m it carries 3 m of floor, so M = 3 m x (8 m)^2/8 times the load, 1.4 times as much in LRFD, and a little for the weight.
    /// </summary>
    [Theory]
    [InlineData(DesignMethod.Lrfd, 5.5, 180e3, 209e3, true)]
    [InlineData(DesignMethod.Lrfd, 7, 209e3, 290e3, false)]
    [InlineData(DesignMethod.Asd, 5, 110e3, 139e3, true)]
    [InlineData(DesignMethod.Asd, 6.5, 139e3, 190e3, false)]
    public void A_column_has_to_be_stiff_enough_to_keep_a_girder_from_rolling_over(DesignMethod method, double load, double above, double below, bool holds)
    {
        Frame frame = new();
        foreach (double y in new[] { 0, 6 })
        {
            frame.Column($"L{y}", Heb200, 0, y, 0, 8).Column($"M{y}", Heb140, 8, y, 0, 8).Column($"R{y}", Heb200, 16, y, 0, 8);
            frame.Beam($"G{y}", new IShape(0.45, 0.1, 0.0094, 0.0146, 0.021), (0, y, 4), (16, y, 4)).Beam($"T{y}", Ipe300, (0, y, 8), (16, y, 8));
            frame.Brace($"X{y}", (0, y, 0), (8, y, 4)).Brace($"Z{y}", (0, y, 4), (8, y, 8));
        }
        foreach (double x in new[] { 0, 16 })
        {
            frame.Beam($"S{x}", Ipe300, (x, 0, 4), (x, 6, 4)).Beam($"U{x}", Ipe300, (x, 0, 8), (x, 6, 8)).Brace($"Y{x}", (x, 0, 0), (x, 6, 4)).Brace($"V{x}", (x, 0, 4), (x, 6, 8));
        }
        frame.Beam("U8", Ipe300, (8, 0, 8), (8, 6, 8)).Brace("Y8", (8, 0, 0), (8, 6, 8));
        Project project = Loaded(floorDead: load / 2, floorLive: load / 2) with { Method = method, Joints = new() { BeamToColumn = JointChoice.Pinned }, Design = new() { FloorsHoldBeams = false } };
        StudyResult study = frame.Study(project with { Loads = project.Loads with { RigidFloors = false } });
        string[] girder = [.. study.Model.Members.Where(m => m.Source == "G0").Select(m => m.Id)];
        Assert.InRange(study.Results.Where(r => r.SecondOrder).Max(r => girder.Max(g => r.Members[g].Stations.Max(s => Math.Abs(s.Forces.My)))), above, below);
        Assert.Equal(holds ? [8.0, 8.0] : [16.0], study.Runs.Where(r => r.Source.Id == "G0").Select(r => Math.Round(r.Length, 9)));
    }

    /// <summary>
    /// A column that goes on in another section: each part is checked with its own section, over the length of both. HEB200 over 4 m can
    /// bear 1560 kN as above. HEB300 over 4 m has L/r = 53, Fe = 709 MPa, 0.9 x 288 x 149 cm2 = 3860 kN.
    /// </summary>
    [Fact]
    public void Parts_of_a_column_keep_their_own_sections()
    {
        Frame frame = Table(Heb300, 6.8, [0, 1.5], 4).Column("A2", Heb200, 0, 0, 1.5, 4).Column("B2", Heb200, 6.8, 0, 1.5, 4);
        StudyResult study = frame.Study(Loaded(roofDead: 20, roofLive: 20));
        Assert.InRange(Weak(study, "A").Capacity!.Value, 3820e3, 3900e3);
        Assert.InRange(Weak(study, "A2").Capacity!.Value, 1550e3, 1570e3);
    }

    /// <summary>
    /// Winter's model has a solution for equal braces on a chain of equal links: n of them need 2 (1 + cos(pi/(n + 1))) P/L each. Equation
    /// C-A-6-5 of the commentary comes near it with 4 - 2/n.
    /// </summary>
    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 3)]
    [InlineData(3, 3.4142)]
    [InlineData(9, 3.9021)]
    public void Braces_need_the_stiffness_of_Winters_model(int braces, double times)
    {
        const double Load = 1e6, Link = 3;
        double least = times * Load / Link;
        Assert.Equal(braces, Held(1.001 * least).Count);
        Assert.True(Held(0.999 * least).Count < braces);

        List<int> Held(double stiffness)
        {
            Section section = new("", 0.01, 1e-4, 1e-4, 1e-6);
            Material steel = new("", E, 77e9, 7850);
            Node[] nodes = [.. Enumerable.Range(0, braces + 2).Select(i => new Node($"{i}", new(0, 0, i * Link), i == 0 ? Freedoms.Translations | Freedoms.RotZ : i == braces + 1 ? Freedoms.X | Freedoms.Y : Freedoms.None))];
            Member[] links = [.. Enumerable.Range(0, braces + 1).Select(i => new Member($"m{i}", $"{i}", $"{i + 1}", section, steel, Vec3.UnitY) { StartRelease = i > 0 ? Freedoms.RotY | Freedoms.RotZ : Freedoms.None })];
            Frames.FrameAnalysis frame = new(new(nodes, links, [], []) { Springs = [.. Enumerable.Range(1, braces).Select(i => new Spring($"{i}", new(stiffness, 1e9, 0)))] }, 1);
            Frames.Pushes pushes = frame.Push([.. Enumerable.Range(1, braces).Select(i =>
            {
                double part = (double)i / (braces + 1);
                return new NodeLoad[] { new($"{i}", Vec3.UnitX), new("0", (part - 1) * Vec3.UnitX), new($"{braces + 1}", -part * Vec3.UnitX) };
            })]);
            return Winter.Hold(pushes, [[.. links.Select(_ => (Load, Load))]], 1);
        }
    }

    private static MemberCheck Of(StudyResult study, string member) => study.Checks.Single(c => c.Member == member);

    /// <summary>Deflection under the total load, for which L/240 is allowed.</summary>
    private static Check Sag(StudyResult study, string member) => Sag(Of(study, member));

    private static Check Sag(MemberCheck member) => member.Checks.Single(c => c.Clause == "L3" && c.Capacity is not null && c.Name.Contains("D +", StringComparison.Ordinal));

    private static Check Twisting(StudyResult study, string member) => Twisting(Of(study, member));

    private static Check Twisting(MemberCheck member) => member.Checks.Single(c => c.Name.StartsWith("Lateral-torsional", StringComparison.Ordinal));

    private static Check Weak(StudyResult study, string member) => Weak(Of(study, member));

    private static Check Weak(MemberCheck member) => member.Checks.Where(c => c.Clause.StartsWith("E3", StringComparison.Ordinal)).MinBy(c => c.Capacity)!;
}
