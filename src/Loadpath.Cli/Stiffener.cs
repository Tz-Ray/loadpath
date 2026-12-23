using Loadpath.Joining;
using Loadpath.Model;

namespace Loadpath.Cli;

/// <summary>
/// Makes pinned joints rigid where the frame needs it. The least surprising kind of joint comes first: beams to columns, then
/// column bases, then beams to beams.
/// </summary>
internal sealed class Stiffener(ProjectJoints choices, PhysicalModel building)
{
    private readonly Dictionary<string, PhysicalMember> physical = building.Members.ToDictionary(m => m.Id);

    /// <param name="members">Physical members that take part in the unwanted movement, the most affected first.</param>
    /// <returns>The frame with stiffer joints, or null if there is nothing left to stiffen.</returns>
    public JoinedModel? Stiffen(JoinedModel frame, IReadOnlyCollection<string> members, string problem, List<Finding> findings)
    {
        foreach ((JointChoice choice, FixityRule rule, string what) in new[]
        {
            (choices.BeamToColumn, FixityRule.BeamToColumn, "joints between beams and columns"),
            (choices.ColumnBase, FixityRule.Base, "column bases"),
            (choices.BeamToBeam, FixityRule.BeamToBeam, "joints between beams"),
        })
        {
            JointDecision[] ends = choice != JointChoice.Auto ? [] :
                [.. frame.Decisions.Where(d => d.FixityRule == rule && members.Contains(d.Member) && (rule == FixityRule.Base && d.Rule == JointRule.Ground ? !IsFixed(frame, d.Node) : d.Fixity == Fixity.Pinned))];
            if (ends.Length > 0)
            {
                PhysicalMember first = physical[members.First()];
                string where = string.Join(", ", ends.Select(d => physical[d.Member].Storey ?? "no storey").Distinct().Take(3));
                findings.Add(new(Severity.Warning, "joints-made-rigid", ends[0].Member, $"{ends.Length} {what} ({where}) are taken as rigid. Pinned, the part around {first.Name} {problem}. The frame needs such joints there, or bracing or walls that the file does not show. If walls hold the floors, set joints.floorsHeld in the project file."));
                return Apply(frame, [.. ends]);
            }
        }
        return null;
    }

    private static bool IsFixed(JoinedModel frame, string node) => frame.Nodes.First(n => n.Id == node).Fixed == Freedoms.All;

    private static JoinedModel Apply(JoinedModel frame, HashSet<JointDecision> ends)
    {
        // The base of a column that stands on a beam is a joint like any other. Only the ground can hold a node.
        HashSet<string> bases = [.. ends.Where(d => d.Rule == JointRule.Ground).Select(d => d.Node)];
        HashSet<(string Member, string Node)> joints = [.. ends.Where(d => d.Rule != JointRule.Ground).Select(d => (d.Member, d.Node))];
        return frame with
        {
            Nodes = [.. frame.Nodes.Select(n => bases.Contains(n.Id) ? n with { Fixed = Freedoms.All } : n)],
            Members =
            [
                .. frame.Members.Select(m => m with
                {
                    StartRelease = joints.Contains((m.Source!, m.Start)) ? Freedoms.None : m.StartRelease,
                    EndRelease = joints.Contains((m.Source!, m.End)) ? Freedoms.None : m.EndRelease,
                }),
            ],
            Decisions =
            [
                .. frame.Decisions.Select(d => ends.Contains(d)
                    ? d with { Fixity = Fixity.Rigid, Explanation = d.Explanation + (d.FixityRule == FixityRule.Base ? " The base is taken as rigid" : " The joint is taken as rigid") + ", because the frame would be loose otherwise." }
                    : d),
            ],
        };
    }
}
