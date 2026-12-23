using Loadpath.Model;

namespace Loadpath.Ifc.Tests;

/// <summary>Units, placements, roles, storeys, materials and the reference axis.</summary>
public class MemberTests
{
    private const string Bar = "IFCRECTANGLEPROFILEDEF(.AREA.,'R',$,1.,2.)";

    [Theory]
    [InlineData(Ifc.Metres, 1)]
    [InlineData(Ifc.Millimetres, 0.001)]
    [InlineData(Ifc.Feet, 0.3048)]
    public void Lengths_are_converted_to_metres(string unit, double metres)
    {
        string data = Ifc.Element("""
            #30=IFCEXTRUDEDAREASOLID(#31,#32,#6,12.);
            #31=IFCRECTANGLEPROFILEDEF(.AREA.,'R',$,1.,2.);
            #32=IFCAXIS2PLACEMENT3D(#33,$,$);
            #33=IFCCARTESIANPOINT((3.,4.,5.));
            #40=IFCLOCALPLACEMENT($,#41);
            #41=IFCAXIS2PLACEMENT3D(#33,$,$);
            """, placement: "#40");

        (PhysicalMember member, _) = Ifc.One(Ifc.File(data, unit));

        Ifc.Near(metres * new Vec3(6, 8, 10), member.Start);
        Ifc.Near(metres * new Vec3(6, 8, 22), member.End);
        Assert.Equal(new RectangleShape(Math.Round(2 * metres, 9), Math.Round(metres, 9)), member.Shape);
    }

    [Theory]
    [InlineData(Ifc.Radians, "0.523598775598299")]
    [InlineData(Ifc.Degrees, "30.")]
    public void Angles_follow_the_unit_of_the_project(string unit, string angle)
    {
        string data = Ifc.Element($"""
            #30=IFCREVOLVEDAREASOLID(#31,$,#32,{angle});
            #31=IFCRECTANGLEPROFILEDEF(.AREA.,'R',$,100.,200.);
            #32=IFCAXIS1PLACEMENT(#33,#8);
            #33=IFCCARTESIANPOINT((4000.,0.,0.));
            """);

        Ifc.Near(new(4 - 4 * Math.Cos(Math.PI / 6), 0, 2), Ifc.One(Ifc.File(data, angle: unit)).Member.End);
    }

    [Fact]
    public void A_project_without_units_is_read_in_metres_with_a_warning()
    {
        string file = Ifc.File(Ifc.Extruded(Bar, 3), length: "IFCSIUNIT(*,.MASSUNIT.,.KILO.,.GRAM.)");

        (PhysicalMember member, IReadOnlyList<Finding> findings) = Ifc.One(file);

        Ifc.Near(new(0, 0, 3), member.End);
        Assert.Equal(Severity.Warning, Assert.Single(findings, f => f.Code == "unit-missing").Severity);
    }

    [Fact]
    public void Lengths_that_no_building_has_are_pointed_out() =>
        Assert.Contains(Ifc.One(Ifc.File(Ifc.Extruded(Bar), Ifc.Metres)).Findings, f => f.Code == "size-implausible");

    [Fact]
    public void Placements_nest_and_turn()
    {
        // The outer one stands at (10, 0, 0) with x along Y; the inner one at (5, 0, 0) of that has z along its x.
        string data = Ifc.Element($"""
            #30=IFCEXTRUDEDAREASOLID(#31,$,#6,2.);
            #31={Bar};
            #40=IFCLOCALPLACEMENT(#41,#42);
            #41=IFCLOCALPLACEMENT($,#43);
            #42=IFCAXIS2PLACEMENT3D(#45,#7,#8);
            #43=IFCAXIS2PLACEMENT3D(#46,#6,#8);
            #45=IFCCARTESIANPOINT((5.,0.,0.));
            #46=IFCCARTESIANPOINT((10.,0.,0.));
            """, "IFCBEAM", placement: "#40");

        (PhysicalMember member, _) = Ifc.One(Ifc.File(data, Ifc.Metres));

        // Local y is z cross x: inner x cross y = z, which stays up.
        Ifc.Near(new(10, 5, 0), member.Start);
        Ifc.Near(new(10, 7, 0), member.End);
        Ifc.Near(new(0, 0, 1), member.Up);
    }

    [Theory]
    [InlineData("#40=IFCLOCALPLACEMENT(#41,#9);#41=IFCLOCALPLACEMENT(#40,#9);", "circular")]
    [InlineData("#40=IFCLOCALPLACEMENT(#99,#9);", "missing-part")]
    [InlineData("#40=IFCGRIDPLACEMENT(#9,$);", "placement-unsupported")]
    [InlineData(
        "#40=IFCLOCALPLACEMENT($,#41);#41=IFCAXIS2PLACEMENT3D(#5,#42,$);#42=IFCDIRECTION((0.,0.,0.));", "impossible-direction")]
    public void A_placement_that_leads_nowhere_leaves_the_member_out(string placement, string code)
    {
        string data = Ifc.Element($"#30=IFCEXTRUDEDAREASOLID(#31,$,#6,2.);#31={Bar};{placement}", placement: "#40");

        Finding finding = Ifc.Failure(Ifc.File(data));

        Assert.Equal((code, "E"), (finding.Code, finding.Subject));
    }

    [Theory]
    [InlineData("IFCBEAM", "$", "(1.,0.,0.)", MemberRole.Beam, null)]
    [InlineData("IFCBEAM", "$", "(1.,0.,3.)", MemberRole.Beam, null)]
    [InlineData("IFCBEAM", "$", "(0.,0.,1.)", MemberRole.Column, "role-corrected")]
    [InlineData("IFCCOLUMN", "$", "(1.,0.,3.)", MemberRole.Column, null)]
    [InlineData("IFCCOLUMNSTANDARDCASE", "$", "(1.,1.,0.)", MemberRole.Beam, "role-corrected")]
    [InlineData("IFCMEMBER", ".BRACE.", "(1.,0.,0.)", MemberRole.Brace, null)]
    [InlineData("IFCMEMBER", ".POST.", "(0.,0.,1.)", MemberRole.Column, null)]
    [InlineData("IFCMEMBER", ".PURLIN.", "(0.,1.,0.1)", MemberRole.Beam, null)]
    [InlineData("IFCMEMBER", ".NOTDEFINED.", "(0.,1.,1.)", MemberRole.Brace, "role-from-geometry")]
    [InlineData("IFCMEMBER", "$", "(0.,1.,0.1)", MemberRole.Beam, "role-from-geometry")]
    [InlineData("IFCMEMBER", "$", "(0.,0.1,1.)", MemberRole.Column, "role-from-geometry")]
    public void The_role_comes_from_the_class_unless_the_direction_contradicts_it(
        string type, string predefined, string direction, MemberRole role, string? code)
    {
        string data = Ifc.Element($"""
            #30=IFCEXTRUDEDAREASOLID(#31,$,#6,3.);
            #31={Bar};
            #40=IFCLOCALPLACEMENT($,#41);
            #41=IFCAXIS2PLACEMENT3D(#5,#42,$);
            #42=IFCDIRECTION({direction});
            """, type, predefined, "#40");

        (PhysicalMember member, IReadOnlyList<Finding> findings) = Ifc.One(Ifc.File(data, Ifc.Metres));

        Assert.Equal(role, member.Role);
        Assert.Equal(code, findings.SingleOrDefault(f => f.Code.StartsWith("role", StringComparison.Ordinal))?.Code);
    }

    [Fact]
    public void In_IFC2x3_the_type_says_what_a_member_is_for()
    {
        string data = Ifc.Extruded(Bar, 3, "IFCMEMBER").Replace(",#21,$,$);", ",#21,'tag');", StringComparison.Ordinal) + """
            #50=IFCMEMBERTYPE('T',$,'Post',$,$,$,$,$,$,.POST.);
            #51=IFCRELDEFINESBYTYPE('R',$,$,$,(#20),#50);
            """;

        (PhysicalMember member, IReadOnlyList<Finding> findings) = Ifc.One(Ifc.File(data, Ifc.Metres, schema: "IFC2X3"));

        Assert.Equal(MemberRole.Column, member.Role);
        Assert.DoesNotContain(findings, f => f.Code == "role-from-geometry");
    }

    [Fact]
    public void A_part_of_an_assembly_is_in_the_storey_of_the_assembly()
    {
        string data = Ifc.Extruded(Bar, 3) + """
            #50=IFCELEMENTASSEMBLY('A',$,'Frame',$,$,$,$,$,$,$);
            #51=IFCRELAGGREGATES('R1',$,$,$,#50,(#20));
            #52=IFCBUILDINGSTOREY('S',$,'Second \X2\00E9\X0\tage',$,$,$,$,$,$,$);
            #53=IFCRELCONTAINEDINSPATIALSTRUCTURE('R2',$,$,$,(#50),#52);
            """;

        Assert.Equal("Second étage", Ifc.One(Ifc.File(data, Ifc.Metres)).Member.Storey);
    }

    [Fact]
    public void Stair_stringers_are_marked()
    {
        string data = Ifc.Extruded(Bar, 3) + "#50=IFCSTAIR('A',$,$,$,$,$,$,$,$);#51=IFCRELAGGREGATES('R1',$,$,$,#50,(#20));";

        Assert.Contains(Ifc.One(Ifc.File(data, Ifc.Metres)).Findings, f => f.Code == "maybe-not-structural");
    }

    [Theory]
    [InlineData("IFCMATERIAL('S355')", "S355", null)]
    [InlineData("IFCMATERIALLIST((#61,#62))", "Steel", "several-materials")]
    [InlineData("IFCMATERIALLAYERSETUSAGE(#63,.AXIS2.,.POSITIVE.,0.)", "Paint", null)]
    [InlineData("IFCMATERIALCONSTITUENTSET($,$,(#65))", "Steel", null)]
    [InlineData("IFCMATERIALPROFILESET($,$,(#66),$)", "Steel", null)]
    [InlineData("IFCMATERIALPROFILESETUSAGE(#67,5,$)", "Steel", null)]
    public void Materials_come_in_many_forms(string material, string name, string? code)
    {
        string data = Ifc.Extruded(Bar, 3) + $"""
            #60={material};
            #61=IFCMATERIAL('Steel',$,$);
            #62=IFCMATERIAL('Paint',$,$);
            #63=IFCMATERIALLAYERSET((#64),$);
            #64=IFCMATERIALLAYER(#62,1.,$);
            #65=IFCMATERIALCONSTITUENT($,$,#61,$,$);
            #66=IFCMATERIALPROFILE($,$,#61,#31,$,$);
            #67=IFCMATERIALPROFILESET($,$,(#66),$);
            #68=IFCRELASSOCIATESMATERIAL('R',$,$,$,(#20),#60);
            """;

        (PhysicalMember member, IReadOnlyList<Finding> findings) = Ifc.One(Ifc.File(data, Ifc.Metres));

        Assert.Equal(name, member.Material);
        Assert.Equal(code, findings.SingleOrDefault(f => f.Code == "several-materials")?.Code);
    }

    /// <summary>
    /// An angle of 100 x 75 x 8 given only by its axis along z and a cardinal point. Left is towards positive x, and the
    /// centroid is 19.045 mm from the back (at negative x) and 31.545 mm from the bottom.
    /// </summary>
    [Theory]
    [InlineData(1, 19.0449 - 75, 31.5449)]
    [InlineData(2, 19.0449 - 37.5, 31.5449)]
    [InlineData(3, 19.0449, 31.5449)]
    [InlineData(4, 19.0449 - 75, 31.5449 - 50)]
    [InlineData(5, 19.0449 - 37.5, 31.5449 - 50)]
    [InlineData(6, 19.0449, 31.5449 - 50)]
    [InlineData(7, 19.0449 - 75, 31.5449 - 100)]
    [InlineData(8, 19.0449 - 37.5, 31.5449 - 100)]
    [InlineData(9, 19.0449, 31.5449 - 100)]
    [InlineData(10, 0, 0)]
    [InlineData(11, 0, 31.5449)]
    [InlineData(12, 19.0449 - 75, 0)]
    [InlineData(13, 19.0449, 0)]
    [InlineData(14, 0, 31.5449 - 100)]
    public void Without_a_body_the_cardinal_point_places_the_section(int point, double x, double y)
    {
        string data = $"""
            #20=IFCBEAM('E',$,'E',$,$,#10,#21,$,$);
            #21=IFCPRODUCTDEFINITIONSHAPE($,$,(#22));
            #22=IFCSHAPEREPRESENTATION(#12,'Axis','Curve3D',(#23));
            #23=IFCPOLYLINE((#5,#24));
            #24=IFCCARTESIANPOINT((0.,0.,3000.));
            #31=IFCLSHAPEPROFILEDEF(.AREA.,'L',$,100.,75.,8.,0.,$,$);
            #60=IFCMATERIALPROFILE($,$,$,#31,$,$);
            #61=IFCMATERIALPROFILESET($,$,(#60),$);
            #62=IFCMATERIALPROFILESETUSAGE(#61,{point},$);
            #63=IFCRELASSOCIATESMATERIAL('R',$,$,$,(#20),#62);
            """;

        (PhysicalMember member, IReadOnlyList<Finding> findings) = Ifc.One(Ifc.File(data));

        Ifc.Near(new(x / 1000, y / 1000, 0), member.Start, 1e-6);
        Ifc.Near(new(x / 1000, y / 1000, 3), member.End, 1e-6);
        Ifc.Near(new(0, 0, 3), member.AxisEnd);
        Assert.Contains(findings, f => f.Code == "body-from-axis");
    }

    [Fact]
    public void An_axis_that_runs_against_the_body_is_turned_round()
    {
        string data = Ifc.Extruded(Bar, 3).Replace("(#22)", "(#22,#40)", StringComparison.Ordinal) + """
            #40=IFCSHAPEREPRESENTATION(#12,'Axis','Curve3D',(#41));
            #41=IFCTRIMMEDCURVE(#42,(IFCPARAMETERVALUE(3.5)),(#5),.F.,.UNSPECIFIED.);
            #42=IFCLINE(#5,#43);
            #43=IFCVECTOR(#6,1.);
            """;

        (PhysicalMember member, _) = Ifc.One(Ifc.File(data, Ifc.Metres));

        Ifc.Near(Vec3.Zero, member.AxisStart);
        Ifc.Near(new(0, 0, 3.5), member.AxisEnd);
    }

    [Fact]
    public void An_element_without_any_shape_is_an_error() =>
        Assert.Equal("no-body", Ifc.Failure(Ifc.File("#20=IFCBEAM('E',$,'E',$,$,#10,$,$,$);")).Code);

    [Fact]
    public void Elements_with_the_same_or_no_identifier_are_told_apart()
    {
        string data = Ifc.Extruded(Bar, 3) + """
            #40=IFCCOLUMN('E',$,'twin',$,$,#10,#21,$,$);
            #41=IFCCOLUMN($,$,'nameless',$,$,#10,#21,$,$);
            """;

        PhysicalModel model = Ifc.Read(Ifc.File(data, Ifc.Metres));

        Assert.Equal(["E", "E#40", "#41"], model.Members.Select(m => m.Id));
        Assert.Equal(["id-repeated", "id-missing"], model.Findings.Select(f => f.Code).Intersect(["id-repeated", "id-missing"]));
    }

    [Fact]
    public void Connections_to_other_elements_are_counted()
    {
        string data = Ifc.Extruded(Bar, 3) + """
            #40=IFCWALL('W',$,$,$,$,$,$,$,$);
            #41=IFCRELCONNECTSPATHELEMENTS('R',$,$,$,$,#40,#20,$,$,.ATEND.,.ATSTART.);
            """;

        (PhysicalMember member, IReadOnlyList<Finding> findings) = Ifc.One(Ifc.File(data, Ifc.Metres));

        Assert.Empty(member.ConnectedTo);
        Assert.Contains(findings, f => f.Code == "connection-elsewhere");
        Assert.Contains(findings, f => f.Code == "other-elements" && f.Message.Contains("1 walls", StringComparison.Ordinal));
    }

    [Fact]
    public void A_body_that_differs_from_the_profile_in_its_material_is_pointed_out()
    {
        string data = Ifc.Extruded(Bar, 3) + """
            #40=IFCRECTANGLEPROFILEDEF(.AREA.,'other',$,1.,3.);
            #60=IFCMATERIALPROFILE($,$,$,#40,$,$);
            #61=IFCMATERIALPROFILESET($,$,(#60),$);
            #63=IFCRELASSOCIATESMATERIAL('R',$,$,$,(#20),#61);
            """;

        (PhysicalMember member, IReadOnlyList<Finding> findings) = Ifc.One(Ifc.File(data, Ifc.Metres));

        Assert.Equal(new RectangleShape(2, 1), member.Shape);
        Assert.Contains(findings, f => f.Code == "section-mismatch");
    }
}
