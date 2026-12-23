using Loadpath.Model;

namespace Loadpath.Joining;

/// <summary>An end of a member as the file draws it.</summary>
public enum MemberEnd
{
    Start,
    End,
}

/// <summary>Why a member end is joined to what it is joined to.</summary>
public enum JointRule
{
    /// <summary>
    /// The end faces the side of the other member: beam to column, secondary to girder, column to the beam it carries.
    /// </summary>
    Frames,

    /// <summary>Two ends in one line, or nearly: a column on a column, two rafters at a ridge.</summary>
    Splice,

    /// <summary>One body lies on the other or runs through it.</summary>
    Bearing,

    /// <summary>The axis of a brace, extended past its gusset, reaches the other member.</summary>
    Brace,

    /// <summary>Ends that reach no member, but whose extended axes meet each other.</summary>
    Meeting,

    /// <summary>The file says these members are connected, and the drawing does not contradict it.</summary>
    Stated,

    /// <summary>The end stands on the ground.</summary>
    Ground,

    /// <summary>Joined to nothing.</summary>
    Loose,
}

/// <summary>What a joint does with bending moment.</summary>
public enum Fixity
{
    Pinned,
    Rigid,
}

/// <summary>Why a member end is assumed pinned or rigid.</summary>
public enum FixityRule
{
    /// <summary>
    /// <see cref="JoiningOptions.BeamToColumn"/>, also used for the head of a column under a beam that runs over it.
    /// </summary>
    BeamToColumn,

    /// <summary><see cref="JoiningOptions.BeamToBeam"/>.</summary>
    BeamToBeam,

    /// <summary>Braces are always pinned.</summary>
    Brace,

    /// <summary>Two pieces of one column or beam act as one.</summary>
    Continuous,

    /// <summary>Rigid because the node could turn freely if every member in it were pinned.</summary>
    HoldsJoint,

    /// <summary>
    /// Rigid because the member is joined nowhere else, or its whole structure stands on this one base, and would fall if it were
    /// pinned.
    /// </summary>
    OnlySupport,

    /// <summary>
    /// The foot of a column, held as <see cref="JoiningOptions.ColumnBase"/> says: by the ground or by a beam it stands on. On the
    /// ground it is the support that turns or not; the member itself is always rigid to its node.
    /// </summary>
    Base,

    /// <summary>A loose end carries no moment.</summary>
    Free,
}

/// <summary>What joining has to assume because a drawing does not show it.</summary>
/// <param name="Properties">Section and material of a member. Called once for every member that is not left out.</param>
public sealed record JoiningOptions(Func<PhysicalMember, (Section Section, Material Material)> Properties)
{
    /// <summary>The end of a beam at a column, and the head of a column under a beam that runs over it.</summary>
    public Fixity BeamToColumn { get; init; } = Fixity.Pinned;

    /// <summary>The end of a beam at another beam that runs through.</summary>
    public Fixity BeamToBeam { get; init; } = Fixity.Pinned;

    /// <summary>
    /// How a column's foot is held, on the ground or on a beam. A pinned base is still held against turning about the vertical,
    /// or the column could spin on it.
    /// </summary>
    public Fixity ColumnBase { get; init; } = Fixity.Pinned;

    /// <summary>Multiplies every allowed gap: above 1 for a sloppy drawing, below 1 for a crowded, precise one.</summary>
    public double Slack { get; init; } = 1;
}

/// <summary>What was decided about one end of one member, and how sure that is.</summary>
/// <param name="Member">Identifier of the physical member.</param>
/// <param name="JoinedTo">The member it is joined to; null for the ground or nothing. Others may share the node.</param>
/// <param name="At">Distance of the node along <paramref name="JoinedTo"/> from that member's start.</param>
/// <param name="Node">The node this end belongs to, in <see cref="JoinedModel.Nodes"/>.</param>
/// <param name="Gap">Clear distance between the two drawn bodies, along this member's axis; 0 if they touch.</param>
/// <param name="Extension">
/// How far the member was lengthened along its axis to be level with the node. Negative if shortened.
/// </param>
/// <param name="Offset">Sideways distance from the member's axis to the node, bridged by a rigid link.</param>
/// <param name="Confidence">
/// The part of the allowed gap that was not needed: 1 for bodies that touch, near 0 at the limit; halved where only the edge of
/// the section faces the other member. For a loose end, 1 means that nothing else came near. It is not a probability.
/// </param>
/// <param name="RunnerUp">The nearest member that this end could have been joined to but was not, or null.</param>
/// <param name="RunnerUpGap">Clear distance to <paramref name="RunnerUp"/>.</param>
/// <param name="Explanation">The decision in one sentence.</param>
public sealed record JointDecision(
    string Member, MemberEnd End, JointRule Rule, string? JoinedTo, double At, string Node, double Gap, double Extension,
    double Offset, Fixity Fixity, FixityRule FixityRule, double Confidence, string? RunnerUp, double RunnerUpGap,
        string Explanation);

/// <summary>Members that hang together, directly or through others.</summary>
/// <param name="Members">Identifiers of the physical members.</param>
/// <param name="Bases">How many of its nodes stand on the ground. A structure with none cannot be analysed.</param>
public sealed record SeparateStructure(IReadOnlyList<string> Members, IReadOnlyList<string> Nodes, int Bases);

/// <summary>A building file's members, joined.</summary>
/// <param name="Members">
/// Pieces of the physical members between nodes, each on its drawn axis; <see cref="Member.Source"/> names the physical member.
/// </param>
/// <param name="Decisions">Two for every physical member that was not left out, ordered by member.</param>
/// <param name="Structures">Largest first.</param>
/// <param name="Findings">What joining found. The findings of the physical model are not repeated.</param>
public sealed record JoinedModel(
    IReadOnlyList<Node> Nodes, IReadOnlyList<Member> Members, IReadOnlyList<JointDecision> Decisions,
    IReadOnlyList<SeparateStructure> Structures, IReadOnlyList<Finding> Findings)
{
    /// <summary>The structures that stand on the ground, ready to be loaded. The others have a finding each.</summary>
    public AnalysisModel ToAnalysisModel(IReadOnlyList<LoadCase> cases, IReadOnlyList<Combination> combinations)
    {
        HashSet<string> standing = [.. Structures.Where(s => s.Bases > 0).SelectMany(s => s.Nodes)];
        return new(
            [.. Nodes.Where(n => standing.Contains(n.Id))], [.. Members.Where(m => standing.Contains(m.Start))], cases,
                combinations);
    }

    /// <summary>For every node where at least two physical members meet: their identifiers.</summary>
    public IReadOnlyList<IReadOnlySet<string>> Joints()
    {
        Dictionary<string, HashSet<string>> at = Nodes.ToDictionary(n => n.Id, _ => new HashSet<string>());
        foreach (Member member in Members)
        {
            at[member.Start].Add(member.Source!);
            at[member.End].Add(member.Source!);
        }

        // Members that vanished inside a joint have decisions but no piece of their own.
        foreach (JointDecision decision in Decisions)
            at[decision.Node].Add(decision.Member);
        return [.. at.Values.Where(members => members.Count > 1)];
    }
}
