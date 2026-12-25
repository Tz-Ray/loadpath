using System.Text;
using Loadpath.Model;

namespace Loadpath.Ifc.Tests;

/// <summary>
/// Members of which only the envelope can be given. The lattice has two chords of 40 x 40 mm, 4 m long and 360 mm apart, with
/// five posts of 20 x 20 mm between them: 0.0128 + 0.00072 = 0.01352 m3, or 33.8 cm2 times its length.
/// </summary>
public class OpenworkTests
{
    private const double Area = 0.01352 / 4;

    private sealed record Box(double X, double Y, double Z, double Length, double Width, double Height);

    private static readonly Box Top = new(0, -0.02, 0.4, 4, 0.04, 0.04);

    private static readonly Box[] Lattice =
    [
        Top, new(0, -0.02, 0, 4, 0.04, 0.04),
        .. Enumerable.Range(0, 5).Select(i => new Box(0.5 + 0.7 * i, -0.01, 0.04, 0.02, 0.02, 0.36)),
    ];

    /// <summary>All boxes in one IfcPolygonalFaceSet. Each face may be turned round or left out.</summary>
    private static string Faces(IReadOnlyList<Box> boxes, Func<int, bool> turned, int missing = -1)
    {
        int[][] sides = [[1, 4, 3, 2], [5, 6, 7, 8], [1, 2, 6, 5], [2, 3, 7, 6], [3, 4, 8, 7], [4, 1, 5, 8]];
        List<Vec3> points = [];
        var faces = new StringBuilder();
        List<string> numbers = [];
        foreach (Box b in boxes)
        {
            foreach (int[] side in sides)
            {
                int number = numbers.Count + 100;
                numbers.Add($"#{number}");
                IEnumerable<int> corners = side.Select(corner => corner + points.Count);
                corners = turned(number) ? corners.Reverse() : corners;
                faces.Append($"#{number}=IFCINDEXEDPOLYGONALFACE(({string.Join(',', corners)}));");
            }

            foreach (double z in new[] { b.Z, b.Z + b.Height })
            {
                points.AddRange([new(b.X, b.Y, z), new(b.X + b.Length, b.Y, z)]);
                points.AddRange([new(b.X + b.Length, b.Y + b.Width, z), new(b.X, b.Y + b.Width, z)]);
            }
        }

        numbers.Remove($"#{missing}");
        return $"#30=IFCPOLYGONALFACESET(#40,$,({string.Join(',', numbers)}),$);"
            + $"#40=IFCCARTESIANPOINTLIST3D(({string.Join(',', points.Select(Ifc.Triple))}));{faces}";
    }

    private static (PhysicalMember Member, Finding Finding) Read(string body, string items = "#30")
    {
        string element = Ifc.Element(body, "IFCBEAM").Replace("(#30));", $"({items}));", StringComparison.Ordinal);
        (PhysicalMember member, IReadOnlyList<Finding> findings) = Ifc.One(Ifc.File(element, Ifc.Metres));
        return (member, Assert.Single(findings, f => f.Code == "envelope-only"));
    }

    private static void IsTheLattice(PhysicalMember member)
    {
        Assert.Equal(Area, member.OpenworkArea!.Value, 1e-9);
        var envelope = Assert.IsType<OutlineShape>(member.Shape);
        Assert.Equal((-0.22, 0.22), (envelope.Points.Min(p => p.Z), envelope.Points.Max(p => p.Z)));
        Ifc.Near(new(0, 0, 0.22), member.Start);
        Ifc.Near(new(4, 0, 0.22), member.End);
    }

    [Fact]
    public void A_lattice_of_solids_has_the_material_of_all_its_bars()
    {
        IEnumerable<string> bars = Lattice.Select((b, i) => $"""
            #{100 + i}=IFCEXTRUDEDAREASOLID(#{200 + i},#{300 + i},#6,{Ifc.Number(b.Height)});
            #{200 + i}=IFCRECTANGLEPROFILEDEF(.AREA.,$,$,{Ifc.Number(b.Length)},{Ifc.Number(b.Width)});
            #{300 + i}=IFCAXIS2PLACEMENT3D(#{400 + i},$,$);
            #{400 + i}=IFCCARTESIANPOINT({Ifc.Triple(new(b.X + b.Length / 2, b.Y + b.Width / 2, b.Z))});
            """);

        (PhysicalMember member, Finding finding) =
            Read(string.Concat(bars), string.Join(',', Enumerable.Range(100, Lattice.Length).Select(i => $"#{i}")));

        IsTheLattice(member);
        Assert.Contains("33.8 cm2", finding.Message);
    }

    [Fact]
    public void Faces_may_look_in_any_direction()
    {
        IsTheLattice(Read(Faces(Lattice, turned: _ => false)).Member);
        IsTheLattice(Read(Faces(Lattice, turned: _ => true)).Member);
        IsTheLattice(Read(Faces(Lattice, turned: number => number * 7 % 5 < 2)).Member);
    }

    [Fact]
    public void Bars_may_meet_end_to_end_or_along_an_edge()
    {
        // The top chord in two halves, whose ends lie on each other; and with a bar of 20 x 20 beside it that shares an edge.
        Box[] halves = [Top with { Length = 1.5 }, Top with { X = 1.5, Length = 2.5 }, .. Lattice[1..]];
        IsTheLattice(Read(Faces(halves, turned: number => number % 3 == 0)).Member);

        Box[] touching = [.. Lattice, new(0, 0.02, 0.38, 4, 0.02, 0.02)];
        Assert.Equal(Area + 0.0004, Read(Faces(touching, turned: number => number % 3 == 0)).Member.OpenworkArea!.Value, 1e-9);
    }

    [Theory]
    [InlineData(100)]
    [InlineData(102)]
    [InlineData(141)]
    public void A_missing_face_makes_the_material_unknown(int missing)
    {
        (PhysicalMember member, Finding finding) = Read(Faces(Lattice, turned: _ => false, missing));

        Assert.Equal(0, member.OpenworkArea);
        Assert.Contains("cannot be told", finding.Message);
    }

    [Fact]
    public void Parts_that_hold_more_than_the_envelope_overlap_so_the_material_is_unknown()
    {
        Box[] stack = [.. Enumerable.Range(0, 3).Select(i => new Box(0.01 * i, 0, 0.01 * i, 2, 0.1, 0.1))];

        Assert.Equal(0, Read(Faces(stack, turned: _ => false)).Member.OpenworkArea);
    }

    [Fact]
    public void A_real_section_has_no_openwork_area() =>
        Assert.Null(Ifc.One(Ifc.File(Ifc.Element(Faces([Top], turned: _ => true)), Ifc.Metres)).Member.OpenworkArea);

    [Fact]
    public void A_solid_profile_in_the_material_does_not_fill_a_lattice()
    {
        const string Material = """
            #60=IFCMATERIALPROFILE($,$,$,#64,$,$);
            #61=IFCMATERIALPROFILESET($,$,(#60),$);
            #63=IFCRELASSOCIATESMATERIAL('R',$,$,$,(#20),#61);
            #64=IFCRECTANGLEPROFILEDEF(.AREA.,'solid',$,0.04,0.44);
            """;

        IsTheLattice(Read(Faces(Lattice, turned: _ => false) + Material).Member);
    }

    /// <summary>What is missing from that profile is then measured, as it is for cuts.</summary>
    [Theory]
    [InlineData(0.1, true)]
    [InlineData(0.12, false)]
    public void A_profile_in_the_material_with_as_much_steel_takes_over(double notch, bool small)
    {
        // A bar of 100 x 100, 4 m long, from which one corner of 20 x 20 is missing at the end: 1 % less than a full bar.
        Box[] notched =
        [
            new(0, 0, 0, 4 - notch, 0.1, 0.1), new(4 - notch, 0, 0, notch, 0.1, 0.08), new(4 - notch, 0, 0.08, notch, 0.08, 0.02),
        ];
        string body = Faces(notched, turned: _ => false);
        const string Material = """
            #60=IFCMATERIALPROFILE($,$,$,#64,$,$);
            #61=IFCMATERIALPROFILESET($,$,(#60),$);
            #63=IFCRELASSOCIATESMATERIAL('R',$,$,$,(#20),#61);
            #64=IFCRECTANGLEPROFILEDEF(.AREA.,'solid',$,0.1,0.1);
            """;

        Assert.Equal(0.01 - 0.0004 * notch / 4, Read(body).Member.OpenworkArea!.Value, 1e-9);
        PhysicalMember member = Ifc.One(Ifc.File(Ifc.Element(body + Material, "IFCBEAM"), Ifc.Metres)).Member;
        Assert.Equal((new RectangleShape(0.1, 0.1), null), (member.Shape, member.OpenworkArea));
        Assert.Equal(small, member.NotAsDrawn is null);
    }
}
