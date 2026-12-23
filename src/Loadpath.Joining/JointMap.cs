using Loadpath.Model;

namespace Loadpath.Joining;

/// <summary>A member's part in a joint.</summary>
/// <param name="At">Distance along the member where it was touched.</param>
/// <param name="End">0 or 1 if the member ends here, or <see cref="Touch.Along"/> if it runs through.</param>
internal readonly record struct Attachment(Body Body, double At, int End);

internal sealed class Joint
{
    public List<Attachment> Attachments { get; } = [];

    /// <summary>The attachment whose axis the node lies on: the member that carries the others.</summary>
    public Attachment Leader { get; set; }

    public Vec3 Position { get; set; }

    public bool Grounded { get; set; }

    /// <summary>Any one of the elements that <see cref="JointMap"/> grouped into this joint.</summary>
    public required int Element { get; init; }

    public string Node { get; set; } = "";
}

/// <summary>Groups contacts into joints and places a node in each.</summary>
internal sealed class JointMap
{
    private readonly IReadOnlyList<Body> bodies;
    private readonly IReadOnlyList<Contact> contacts;
    private readonly Ground ground;

    /// <summary>Holds one element per contact, then two per body for its ends.</summary>
    private readonly UnionFind sets;

    private readonly List<int>[] touching;
    private readonly bool[] held;

    /// <summary>The joint of each element of <see cref="sets"/> when nodes were last placed; null for loose ends.</summary>
    private readonly Joint?[] jointOf;
    private readonly List<(double At, Joint Joint)>[] stations;
    private List<Joint> joints = [];

    public JointMap(IReadOnlyList<Body> bodies, IReadOnlyList<Contact> contacts, Ground ground)
    {
        (this.bodies, this.contacts, this.ground) = (bodies, contacts, ground);
        sets = new(contacts.Count + 2 * bodies.Count);
        jointOf = new Joint?[contacts.Count + 2 * bodies.Count];
        held = new bool[2 * bodies.Count];
        touching = [.. bodies.Select(_ => new List<int>())];
        for (int i = 0; i < contacts.Count; i++)
        {
            touching[contacts[i].From.Body.Index].Add(i);
            touching[contacts[i].To.Body.Index].Add(i);
        }

        foreach (Body body in bodies)
        {
            GroupAlong(body);
            for (int end = 0; end < 2; end++)
                held[2 * body.Index + end] |= ground.Holds(body, end);
        }

        do
            Place();
        while (MergeCrowded());
        stations = [.. bodies.Select(Stations)];
    }

    public IReadOnlyList<Joint> Joints => joints;

    /// <summary>The joint at an end of a body, or null if that end is loose.</summary>
    public Joint? AtEnd(Body body, int end) => jointOf[Element(body, end)];

    /// <summary>The joints along a body from start to end. Loose ends have none.</summary>
    public IReadOnlyList<(double At, Joint Joint)> Along(Body body) => stations[body.Index];

    /// <summary>The contacts through which a body belongs to a joint.</summary>
    public IEnumerable<Contact> ContactsIn(Body body, Joint joint) =>
        touching[body.Index].Where(i => jointOf[i] == joint).Select(i => contacts[i]);

    private int Element(Body body, int end) => contacts.Count + 2 * body.Index + end;

    private List<(double At, Joint Joint)> Stations(Body body)
    {
        Joint? first = AtEnd(body, 0), last = AtEnd(body, 1);
        List<(double At, Joint Joint)> along =
        [
            .. touching[body.Index].Select(i => (contacts[i].On(body).At, jointOf[i]!))
                .Where(s => s.Item2 != first && s.Item2 != last)
                .GroupBy(s => s.Item2, (joint, touches) => (touches.Average(t => t.At), joint))
                .OrderBy(s => s.Item1),
        ];
        if (first is not null)
            along.Insert(0, (body.Project(first.Position), first));
        if (last is not null && last != first)
            along.Add((body.Project(last.Position), last));
        for (int i = 0; i < along.Count; i++)
            along[i] = (body.Project(along[i].Joint.Position), along[i].Joint);
        return along;
    }

    /// <summary>Joins the contacts on one body that are at the same place, going by how much of the body each covers.</summary>
    private void GroupAlong(Body body)
    {
        List<(Touch Touch, int Contact)> touches =
            [.. touching[body.Index].Select(i => (contacts[i].On(body), i)).OrderBy(t => t.Item1.At).ThenBy(t => t.i)];
        double widest = touches.Count == 0 ? 0 : touches.Max(t => t.Touch.Half);
        for (int i = 0; i < touches.Count; i++)
        {
            (Touch a, int contact) = touches[i];
            if (a.End != Touch.Along)
            {
                held[2 * body.Index + a.End] = true;
                sets.Union(contact, Element(body, a.End));
            }

            double reach = a.Half + widest + Rules.BraceEccentricity * body.Size;
            for (int j = i - 1; j >= Math.Max(0, i - Rules.MostAtOnePlace) && a.At - touches[j].Touch.At <= reach; j--)
            {
                if (SamePlace(a, touches[j].Touch, contacts[contact].Other(body), contacts[touches[j].Contact].Other(body)))
                    sets.Union(contact, touches[j].Contact);
            }
        }
    }

    private static bool SamePlace(Touch a, Touch b, Body onA, Body onB)
    {
        double shared = a.Half + b.Half - Math.Abs(a.At - b.At);
        double needed = onA.Role == MemberRole.Brace || onB.Role == MemberRole.Brace
            ? -Rules.BraceEccentricity * a.Body.Size
            : Rules.SamePlace * Math.Min(a.Half, b.Half);
        return shared > needed - Contacts.Hair;
    }

    private void Place()
    {
        joints = [];
        var bySet = new Dictionary<int, Joint>();
        Array.Clear(jointOf);
        for (int i = 0; i < jointOf.Length; i++)
        {
            if (i >= contacts.Count && !held[i - contacts.Count])
                continue;
            if (!bySet.TryGetValue(sets.Find(i), out Joint? joint))
            {
                joint = new() { Element = i };
                bySet.Add(sets.Find(i), joint);
                joints.Add(joint);
            }

            jointOf[i] = joint;
        }

        foreach (Body body in bodies)
        {
            Joint? first = AtEnd(body, 0), last = AtEnd(body, 1);
            first?.Attachments.Add(new(body, 0, 0));
            if (last != first)
                last?.Attachments.Add(new(body, body.Length, 1));
            foreach (IGrouping<Joint, int> through in touching[body.Index].GroupBy(i => jointOf[i]!)
                .Where(g => g.Key != first && g.Key != last))
                through.Key.Attachments.Add(new(body, through.Average(i => contacts[i].On(body).At), Touch.Along));
        }

        foreach (Joint joint in joints)
            Place(joint);
    }

    /// <summary>
    /// The node goes on the axis of the member that carries the others, level with the largest of those. At a base it goes to
    /// the foot itself.
    /// </summary>
    private void Place(Joint joint)
    {
        List<Attachment> feet = [.. joint.Attachments.Where(a => a.End != Touch.Along && ground.Holds(a.Body, a.End))];
        joint.Grounded = feet.Count > 0;
        if (feet.Exists(f => f.Body.Role == MemberRole.Column))
        {
            joint.Leader = feet.MaxBy(Precedence);
            joint.Position = joint.Leader.Body.Axis(joint.Leader.At);
            return;
        }

        Attachment leader = joint.Attachments.MaxBy(Precedence);
        List<Attachment> crossing =
            [.. joint.Attachments.Where(a => a.Body.U.Cross(leader.Body.U).Length >= Rules.Parallel)];
        double at;
        if (crossing.Count > 0)
        {
            (int, double) largest = crossing.Max(a => (a.Body.Rank, Math.Round(a.Body.Size, 3)));
            at = crossing.Where(a => (a.Body.Rank, Math.Round(a.Body.Size, 3)) == largest)
                .Average(a => Contacts.Approach(leader.Body.Axis(0), leader.Body.U, a.Body.Axis(0), a.Body.U));
        }
        else
        {
            at = joint.Attachments.Average(a => leader.Body.Project(a.Body.Axis(a.At)));
        }

        joint.Leader = leader;
        joint.Position = leader.Body.Axis(at);
    }

    /// <summary>Columns before beams before braces, then members that run through, then the larger, then the lower one.</summary>
    private static (int, bool, double, double, int) Precedence(Attachment a) =>
        (a.Body.Rank, a.End == Touch.Along, a.Body.Size, -Math.Round(a.Body.Axis(a.Body.Length / 2).Z, 6), -a.Body.Index);

    /// <summary>Makes one joint of those that would leave a piece of a member too short to mean anything.</summary>
    private bool MergeCrowded()
    {
        bool merged = false;
        foreach (Body body in bodies)
        {
            Joint? first = AtEnd(body, 0), last = AtEnd(body, 1);
            List<(double At, Joint Joint)> along = Stations(body);
            double shortest = Rules.ShortestPiece * body.Size;
            for (int i = 1; i < along.Count; i++)
            {
                // Whatever lies between two ends that share a joint is in that joint too.
                if (along[i].At - along[i - 1].At < shortest || first is not null && first == last)
                    merged |= sets.Union(along[i - 1].Joint.Element, along[i].Joint.Element);
            }

            if (along.Count == 0)
                continue;
            if (first is null && along[0].At < shortest)
                merged |= Hold(body, 0, along[0].Joint);
            if (last is null && along[^1].At > body.Length - shortest)
                merged |= Hold(body, 1, along[^1].Joint);
        }

        return merged;
    }

    private bool Hold(Body body, int end, Joint joint)
    {
        held[2 * body.Index + end] = true;
        return sets.Union(Element(body, end), joint.Element);
    }
}

internal sealed class UnionFind(int count)
{
    private readonly int[] parent = [.. Enumerable.Range(0, count)];

    public int Find(int i)
    {
        while (parent[i] != i)
            i = parent[i] = parent[parent[i]];
        return i;
    }

    /// <summary>Whether the two were apart.</summary>
    public bool Union(int a, int b)
    {
        (a, b) = (Find(a), Find(b));
        // The lower one leads, so the outcome does not depend on the order of calls.
        parent[Math.Max(a, b)] = Math.Min(a, b);
        return a != b;
    }
}
