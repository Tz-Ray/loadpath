using Loadpath.Model;

namespace Loadpath.Joining;

/// <summary>Collects what a person should look at.</summary>
internal static class Findings
{
    public static IEnumerable<Finding> Of(
        IReadOnlyList<Body> bodies, Contacts contacts, Ground ground, JointMap map,
        IReadOnlyList<JointDecision> decisions, IReadOnlyList<SeparateStructure> structures) =>
    [
        .. LooseEnds(bodies, decisions),
        .. Pieces(structures),
        .. Vanished(bodies, map),
        .. Overlaps(bodies),
        .. ground.Doubtful.Select(d => new Finding(Severity.Warning, "doubtful-base", d.Body.Id, $"Taken as a base: {d.Why}.")),
        .. contacts.Unfound.Where(u => !Share(map, u.Item1, u.Item2)).Select(u => new Finding(
            Severity.Warning, "stated-connection-not-found", u.Item1.Id,
            $"The file says it is connected to {u.Item2.Id}, but they are drawn apart.")),
        .. PerMember(contacts.Passed, Severity.Note, "brace-crosses", "Crosses these members without being joined to them: "),
        .. PerMember(contacts.Hovering, Severity.Note, "near-miss", "Passes these members closely without touching them: "),
        .. PerMember(
            contacts.All.Where(c => c.Rule == JointRule.Bearing && c.From.End == Touch.Along)
                .Select(c => (c.From.Body, c.To.Body)),
            Severity.Note, "joined-in-passing", "Lies on or runs through these members, and is joined to them: "),
    ];

    private static bool Share(JointMap map, Body a, Body b) =>
        map.Along(a).Any(s => s.Joint.Attachments.Exists(o => o.Body == b));

    private static IEnumerable<Finding> LooseEnds(IReadOnlyList<Body> bodies, IReadOnlyList<JointDecision> decisions)
    {
        foreach (Body body in bodies)
        {
            JointDecision[] loose = [.. decisions.Skip(2 * body.Index).Take(2).Where(d => d.Rule == JointRule.Loose)];
            foreach (JointDecision end in loose)
            {
                bool near = end.RunnerUp is not null;
                bool foot = body.Role == MemberRole.Column && body.Outward((int)end.End).Z < 0;
                bool expected = !near && !foot && body.Role != MemberRole.Brace && loose.Length == 1;
                yield return new(
                    expected ? Severity.Note : Severity.Warning, near ? "near-miss" : "loose-end", body.Id,
                    $"Its {(end.End == MemberEnd.Start ? "start" : "end")} is joined to nothing. {end.Explanation}");
            }
        }
    }

    private static IEnumerable<Finding> Pieces(IReadOnlyList<SeparateStructure> structures)
    {
        for (int i = 0; i < structures.Count; i++)
        {
            SeparateStructure structure = structures[i];
            string subject = structure.Members[0];
            if (structure.Members.Count == 1)
                yield return new(Severity.Warning, "isolated-member", subject, "It is joined to no other member.");
            else if (i > 0)
                yield return new(
                    Severity.Note, "separate-structure", subject,
                        $"{List(structure.Members)} are joined to each other but not to the rest.");
            if (structure.Bases == 0)
                yield return new(Severity.Warning, "no-base", subject,
                    $"Nothing holds this up: {List(structure.Members)}. It cannot be analysed.");
        }
    }

    private static IEnumerable<Finding> Vanished(IReadOnlyList<Body> bodies, JointMap map) =>
        from body in bodies
        let joint = map.AtEnd(body, 0)
        where joint is not null && joint == map.AtEnd(body, 1)
        select new Finding(
            Severity.Warning, "inside-joint", body.Id,
                $"It is so short that both its ends fall in joint {joint.Node}. It has no piece of its own.");

    /// <summary>
    /// One finding for each member that shares its line with an earlier one for more than the length of a joint.
    /// </summary>
    private static IEnumerable<Finding> Overlaps(IReadOnlyList<Body> bodies)
    {
        var tree = new BoxTree(bodies.Select(b => b.Bounds()));
        foreach (Body body in bodies)
        {
            foreach (int i in tree.Find(body.Bounds()).TakeWhile(i => i < body.Index))
            {
                Body other = bodies[i];
                double from = other.Project(body.Axis(0)), to = other.Project(body.Axis(body.Length));
                double shared = Math.Min(other.Length, Math.Max(from, to)) - Math.Max(0, Math.Min(from, to));
                if (body.U.Cross(other.U).Length > Rules.Parallel || shared < (body.Size + other.Size) / 2)
                    continue;
                Vec3 apart = body.Centre(body.Length / 2) - other.Centre(other.Project(body.Axis(body.Length / 2)));
                if (Math.Abs(apart.Dot(other.V)) > other.HalfV || Math.Abs(apart.Dot(other.W)) > other.HalfW)
                    continue;
                yield return new(
                    Severity.Warning, "overlapping-members", body.Id,
                        $"It runs inside {other.Id} for {Decisions.Metres(shared)}. Both were kept.");
                break;
            }
        }
    }

    private static IEnumerable<Finding> PerMember(
        IEnumerable<(Body Member, Body Other)> pairs, Severity severity, string code, string text) =>
        pairs.GroupBy(p => p.Member, p => p.Other.Id)
            .Select(g => new Finding(severity, code, g.Key.Id, text + List([.. g]) + "."));

    private static string List(IReadOnlyList<string> ids) =>
        string.Join(", ", ids.Take(5)) + (ids.Count > 5 ? FormattableString.Invariant($" and {ids.Count - 5} more") : "");
}
