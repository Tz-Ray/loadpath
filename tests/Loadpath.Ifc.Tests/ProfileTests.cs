using Loadpath.Model;

namespace Loadpath.Ifc.Tests;

/// <summary>Sections, and where their centroid is. The profile's origin is the middle of its bounding box.</summary>
public class ProfileTests
{
    /// <summary>Reads a profile extruded up from the origin; its x and y are then global X and Y.</summary>
    private static (PhysicalMember Member, IReadOnlyList<Finding> Findings) Section(string profile) =>
        Ifc.One(Ifc.File(Ifc.Extruded(profile)));

    private static void Codes(IReadOnlyList<Finding> findings, params string[] expected) =>
        Assert.Equal(expected.Order(), findings.Select(f => f.Code).Except(["material-missing", "storey-missing"]).Order());

    [Fact]
    public void Symmetric_sections_have_their_centroid_at_the_origin()
    {
        (string Profile, SectionShape Shape)[] cases =
        [
            ("IFCISHAPEPROFILEDEF(.AREA.,'I',$,150.,300.,7.1,10.7,15.,$,$)", new IShape(0.3, 0.15, 0.0071, 0.0107, 0.015)),
            ("IFCRECTANGLEPROFILEDEF(.AREA.,'R',$,120.,240.)", new RectangleShape(0.24, 0.12)),
            ("IFCRECTANGLEHOLLOWPROFILEDEF(.AREA.,'RHS',$,100.,200.,8.,$,12.)", new BoxShape(0.2, 0.1, 0.008, 0.012)),
            ("IFCCIRCLEPROFILEDEF(.AREA.,'O',$,20.)", new RoundShape(0.04)),
            ("IFCCIRCLEHOLLOWPROFILEDEF(.AREA.,'CHS',$,50.,4.)", new PipeShape(0.1, 0.004)),
        ];
        foreach ((string profile, SectionShape shape) in cases)
        {
            (PhysicalMember member, IReadOnlyList<Finding> findings) = Section(profile);

            Assert.Equal(shape, member.Shape);
            Ifc.Near(Vec3.Zero, member.Start);
            Ifc.Near(new(0, 0, 3), member.End);
            Ifc.Near(new(0, 1, 0), member.Up);
            Codes(findings);
        }
    }

    [Fact]
    public void A_channel_has_its_centroid_towards_the_web()
    {
        // 2 flanges of 75 x 11.5 and a web of 177 x 8.5: 22.010 mm from the back, 37.5 mm being the middle.
        (PhysicalMember member, _) = Section("IFCUSHAPEPROFILEDEF(.AREA.,'U',$,200.,75.,8.5,11.5,0.,$,$)");

        Assert.Equal(new ChannelShape(0.2, 0.075, 0.0085, 0.0115), member.Shape);
        Ifc.Near(new((1725 * 37.5 + 1504.5 * 4.25) / 3229.5 / 1000 - 0.0375, 0, 0), member.Start);
        Ifc.Near(new(1, 0, 0), Ifc.Side(member));
    }

    [Fact]
    public void An_angle_has_its_centroid_towards_the_heel()
    {
        // Legs of 100 x 8 upright and 67 x 8 flat.
        (PhysicalMember member, _) = Section("IFCLSHAPEPROFILEDEF(.AREA.,'L',$,100.,75.,8.,0.,$,$)");

        Assert.Equal(new AngleShape(0.1, 0.075, 0.008), member.Shape);
        double x = ((800 * 4) + (536 * 41.5)) / 1336 / 1000;
        double y = ((800 * 50) + (536 * 4)) / 1336.0 / 1000;
        Ifc.Near(new(x - 0.0375, y - 0.05, 0), member.Start);
    }

    [Fact]
    public void A_tee_has_its_centroid_towards_the_flange()
    {
        // A flange of 200 x 15 on top of a web of 135 x 10.
        (PhysicalMember member, _) = Section("IFCTSHAPEPROFILEDEF(.AREA.,'T',$,150.,200.,10.,15.,0.,$,$,$,$)");

        Assert.Equal(new TeeShape(0.15, 0.2, 0.01, 0.015), member.Shape);
        Ifc.Near(new(0, ((3000 * 142.5) + (1350 * 67.5)) / 4350 / 1000 - 0.075, 0), member.Start);
        Ifc.Near(new(0, 1, 0), member.Up);
    }

    [Fact]
    public void An_unequal_I_becomes_an_outline_about_its_centroid()
    {
        // Bottom flange 200 x 20, web 260 x 10, top flange 100 x 20.
        (PhysicalMember member, _) =
            Section("IFCASYMMETRICISHAPEPROFILEDEF(.AREA.,'A',$,200.,300.,10.,20.,0.,100.,20.,0.,$,$,$,$)");

        var outline = Assert.IsType<OutlineShape>(member.Shape);
        double centroid = ((4000 * 10) + (2600 * 150) + (2000 * 290)) / 8600.0 / 1000;
        Assert.Equal(12, outline.Points.Count);
        Assert.Equal(-centroid, outline.Points.Min(p => p.Z), 9);
        Assert.Equal(0.3 - centroid, outline.Points.Max(p => p.Z), 9);
        Assert.Equal(0.05, outline.Points.Where(p => p.Z > 0).Max(p => p.Y), 9);
        Ifc.Near(new(0, centroid - 0.15, 0), member.Start);
    }

    [Fact]
    public void A_zed_has_its_top_flange_towards_negative_x()
    {
        (PhysicalMember member, _) = Section("IFCZSHAPEPROFILEDEF(.AREA.,'Z',$,200.,60.,8.,10.,0.,$)");

        var outline = Assert.IsType<OutlineShape>(member.Shape);
        Ifc.Near(Vec3.Zero, member.Start);
        Assert.Contains(outline.Points, p => Math.Abs(p.Y + 0.056) < 1e-9 && Math.Abs(p.Z - 0.1) < 1e-9);
        Assert.Contains(outline.Points, p => Math.Abs(p.Y - 0.056) < 1e-9 && Math.Abs(p.Z + 0.1) < 1e-9);
    }

    [Fact]
    public void Missing_details_are_noted()
    {
        Codes(Section("IFCISHAPEPROFILEDEF(.AREA.,'I',$,150.,300.,7.1,10.7,$,$,$)").Findings, "fillet-missing");
        Codes(Section("IFCISHAPEPROFILEDEF(.AREA.,'I',$,150.,300.,7.1,10.7,15.,$,0.14)").Findings, "profile-detail-ignored");
        Codes(Section("IFCLSHAPEPROFILEDEF(.AREA.,'L',$,100.,$,8.,0.,$,$)").Findings, "leg-missing");
        Codes(Section("IFCISHAPEPROFILEDEF(.AREA.,'I',$,150.,300.,7.1,10.7,99.,$,$)").Findings, "fillet-impossible");
        Codes(Section("IFCZSHAPEPROFILEDEF(.AREA.,'Z',$,200.,60.,8.,10.,99.,$)").Findings, "fillet-impossible");
    }

    [Theory]
    [InlineData("IFCISHAPEPROFILEDEF(.AREA.,'I',$,150.,300.,7.1,160.,0.,$,$)", "impossible-profile")]
    [InlineData("IFCRECTANGLEHOLLOWPROFILEDEF(.AREA.,'RHS',$,100.,200.,50.,$,$)", "impossible-profile")]
    [InlineData("IFCUSHAPEPROFILEDEF(.AREA.,'U',$,200.,75.,8.5,100.,0.,$,$)", "impossible-profile")]
    [InlineData("IFCCSHAPEPROFILEDEF(.AREA.,'C',$,200.,75.,2.,100.,3.)", "impossible-profile")]
    [InlineData("IFCRECTANGLEPROFILEDEF(.AREA.,'R',$,-120.,240.)", "impossible-size")]
    [InlineData("IFCRECTANGLEPROFILEDEF(.AREA.,'R',$,$,240.)", "missing-part")]
    [InlineData("IFCARBITRARYCLOSEDPROFILEDEF(.AREA.,'?',#99)", "missing-part")]
    [InlineData("IFCARBITRARYOPENPROFILEDEF(.CURVE.,'?',#5)", "profile-unsupported")]
    [InlineData("IFCMIRROREDPROFILEDEF(.AREA.,'?',#31,*,$)", "circular")]
    public void An_impossible_section_leaves_the_member_out(string profile, string code) =>
        Assert.Equal(code, Ifc.Failure(Ifc.File(Ifc.Extruded(profile))).Code);

    [Fact]
    public void The_position_of_a_profile_moves_and_turns_it()
    {
        // Turned by 90 degrees and moved by (30, 40): the depth now points to -X.
        string data = Ifc.Extruded("IFCRECTANGLEPROFILEDEF(.AREA.,'R',#32,120.,240.)")
            + "#32=IFCAXIS2PLACEMENT2D(#33,#34);#33=IFCCARTESIANPOINT((30.,40.));#34=IFCDIRECTION((0.,1.));";

        (PhysicalMember member, _) = Ifc.One(Ifc.File(data));

        Assert.Equal(new RectangleShape(0.24, 0.12), member.Shape);
        Ifc.Near(new(0.03, 0.04, 0), member.Start);
        Ifc.Near(new(-1, 0, 0), member.Up);
    }

    [Theory]
    [InlineData("IFCMIRROREDPROFILEDEF(.AREA.,'M',#33,*,$)")]
    [InlineData("IFCDERIVEDPROFILEDEF(.AREA.,'M',#33,#34,$)")]
    public void A_mirrored_channel_opens_the_other_way(string profile)
    {
        string data = Ifc.Extruded(profile) + """
            #33=IFCUSHAPEPROFILEDEF(.AREA.,'U',$,200.,75.,8.5,11.5,0.,$,$);
            #34=IFCCARTESIANTRANSFORMATIONOPERATOR2D(#35,#8,#5,1.);
            #35=IFCDIRECTION((-1.,0.));
            """;

        (PhysicalMember member, _) = Ifc.One(Ifc.File(data));

        Assert.Equal(new ChannelShape(0.2, 0.075, 0.0085, 0.0115), member.Shape);
        Ifc.Near(new(0.0375 - (1725 * 37.5 + 1504.5 * 4.25) / 3229.5 / 1000, 0, 0), member.Start);
        Ifc.Near(new(-1, 0, 0), Ifc.Side(member));
    }

    [Fact]
    public void A_mirrored_angle_keeps_its_heel_in_the_right_corner()
    {
        string data = Ifc.Extruded("IFCMIRROREDPROFILEDEF(.AREA.,'M',#33,*,$)")
            + "#33=IFCLSHAPEPROFILEDEF(.AREA.,'L',$,100.,75.,8.,0.,$,$);";

        (PhysicalMember member, _) = Ifc.One(Ifc.File(data));

        Ifc.Near(new(0.0375, -0.05, 0), Heel(member));
    }

    [Fact]
    public void A_scaled_profile_is_measured_again()
    {
        string data = Ifc.Extruded("IFCDERIVEDPROFILEDEF(.AREA.,'D',#33,#34,$)") + """
            #33=IFCRECTANGLEPROFILEDEF(.AREA.,'R',$,120.,240.);
            #34=IFCCARTESIANTRANSFORMATIONOPERATOR2DNONUNIFORM($,$,#5,2.,1.5);
            """;

        (PhysicalMember member, IReadOnlyList<Finding> findings) = Ifc.One(Ifc.File(data));

        var shape = Assert.IsType<RectangleShape>(member.Shape);
        Assert.Equal((0.36, 0.24), (shape.Depth, shape.Width));
        Codes(findings, "profile-scaled");
    }

    [Fact]
    public void Of_a_composite_profile_the_largest_part_is_used_with_a_warning()
    {
        string data = Ifc.Extruded("IFCCOMPOSITEPROFILEDEF(.AREA.,'2L',(#33,#34),$)") + """
            #33=IFCRECTANGLEPROFILEDEF(.AREA.,'R',$,120.,240.);
            #34=IFCCIRCLEPROFILEDEF(.AREA.,'O',$,20.);
            """;

        (PhysicalMember member, IReadOnlyList<Finding> findings) = Ifc.One(Ifc.File(data));

        Assert.IsType<RectangleShape>(member.Shape);
        Codes(findings, "composite-profile");
    }

    [Fact]
    public void An_arbitrary_outline_with_arcs_and_a_hole_is_drawn()
    {
        // A half circle of radius 50 on a square of 100, with a square hole of 20 in the middle of the square.
        string data = Ifc.Extruded("IFCARBITRARYPROFILEDEFWITHVOIDS(.AREA.,'X',#40,(#60))") + """
            #40=IFCCOMPOSITECURVE((#41,#42),.F.);
            #41=IFCCOMPOSITECURVESEGMENT(.CONTINUOUS.,.T.,#43);
            #42=IFCCOMPOSITECURVESEGMENT(.CONTINUOUS.,.F.,#44);
            #43=IFCPOLYLINE((#51,#52,#53,#54));
            #44=IFCTRIMMEDCURVE(#45,(IFCPARAMETERVALUE(180.)),(IFCPARAMETERVALUE(0.)),.F.,.PARAMETER.);
            #45=IFCCIRCLE(#46,50.);
            #46=IFCAXIS2PLACEMENT2D(#47,$);
            #47=IFCCARTESIANPOINT((0.,100.));
            #51=IFCCARTESIANPOINT((-50.,100.));
            #52=IFCCARTESIANPOINT((-50.,0.));
            #53=IFCCARTESIANPOINT((50.,0.));
            #54=IFCCARTESIANPOINT((50.,100.));
            #60=IFCINDEXEDPOLYCURVE(#61,$,.F.);
            #61=IFCCARTESIANPOINTLIST2D(((-10.,40.),(10.,40.),(10.,60.),(-10.,60.)));
            """;

        (PhysicalMember member, _) = Ifc.One(Ifc.File(data, angle: Ifc.Degrees));

        // The half circle has 4/(3 pi) of its radius below its centroid.
        double half = Math.PI * 2500 / 2;
        double centroid = ((10000 * 50) + (half * (100 + (200 / (3 * Math.PI)))) - (400 * 50)) / (10000 + half - 400);
        var outline = Assert.IsType<OutlineShape>(member.Shape);
        Assert.Equal(4, Assert.Single(outline.Holes).Count);
        Ifc.Near(new(0, centroid / 1000, 0), member.Start, 1e-4);
        Assert.Equal(0.15, outline.Points.Max(p => p.Z) - outline.Points.Min(p => p.Z), 6);
    }

    [Fact]
    public void Arcs_through_three_points_are_followed()
    {
        // Two half circles make a round bar.
        string data = Ifc.Extruded("IFCARBITRARYCLOSEDPROFILEDEF(.AREA.,'X',#40)") + """
            #40=IFCINDEXEDPOLYCURVE(#41,(IFCARCINDEX((1,2,3)),IFCARCINDEX((3,4,1))),.F.);
            #41=IFCCARTESIANPOINTLIST2D(((50.,10.),(30.,30.),(10.,10.),(30.,-10.)));
            """;

        (PhysicalMember member, IReadOnlyList<Finding> findings) = Ifc.One(Ifc.File(data));

        Assert.Equal(0.04, Assert.IsType<RoundShape>(member.Shape).Diameter, 9);
        Ifc.Near(new(0.03, 0.01, 0), member.Start, 1e-7);
        Codes(findings, "section-recognised");
    }

    /// <summary>Where the outer corner of an angle is in space, at the start of the member.</summary>
    internal static Vec3 Heel(PhysicalMember member)
    {
        var angle = Assert.IsType<AngleShape>(member.Shape);
        double upright = angle.Depth * angle.Thickness;
        double flat = (angle.Width - angle.Thickness) * angle.Thickness;
        double y = ((upright * angle.Thickness / 2) + (flat * (angle.Width + angle.Thickness) / 2)) / (upright + flat);
        double z = ((upright * angle.Depth / 2) + (flat * angle.Thickness / 2)) / (upright + flat);
        return member.Start - y * Ifc.Side(member) - z * member.Up.Normalized();
    }
}
