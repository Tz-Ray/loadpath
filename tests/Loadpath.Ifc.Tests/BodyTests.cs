using Loadpath.Model;

namespace Loadpath.Ifc.Tests;

/// <summary>Solids, and what cutting pieces off does to the length of a member.</summary>
public class BodyTests
{
    /// <summary>A bar 100 wide (x) and 200 deep (y), 3000 long, with one piece taken away.</summary>
    private static string Bar(string cut) => Ifc.File(Ifc.Element($"""
        #30=IFCBOOLEANCLIPPINGRESULT(.DIFFERENCE.,#31,#40);
        #31=IFCEXTRUDEDAREASOLID(#32,$,#6,3000.);
        #32=IFCRECTANGLEPROFILEDEF(.AREA.,'R',$,100.,200.);
        {cut}
        """));

    /// <summary>
    /// A plane through a point on the z axis; what lies on the side of the normal is taken away unless the flag is set.
    /// </summary>
    private static string Plane(double z, string normal = "(0.,0.,1.)", string flag = ".F.", double y = 0) => $"""
        #40=IFCHALFSPACESOLID(#41,{flag});
        #41=IFCPLANE(#42);
        #42=IFCAXIS2PLACEMENT3D(#43,#44,$);
        #43=IFCCARTESIANPOINT((0.,{Ifc.Number(y)},{Ifc.Number(z)}));
        #44=IFCDIRECTION({normal});
        """;

    private static (double From, double To, string Codes) Cut(string cut)
    {
        (PhysicalMember member, IReadOnlyList<Finding> findings) = Ifc.One(Bar(cut));
        Assert.Equal(new RectangleShape(0.2, 0.1), member.Shape);
        Assert.Equal((0, 0), (member.Start.X, member.Start.Y));
        return (Math.Round(member.Start.Z, 9), Math.Round(member.End.Z, 9),
            string.Join(' ', findings.Select(f => f.Code).Where(c => c.StartsWith("cut", StringComparison.Ordinal))));
    }

    [Fact]
    public void A_plane_across_the_member_shortens_it() => Assert.Equal((0, 2.9, "cut-shortens"), Cut(Plane(2900)));

    [Fact]
    public void The_agreement_flag_turns_the_half_space_round() =>
        Assert.Equal((2.9, 3, "cut-shortens"), Cut(Plane(2900, flag: ".T.")));

    [Fact]
    public void A_mitre_ends_the_member_where_it_crosses_the_axis()
    {
        Assert.Equal((0, 2.9, "cut-shortens"), Cut(Plane(2900, "(0.,1.,1.)")));
        // This one starts at the upper corner, so half of the section keeps its full length.
        Assert.Equal((0, 2.95, "cut-shortens"), Cut(Plane(2950, "(0.,1.,1.)")));
    }

    [Fact]
    public void A_plane_along_the_member_is_ignored_with_a_warning() =>
        Assert.Equal((0, 3, "cut-lengthwise"), Cut(Plane(0, "(0.,1.,0.)", y: -50)));

    [Theory]
    [InlineData(50, 0, 3, "cut-partial")]
    [InlineData(-110, 0, 2.8, "cut-shortens")]
    [InlineData(-90, 0, 3, "cut-partial")]
    public void A_bounded_half_space_shortens_only_if_it_covers_the_section(double lowerEdge, double from, double to, string code)
    {
        // The plane is at 2800. Its outline reaches from the given height over the top of the section.
        string low = Ifc.Number(lowerEdge);
        string cut = $"""
            #40=IFCPOLYGONALBOUNDEDHALFSPACE(#41,.F.,#9,#45);
            #41=IFCPLANE(#42);
            #42=IFCAXIS2PLACEMENT3D(#43,$,$);
            #43=IFCCARTESIANPOINT((0.,0.,2800.));
            #45=IFCPOLYLINE((#46,#47,#48,#49,#46));
            #46=IFCCARTESIANPOINT((-60.,{low}));
            #47=IFCCARTESIANPOINT((60.,{low}));
            #48=IFCCARTESIANPOINT((60.,110.));
            #49=IFCCARTESIANPOINT((-60.,110.));
            """;

        Assert.Equal((from, to, code), Cut(cut));
    }

    [Theory]
    [InlineData(100, 200, 2800, 0, 2.8, "cut-shortens")]
    [InlineData(120, 220, -50, 0.25, 3, "cut-shortens")]
    [InlineData(120, 220, 1500, 0, 3, "cut-partial")]
    [InlineData(40, 220, 2800, 0, 3, "cut-partial")]
    [InlineData(500, 500, 4000, 0, 3, "cut-partial")]
    public void A_box_taken_away_shortens_only_if_it_reaches_the_end(
        double x, double y, double z, double from, double to, string code)
    {
        string cut = $"""
            #40=IFCEXTRUDEDAREASOLID(#41,#42,#6,300.);
            #41=IFCRECTANGLEPROFILEDEF(.AREA.,$,$,{Ifc.Number(x)},{Ifc.Number(y)});
            #42=IFCAXIS2PLACEMENT3D(#43,$,$);
            #43=IFCCARTESIANPOINT((0.,0.,{Ifc.Number(z)}));
            """;

        Assert.Equal((from, to, code), Cut(cut));
    }

    [Fact]
    public void Nothing_left_is_an_error() => Assert.Equal("cut-away", Ifc.Failure(Bar(Plane(-10))).Code);

    [Fact]
    public void A_cut_that_cannot_be_read_is_reported()
    {
        Assert.Equal((0, 3, "cut-ignored"), Cut("#40=IFCSPHERE(#9,50.);"));
        Assert.Equal((0, 3, "cut-ignored"), Cut(Plane(2900, flag: "$")));
    }

    [Fact]
    public void Hundreds_of_nested_cuts_are_followed()
    {
        var cuts = new System.Text.StringBuilder(Plane(2900));
        for (int i = 0; i < 500; i++)
        {
            cuts.Append($"#{100 + i}=IFCBOOLEANCLIPPINGRESULT(.DIFFERENCE.,#{(i == 499 ? 31 : 101 + i)},#40);");
        }

        string file = Bar(cuts.ToString())
            .Replace("(.DIFFERENCE.,#31,#40);\n#31", "(.DIFFERENCE.,#100,#40);\n#31", StringComparison.Ordinal);

        Ifc.Near(new(0, 0, 2.9), Ifc.One(file).Member.End);
    }

    [Fact]
    public void A_section_faces_the_same_way_whichever_way_it_is_extruded()
    {
        const string Angle = "IFCLSHAPEPROFILEDEF(.AREA.,'L',$,100.,75.,8.,0.,$,$)";
        const string Channel = "IFCUSHAPEPROFILEDEF(.AREA.,'U',$,200.,75.,8.5,11.5,0.,$,$)";
        static string Down(string profile) =>
            Ifc.Extruded(profile).Replace("$,#6,", "$,#32,", StringComparison.Ordinal) + "#32=IFCDIRECTION((0.,0.,-1.));";

        PhysicalMember up = Ifc.One(Ifc.File(Ifc.Extruded(Angle))).Member;
        PhysicalMember down = Ifc.One(Ifc.File(Down(Angle))).Member;
        PhysicalMember channel = Ifc.One(Ifc.File(Down(Channel))).Member;

        Ifc.Near(new(0, 0, -3), down.End - down.Start);
        Ifc.Near(new(-0.0375, -0.05, 0), ProfileTests.Heel(up));
        Ifc.Near(new(-0.0375, -0.05, 0), ProfileTests.Heel(down));
        Ifc.Near(new(1, 0, 0), Ifc.Side(channel));
    }

    [Fact]
    public void A_slanted_extrusion_is_measured_across_its_axis()
    {
        // 100 wide along x, pushed at 45 degrees towards x: across the axis 70.7 is left.
        string data =
            Ifc.Extruded("IFCRECTANGLEPROFILEDEF(.AREA.,'R',$,100.,200.)").Replace("$,#6,", "$,#32,", StringComparison.Ordinal)
            + "#32=IFCDIRECTION((1.,0.,1.));";

        (PhysicalMember member, IReadOnlyList<Finding> findings) = Ifc.One(Ifc.File(data));

        Assert.Equal(new RectangleShape(0.2, Math.Round(0.1 / Math.Sqrt(2), 9)), member.Shape);
        Ifc.Near(new(3 / Math.Sqrt(2), 0, 3 / Math.Sqrt(2)), member.End);
        Assert.Contains(findings, f => f.Code == "slanted-extrusion");
    }

    [Fact]
    public void A_stringer_drawn_in_side_view_is_turned_the_right_way()
    {
        // A board 4 m long and 300 deep, rising at 3 in 4, drawn in the x-y plane and extruded by 50.
        string data = Ifc.Extruded("IFCARBITRARYCLOSEDPROFILEDEF(.AREA.,'S',#40)", 50, "IFCMEMBER") + """
            #40=IFCPOLYLINE((#41,#42,#43,#44,#41));
            #41=IFCCARTESIANPOINT((0.,0.));
            #42=IFCCARTESIANPOINT((3200.,2400.));
            #43=IFCCARTESIANPOINT((3020.,2640.));
            #44=IFCCARTESIANPOINT((-180.,240.));
            """;

        (PhysicalMember member, IReadOnlyList<Finding> findings) = Ifc.One(Ifc.File(data));

        Assert.Contains(findings, f => f.Code == "drawn-from-side");
        Assert.Equal(new RectangleShape(0.3, 0.05), member.Shape);
        Ifc.Near(new(-0.09, 0.12, 0.025), member.Start, 1e-6);
        Ifc.Near(new(3.11, 2.52, 0.025), member.End, 1e-6);
    }

    [Fact]
    public void An_arched_member_becomes_its_chord_with_a_warning()
    {
        // A quarter of a circle of radius 4 m about an axis along y, 4 m to the right of the section.
        string data = Ifc.Element("""
            #30=IFCREVOLVEDAREASOLID(#31,$,#32,1.5707963267948966);
            #31=IFCRECTANGLEPROFILEDEF(.AREA.,'R',$,100.,200.);
            #32=IFCAXIS1PLACEMENT(#33,#8);
            #33=IFCCARTESIANPOINT((4000.,0.,0.));
            """);

        (PhysicalMember member, IReadOnlyList<Finding> findings) = Ifc.One(Ifc.File(data));

        Ifc.Near(new(4, 0, 4), member.End);
        Ifc.Near(Vec3.Zero, member.Start);
        Finding finding = Assert.Single(findings, f => f.Code == "curved-member");
        // The bow of a quarter circle is (1 - cos 45) times its radius.
        Assert.Contains("1171.6 mm", finding.Message);
    }

    [Fact]
    public void A_tapered_member_keeps_its_smaller_section_with_a_warning()
    {
        string data = Ifc.Element("""
            #30=IFCEXTRUDEDAREASOLIDTAPERED(#31,$,#6,3000.,#32);
            #31=IFCRECTANGLEPROFILEDEF(.AREA.,'R',$,100.,400.);
            #32=IFCRECTANGLEPROFILEDEF(.AREA.,'R',#33,100.,200.);
            #33=IFCAXIS2PLACEMENT2D(#34,$);
            #34=IFCCARTESIANPOINT((0.,100.));
            """);

        (PhysicalMember member, IReadOnlyList<Finding> findings) = Ifc.One(Ifc.File(data));

        Assert.Equal(new RectangleShape(0.2, 0.1), member.Shape);
        Ifc.Near(Vec3.Zero, member.Start);
        Ifc.Near(new(0, 0.1, 3), member.End);
        Assert.Contains(findings, f => f.Code == "tapered-member" && f.Severity == Severity.Warning);
    }

    [Fact]
    public void A_rod_swept_along_a_line_is_a_round_bar()
    {
        string data = Ifc.Element("""
            #30=IFCSWEPTDISKSOLID(#31,10.,8.,$,$);
            #31=IFCPOLYLINE((#5,#32));
            #32=IFCCARTESIANPOINT((3000.,0.,4000.));
            """, "IFCMEMBER", ".BRACE.");

        (PhysicalMember member, _) = Ifc.One(Ifc.File(data));

        Assert.Equal((MemberRole.Brace, new PipeShape(0.02, 0.002)), (member.Role, member.Shape));
        Ifc.Near(new(3, 0, 4), member.End);
    }

    [Fact]
    public void A_shared_shape_can_be_mirrored_and_moved()
    {
        string data = Ifc.Element("""
            #30=IFCMAPPEDITEM(#40,#41);
            #40=IFCREPRESENTATIONMAP(#9,#42);
            #41=IFCCARTESIANTRANSFORMATIONOPERATOR3D(#43,#8,#44,1.,#6);
            #42=IFCSHAPEREPRESENTATION(#12,'Body','SweptSolid',(#45));
            #43=IFCDIRECTION((1.,0.,0.));
            #44=IFCCARTESIANPOINT((0.,0.,1000.));
            #45=IFCEXTRUDEDAREASOLID(#46,$,#6,3000.);
            #46=IFCLSHAPEPROFILEDEF(.AREA.,'L',$,100.,75.,8.,0.,$,$);
            """);
        string mirrored =
            data.Replace("(#43,#8,#44", "(#43,#47,#44", StringComparison.Ordinal) + "#47=IFCDIRECTION((0.,-1.,0.));";

        Ifc.Near(new(-0.0375, -0.05, 1), ProfileTests.Heel(Ifc.One(Ifc.File(data)).Member));
        Ifc.Near(new(-0.0375, 0.05, 1), ProfileTests.Heel(Ifc.One(Ifc.File(mirrored)).Member));
    }

    [Fact]
    public void A_shared_shape_that_is_scaled_is_measured_again()
    {
        string data = Ifc.Element("""
            #30=IFCMAPPEDITEM(#40,#41);
            #40=IFCREPRESENTATIONMAP(#9,#42);
            #41=IFCCARTESIANTRANSFORMATIONOPERATOR3DNONUNIFORM($,$,#5,1.,$,2.,1.5);
            #42=IFCSHAPEREPRESENTATION(#12,'Body','SweptSolid',(#45));
            #45=IFCEXTRUDEDAREASOLID(#46,$,#6,3000.);
            #46=IFCRECTANGLEPROFILEDEF(.AREA.,'R',$,100.,200.);
            """);

        (PhysicalMember member, IReadOnlyList<Finding> findings) = Ifc.One(Ifc.File(data));

        Assert.Equal(new RectangleShape(0.4, 0.1), member.Shape);
        Assert.Equal(4.5, (member.End - member.Start).Length, 9);
        Assert.Contains(findings, f => f.Code == "shape-scaled");
    }

    [Theory]
    [InlineData("IFCBLOCK(#9,1.,1.,1.)", "body-unsupported")]
    [InlineData("IFCEXTRUDEDAREASOLID(#31,$,#7,3000.);#31=IFCRECTANGLEPROFILEDEF(.AREA.,$,$,1.,1.)", "impossible-direction")]
    [InlineData("IFCEXTRUDEDAREASOLID(#31,$,#6,0.);#31=IFCRECTANGLEPROFILEDEF(.AREA.,$,$,1.,1.)", "impossible-size")]
    [InlineData("IFCEXTRUDEDAREASOLID(#31,$,#6,0.5);#31=IFCRECTANGLEPROFILEDEF(.AREA.,$,$,1.,1.)", "no-length")]
    [InlineData("IFCBOOLEANRESULT(.DIFFERENCE.,#30,#30)", "circular")]
    public void A_body_that_cannot_be_used_leaves_the_member_out(string body, string code) =>
        Assert.Equal(code, Ifc.Failure(Ifc.File(Ifc.Element($"#30={body};"))).Code);
}
