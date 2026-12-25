using System.Globalization;
using System.Text.RegularExpressions;
using Loadpath.Model;

namespace Loadpath.Ifc.Tests;

/// <summary>
/// Openings, notches and gaps in bodies that say nothing about them: they are given by their faces or in pieces. The limits are
/// the same as for cuts, and a member that is over them must not come out as if it were whole.
/// </summary>
public class MissingPartsTests
{
    private const string Ipe300 = "IFCISHAPEPROFILEDEF(.AREA.,'IPE300',$,150.,300.,7.1,10.7,15.,$,$)";

    /// <summary>The profile of the material.</summary>
    private static string Stated(string profile) => $"""
        #9060=IFCMATERIALPROFILE($,$,$,#9064,$,$);
        #9061=IFCMATERIALPROFILESET($,$,(#9060),$);
        #9063=IFCRELASSOCIATESMATERIAL('R',$,$,$,(#20),#9061);
        #9064={profile};
        """;

    private static (PhysicalMember Member, IReadOnlyList<Finding> Findings) Read(string body, string type = "IFCBEAM") => Ifc.One(Ifc.File(
        Ifc.Element(body + "#9090=IFCLOCALPLACEMENT($,#9091);#9091=IFCAXIS2PLACEMENT3D(#5,#7,#8);", type,
            placement: type == "IFCBEAM" ? "#9090" : "#10")));

    private static PhysicalMember Beam(params Block[] missing) => Read(Blocks.Body(30, Blocks.Ipe300(), missing)).Member;

    [Fact]
    public void A_whole_beam_lacks_nothing()
    {
        PhysicalMember beam = Beam();
        Assert.Equal(new IShape(0.3, 0.15, 0.0071, 0.0107), beam.Shape);
        Assert.Equal((null, null, 6), (beam.NotAsDrawn, beam.OpenworkArea, Math.Round((beam.End - beam.Start).Length, 9)));
    }

    [Theory]
    [InlineData(20, 40, true)]
    [InlineData(20, 42, false)]
    [InlineData(70, 30, true)] // 23 % of the web's depth
    [InlineData(80, 30, false)] // 27 %
    [InlineData(150, 400, false)]
    public void An_opening_in_the_web_is_found(double depth, double length, bool small)
    {
        foreach (double from in new[] { 500, 3000, 5000 })
        {
            PhysicalMember beam = Beam(new Block(40, depth, from, from + length));
            Assert.Equal(new IShape(0.3, 0.15, 0.0071, 0.0107), beam.Shape);
            Assert.Equal(6, (beam.End - beam.Start).Length, 1e-9);
            Assert.Equal(small, beam.NotAsDrawn is null);
            if (!small)
            {
                Assert.Contains($"holes up to {length} mm long", beam.NotAsDrawn, StringComparison.Ordinal);
            }
        }
    }

    [Theory]
    [InlineData(70, 290, true)]
    [InlineData(70, 310, false)]
    [InlineData(80, 100, false)]
    public void A_notch_at_an_end_is_found(double depth, double length, bool small)
    {
        PhysicalMember start = Beam(new Block(150, 2 * depth, 0, length)), end = Beam(new Block(-150, 2 * depth, 6000 - length, 6000));
        Assert.Equal((small, small), (start.NotAsDrawn is null, end.NotAsDrawn is null));
        Assert.Equal((true, false, false, true), (start.StartCoped, start.EndCoped, end.StartCoped, end.EndCoped));
        Assert.Equal((6, 6), (Math.Round((start.End - start.Start).Length, 9), Math.Round((end.End - end.Start).Length, 9)));
    }

    /// <summary>Both ends may be notched, so that no end shows the whole section.</summary>
    [Fact]
    public void The_whole_section_is_found_between_two_notches()
    {
        Block[] small = [new(150, 100, 0, 200), new(-150, 100, 0, 200), new(150, 100, 5800, 6000), new(-150, 60, 5800, 6000)];
        PhysicalMember beam = Beam(small);
        Assert.Equal((new IShape(0.3, 0.15, 0.0071, 0.0107), false), (beam.Shape, beam.NotAsDrawn is null));
        Assert.Null(Beam([.. small.Select(block => block with { Depth = 60 })]).NotAsDrawn);
    }

    [Fact]
    public void A_missing_flange_counts_for_what_it_takes()
    {
        // One flange is 31 % of the area, half of one 15 %.
        Assert.Null(Beam(new Block(150, 21.4, 3000, 3040, 75, 37.5)).NotAsDrawn);
        Assert.Contains("31 % of the area", Beam(new Block(150, 21.4, 3000, 3040)).NotAsDrawn, StringComparison.Ordinal);
    }

    [Fact]
    public void Faces_that_do_not_close_cannot_be_measured()
    {
        string open = Regex.Replace(Blocks.Body(30, Blocks.Ipe300()), @"SHELL\(\(#\d+,", "SHELL((");
        (PhysicalMember member, IReadOnlyList<Finding> findings) = Read(open);
        Assert.Contains(findings, f => f.Code == "body-open" && f.Severity == Severity.Warning);
        Assert.Contains("do not close", member.NotAsDrawn, StringComparison.Ordinal);
    }

    /// <summary>With a stiffener the body fits into no section, and only the profile in the material says what it is.</summary>
    [Theory]
    [InlineData(20, 40, true)]
    [InlineData(150, 400, false)]
    public void A_profile_in_the_material_does_not_hide_an_opening(double depth, double length, bool small)
    {
        Block[] stiffened = [.. Blocks.Ipe300(), new(0, 278.6, 1000, 1010, 60, 33.55)];
        string body = Blocks.Body(30, stiffened, new Block(40, depth, 3000, 3000 + length));
        Assert.NotNull(Read(body).Member.OpenworkArea);

        PhysicalMember beam = Read(body + Stated(Ipe300)).Member;
        Assert.Equal((new IShape(0.3, 0.15, 0.0071, 0.0107, 0.015), null), (beam.Shape, beam.OpenworkArea));
        Assert.Equal(small, beam.NotAsDrawn is null);
    }

    /// <summary>The depth of the section shrinks from 300 mm. The profile in the material is the one at the start.</summary>
    [Theory]
    [InlineData(299.9, true)]
    [InlineData(260, false)] // the area is still within 5 % of that of the profile
    public void A_profile_in_the_material_does_not_hide_a_taper(double last, bool small)
    {
        PhysicalMember beam = Tapered(last);
        Assert.Equal(small, beam.NotAsDrawn is null);
        Assert.Null(beam.OpenworkArea);
        Assert.Equal(new IShape(0.3, 0.15, 0.0071, 0.0107, 0.015), beam.Shape);

        // Half as deep at the end it holds so much less that the profile is not believed, and a mere envelope is not checked.
        Assert.NotNull(Tapered(150).OpenworkArea);
    }

    private static PhysicalMember Tapered(double last)
    {
        // Every point beyond the middle of the depth moves in.
        string body = Regex.Replace(Blocks.Body(30, Blocks.Ipe300()), @"\((-?[\d.]+),(-?)(150\.0|139\.3),6000\.0\)", match =>
            $"({match.Groups[1].Value},{match.Groups[2].Value}{Ifc.Number(double.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture) - (300 - last) / 2)},6000.0)");
        return Read(body + Stated(Ipe300)).Member;
    }

    /// <summary>Two pieces of one beam, as solids or as faces.</summary>
    [Theory]
    [InlineData(3000, true)]
    [InlineData(3002, false)]
    [InlineData(3600, false)]
    public void A_gap_between_two_pieces_is_found(double from, bool small)
    {
        string solids = $"""
            #30=IFCEXTRUDEDAREASOLID(#32,$,#6,3000.);
            #31=IFCEXTRUDEDAREASOLID(#32,#33,#6,{Ifc.Number(6000 - from)});
            #32={Ipe300};
            #33=IFCAXIS2PLACEMENT3D(#34,$,$);
            #34=IFCCARTESIANPOINT((0.,0.,{Ifc.Number(from)}));
            """;
        string faces = Blocks.Body(30, Blocks.Ipe300(3000)) + Blocks.Body(5000, [.. Blocks.Ipe300().Select(b => b with { From = from })]);
        foreach ((string body, string second) in new[] { (solids, "#31"), (faces, "#5000") })
        {
            string file = Ifc.File(Ifc.Element(body).Replace("(#30));", $"(#30,{second}));", StringComparison.Ordinal));
            (PhysicalMember member, IReadOnlyList<Finding> findings) = Ifc.One(file);
            Assert.Contains(findings, f => f.Code == "several-solids");
            Assert.IsType<IShape>(member.Shape);
            Assert.Equal(6, (member.End - member.Start).Length, 1e-9);
            Assert.Equal(small, member.NotAsDrawn is null);
        }
    }

    /// <summary>A short piece of the same section is part of the member, while a plate beside it is not.</summary>
    [Fact]
    public void A_short_piece_in_line_belongs_to_the_member()
    {
        string With(string second) => Ifc.File(Ifc.Element($"""
            #30=IFCEXTRUDEDAREASOLID(#32,$,#6,5000.);
            #31=IFCEXTRUDEDAREASOLID({second},#33,#6,300.);
            #32={Ipe300};
            #33=IFCAXIS2PLACEMENT3D(#34,$,$);
            #34=IFCCARTESIANPOINT((0.,0.,5700.));
            #35=IFCRECTANGLEPROFILEDEF(.AREA.,$,$,50.,50.);
            """).Replace("(#30));", "(#30,#31));", StringComparison.Ordinal));
        PhysicalMember pieces = Ifc.One(With("#32")).Member, plate = Ifc.One(With("#35")).Member;
        Assert.Equal((6, 5), (Math.Round((pieces.End - pieces.Start).Length, 9), Math.Round((plate.End - plate.Start).Length, 9)));
        Assert.Equal((false, true), (pieces.NotAsDrawn is null, plate.NotAsDrawn is null));
    }
}
