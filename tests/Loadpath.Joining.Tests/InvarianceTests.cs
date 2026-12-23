using Loadpath.Joining.Tests.Measuring;
using Loadpath.Model;

namespace Loadpath.Joining.Tests;

public class InvarianceTests
{
    public static TheoryData<string> Families => [.. Buildings.Families.Select(f => f.Name)];

    [Theory]
    [MemberData(nameof(Families))]
    public void Order_place_and_direction_do_not_change_what_is_joined(string family)
    {
        for (int seed = 1; seed <= 2; seed++)
        {
            PhysicalModel model = Draw(family, seed, sloppiness: 0.005);
            JoinedModel reference = Joiner.Join(model, Make.Options);

            PhysicalMember[] shuffled = [.. model.Members];
            new Random(seed).Shuffle(shuffled);
            Same(reference, Joiner.Join(model with { Members = shuffled }, Make.Options), v => v);

            foreach (double degrees in new[] { 0, 37, 90, 180, 211.3 })
            {
                (double sine, double cosine) = Math.SinCos(degrees * Math.PI / 180);
                Vec3 shift = new(12_345.678, -98_765.432, 87.6);
                Same(reference, Joiner.Join(Moved(model, v => Turn(v) + shift, Turn), Make.Options), v => Turn(v) + shift);

                Vec3 Turn(Vec3 v) => new(cosine * v.X - sine * v.Y, sine * v.X + cosine * v.Y, v.Z);
            }
        }
    }

    [Fact]
    public void Turning_members_end_for_end_joins_the_same_members()
    {
        foreach ((string family, _) in Buildings.Families)
        {
            PhysicalModel model = Draw(family, 5, sloppiness: 0);
            PhysicalMember[] turned = [.. model.Members.Select(m => m with { Start = m.End, End = m.Start })];

            Assert.Equal(Joints(Joiner.Join(model, Make.Options)),
                Joints(Joiner.Join(model with { Members = turned }, Make.Options)));
        }
    }

    [Theory]
    [MemberData(nameof(Families))]
    public void Every_member_is_in_the_result_and_every_length_is_accounted_for(string family)
    {
        foreach (double sloppiness in new[] { 0, 0.02, 0.08 })
        {
            PhysicalModel model = Draw(family, 7, sloppiness);
            JoinedModel joined = Joiner.Join(model, Make.Options);
            Dictionary<string, Node> nodes = joined.Nodes.ToDictionary(n => n.Id);
            ILookup<string, Member> pieces = joined.Members.ToLookup(m => m.Source!);
            ILookup<string, JointDecision> decisions = joined.Decisions.ToLookup(d => d.Member);

            foreach (PhysicalMember member in model.Members)
            {
                if (joined.Findings.Any(
                    f => f.Subject == member.Id && (f.Severity == Severity.Error || f.Code == "inside-joint")))
                    continue;
                Assert.Equal([MemberEnd.Start, MemberEnd.End], decisions[member.Id].Select(d => d.End));

                // The pieces lie on the drawn axis, one after the other, and are as long as the decisions say.
                Vec3 along = (member.End - member.Start).Normalized();
                double length = 0;
                foreach (Member piece in pieces[member.Id])
                {
                    Vec3 start = nodes[piece.Start].Position + piece.StartOffset,
                        end = nodes[piece.End].Position + piece.EndOffset;
                    Assert.True((start - member.Start).Cross(along).Length < 2e-4);
                    Assert.True((end - start).Dot(along) > 0);
                    length += (end - start).Length;
                }

                Assert.Equal((member.End - member.Start).Length + decisions[member.Id].Sum(d => d.Extension), length, 1e-3);
            }
        }
    }

    private static PhysicalModel Draw(string family, int seed, double sloppiness) =>
        Buildings.Draw(Buildings.Families.Single(f => f.Name == family).Draw, seed, sloppiness).Model;

    private static PhysicalModel Moved(PhysicalModel model, Func<Vec3, Vec3> point, Func<Vec3, Vec3> direction) =>
        model with
        {
            Members = [.. model.Members.Select(
            m => m with { Start = point(m.Start), End = point(m.End), Up = direction(m.Up) })]
        };

    private static string[] Joints(JoinedModel model) =>
        [.. model.Joints().Select(j => string.Join(' ', j.Order(StringComparer.Ordinal))).Order(StringComparer.Ordinal)];

    private static void Same(JoinedModel expected, JoinedModel actual, Func<Vec3, Vec3> moved)
    {
        Assert.Equal(
            expected.Decisions.Select(d => (d.Member, d.End, d.Rule, d.JoinedTo, d.Node, d.Fixity, d.FixityRule, d.RunnerUp)),
            actual.Decisions.Select(d => (d.Member, d.End, d.Rule, d.JoinedTo, d.Node, d.Fixity, d.FixityRule, d.RunnerUp)));
        Assert.Equal(expected.Findings, actual.Findings);
        Assert.Equal(expected.Nodes.Count, actual.Nodes.Count);
        foreach ((Node before, Node after) in expected.Nodes.Zip(actual.Nodes))
        {
            Assert.Equal((before.Id, before.Fixed), (after.Id, after.Fixed));
            Assert.True((moved(before.Position) - after.Position).Length < 1e-6);
        }
    }
}
