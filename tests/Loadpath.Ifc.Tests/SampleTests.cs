using Loadpath.Model;

namespace Loadpath.Ifc.Tests;

/// <summary>What the reader makes of public models, as far as it was checked against the files or published tables.</summary>
public class SampleTests
{
    private static PhysicalModel Read(string sample)
    {
        using FileStream file = File.OpenRead(Samples.PathOf(sample));
        PhysicalModel model = IfcReader.Read(file, sample);
        Ifc.Accounted(model);
        return model;
    }

    private static double Length(PhysicalMember m) => (m.End - m.Start).Length;

    [Theory]
    [InlineData("Building-Structural-IFC2x3.ifc")]
    [InlineData("Building-Structural-IFC4.ifc")]
    [InlineData("Building-Structural-IFC4x3.ifc")]
    public void The_same_timber_roof_comes_out_of_three_versions_of_the_standard(string sample)
    {
        PhysicalModel model = Read(sample);

        Assert.Equal(6, model.Members.Count);
        Assert.All(model.Members, m =>
        {
            var shape = Assert.IsType<RectangleShape>(m.Shape);
            Assert.Equal((0.2, 0.1), (Math.Round(shape.Depth, 6), Math.Round(shape.Width, 6)));
            Assert.InRange(Length(m), 0.5, 6);
        });
    }

    [Fact]
    public void The_clinic_is_read_completely()
    {
        PhysicalModel model = Read("Clinic_Structural.ifc");

        Assert.Equal((933, 933), (model.Read, model.Members.Count));
        Assert.Equal(195, model.Members.Count(m => m.Role == MemberRole.Column));
        Assert.All(model.Members, m => Assert.InRange(Length(m), 0.5, 12));
        // W18x40 of the US tables: 455 x 153 x 8.0 x 13.3 mm.
        IEnumerable<PhysicalMember> named = model.Members.Where(m => m.Name.Contains("W460X60", StringComparison.Ordinal));
        IShape[] wide = [.. named.Select(m => Assert.IsType<IShape>(m.Shape))];
        Assert.NotEmpty(wide);
        Assert.All(wide, s =>
        {
            Assert.Equal(0.455, s.Depth, 0.001);
            Assert.Equal(0.153, s.Width, 0.001);
            Assert.Equal(0.008, s.Web, 0.0002);
            Assert.Equal(0.0133, s.Flange, 0.0002);
        });
        // The open web joists are lattices, for which only an envelope can be given, and the reader says so.
        Assert.Equal(461, model.Findings.Count(f => f.Code == "envelope-only"));
        PhysicalMember[] joists = [.. model.Members.Where(m => m.Name.Contains("Bar Joist", StringComparison.Ordinal))];
        Assert.Equal(461, joists.Length);
        double[] areas = [.. joists.Select(joist => 1e4 * joist.OpenworkArea!.Value).Order()];
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"joists: {areas[0]:0.00} to {areas[^1]:0.00} cm2, median {areas[areas.Length / 2]:0.00} cm2");
        Assert.All(joists, joist =>
        {
            // As drawn: 6 to 7 cm2 in each pair of chord angles and 1 to 2 cm2 of web, 10 or 14 inches deep.
            Assert.InRange(joist.OpenworkArea!.Value, 0.0013, 0.0016);
            var envelope = Assert.IsType<OutlineShape>(joist.Shape);
            Assert.InRange(envelope.Points.Max(p => p.Z) - envelope.Points.Min(p => p.Z), 0.25, 0.36);
            Assert.True(Math.Abs(joist.Up.Normalized().Z) > 0.99);
        });
    }

    [Fact]
    public void Cardinal_points_put_the_section_beside_the_axis()
    {
        PhysicalModel model = Read("beam-standard-case.ifc");

        // The IPE 220 at points 1 to 9: the centroid is half a section away from the axis, or on it.
        IEnumerable<PhysicalMember> beams = model.Members.Where(m => m.Shape is IShape);
        Assert.Equal(9, beams.Count());
        List<(int, int)> offsets = [.. beams.Select(m =>
        {
            Vec3 offset = m.Start - m.AxisStart!.Value;
            return ((int)Math.Round(offset.Dot(m.Up) / 0.11), (int)Math.Round(offset.Dot(Ifc.Side(m)) / 0.055));
        })];
        Assert.Equal(9, offsets.Distinct().Count());
        Assert.All(offsets, o => Assert.True(Math.Abs(o.Item1) <= 1 && Math.Abs(o.Item2) <= 1));
    }

    [Theory]
    [InlineData("TallBuilding.ifc")]
    [InlineData("LargeBuilding.ifc")]
    [InlineData("structural-curve-member.ifc")]
    public void A_model_without_beams_and_columns_says_so(string sample)
    {
        PhysicalModel model = Read(sample);

        Assert.Equal(0, model.Read);
        Assert.Contains(model.Findings, f => f.Code == "no-members");
        Assert.Contains(model.Findings, f => f.Code is "other-elements" or "analytical-model-ignored");
    }
}
