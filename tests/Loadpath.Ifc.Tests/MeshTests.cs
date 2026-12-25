using System.Text;
using Loadpath.Model;

namespace Loadpath.Ifc.Tests;

/// <summary>Bodies given by their faces only.</summary>
public class MeshTests
{
    /// <summary>
    /// A prism as an IfcPolygonalFaceSet in metres. The outline is given counter-clockwise in x and y; the top is the plane
    /// z = length + slope * y.
    /// </summary>
    private static string Prism((double X, double Y)[] outline, double length, double slope = 0)
    {
        int n = outline.Length;
        IEnumerable<Vec3> points =
            outline.Select(p => new Vec3(p.X, p.Y, 0)).Concat(outline.Select(p => new Vec3(p.X, p.Y, length + slope * p.Y)));
        var faces = new List<string>
        {
            string.Join(',', Enumerable.Range(1, n).Reverse()),
            string.Join(',', Enumerable.Range(n + 1, n)),
        };
        faces.AddRange(Enumerable.Range(0, n).Select(i => $"{i + 1},{(i + 1) % n + 1},{(i + 1) % n + n + 1},{i + n + 1}"));
        var data = new StringBuilder("#30=IFCPOLYGONALFACESET(#40,.T.,(");
        data.AppendJoin(',', faces.Select((_, i) => $"#{100 + i}")).Append("),$);");
        data.Append("#40=IFCCARTESIANPOINTLIST3D((").AppendJoin(',', points.Select(Ifc.Triple)).Append("));");
        for (int i = 0; i < faces.Count; i++)
        {
            data.Append($"#{100 + i}=IFCINDEXEDPOLYGONALFACE(({faces[i]}));");
        }

        return data.ToString();
    }

    private static (PhysicalMember Member, IReadOnlyList<Finding> Findings) Read(string body) =>
        Ifc.One(Ifc.File(Ifc.Element(body), Ifc.Metres));

    [Fact]
    public void A_rectangular_prism_is_found_again()
    {
        (PhysicalMember member, IReadOnlyList<Finding> findings) = Read(Prism([(1, 2), (1.1, 2), (1.1, 2.3), (1, 2.3)], 4));

        Assert.Equal(new RectangleShape(0.3, 0.1), member.Shape);
        Ifc.Near(new(1.05, 2.15, 0), member.Start);
        Ifc.Near(new(1.05, 2.15, 4), member.End);
        Assert.Contains(findings, f => f.Code == "section-from-mesh");
        Assert.DoesNotContain(findings, f => f.Code == "envelope-only");
    }

    [Fact]
    public void The_longer_side_is_the_depth_but_an_I_shape_knows_better()
    {
        PhysicalMember flat = Read(Prism([(0, 0), (0.3, 0), (0.3, 0.1), (0, 0.1)], 4)).Member;
        Assert.Equal(new RectangleShape(0.3, 0.1), flat.Shape);
        Ifc.Near(new(1, 0, 0), new(Math.Abs(flat.Up.X), flat.Up.Y, flat.Up.Z));

        // A column section 200 deep with flanges 300 wide.
        (double, double)[] wide =
        [
            (0, 0), (0.3, 0), (0.3, 0.02), (0.155, 0.02), (0.155, 0.18), (0.3, 0.18),
            (0.3, 0.2), (0, 0.2), (0, 0.18), (0.145, 0.18), (0.145, 0.02), (0, 0.02),
        ];
        PhysicalMember column = Read(Prism(wide, 4)).Member;
        Assert.Equal(new IShape(0.2, 0.3, 0.01, 0.02), column.Shape);
        Assert.Equal(1, Math.Abs(column.Up.Normalized().Y), 9);
    }

    [Fact]
    public void A_mitred_prism_ends_on_its_centre_line()
    {
        // At y = 0.15 the sloping top is 0.15 above the length at y = 0.
        (PhysicalMember member, _) = Read(Prism([(0, 0), (0.1, 0), (0.1, 0.3), (0, 0.3)], 4, slope: 1));

        Assert.Equal(new RectangleShape(0.3, 0.1), member.Shape);
        Ifc.Near(new(0.05, 0.15, 4.15), member.End);
    }

    [Fact]
    public void An_I_shape_is_recognised()
    {
        // 300 x 150, web 10, flanges 20, no fillets, standing on (0, 0).
        (double, double)[] outline =
        [
            (0, 0), (0.15, 0), (0.15, 0.02), (0.08, 0.02), (0.08, 0.28), (0.15, 0.28),
            (0.15, 0.3), (0, 0.3), (0, 0.28), (0.07, 0.28), (0.07, 0.02), (0, 0.02),
        ];

        (PhysicalMember member, _) = Read(Prism(outline, 4));

        Assert.Equal(new IShape(0.3, 0.15, 0.01, 0.02), member.Shape);
        Ifc.Near(new(0.075, 0.15, 0), member.Start);
        Ifc.Near(new(0, 1, 0), member.Up);
    }

    [Fact]
    public void A_Brep_with_a_hole_in_its_ends_is_a_tube()
    {
        // Outside 200 x 100, inside 180 x 80: the ends are faces with two loops.
        var data = new StringBuilder();
        Vec3[] corners = [new(0, 0, 0), new(0.1, 0, 0), new(0.1, 0.2, 0), new(0, 0.2, 0)];
        Vec3[] inner = [new(0.01, 0.01, 0), new(0.09, 0.01, 0), new(0.09, 0.19, 0), new(0.01, 0.19, 0)];
        Vec3 up = new(0, 0, 5);
        Vec3[] points = [.. corners, .. inner, .. corners.Select(p => p + up), .. inner.Select(p => p + up)];
        for (int i = 0; i < points.Length; i++)
        {
            data.Append($"#{100 + i}=IFCCARTESIANPOINT({Ifc.Triple(points[i])});");
        }

        int[][][] faces =
        [
            [[3, 2, 1, 0], [4, 5, 6, 7]], [[8, 9, 10, 11], [15, 14, 13, 12]],
            .. Enumerable.Range(0, 4).Select(i => new[] { new[] { i, (i + 1) % 4, 8 + (i + 1) % 4, 8 + i } }),
            .. Enumerable.Range(0, 4).Select(i => new[] { new[] { 4 + i, 12 + i, 12 + (i + 1) % 4, 4 + (i + 1) % 4 } }),
        ];
        int next = 200;
        List<string> faceIds = [];
        foreach (int[][] face in faces)
        {
            List<string> bounds = [];
            foreach (int[] loop in face)
            {
                data.Append($"#{next}=IFCPOLYLOOP(({string.Join(',', loop.Select(i => $"#{100 + i}"))}));");
                data.Append($"#{next + 1}=IFCFACE{(bounds.Count == 0 ? "OUTER" : "")}BOUND(#{next},.T.);");
                bounds.Add($"#{next + 1}");
                next += 2;
            }

            data.Append($"#{next}=IFCFACE(({string.Join(',', bounds)}));");
            faceIds.Add($"#{next++}");
        }

        data.Append($"#30=IFCFACETEDBREP(#31);#31=IFCCLOSEDSHELL(({string.Join(',', faceIds)}));");

        (PhysicalMember member, _) = Read(data.ToString());

        Assert.Equal(new BoxShape(0.2, 0.1, 0.01), member.Shape);
        Ifc.Near(new(0.05, 0.1, 5), member.End);

        string withVoids = data.ToString().Replace("BREP(#31)", "BREPWITHVOIDS(#31,(#31))", StringComparison.Ordinal);
        Assert.Contains(Read(withVoids).Findings, f => f.Code == "cavities-ignored");
    }

    /// <summary>A round bar of 100 mm, 3 m long, whose wall has a seam.</summary>
    private const string Cylinder = """
        #30=IFCADVANCEDBREP(#31);
        #31=IFCCLOSEDSHELL((#32,#33,#34));
        #32=IFCADVANCEDFACE((#35),#38,.T.);
        #33=IFCADVANCEDFACE((#36),#39,.T.);
        #34=IFCADVANCEDFACE((#37),#80,.T.);
        #35=IFCFACEOUTERBOUND(#41,.F.);
        #36=IFCFACEOUTERBOUND(#42,.T.);
        #37=IFCFACEOUTERBOUND(#43,.T.);
        #38=IFCPLANE(#9);
        #39=IFCPLANE(#70);
        #41=IFCEDGELOOP((#44));
        #42=IFCEDGELOOP((#45));
        #43=IFCEDGELOOP((#44,#46,#47,#48));
        #44=IFCORIENTEDEDGE(*,*,#51,.T.);
        #45=IFCORIENTEDEDGE(*,*,#52,.T.);
        #46=IFCORIENTEDEDGE(*,*,#53,.T.);
        #47=IFCORIENTEDEDGE(*,*,#52,.F.);
        #48=IFCORIENTEDEDGE(*,*,#53,.F.);
        #51=IFCEDGECURVE(#61,#61,#63,.T.);
        #52=IFCEDGECURVE(#62,#62,#64,.T.);
        #53=IFCEDGECURVE(#61,#62,#65,.T.);
        #61=IFCVERTEXPOINT(#66);
        #62=IFCVERTEXPOINT(#67);
        #63=IFCCIRCLE(#9,0.05);
        #64=IFCCIRCLE(#70,0.05);
        #65=IFCLINE(#66,#68);
        #66=IFCCARTESIANPOINT((0.05,0.,0.));
        #67=IFCCARTESIANPOINT((0.05,0.,3.));
        #68=IFCVECTOR(#6,1.);
        #69=IFCCARTESIANPOINT((0.,0.,3.));
        #70=IFCAXIS2PLACEMENT3D(#69,$,$);
        #80=IFCCYLINDRICALSURFACE(#9,0.05);
        """;

    [Fact]
    public void A_cylinder_with_true_circles_as_edges_is_a_round_bar()
    {
        (PhysicalMember member, _) = Read(Cylinder);

        Assert.Equal(new RoundShape(0.1), member.Shape);
        Ifc.Near(new(0, 0, 3), member.End, 1e-6);
        Assert.Null(member.NotAsDrawn);
    }

    [Theory]
    [InlineData("#66,#67", true)]
    [InlineData("#66,#69,#67", false)]
    public void An_edge_with_a_bend_is_not_taken_as_straight_in_silence(string points, bool straight)
    {
        string body = Cylinder.Replace("IFCLINE(#66,#68)", $"IFCPOLYLINE(({points}))", StringComparison.Ordinal);
        Assert.Equal(straight, Read(body).Member.NotAsDrawn is null);
    }

    /// <summary>
    /// A flat bar of 100 x 10 mm with a round hole through it, whose wall is a cylinder. Most programs give the wall a seam,
    /// some give it two loops.
    /// </summary>
    [Theory]
    [InlineData(22, "IFCCYLINDRICALSURFACE(#60,{0})", true)]
    [InlineData(30, "IFCCYLINDRICALSURFACE(#60,{0})", false)] // 30 % of the section
    [InlineData(22, "IFCSURFACEOFLINEAREXTRUSION(#59,$,#8,10.)", true)]
    [InlineData(30, "IFCSURFACEOFLINEAREXTRUSION(#59,$,#8,10.)", false)]
    [InlineData(22, "IFCSPHERICALSURFACE(#60,{0})", false)] // nobody can tell what this is
    public void A_round_hole_is_measured(double size, string surface, bool small)
    {
        string radius = Ifc.Number(size / 2);
        foreach (string wall in new[] { "#51", "#52,#53" })
        {
            string data = $"""
                #30=IFCADVANCEDBREP(#31);
                #31=IFCCLOSEDSHELL((#32,#33,#34,#35,#36,#37,#38));
                #32=IFCFACE((#42));#42=IFCFACEOUTERBOUND(#72,.T.);#72=IFCPOLYLOOP((#80,#83,#82,#81));
                #33=IFCFACE((#43));#43=IFCFACEOUTERBOUND(#73,.T.);#73=IFCPOLYLOOP((#84,#85,#86,#87));
                #34=IFCFACE((#44));#44=IFCFACEOUTERBOUND(#74,.T.);#74=IFCPOLYLOOP((#81,#82,#86,#85));
                #35=IFCFACE((#45));#45=IFCFACEOUTERBOUND(#75,.T.);#75=IFCPOLYLOOP((#83,#80,#84,#87));
                #36=IFCFACE((#46,#52));#46=IFCFACEOUTERBOUND(#76,.T.);#76=IFCPOLYLOOP((#80,#81,#85,#84));
                #37=IFCFACE((#47,#53));#47=IFCFACEOUTERBOUND(#77,.T.);#77=IFCPOLYLOOP((#82,#83,#87,#86));
                #38=IFCADVANCEDFACE(({wall}),#50,.F.);
                #50={string.Format(null, surface, radius)};
                #51=IFCFACEOUTERBOUND(#54,.T.);#54=IFCEDGELOOP((#61,#62,#63,#64));
                #52=IFCFACEBOUND(#55,.T.);#55=IFCEDGELOOP((#61));
                #53=IFCFACEBOUND(#56,.T.);#56=IFCEDGELOOP((#63));
                #59=IFCARBITRARYOPENPROFILEDEF(.CURVE.,$,#68);
                #60=IFCAXIS2PLACEMENT3D(#90,#8,#7);
                #61=IFCORIENTEDEDGE(*,*,#65,.T.);
                #62=IFCORIENTEDEDGE(*,*,#66,.T.);
                #63=IFCORIENTEDEDGE(*,*,#67,.F.);
                #64=IFCORIENTEDEDGE(*,*,#66,.F.);
                #65=IFCEDGECURVE(#91,#91,#68,.T.);
                #66=IFCEDGECURVE(#91,#92,#70,.T.);
                #67=IFCEDGECURVE(#92,#92,#69,.T.);
                #68=IFCCIRCLE(#60,{radius});
                #69=IFCCIRCLE(#71,{radius});
                #70=IFCLINE(#93,#95);
                #71=IFCAXIS2PLACEMENT3D(#96,#8,#7);
                #80=IFCCARTESIANPOINT((-50.,-5.,0.));
                #81=IFCCARTESIANPOINT((50.,-5.,0.));
                #82=IFCCARTESIANPOINT((50.,5.,0.));
                #83=IFCCARTESIANPOINT((-50.,5.,0.));
                #84=IFCCARTESIANPOINT((-50.,-5.,1000.));
                #85=IFCCARTESIANPOINT((50.,-5.,1000.));
                #86=IFCCARTESIANPOINT((50.,5.,1000.));
                #87=IFCCARTESIANPOINT((-50.,5.,1000.));
                #90=IFCCARTESIANPOINT((0.,-5.,500.));
                #91=IFCVERTEXPOINT(#93);
                #92=IFCVERTEXPOINT(#94);
                #93=IFCCARTESIANPOINT(({radius},-5.,500.));
                #94=IFCCARTESIANPOINT(({radius},5.,500.));
                #95=IFCVECTOR(#8,1.);
                #96=IFCCARTESIANPOINT((0.,5.,500.));
                """;
            PhysicalMember member = Ifc.One(Ifc.File(Ifc.Element(data))).Member;
            Assert.Equal(new RectangleShape(0.1, 0.01), member.Shape);
            Assert.Equal(1, (member.End - member.Start).Length, 1e-9);
            Assert.Equal(small, member.NotAsDrawn is null);
        }
    }

    [Fact]
    public void Of_a_body_that_is_no_prism_only_the_envelope_is_given()
    {
        // Two blocks of 0.1 x 0.1, one on the left for the lower half and one on the right for the upper half.
        const string Data = """
            #30=IFCEXTRUDEDAREASOLID(#31,#32,#6,2.);
            #31=IFCRECTANGLEPROFILEDEF(.AREA.,$,$,0.1,0.1);
            #32=IFCAXIS2PLACEMENT3D(#33,$,$);
            #33=IFCCARTESIANPOINT((-0.05,0.,0.));
            #40=IFCEXTRUDEDAREASOLID(#31,#42,#6,2.);
            #42=IFCAXIS2PLACEMENT3D(#43,$,$);
            #43=IFCCARTESIANPOINT((0.05,0.,2.));
            """;
        string file = Ifc.File(Ifc.Element(Data).Replace("(#30));", "(#30,#40));", StringComparison.Ordinal), Ifc.Metres);

        (PhysicalMember member, IReadOnlyList<Finding> findings) = Ifc.One(file);

        var outline = Assert.IsType<OutlineShape>(member.Shape);
        Assert.Equal((-0.05, 0.05), (outline.Points.Min(p => p.Y), outline.Points.Max(p => p.Y)));
        Assert.Equal((-0.1, 0.1), (outline.Points.Min(p => p.Z), outline.Points.Max(p => p.Z)));
        Assert.Equal(1, Math.Abs(member.Up.Normalized().X), 9);
        Assert.Equal(0.01, member.OpenworkArea!.Value, 1e-9);
        Ifc.Near(new(0, 0, 4), member.End);
        Assert.Contains(findings, f => f.Code == "several-solids");
        Assert.Contains(findings, f => f.Code == "envelope-only" && f.Message.Contains("50 %", StringComparison.Ordinal));
    }

    /// <summary>One side is drawn as two faces, so two short edges run along each long one of its neighbours.</summary>
    [Theory]
    [InlineData("#107", true)]
    [InlineData("#106", false)]
    public void Edges_may_be_divided_on_one_side_only(string last, bool closed)
    {
        string body = $"""
            #30=IFCPOLYGONALFACESET(#40,.T.,(#101,#102,#103,#104,#105,#106,{last}),$);
            #40=IFCCARTESIANPOINTLIST3D(((0.,0.,0.),(0.1,0.,0.),(0.1,0.3,0.),(0.,0.3,0.),(0.,0.,4.),(0.1,0.,4.),(0.1,0.3,4.),(0.,0.3,4.),(0.,0.,1.),(0.1,0.,1.)));
            #101=IFCINDEXEDPOLYGONALFACE((4,3,2,1));
            #102=IFCINDEXEDPOLYGONALFACE((5,6,7,8));
            #103=IFCINDEXEDPOLYGONALFACE((2,3,7,6));
            #104=IFCINDEXEDPOLYGONALFACE((3,4,8,7));
            #105=IFCINDEXEDPOLYGONALFACE((4,1,5,8));
            #106=IFCINDEXEDPOLYGONALFACE((1,2,10,9));
            #107=IFCINDEXEDPOLYGONALFACE((9,10,6,5));
            """;
        PhysicalMember member = Read(body).Member;
        Assert.Equal(new RectangleShape(0.3, 0.1), member.Shape);
        Assert.Equal(closed, member.NotAsDrawn is null);
    }

    [Fact]
    public void Faces_that_enclose_nothing_are_an_error()
    {
        string body =
            "#30=IFCTRIANGULATEDFACESET(#40,$,.F.,((1,2,3)),$);#40=IFCCARTESIANPOINTLIST3D(((0.,0.,0.),(1.,0.,0.),(0.,1.,0.)));";

        Assert.Equal("mesh-flat", Ifc.Failure(Ifc.File(Ifc.Element(body), Ifc.Metres)).Code);
    }

    [Fact]
    public void A_point_that_is_not_in_the_list_is_an_error()
    {
        string body =
            "#30=IFCTRIANGULATEDFACESET(#40,$,.F.,((1,2,9)),$);#40=IFCCARTESIANPOINTLIST3D(((0.,0.,0.),(1.,0.,0.),(0.,1.,0.)));";

        Assert.Equal("missing-part", Ifc.Failure(Ifc.File(Ifc.Element(body), Ifc.Metres)).Code);
    }
}
