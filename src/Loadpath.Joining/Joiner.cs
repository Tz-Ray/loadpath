using Loadpath.Model;

namespace Loadpath.Joining;

/// <summary>Turns the drawn members of a building into a connected model that can be analysed.</summary>
public static class Joiner
{
    /// <summary>
    /// Joins the members. The outcome does not depend on their order, nor on where the building stands or how it is turned in
    /// plan. Every member is in the result or has a finding of severity <see cref="Severity.Error"/>.
    /// </summary>
    public static JoinedModel Join(PhysicalModel model, JoiningOptions options)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.Slack);
        var findings = new List<Finding>();
        List<Body> bodies = Intake.Accept(model.Members, findings);
        var contacts = new Contacts(bodies, options.Slack);
        var ground = new Ground(bodies, contacts);
        var map = new JointMap(bodies, contacts.All, ground);
        var fixities = new Fixities(map, bodies, options);

        var nodes = new List<Node>();
        var members = new List<Member>();
        var looseNodes = new Dictionary<(string Member, int End), string>();
        foreach (Body body in bodies)
            Cut(body, map, fixities, options, nodes, members, looseNodes);

        var decisions = new List<JointDecision>();
        foreach (Body body in bodies)
        {
            decisions.Add(Decisions.Of(body, 0, map, contacts, ground, fixities, looseNodes));
            decisions.Add(Decisions.Of(body, 1, map, contacts, ground, fixities, looseNodes));
        }

        List<SeparateStructure> structures = Hang(nodes, members, decisions);
        HoldSingleBases(nodes, structures, bodies, fixities, decisions);
        findings.AddRange(Findings.Of(bodies, contacts, ground, map, decisions, structures));
        return new(
            nodes, members, decisions, structures,
            [.. findings.OrderByDescending(f => f.Severity).ThenBy(f => f.Code, StringComparer.Ordinal)
                .ThenBy(f => f.Subject, StringComparer.Ordinal)]);
    }

    /// <summary>Cuts a body into pieces between its nodes, numbering nodes as they are first met.</summary>
    private static void Cut(
        Body body, JointMap map, Fixities fixities, JoiningOptions options,
        List<Node> nodes, List<Member> members, Dictionary<(string Member, int End), string> looseNodes)
    {
        IReadOnlyList<(double At, Joint Joint)> along = map.Along(body);
        foreach ((_, Joint joint) in along)
        {
            if (joint.Node.Length == 0)
                joint.Node = AddNode(joint.Position, fixities.Support(joint));
        }

        // A member whose ends share a joint has vanished inside it.
        Joint? first = map.AtEnd(body, 0), last = map.AtEnd(body, 1);
        if (first is not null && first == last)
            return;

        List<(double At, string Node, Vec3 Position)> stops = [.. along.Select(a => (a.At, a.Joint.Node, a.Joint.Position))];
        if (first is null)
            stops.Insert(0, Loose(0));
        if (last is null)
            stops.Add(Loose(1));

        (Section section, Material material) = options.Properties(body.Source);
        for (int i = 1; i < stops.Count; i++)
        {
            string id = stops.Count == 2 ? body.Id : FormattableString.Invariant($"{body.Id}/{i}");
            members.Add(new(id, stops[i - 1].Node, stops[i].Node, section, material, body.W, body.Id)
            {
                StartOffset = Offset(stops[i - 1].At, stops[i - 1].Position),
                EndOffset = Offset(stops[i].At, stops[i].Position),
                StartRelease = i == 1 ? fixities.Release(body, 0) : Freedoms.None,
                EndRelease = i == stops.Count - 1 ? fixities.Release(body, 1) : Freedoms.None,
            });
        }

        (double, string, Vec3) Loose(int end)
        {
            Vec3 position = body.Axis(body.AtEnd(end));
            string node = AddNode(position, Freedoms.None);
            looseNodes.Add((body.Id, end), node);
            return (body.AtEnd(end), node, position);
        }

        string AddNode(Vec3 position, Freedoms support)
        {
            nodes.Add(new(FormattableString.Invariant($"N{nodes.Count + 1}"), position, support));
            return nodes[^1].Id;
        }

        Vec3 Offset(double at, Vec3 node)
        {
            Vec3 offset = body.Axis(at) - node;
            return offset.Length < Rules.Negligible ? Vec3.Zero : offset;
        }
    }

    /// <summary>A structure on one base would fall over if that base were pinned.</summary>
    private static void HoldSingleBases(
        List<Node> nodes, List<SeparateStructure> structures, List<Body> bodies, Fixities fixities, List<JointDecision> decisions)
    {
        HashSet<string> alone = [.. structures.Where(s => s.Bases == 1).SelectMany(s => s.Nodes)];
        for (int i = 0; i < nodes.Count; i++)
        {
            if (nodes[i].Fixed != Freedoms.None && alone.Contains(nodes[i].Id))
                nodes[i] = nodes[i] with { Fixed = Freedoms.All };
        }

        for (int i = 0; i < decisions.Count; i++)
        {
            JointDecision d = decisions[i];
            if (d.Rule == JointRule.Ground && d.Fixity == Fixity.Pinned && alone.Contains(d.Node)
                && fixities.Of(bodies[i / 2], i % 2).Fixity == Fixity.Rigid)
                decisions[i] = d with { Fixity = Fixity.Rigid, FixityRule = FixityRule.OnlySupport };
        }
    }

    private static List<SeparateStructure> Hang(List<Node> nodes, List<Member> members, List<JointDecision> decisions)
    {
        Dictionary<string, int> index = nodes.Select((n, i) => (n.Id, i)).ToDictionary(n => n.Id, n => n.i);
        var sets = new UnionFind(nodes.Count);
        foreach (Member member in members)
            sets.Union(index[member.Start], index[member.End]);
        ILookup<int, string> physical = decisions.ToLookup(d => sets.Find(index[d.Node]), d => d.Member);
        return
        [
            .. nodes.GroupBy(n => sets.Find(index[n.Id]))
                .Select(g => new SeparateStructure(
                    [.. physical[g.Key].Distinct()], [.. g.Select(n => n.Id)], g.Count(n => n.Fixed != Freedoms.None)))
                .OrderByDescending(s => s.Members.Count),
        ];
    }
}
