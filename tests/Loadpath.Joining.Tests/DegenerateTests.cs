using Loadpath.Joining.Tests.Measuring;
using Loadpath.Model;

namespace Loadpath.Joining.Tests;

/// <summary>Input that no building should contain, but that files do.</summary>
public class DegenerateTests
{
    [Fact]
    public void Nothing_gives_nothing()
    {
        JoinedModel model = Make.Join();

        Assert.Empty(model.Nodes);
        Assert.Empty(model.Findings);
    }

    [Fact]
    public void A_single_beam_is_kept_and_reported()
    {
        JoinedModel model = Make.Join(Make.Beam("G", new(0, 0, 3), new(5, 0, 3)));

        Assert.Equal("G", Assert.Single(model.Members).Id);
        Assert.All(model.Decisions, d => Assert.Equal(JointRule.Loose, d.Rule));
        Assert.Contains(model.Findings, f => f.Code == "isolated-member");
        Assert.Contains(model.Findings, f => f.Code == "no-base");
    }

    [Fact]
    public void Members_that_cannot_be_used_are_left_out_with_an_error()
    {
        PhysicalMember good = Make.Beam("G", new(0, 0, 3), new(5, 0, 3));
        JoinedModel model = Make.Join(
            good, good, good with { Id = "copy" }, good with { Id = "turned", Start = good.End, End = good.Start },
            good with { Id = "point", End = good.Start }, good with { Id = "nowhere", End = new(double.NaN, 0, 0) });

        Assert.Equal("G", Assert.Single(model.Members).Source);
        Assert.Equal(
            [("bad-geometry", "nowhere"), ("duplicate-id", "G"), ("duplicate-member", "copy"), ("duplicate-member", "turned"),
                ("zero-length", "point")],
            model.Findings.Where(f => f.Severity == Severity.Error).Select(f => (f.Code, f.Subject)));
    }

    [Fact]
    public void Slack_must_be_positive() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Joiner.Join(Make.Model(), Make.Options with { Slack = 0 }));

    [Fact]
    public void Members_that_overlap_on_one_line_are_kept_and_reported()
    {
        JoinedModel model = Make.Join(Make.Beam("G", new(0, 0, 3), new(5, 0, 3)), Make.Beam("H", new(3, 0, 3), new(8, 0, 3)));

        Finding overlap = Assert.Single(model.Findings, f => f.Code == "overlapping-members");
        Assert.Contains("2.000 m", overlap.Message, StringComparison.Ordinal);
        Assert.Contains(model.Joints(), j => j.SetEquals(["G", "H"]));
    }

    [Fact]
    public void Sections_without_dimensions_and_up_vectors_along_the_axis_do_no_harm()
    {
        PhysicalMember beam = Make.Beam(
            "G", new(0.001, 0, 3), new(5, 0, 3), new IShape(0, double.NaN, 0, 0)) with
        { Up = Vec3.UnitX };
        JoinedModel model = Make.Join(beam, Make.Column("C", new(0, 0, 0), new(0, 0, 3)) with { Up = Vec3.Zero });

        Assert.Equal("C", RuleTests.Of(model, "G", MemberEnd.Start).JoinedTo);
        Assert.All(model.Nodes, n => Assert.True(double.IsFinite(n.Position.Length)));
    }

    [Fact]
    public void A_member_shorter_than_its_joint_vanishes_with_a_finding()
    {
        // A 100 mm piece that lies wholly inside the column.
        JoinedModel model = Make.Join(
            Make.Column("C", new(0, 0, 0), new(0, 0, 4)), Make.Beam("plate", new(-0.05, 0, 2), new(0.05, 0, 2)));

        Assert.DoesNotContain(model.Members, m => m.Source == "plate");
        Assert.Contains(model.Findings, f => f is { Code: "inside-joint", Subject: "plate" });
        Assert.Contains(model.Joints(), j => j.SetEquals(["C", "plate"]));
        Assert.Equal(2, model.Decisions.Count(d => d.Member == "plate"));
    }

    [Fact]
    public void Thousands_of_identical_members_become_one()
    {
        JoinedModel model = Make.Join([.. Enumerable.Range(0, 3000).Select(i => Make.Beam($"G{i}", new(0, 0, 3), new(5, 0, 3)))]);

        Assert.Single(model.Members);
        Assert.Equal(2999, model.Findings.Count(f => f.Code == "duplicate-member"));
    }

    [Theory]
    [InlineData(300, 0)]   // all start at one point
    [InlineData(300, 0.5)] // all cross at one point
    public void A_heap_of_members_at_one_point_shares_one_node(int count, double part) => Heap(count, part);

    /// <summary>The time grows with the square of the heap, so this is not part of the default run.</summary>
    [Theory(Explicit = true)]
    [InlineData(3000, 0)]
    [InlineData(3000, 0.5)]
    public void So_do_thousands(int count, double part) => Heap(count, part);

    private static void Heap(int count, double part)
    {
        var random = new Random(3);
        PhysicalMember[] star = [.. Enumerable.Range(0, count).Select(i =>
        {
            Vec3 along = new Vec3(random.Normal(), random.Normal(), random.Normal()).Normalized();
            return Make.Beam($"G{i}", -5 * part * along, 5 * (1 - part) * along);
        })];

        JoinedModel model = Make.Join(star);

        // In a large heap, some happen to lie within millimetres of each other.
        int copies = model.Findings.Count(f => f.Code == "duplicate-member");
        Assert.Contains(model.Joints(), j => j.Count == star.Length - copies);
        Assert.True(model.Findings.Count < 3 * star.Length);
    }
}
