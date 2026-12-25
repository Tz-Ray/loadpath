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
}
