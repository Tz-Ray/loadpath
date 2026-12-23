using Loadpath.Model;

namespace Loadpath.Joining;

/// <summary>Decides which member ends are pinned, so that no node is left free to turn.</summary>
internal sealed class Fixities
{
    private readonly JointMap map;
    private readonly JoiningOptions options;
    private readonly int[] joints;
    private readonly Dictionary<(int Body, int End), (Fixity, FixityRule)> chosen = [];

    public Fixities(JointMap map, IReadOnlyList<Body> bodies, JoiningOptions options)
    {
        (this.map, this.options) = (map, options);
        joints = [.. bodies.Select(b => map.Along(b).Count)];
        foreach (Joint joint in map.Joints)
        {
            List<Attachment> ends = [.. joint.Attachments.Where(a => a.End != Touch.Along)];
            foreach (Attachment end in ends)
                chosen[(end.Body.Index, end.End)] = Choose(joint, end);

            bool heldFast = joint.Attachments.Exists(a =>
                a.End == Touch.Along ? joints[a.Body.Index] > 1 : chosen[(a.Body.Index, a.End)].Item1 == Fixity.Rigid);
            if (heldFast)
                continue;
            foreach (Attachment end in joint.Grounded ? [joint.Leader] : ends)
                chosen[(end.Body.Index, end.End)] = (Fixity.Rigid, FixityRule.HoldsJoint);
        }
    }

    public (Fixity Fixity, FixityRule Rule) Of(Body body, int end) =>
        chosen.GetValueOrDefault((body.Index, end), (Fixity.Pinned, FixityRule.Free));

    /// <summary>
    /// How an end that stands on the ground is held in the end: a column is rigid to its node, but a pinned base lets both turn.
    /// </summary>
    public (Fixity Fixity, FixityRule Rule) OnGround(Body body, int end)
    {
        (Fixity toNode, FixityRule rule) = Of(body, end);
        if (toNode == Fixity.Pinned || Support(map.AtEnd(body, end)!) == Freedoms.All)
            return (toNode, rule);
        return (Fixity.Pinned, body.Role == MemberRole.Brace ? FixityRule.Brace : FixityRule.Base);
    }

    public Freedoms Release(Body body, int end) =>
        map.AtEnd(body, end) is not null && Of(body, end).Fixity == Fixity.Pinned ? Freedoms.RotY | Freedoms.RotZ : Freedoms.None;

    public Freedoms Support(Joint joint)
    {
        if (!joint.Grounded)
            return Freedoms.None;
        bool mast = joint.Attachments.Exists(a => a.End != Touch.Along && joints[a.Body.Index] == 1);
        return mast || options.ColumnBase == Fixity.Rigid ? Freedoms.All : Freedoms.Translations | Freedoms.RotZ;
    }

    private (Fixity, FixityRule) Choose(Joint joint, Attachment end)
    {
        if (joints[end.Body.Index] == 1)
            return (Fixity.Rigid, FixityRule.OnlySupport);

        List<Attachment> others = [.. joint.Attachments.Where(a => a.Body != end.Body)];
        bool column = others.Exists(a => a.Body.Role == MemberRole.Column);
        bool beamThrough = others.Exists(a => a.Body.Role == MemberRole.Beam && a.End == Touch.Along && joints[a.Body.Index] > 1);
        switch (end.Body.Role)
        {
            case MemberRole.Brace:
                return (Fixity.Pinned, FixityRule.Brace);
            case MemberRole.Column when joint.Grounded:
                return (Fixity.Rigid, FixityRule.Base);
            case MemberRole.Column when column:
                return (Fixity.Rigid, FixityRule.Continuous);
            case MemberRole.Column when beamThrough && end.Body.Outward(end.End).Z < 0:
                return (options.ColumnBase, FixityRule.Base);
            case MemberRole.Column when beamThrough:
            case MemberRole.Beam when column:
                return (options.BeamToColumn, FixityRule.BeamToColumn);
            case MemberRole.Beam when beamThrough:
                return (options.BeamToBeam, FixityRule.BeamToBeam);
            case MemberRole.Beam when others.Exists(
                a => a.Body.Role == MemberRole.Beam && a.Body.U.Cross(end.Body.U).Length < Rules.Parallel):
                return (Fixity.Rigid, FixityRule.Continuous);
            default:
                return (Fixity.Rigid, FixityRule.HoldsJoint);
        }
    }
}
