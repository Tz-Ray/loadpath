using Loadpath.Model;

namespace Loadpath.Joining;

/// <summary>Decides which member ends stand on the ground.</summary>
internal sealed class Ground
{
    /// <summary>A base this much above the lowest one of the same structure is worth a look: about a storey, in metres.</summary>
    private const double High = 2;

    private readonly Dictionary<(int Body, int End), (double Confidence, string Why)> feet = [];

    public Ground(IReadOnlyList<Body> bodies, Contacts contacts)
    {
        ILookup<(int Body, int End), Contact> atEnd = contacts.All
            .SelectMany(c => new[] { (Touch: c.From, Contact: c), (Touch: c.To, Contact: c) })
            .Where(t => t.Touch.End != Touch.Along)
            .ToLookup(t => (t.Touch.Body.Index, t.Touch.End), t => t.Contact);

        List<Body> standing = [.. bodies.Where(b => b.Role == MemberRole.Column && Math.Abs(b.U.Z) >= 0.5)];
        foreach (Body column in standing)
        {
            int foot = Lower(column);
            List<Contact> here = [.. atEnd[(column.Index, foot)]];
            if (here.Exists(c => StandsOn(column, foot, c)))
                continue;
            if (contacts.Below(column, foot, b => here.Exists(c => c.Other(column) == b)) is { } below)
                Hanging.Add((column.Index, foot), new(below.Body, below.Gap, Rules.ColumnGap * column.Size, Beside: false));
            else
                feet.Add((column.Index, foot), (1, "the lower end of a column with nothing below it"));
        }

        foreach (List<Body> structure in Structures(bodies, contacts.All))
            Stand(structure, atEnd, contacts);
        StandBraces(bodies, atEnd, contacts);
    }

    /// <summary>Column feet with nothing in reach but a member further down: these do not count as bases.</summary>
    public Dictionary<(int Body, int End), Miss> Hanging { get; } = [];

    /// <summary>Bodies whose foot was taken for a base although it is a storey above the others, or stands on a beam.</summary>
    public List<(Body Body, string Why)> Doubtful { get; } = [];

    public bool Holds(Body body, int end) => feet.ContainsKey((body.Index, end));

    public (double Confidence, string Why) Why(Body body, int end) => feet[(body.Index, end)];

    /// <summary>Sets of bodies that hang together, each in the order of <paramref name="bodies"/>.</summary>
    public static IEnumerable<List<Body>> Structures(IReadOnlyList<Body> bodies, IEnumerable<Contact> contacts)
    {
        var sets = new UnionFind(bodies.Count);
        foreach (Contact contact in contacts)
            sets.Union(contact.From.Body.Index, contact.To.Body.Index);
        return bodies.GroupBy(b => sets.Find(b.Index)).Select(g => g.ToList());
    }

    private static int Lower(Body body) => body.U.Z > 0 ? 0 : 1;

    private static bool StandsOn(Body column, int foot, Contact contact)
    {
        Body other = contact.Other(column);
        double level = column.Axis(column.AtEnd(foot)).Z;
        return other.Role switch
        {
            MemberRole.Column => other.Axis(other.Length / 2).Z < level,

            // A beam that ends beside the foot, such as a ground beam, does not carry it.
            MemberRole.Beam => contact.From.Body == column
                && level > other.Axis(contact.To.At).Z - other.HalfAlong(Vec3.UnitZ) / 2,
            _ => false,
        };
    }

    /// <summary>Marks bases far above the others. Finds bases on ground beams for a structure that would have none.</summary>
    private void Stand(List<Body> structure, ILookup<(int, int), Contact> atEnd, Contacts contacts)
    {
        List<(Body Body, double Level)> based = [.. structure.Where(b => Holds(b, Lower(b))).Select(b => (b, Foot(b)))];
        if (based.Count > 0)
        {
            double lowest = based.Min(b => b.Level);
            foreach ((Body body, double level) in based.Where(b => b.Level > lowest + High))
            {
                string above = FormattableString.Invariant($"{level - lowest:0.0} m above the lowest base of this structure");
                string why = $"the lower end of a column with nothing below it, but {above}";
                feet[(body.Index, Lower(body))] = (0.5, why);
                Doubtful.Add((body, why));
            }

            return;
        }

        List<Body> columns = [.. structure.Where(b =>
            b.Role == MemberRole.Column && Math.Abs(b.U.Z) >= 0.5
            && !atEnd[(b.Index, Lower(b))].Any(c => c.Other(b).Role == MemberRole.Column && StandsOn(b, Lower(b), c)))];
        if (columns.Count == 0)
            return;
        double bottom = columns.Min(Foot);
        HashSet<Body> own = [.. structure];
        foreach (Body body in columns.Where(b => Foot(b) <= bottom + b.Size && contacts.Below(b, Lower(b), own.Contains) is null))
        {
            const string OnBeam =
                "the lowest column in a structure that has no other base; it stands on a beam that must lie on the ground";
            feet.Add((body.Index, Lower(body)), (0.25, OnBeam));
            Doubtful.Add((body, OnBeam));
        }

        static double Foot(Body body) => body.Axis(body.AtEnd(Lower(body))).Z;
    }

    /// <summary>A brace that ends in the air level with the nearest column base stands on a foundation of its own.</summary>
    private void StandBraces(IReadOnlyList<Body> bodies, ILookup<(int, int), Contact> atEnd, Contacts contacts)
    {
        List<(Body Column, Vec3 Foot)> bases =
            [.. feet.Keys.Select(f => (bodies[f.Body], bodies[f.Body].Axis(bodies[f.Body].AtEnd(f.End))))];
        if (bases.Count == 0)
            return;
        foreach (Body brace in bodies.Where(b => b.Role == MemberRole.Brace && Math.Abs(b.U.Z) >= Rules.Parallel))
        {
            int foot = Lower(brace);
            List<Contact> here = [.. atEnd[(brace.Index, foot)]];
            if (here.Exists(c => !MeetsFoot(c.On(c.Other(brace)))))
                continue;
            Vec3 at = brace.Axis(brace.AtEnd(foot));
            (Body column, Vec3 level) = bases.MinBy(b => (new Vec3(b.Foot.X - at.X, b.Foot.Y - at.Y, 0).Length, b.Column.Index));
            if (Math.Abs(at.Z - level.Z) <= Rules.BraceGap * (brace.Size + column.Size)
                && contacts.Below(brace, foot, b => here.Exists(c => c.Other(brace) == b)) is null)
                feet.Add((brace.Index, foot), (0.5, "the lower end of a brace, level with the nearest column base"));
        }

        static bool MeetsFoot(Touch other) =>
            other.Body.Role == MemberRole.Brace && Math.Abs(other.At - other.Body.AtEnd(Lower(other.Body))) <= other.Body.Size;
    }
}
