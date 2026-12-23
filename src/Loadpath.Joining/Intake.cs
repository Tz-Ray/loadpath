using Loadpath.Model;

namespace Loadpath.Joining;

/// <summary>Turns physical members into bodies, leaving out those that cannot be used.</summary>
internal static class Intake
{
    /// <summary>Copies of a member are seldom exact to the last digit.</summary>
    private const double SamePlace = 0.005;

    public static List<Body> Accept(IReadOnlyList<PhysicalMember> members, List<Finding> findings)
    {
        var usable = new List<PhysicalMember>();
        var ids = new HashSet<string>();

        // Of members with the same identifier the longest is kept, wherever it comes in the file.
        IEnumerable<PhysicalMember> ordered = members.OrderBy(m => m.Id, StringComparer.Ordinal)
            .ThenByDescending(m => Math.Round((m.End - m.Start).Length, 6))
            .ThenBy(m => m.Start.Z).ThenBy(m => m.Start.X).ThenBy(m => m.Start.Y);
        foreach (PhysicalMember member in ordered)
        {
            if (!Finite(member.Start) || !Finite(member.End) || !Finite(member.Up))
                LeaveOut(member, "bad-geometry", "Its coordinates are not numbers.");
            else if ((member.End - member.Start).Length < Body.MinLength)
                LeaveOut(member, "zero-length", "It has no length.");
            else if (!ids.Add(member.Id))
                LeaveOut(member, "duplicate-id", "Another member has the same identifier.");
            else
                usable.Add(member);
        }

        List<Body> bodies = [.. usable.Select((m, i) => new Body(m, i))];
        var tree = new BoxTree(bodies.Select(b => b.Bounds()));
        var copyOf = new Body?[bodies.Count];
        foreach (Body body in bodies)
        {
            foreach (int i in tree.Find(Box.Around(body.Centre(0), body.Centre(0)).Grow(SamePlace)))
            {
                if (i >= body.Index)
                    break;
                if (copyOf[i] is null && Same(bodies[i], body))
                {
                    copyOf[body.Index] = bodies[i];
                    LeaveOut(body.Source, "duplicate-member",
                        $"It is drawn in the same place as {bodies[i].Id}, with the same size.");
                    break;
                }
            }
        }

        return [.. bodies.Where(b => copyOf[b.Index] is null).Select((b, i) => new Body(b.Source, i))];

        void LeaveOut(PhysicalMember member, string code, string why) =>
            findings.Add(new(Severity.Error, code, member.Id, $"Left out. {why}"));
    }

    private static bool Finite(Vec3 v) => double.IsFinite(v.X) && double.IsFinite(v.Y) && double.IsFinite(v.Z);

    private static bool Same(Body a, Body b) =>
        Math.Abs(a.HalfV - b.HalfV) < SamePlace && Math.Abs(a.HalfW - b.HalfW) < SamePlace
        && (Near(a.Axis(0), b.Axis(0)) && Near(a.Axis(a.Length), b.Axis(b.Length))
            || Near(a.Axis(0), b.Axis(b.Length)) && Near(a.Axis(a.Length), b.Axis(0)));

    private static bool Near(Vec3 a, Vec3 b) => (a - b).Length < SamePlace;
}
