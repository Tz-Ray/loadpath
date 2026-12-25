using Loadpath.Model;

namespace Loadpath.Ifc.Tests;

/// <summary>Where the line is between cuts that the checks may overlook and those that make a member "not fully checked".</summary>
public class LossTests
{
    private const string Ipe300 = "IFCISHAPEPROFILEDEF(.AREA.,'IPE300',$,150.,300.,7.1,10.7,15.,$,$)";

    /// <summary>A box to take away: its middle and size across the beam, and where it starts and ends along it, in millimetres.</summary>
    private static string Box(int id, double y, double depth, double from, double to, double width = 300, double x = 0) => $"""
        #{id}=IFCEXTRUDEDAREASOLID(#{id + 1},#{id + 2},#6,{Ifc.Number(to - from)});
        #{id + 1}=IFCRECTANGLEPROFILEDEF(.AREA.,$,$,{Ifc.Number(width)},{Ifc.Number(depth)});
        #{id + 2}=IFCAXIS2PLACEMENT3D(#{id + 3},$,$);
        #{id + 3}=IFCCARTESIANPOINT(({Ifc.Number(x)},{Ifc.Number(y)},{Ifc.Number(from)}));
        """;

    /// <summary>
    /// An IPE 300 of 6 m along z, with its depth along y and its middle in the origin, with pieces cut from its body. A beam is then laid down
    /// with its web upright, for what stands is a column by whatever name.
    /// </summary>
    private static PhysicalMember Beam(string cuts, int count = 1, string type = "IFCBEAM")
    {
        string nested = string.Concat(Enumerable.Range(0, count).Select(i =>
            $"#{(i == 0 ? 30 : 200 + i)}=IFCBOOLEANRESULT(.DIFFERENCE.,#{(i == count - 1 ? 31 : 201 + i)},#{40 + 10 * i});"));
        return Ifc.One(Ifc.File(Ifc.Element($"{nested}#31=IFCEXTRUDEDAREASOLID(#32,$,#6,6000.);#32={Ipe300};{cuts}{Lying}", type, placement: type == "IFCBEAM" ? "#90" : "#10"))).Member;
    }

    /// <summary>The same beam with openings, which are elements of their own beside its body.</summary>
    private static (PhysicalMember Member, IReadOnlyList<Finding> Findings) Opened(string shape, string placement = "#10") => Ifc.One(Ifc.File(Ifc.Element($"""
        #30=IFCEXTRUDEDAREASOLID(#32,$,#6,6000.);
        #32={Ipe300};
        #50=IFCRELVOIDSELEMENT('v',$,$,$,#20,#51);
        #51=IFCOPENINGELEMENT('o',$,$,$,$,#52,#53,$,$);
        #52=IFCLOCALPLACEMENT(#10,#54);
        #54=IFCAXIS2PLACEMENT3D(#55,$,$);
        #55=IFCCARTESIANPOINT((0.,0.,3000.));
        {shape}
        """, "IFCBEAM", placement: placement)));

    private const string Lying = "#90=IFCLOCALPLACEMENT($,#91);#91=IFCAXIS2PLACEMENT3D(#92,#7,#8);#92=IFCCARTESIANPOINT((0.,0.,0.));";

    private const string Shown = "#53=IFCPRODUCTDEFINITIONSHAPE($,$,(#56));#56=IFCSHAPEREPRESENTATION(#12,'Body','SweptSolid',(#40));";

    [Theory]
    [InlineData(20, 40, true)] // a bolt hole
    [InlineData(20, 42, false)]
    [InlineData(70, 30, true)] // a slot through 23 % of the web's depth
    [InlineData(80, 30, false)] // 27 %
    [InlineData(150, 400, false)] // a duct
    public void A_hole_may_be_40_mm_long_and_leave_three_quarters_of_the_web(double depth, double length, bool small)
    {
        PhysicalMember cut = Beam(Box(40, 0, depth, 3000, 3000 + length));
        PhysicalMember opened = Opened(Shown + Box(40, 0, depth, 0, length)).Member;
        Assert.Equal(small, cut.NotAsDrawn is null);
        Assert.Equal(cut.NotAsDrawn, opened.NotAsDrawn);
        Assert.Equal(6, (opened.End - opened.Start).Length, 1e-9);
        if (!small)
        {
            Assert.Contains($"holes up to {length} mm long", cut.NotAsDrawn, StringComparison.Ordinal);
        }
    }

    /// <summary>Four holes in one line, two in each flange. The flanges are 60 % of the section.</summary>
    [Theory]
    [InlineData(25, true)] // 20 % of the area
    [InlineData(36, false)] // 29 %
    public void Holes_may_take_a_quarter_of_the_area(double width, bool small)
    {
        string holes = string.Join('\n', new[] { (-145, -40), (-145, 40), (145, -40), (145, 40) }
            .Select((at, i) => Box(40 + 10 * i, at.Item1, 20, 1000, 1030, width, at.Item2)));
        Assert.Equal(small, Beam(holes, 4).NotAsDrawn is null);
    }

    [Theory]
    [InlineData(70, 290, true)] // the top flange and 23 % of the depth, over nearly a depth of the beam
    [InlineData(70, 310, false)]
    [InlineData(80, 100, false)] // 27 % of the depth
    public void A_cope_may_be_as_long_as_the_beam_is_deep_and_leave_three_quarters_of_the_web(double depth, double length, bool small)
    {
        string atStart = Box(40, 150, 2 * depth, -50, length), atEnd = Box(40, -150, 2 * depth, 6000 - length, 6050);
        foreach (PhysicalMember beam in new[] { Beam(atStart), Beam(atEnd) })
        {
            Assert.Equal(small, beam.NotAsDrawn is null);
            Assert.Equal(6, (beam.End - beam.Start).Length, 1e-9);
        }

        Assert.Equal((true, false), (Beam(atStart).StartCoped, Beam(atStart).EndCoped));
        Assert.Equal((false, true), (Beam(atEnd).StartCoped, Beam(atEnd).EndCoped));

        // A column or a brace is pressed or pulled as a whole, so there the flange counts.
        Assert.NotNull(Beam(atStart, type: "IFCCOLUMN").NotAsDrawn);
    }

    [Fact]
    public void Copes_of_both_flanges_count_together()
    {
        Assert.Null(Beam(Box(40, 150, 70, 5800, 6050) + Box(50, -150, 70, 5800, 6050), 2).NotAsDrawn);
        Assert.NotNull(Beam(Box(40, 150, 90, 5800, 6050) + Box(50, -150, 90, 5800, 6050), 2).NotAsDrawn);
    }

    [Theory]
    [InlineData("(0.,1.,1.)", true)] // a mitre, whose tip is 300 mm in front of the first whole section
    [InlineData("(0.,0.6,1.)", true)]
    [InlineData("(0.,1.,0.95)", false)] // 316 mm
    [InlineData("(0.,1.,0.4)", false)] // 750 mm
    public void A_slanted_end_may_reach_as_far_as_the_beam_is_deep(string normal, bool small)
    {
        PhysicalMember beam = Beam($"#40=IFCHALFSPACESOLID(#41,.F.);#41=IFCPLANE(#42);#42=IFCAXIS2PLACEMENT3D(#43,#44,$);#43=IFCCARTESIANPOINT((0.,0.,5000.));#44=IFCDIRECTION({normal});");
        Assert.Equal(5, (beam.End - beam.Start).Length, 1e-9);
        Assert.Equal(small, beam.NotAsDrawn is null);
        Assert.False(beam.EndCoped);
    }

    /// <summary>A slant that leaves a corner of the square end is as long as what is left of it.</summary>
    [Fact]
    public void A_slanted_end_stops_where_the_body_does()
    {
        PhysicalMember beam = Beam("#40=IFCHALFSPACESOLID(#41,.F.);#41=IFCPLANE(#42);#42=IFCAXIS2PLACEMENT3D(#43,#44,$);#43=IFCCARTESIANPOINT((0.,0.,5950.));#44=IFCDIRECTION((0.,1.,0.7));");
        Assert.Equal(5.95, (beam.End - beam.Start).Length, 1e-9);
        Assert.Null(beam.NotAsDrawn); // 50 + 214 mm, not 429 mm
    }

    /// <summary>A shared shape that is scaled is drawn again, which must not make its ends square.</summary>
    [Theory]
    [InlineData("(0.,1.,1.)", true)]
    [InlineData("(0.,1.,0.4)", false)]
    public void A_slanted_end_is_not_lost_by_scaling(string normal, bool small)
    {
        PhysicalMember beam = Ifc.One(Ifc.File(Ifc.Element($"""
            #30=IFCMAPPEDITEM(#31,#32);
            #31=IFCREPRESENTATIONMAP(#9,#33);
            #32=IFCCARTESIANTRANSFORMATIONOPERATOR3D($,$,#5,0.5,$);
            #33=IFCSHAPEREPRESENTATION(#12,'Body','Clipping',(#34));
            #34=IFCBOOLEANCLIPPINGRESULT(.DIFFERENCE.,#35,#40);
            #35=IFCEXTRUDEDAREASOLID(#36,$,#6,6000.);
            #36={Ipe300};
            #40=IFCHALFSPACESOLID(#41,.F.);
            #41=IFCPLANE(#42);
            #42=IFCAXIS2PLACEMENT3D(#43,#44,$);
            #43=IFCCARTESIANPOINT((0.,0.,5000.));
            #44=IFCDIRECTION({normal});
            """))).Member;
        Assert.Equal(2.5, (beam.End - beam.Start).Length, 1e-9);
        Assert.Equal(small, beam.NotAsDrawn is null);
    }

    /// <summary>The edges of thin legs lie between lines of any grid, so the lines have to follow the cuts.</summary>
    [Theory]
    [InlineData(7, true)] // 700 of 2856 mm2
    [InlineData(8.9, false)] // 890 mm2
    public void Thin_legs_are_measured_exactly(double milled, bool small)
    {
        string cut = Box(40, -75 + milled / 2, milled, 2860, 3050);
        Assert.Equal(small, Column("IFCLSHAPEPROFILEDEF(.AREA.,'L150x100x12',$,150.,100.,12.,$,$,$)", cut).NotAsDrawn is null);
    }

    /// <summary>Boxes of any size somewhere at the end of an angle and of a tube, against the area worked out by hand.</summary>
    [Fact]
    public void The_lost_area_of_any_box_is_right()
    {
        var random = new Random(7);
        int over = 0;
        for (int i = 0; i < 120; i++)
        {
            double x = random.Next(-60, 60), y = random.Next(-80, 80), width = random.Next(3, 110), depth = random.Next(3, 160);
            string cut = Box(40, y, depth, 2900, 3050, width, x);
            double angle = (Overlap(-50, -38, -75, 75) + Overlap(-38, 50, -75, -63)) / 2856;
            double tube = (Overlap(-50, 50, -75, 75) - Overlap(-44, 44, -69, 69)) / (100 * 150 - 88 * 138);
            Same(angle, Column("IFCLSHAPEPROFILEDEF(.AREA.,'L',$,150.,100.,12.,$,$,$)", cut));
            Same(tube, Column("IFCRECTANGLEHOLLOWPROFILEDEF(.AREA.,'T',$,100.,150.,6.,$,$)", cut));

            double Overlap(double left, double right, double low, double high) =>
                Math.Max(0, Math.Min(right, x + width / 2) - Math.Max(left, x - width / 2))
                * Math.Max(0, Math.Min(high, y + depth / 2) - Math.Max(low, y - depth / 2));
        }

        Assert.InRange(over, 30, 150);

        void Same(double lost, PhysicalMember member)
        {
            // Where everything is gone the member ends earlier.
            if (Math.Abs(lost - 0.25) > 1e-3 && lost < 0.999)
            {
                Assert.True(member.NotAsDrawn is null == lost < 0.25, $"{lost:0.000} of the area is gone: {member.NotAsDrawn}");
                over += lost > 0.25 ? 1 : 0;
            }
        }
    }

    private static PhysicalMember Column(string profile, string cut) =>
        Ifc.One(Ifc.File(Ifc.Element($"#30=IFCBOOLEANRESULT(.DIFFERENCE.,#31,#40);#31=IFCEXTRUDEDAREASOLID(#32,$,#6,3000.);#32={profile};{cut}"))).Member;

    [Fact]
    public void Cuts_beside_the_member_take_nothing()
    {
        Assert.Null(Beam(Box(40, 500, 300, 1000, 2000)).NotAsDrawn);
        Assert.Null(Beam(Box(40, 0, 300, 6000, 7000)).NotAsDrawn);
    }

    [Fact]
    public void Openings_follow_the_placement_of_the_member()
    {
        string turned = """
            #60=IFCLOCALPLACEMENT($,#61);
            #61=IFCAXIS2PLACEMENT3D(#62,#7,#8);
            #62=IFCCARTESIANPOINT((9000.,-4000.,3500.));
            """;
        string within = (Shown + Box(40, 0, 150, 0, 400) + turned).Replace("SweptSolid", "MappedRepresentation", StringComparison.Ordinal);
        // The opening is placed by the beam, so it goes where the beam goes.
        string file = Ifc.File(Ifc.Element($"""
            #30=IFCEXTRUDEDAREASOLID(#32,$,#6,6000.);
            #32={Ipe300};
            #50=IFCRELVOIDSELEMENT('v',$,$,$,#20,#51);
            #51=IFCOPENINGELEMENT('o',$,$,$,$,#52,#53,$,$);
            #52=IFCLOCALPLACEMENT(#60,#54);
            #54=IFCAXIS2PLACEMENT3D(#55,$,$);
            #55=IFCCARTESIANPOINT((0.,0.,3000.));
            {within}
            """, "IFCBEAM", placement: "#60"));
        Assert.Contains("50 % of the web's depth", Ifc.One(file).Member.NotAsDrawn, StringComparison.Ordinal);
        // Somewhere else it takes nothing.
        Assert.Null(Ifc.One(file.Replace("#52=IFCLOCALPLACEMENT(#60,#54)", "#52=IFCLOCALPLACEMENT($,#54)", StringComparison.Ordinal)).Member.NotAsDrawn);
    }

    [Fact]
    public void A_shared_shape_can_be_an_opening()
    {
        string shape = Box(40, 0, 150, 0, 400) + """
            #53=IFCPRODUCTDEFINITIONSHAPE($,$,(#56));
            #56=IFCSHAPEREPRESENTATION(#12,'Body','MappedRepresentation',(#57));
            #57=IFCMAPPEDITEM(#58,#59);
            #58=IFCREPRESENTATIONMAP(#9,#63);
            #59=IFCCARTESIANTRANSFORMATIONOPERATOR3D($,$,#64,1.,$);
            #63=IFCSHAPEREPRESENTATION(#12,'Body','SweptSolid',(#40));
            #64=IFCCARTESIANPOINT((0.,0.,500.));
            """;
        Assert.Contains("50 % of the web's depth", Opened(shape).Member.NotAsDrawn, StringComparison.Ordinal);
        // Moved out of the beam.
        Assert.Null(Opened(shape.Replace("#64=IFCCARTESIANPOINT((0.,0.,500.))", "#64=IFCCARTESIANPOINT((0.,900.,500.))", StringComparison.Ordinal)).Member.NotAsDrawn);
    }

    /// <summary>What nobody could measure may be of any size.</summary>
    [Theory]
    [InlineData("#53=IFCSPHERE(#9,5.);")]
    [InlineData("#53=IFCPRODUCTDEFINITIONSHAPE($,$,(#56));#56=IFCSHAPEREPRESENTATION(#12,'Body','CSG',(#57));#57=IFCSPHERE(#9,5.);")]
    [InlineData("#53=IFCPRODUCTDEFINITIONSHAPE($,$,(#56));#56=IFCSHAPEREPRESENTATION(#12,'Body','CSG',(#99));")]
    [InlineData("")]
    public void An_opening_without_a_shape_is_not_overlooked(string shape)
    {
        (PhysicalMember member, IReadOnlyList<Finding> findings) = Opened(shape);
        Assert.Contains("no shape that can be measured", member.NotAsDrawn, StringComparison.Ordinal);
        Assert.Contains(findings, f => f.Code == "opening-unreadable" && f.Severity == Severity.Warning);
    }

    [Fact]
    public void Small_openings_are_only_noted()
    {
        (PhysicalMember member, IReadOnlyList<Finding> findings) = Opened(Shown + Box(40, 0, 20, 0, 20));
        Assert.Null(member.NotAsDrawn);
        Assert.Equal(Severity.Note, Assert.Single(findings, f => f.Subject == "E" && f.Code == "openings-ignored").Severity);
    }

    /// <summary>Whatever makes the section or the axis another one than the file draws takes away the pass.</summary>
    [Theory]
    [InlineData("#30=IFCEXTRUDEDAREASOLIDTAPERED(#31,$,#6,3000.,#32);#31=IFCRECTANGLEPROFILEDEF(.AREA.,$,$,100.,300.);#32=IFCRECTANGLEPROFILEDEF(.AREA.,$,$,100.,200.);", "tapered-member")]
    [InlineData("#30=IFCREVOLVEDAREASOLID(#31,$,#32,0.1);#31=IFCRECTANGLEPROFILEDEF(.AREA.,$,$,100.,200.);#32=IFCAXIS1PLACEMENT(#33,#8);#33=IFCCARTESIANPOINT((30000.,0.,0.));", "curved-member")]
    [InlineData("#30=IFCBOOLEANRESULT(.DIFFERENCE.,#31,#40);#31=IFCEXTRUDEDAREASOLID(#32,$,#6,3000.);#32=IFCRECTANGLEPROFILEDEF(.AREA.,$,$,100.,200.);#40=IFCSPHERE(#9,50.);", "cut-ignored")]
    [InlineData("#30=IFCBOOLEANRESULT(.UNION.,#31,#40);#31=IFCEXTRUDEDAREASOLID(#32,$,#6,3000.);#32=IFCRECTANGLEPROFILEDEF(.AREA.,$,$,100.,200.);#40=IFCSPHERE(#9,50.);", "cut-ignored")]
    [InlineData("#30=IFCBOOLEANRESULT(.DIFFERENCE.,#31,#40);#31=IFCEXTRUDEDAREASOLID(#32,$,#6,3000.);#32=IFCRECTANGLEPROFILEDEF(.AREA.,$,$,100.,200.);#40=IFCHALFSPACESOLID(#41,.F.);#41=IFCPLANE(#42);#42=IFCAXIS2PLACEMENT3D(#43,#8,$);#43=IFCCARTESIANPOINT((0.,-50.,0.));", "cut-lengthwise")]
    [InlineData("#30=IFCEXTRUDEDAREASOLID(#31,$,#6,3000.);#31=IFCCOMPOSITEPROFILEDEF(.AREA.,$,(#32,#33),$);#32=IFCRECTANGLEPROFILEDEF(.AREA.,$,$,100.,200.);#33=IFCRECTANGLEPROFILEDEF(.AREA.,$,$,50.,50.);", "composite-profile")]
    public void A_member_that_stands_for_another_shape_says_so(string body, string code)
    {
        (PhysicalMember member, IReadOnlyList<Finding> findings) = Ifc.One(Ifc.File(Ifc.Element(body)));
        Finding found = Assert.Single(findings, f => f.Code == code);
        Assert.Equal((Severity.Warning, found.Message), (found.Severity, member.NotAsDrawn));
    }

    [Fact]
    public void A_curved_and_tapered_member_keeps_its_smaller_section()
    {
        foreach ((string first, string last) in new[] { ("400.", "200."), ("200.", "400.") })
        {
            PhysicalMember member = Ifc.One(Ifc.File(Ifc.Element($"""
                #30=IFCREVOLVEDAREASOLIDTAPERED(#31,$,#33,1.5707963267948966,#32);
                #31=IFCRECTANGLEPROFILEDEF(.AREA.,$,$,100.,{first});
                #32=IFCRECTANGLEPROFILEDEF(.AREA.,$,#35,100.,{last});
                #33=IFCAXIS1PLACEMENT(#34,#8);
                #34=IFCCARTESIANPOINT((4000.,0.,0.));
                #35=IFCAXIS2PLACEMENT2D(#36,$);
                #36=IFCCARTESIANPOINT((0.,100.));
                """))).Member;
            Assert.Equal(new RectangleShape(0.2, 0.1), member.Shape);
            Ifc.Near(Vec3.Zero, member.Start);
            Ifc.Near(new(4, 0.1, 4), member.End);
            Assert.NotNull(member.NotAsDrawn);
        }
    }
}
