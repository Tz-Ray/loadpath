using Loadpath.Model;

namespace Loadpath.Joining;

/// <summary>Where a contact lies on one of its two members.</summary>
internal readonly record struct Touch
{
    public const int Along = -1;

    /// <param name="half">Half the length of the member that the other one covers.</param>
    /// <param name="end">0 or 1 if the contact is that end by construction, otherwise <see cref="Along"/>.</param>
    public Touch(Body body, double at, double half, int end)
    {
        (Body, At, Half) = (body, at, half);
        double stub = Rules.Stub * body.Size;
        bool first = at - half <= stub, last = at + half >= body.Length - stub;
        End = end != Along ? end
            : first && last ? (at <= body.Length / 2 + Contacts.Hair ? 0 : 1)
            : first ? 0 : last ? 1 : Along;
    }

    public Body Body { get; }

    public double At { get; }

    public double Half { get; }

    /// <summary>The end that this contact belongs to, or <see cref="Along"/>.</summary>
    public int End { get; }
}

/// <summary>Two members that pass force to each other.</summary>
/// <param name="From">The member whose end reached the other, or the lighter one where bodies cross.</param>
/// <param name="EdgeOnly">
/// The axis of <paramref name="From"/> passes the other body; only the edge of its section faces it.
/// </param>
internal sealed record Contact(Touch From, Touch To, JointRule Rule, double Gap, double Allowed, bool EdgeOnly)
{
    public double Confidence => Math.Clamp(1 - Gap / Allowed, 0, 1) * (EdgeOnly ? 0.5 : 1);

    public Touch On(Body body) => From.Body == body ? From : To;

    public Body Other(Body body) => From.Body == body ? To.Body : From.Body;
}

/// <summary>A member that an end was not joined to although it came near.</summary>
/// <param name="Beside">The end points past the member rather than at it.</param>
internal sealed record Miss(Body Target, double Gap, double Allowed, bool Beside);

/// <summary>Finds which members touch, by the rules in docs/joining.md.</summary>
internal sealed class Contacts
{
    /// <summary>Half a micrometre: keeps round numbers in drawings off the limits, where rounding would decide.</summary>
    public const double Hair = 5e-7;

    private readonly IReadOnlyList<Body> bodies;
    private readonly double slack;

    /// <summary>
    /// Boxes grown by how far a beam or a column can be from the member it is joined to, and likewise for a brace.
    /// </summary>
    private readonly BoxTree nearby, around;

    private readonly HashSet<(int, int)> pairs = [];
    private readonly bool[] held;
    private readonly List<Contact> hovering = [];

    public Contacts(IReadOnlyList<Body> bodies, double slack)
    {
        this.bodies = bodies;
        this.slack = slack;
        held = new bool[2 * bodies.Count];
        Misses = new Miss?[2 * bodies.Count];
        nearby = new(bodies.Select(b => b.Bounds().Grow(Rules.Overshoot * b.Size)));
        around = new(bodies.Select(
            b => b.Bounds().Grow(Math.Max(Rules.Overshoot, Rules.NearMiss * Rules.BraceGap * slack) * b.Size)));

        foreach (Body body in bodies)
        {
            Reach(body, 0, Rules.Facing);
            Reach(body, 1, Rules.Facing);
        }

        foreach (Body body in bodies)
            LieAcross(body);
        LeaveExpansionJoints();
        LookAgain();
        foreach (Body body in bodies)
            TakeAtItsWord(body);
        foreach (Body body in bodies)
        {
            Meet(body, 0);
            Meet(body, 1);
        }
    }

    public List<Contact> All { get; } = [];

    /// <summary>For end e of body b, at 2b + e: the nearest member it was not joined to.</summary>
    public Miss?[] Misses { get; }

    /// <summary>Braces that cross another member on their way, which joins nothing.</summary>
    public List<(Body Brace, Body Other)> Passed { get; } = [];

    /// <summary>Members that nearly lie on each other.</summary>
    public List<(Body, Body)> Hovering { get; } = [];

    /// <summary>Connections the file states but the drawing does not bear out.</summary>
    public List<(Body, Body)> Unfound { get; } = [];

    /// <summary>The nearest member straight below a point of a body, and how far down it is.</summary>
    public (Body Body, double Gap)? Below(Body body, int end, Predicate<Body> ignore)
    {
        Vec3 from = body.Centre(body.AtEnd(end));
        Box down = Box.Around(from, new(from.X, from.Y, double.NegativeInfinity)).Grow(body.Size / 2);
        (Body, double Gap)? nearest = null;
        foreach (int i in nearby.Find(down))
        {
            if (i == body.Index || ignore(bodies[i])
                || Cast(from, -Vec3.UnitZ, body, bodies[i], Rules.Facing) is not { Out: > 0 } hit)
                continue;
            if (nearest is null || hit.In < nearest.Value.Gap)
                nearest = (bodies[i], hit.In);
        }

        return nearest;
    }

    /// <summary>Extends one end along its axis and joins it to the first body it reaches.</summary>
    private void Reach(Body m, int end, double facing)
    {
        Vec3 from = m.Centre(m.AtEnd(end));
        double furthest = Rules.NearMiss * Math.Max(
            Math.Max(Rules.ColumnGap, Rules.BraceGap) * m.Size * slack, m.AxisBeyond(end));
        Box swept = Box.Around(from, from + furthest * m.Outward(end)).Grow((1 + Rules.Facing) * m.Size);

        List<int> candidates = (m.Role == MemberRole.Brace ? around : nearby).Find(swept);
        var ahead = new List<Hit>();
        foreach (Body t in candidates.Select(i => bodies[i]).Where(t => t != m))
        {
            if (Cast(from, m.Outward(end), m, t, facing) is { } hit && NotFarPast(hit, m))
                ahead.Add(hit with { Allowed = Allowed(m, end, t, hit.ByEnd) });
        }

        // A brace beside a column does not carry the beam that ends there.
        if (ahead.Exists(h => h.Target.Role != MemberRole.Brace && h.InReach))
            ahead.RemoveAll(h => h.Target.Role == MemberRole.Brace);
        ahead.Sort(Hit.Compare);

        int taken = 0;
        Miss? miss = null;
        foreach (Hit hit in ahead)
        {
            // Whatever comes first hides what lies behind it, even if it is too far away itself.
            if (hit.InReach && hit.In <= ahead[0].Middle && taken < Rules.MostPerEnd)
            {
                Join(m, end, hit, stated: false);
                taken++;
            }
            else if (hit.Gap <= Rules.NearMiss * hit.Allowed)
            {
                miss = Nearer(miss, new(hit.Target, hit.Gap, hit.Allowed, Beside: false));
            }
        }

        // What a loose end points past may be what it was meant to reach.
        foreach (Body t in candidates.Select(i => bodies[i]).Where(t => t != m && taken == 0))
        {
            if (Cast(from, m.Outward(end), m, t, Rules.Beside) is { Out: >= 0 } beside
                && Allowed(m, end, t, beside.ByEnd) is double allowed && beside.Gap <= allowed
                && !ahead.Exists(h => h.Target == t))
                miss = Nearer(miss, new(t, beside.Gap, allowed, Beside: true));
        }

        Misses[2 * m.Index + end] = miss;
    }

    /// <summary>
    /// Whether an end that lies beyond the other body is there because it was drawn a little too long, straight through it. A
    /// parallel member that ends a little earlier is a neighbour, not a joint.
    /// </summary>
    private static bool NotFarPast(Hit hit, Body m) =>
        hit.Out >= 0
        || -hit.Out <= Rules.Overshoot * hit.Target.Size && hit.In + hit.Out >= -2 * m.Length
        && Sine(m, hit.Target) >= Rules.Parallel;

    private static Miss Nearer(Miss? a, Miss b) => a is null || Math.Round(b.Gap, 6) < Math.Round(a.Gap, 6) ? b : a;

    private double Allowed(Body m, int end, Body t, bool byEnd)
    {
        double gap = slack * m.Role switch
        {
            MemberRole.Brace => Rules.BraceGap * (m.Size + t.Size),
            MemberRole.Column => Rules.ColumnGap * m.Size,
            _ => (byEnd && t.Role != MemberRole.Column ? Rules.BeamSpliceGap : Rules.BeamGap) * m.Size,
        };
        return Math.Max(gap, m.AxisBeyond(end));
    }

    private void Join(Body m, int end, Hit hit, bool stated)
    {
        Body t = hit.Target;
        Vec3 from = m.Axis(m.AtEnd(end));
        bool parallel = Sine(m, t) < Rules.Parallel;
        double at = parallel ? t.Project(from + hit.Gap * m.Outward(end)) : Approach(t.Axis(0), t.U, m.Axis(0), m.U);
        bool splice = (hit.ByEnd || parallel) && (m.Role == t.Role);
        JointRule rule = stated ? JointRule.Stated
            : splice ? JointRule.Splice
            : m.Role == MemberRole.Brace ? JointRule.Brace
            : JointRule.Frames;
        bool edgeOnly = Cast(m.Centre(m.AtEnd(end)), m.Outward(end), m, t, facing: 0) is null;
        int other = !hit.ByEnd ? Touch.Along : m.Outward(end).Dot(t.U) > 0 ? 0 : 1;
        Touch to = new(t, Math.Clamp(at, 0, t.Length), Cover(m, t), other);
        Add(new(new(m, m.AtEnd(end), 0, end), to, rule, hit.Gap, hit.Allowed, edgeOnly));
    }

    /// <summary>Joins bodies that lie on or run through each other away from the ends handled by <see cref="Reach"/>.</summary>
    private void LieAcross(Body m)
    {
        var across = new List<Contact>();
        foreach (int i in nearby.Find(m.Bounds().Grow(Rules.NeededTouching * m.Size)))
        {
            Body t = bodies[i];
            if (!Carries(t, m) || Crossing(m, t) is not { } crossing || pairs.Contains(Key(m, t)))
                continue;
            bool passing = m.Role == MemberRole.Brace && crossing.From.End == Touch.Along
                || t.Role == MemberRole.Brace && crossing.From.End == Touch.Along && crossing.To.End == Touch.Along;
            if (passing)
            {
                if (crossing.Gap <= 0)
                    Passed.Add(m.Role == MemberRole.Brace ? (m, t) : (t, m));
            }
            else if (crossing.Gap > crossing.Allowed + Hair)
            {
                hovering.Add(crossing);
            }
            else
            {
                across.Add(crossing);
            }
        }

        foreach (Contact contact in across.OrderBy(c => Math.Round(c.Gap, 6)).ThenBy(c => c.To.Body.Index).Take(Rules.MostAcross))
            Add(contact);
    }

    private Contact? Crossing(Body m, Body t)
    {
        double sine = Sine(m, t);
        if (sine < Rules.Parallel)
            return null;
        Vec3 normal = m.U.Cross(t.U) / sine;
        double s = Approach(m.Centre(0), m.U, t.Centre(0), t.U), at = Approach(t.Centre(0), t.U, m.Centre(0), m.U);
        double onM = Cover(t, m), onT = Cover(m, t);
        if (s < -onM / 2 || s > m.Length + onM / 2 || at < -onT / 2 || at > t.Length + onT / 2)
            return null;
        double clear = Math.Abs((m.Centre(s) - t.Centre(at)).Dot(normal)) - m.HalfAlong(normal) - t.HalfAlong(normal);
        return new(
            new(m, Math.Clamp(s, 0, m.Length), onM, Touch.Along), new(t, Math.Clamp(at, 0, t.Length), onT, Touch.Along),
            JointRule.Bearing, Math.Max(0, clear), slack * Rules.Touching * (m.Size + t.Size) / 2, EdgeOnly: false);
    }

    /// <summary>
    /// Takes back joints across a gap that the end of a beam does not need, because something nearer carries it: where two
    /// buildings stand side by side, beams on separate columns point at each other.
    /// </summary>
    private void LeaveExpansionJoints()
    {
        Dictionary<(Body, int), double> onColumn = Carried(by: MemberRole.Column), onBeam = Carried(by: MemberRole.Beam);
        All.RemoveAll(contact =>
        {
            (Body Body, int End) from = (contact.From.Body, contact.From.End), to = (contact.To.Body, contact.To.End);
            if (from.Body.Role != MemberRole.Beam || contact.Gap <= Rules.Touching * from.Body.Size || !Needless())
                return false;
            ref Miss? miss = ref Misses[2 * from.Body.Index + from.End];
            miss = Nearer(miss, new(to.Body, contact.Gap, contact.Allowed, Beside: false));
            pairs.Remove(Key(from.Body, to.Body));
            return true;

            bool Needless()
            {
                if (to.Body.Role == MemberRole.Column)
                    return onColumn.TryGetValue(from, out double nearest) && nearest < contact.Gap - Hair;
                if (contact.Rule != JointRule.Splice)
                    return to.Body.Role == MemberRole.Beam && onColumn.ContainsKey(from);
                bool one = onColumn.ContainsKey(from) || onBeam.ContainsKey(from);
                bool other = onColumn.ContainsKey(to) || onBeam.ContainsKey(to);
                return one && other || (one || other) && contact.Gap > slack * Rules.CarriedSpliceGap * from.Body.Size;
            }
        });
    }

    /// <summary>
    /// Joins ends that nothing carries yet to what they barely miss. An end that needs a joint is given more room.
    /// </summary>
    private void LookAgain()
    {
        HashSet<(Body, int)> carried = [.. Carried(by: MemberRole.Column).Keys, .. Carried(by: MemberRole.Beam).Keys];
        foreach (Contact contact in hovering)
        {
            bool needed = contact.From.End != Touch.Along && !carried.Contains((contact.From.Body, contact.From.End));
            if (needed && contact.Gap <= contact.Allowed * Rules.NeededTouching / Rules.Touching)
                Add(contact with { Allowed = contact.Allowed * Rules.NeededTouching / Rules.Touching });
            else if (contact.Gap <= contact.Allowed * Rules.NearMiss)
                Hovering.Add((contact.From.Body, contact.To.Body));
        }

        foreach (int i in Enumerable.Range(0, held.Length).Where(i => !held[i]).ToArray())
            Reach(bodies[i / 2], i % 2, Rules.NeededFacing);
    }

    /// <summary>
    /// Ends that a member of this role holds up, going by the contacts so far, and the gap to the nearest such member. Two ends
    /// in line do not hold each other up.
    /// </summary>
    private Dictionary<(Body, int), double> Carried(MemberRole by) => All
        .Where(c => c.Rule != JointRule.Splice)
        .SelectMany(c => new[] { (Touch: c.From, Other: c.To.Body, c.Gap), (Touch: c.To, Other: c.From.Body, c.Gap) })
        .Where(t => t.Touch.End != Touch.Along && t.Other.Role == by)
        .GroupBy(t => (t.Touch.Body, t.Touch.End), t => t.Gap)
        .ToDictionary(g => g.Key, g => g.Min());

    /// <summary>Looks further than usual for the connections that the file itself states.</summary>
    private void TakeAtItsWord(Body m)
    {
        foreach (string id in m.Source.ConnectedTo.Distinct())
        {
            Body? t = Find(id);
            if (t is null || t == m || pairs.Contains(Key(m, t)))
                continue;

            (Body From, int End, Hit Hit)? best = null;
            foreach ((Body a, Body b, int end) in new[] { (m, t, 0), (m, t, 1), (t, m, 0), (t, m, 1) })
            {
                if (Cast(a.Centre(a.AtEnd(end)), a.Outward(end), a, b, Rules.Facing * Rules.Stated) is not { } hit)
                    continue;
                Hit stretched = hit with { Allowed = Rules.Stated * Allowed(a, end, b, hit.ByEnd) };
                if (stretched.InReach && NotFarPast(hit, a) && (best is null || hit.Gap < best.Value.Hit.Gap))
                    best = (a, end, stretched);
            }

            if (best is { } found)
                Join(found.From, found.End, found.Hit, stated: true);
            else if (Crossing(m, t) is { } crossing && crossing.Gap <= Rules.Stated * crossing.Allowed)
                Add(crossing with { Rule = JointRule.Stated, Allowed = Rules.Stated * crossing.Allowed });
            else
                Unfound.Add((m, t));
        }
    }

    /// <summary>Joins a loose end to other loose ends if their axes, extended, meet: braces at a gusset in mid-air.</summary>
    private void Meet(Body m, int end)
    {
        if (held[2 * m.Index + end])
            return;
        Vec3 from = m.Axis(m.AtEnd(end));
        double furthest = Rules.MeetingGap * m.Size * slack * Math.Max(Rules.BraceGap, Rules.ColumnGap);
        var met = new List<Contact>();
        foreach (int i in around.Find(Box.Around(from, from + furthest * m.Outward(end)).Grow(m.Size)))
        {
            Body t = bodies[i];
            if (t == m || Sine(m, t) < Rules.Parallel)
                continue;
            double s = Approach(m.Axis(0), m.U, t.Axis(0), t.U), at = Approach(t.Axis(0), t.U, m.Axis(0), m.U);
            int other = at < t.Length / 2 ? 0 : 1;
            if (held[2 * i + other] || (m.Axis(s) - t.Axis(at)).Length > Rules.Facing * slack * (m.Size + t.Size) / 2)
                continue;
            double beyond = end == 0 ? -s : s - m.Length, beyondT = other == 0 ? -at : at - t.Length;
            double allowed = Rules.MeetingGap * Allowed(m, end, t, byEnd: false);
            double allowedT = Rules.MeetingGap * Allowed(t, other, m, byEnd: false);
            if (beyond > allowed || beyondT > allowedT || beyond < -Rules.Overshoot * t.Size
                || beyondT < -Rules.Overshoot * m.Size)
                continue;
            Touch own = new(m, m.AtEnd(end), 0, end), theirs = new(t, t.AtEnd(other), 0, other);
            met.Add(new(own, theirs, JointRule.Meeting, Math.Max(0, beyond), allowed, EdgeOnly: false));
        }

        // The ends stay loose for the others in the ring, so that all of them find each other.
        foreach (Contact contact in met.OrderBy(c => Math.Round(c.Gap, 6)).ThenBy(c => c.To.Body.Index).Take(Rules.MostPerEnd))
            All.Add(contact);
    }

    private void Add(Contact contact)
    {
        All.Add(contact);
        pairs.Add(Key(contact.From.Body, contact.To.Body));
        foreach (Touch touch in (ReadOnlySpan<Touch>)[contact.From, contact.To])
        {
            if (touch.End != Touch.Along)
                held[2 * touch.Body.Index + touch.End] = true;
        }
    }

    private Body? Find(string id)
    {
        int low = 0, high = bodies.Count - 1;
        while (low <= high)
        {
            int middle = (low + high) / 2, order = string.CompareOrdinal(bodies[middle].Id, id);
            if (order == 0)
                return bodies[middle];
            (low, high) = order < 0 ? (middle + 1, high) : (low, middle - 1);
        }

        return null;
    }

    private static (int, int) Key(Body a, Body b) => a.Index < b.Index ? (a.Index, b.Index) : (b.Index, a.Index);

    /// <summary>Whether <paramref name="t"/> is the one that carries: the higher rank, then the larger, then the first.</summary>
    private static bool Carries(Body t, Body m) =>
        (t.Rank, t.Size, -t.Index).CompareTo((m.Rank, m.Size, -m.Index)) > 0;

    private static double Sine(Body a, Body b) => a.U.Cross(b.U).Length;

    /// <summary>
    /// Half the length of <paramref name="t"/> that <paramref name="m"/> covers where they cross; 0 if parallel.
    /// </summary>
    private static double Cover(Body m, Body t)
    {
        Vec3 across = t.U - t.U.Dot(m.U) * m.U;
        double sine = across.Length;
        return sine < Rules.Parallel ? 0 : m.HalfAlong(across / sine) / Math.Max(sine, 0.5);
    }

    /// <summary>
    /// Where on the line through <paramref name="a"/> it comes closest to the line through <paramref name="b"/>.
    /// </summary>
    public static double Approach(Vec3 a, Vec3 u, Vec3 b, Vec3 v)
    {
        Vec3 between = a - b;
        double cosine = u.Dot(v);
        return (cosine * v.Dot(between) - u.Dot(between)) / (1 - cosine * cosine);
    }

    /// <summary>
    /// Follows a ray into the body of <paramref name="t"/>, widened by part of the half depth of <paramref name="m"/>.
    /// </summary>
    private static Hit? Cast(Vec3 from, Vec3 direction, Body m, Body t, double facing)
    {
        Vec3 p = from - t.Centre(0);
        double enter = double.NegativeInfinity, leave = double.PositiveInfinity;
        if (!Clip(t.V, -t.HalfV, t.HalfV) || !Clip(t.W, -t.HalfW, t.HalfW))
            return null;
        double side = enter;
        if (!Clip(t.U, 0, t.Length))
            return null;

        // Deep inside a parallel member, its end is behind and has nothing to do with this one.
        bool byEnd = enter > side && enter > -Rules.Overshoot * t.Size;
        return new(t, enter, leave, byEnd);

        bool Clip(Vec3 n, double low, double high)
        {
            double at = p.Dot(n), speed = direction.Dot(n), grow = facing * m.HalfAlong(n) + Hair;
            if (Math.Abs(speed) < 1e-9)
                return at >= low - grow && at <= high + grow;
            double first = (low - grow - at) / speed, second = (high + grow - at) / speed;
            enter = Math.Max(enter, Math.Min(first, second));
            leave = Math.Min(leave, Math.Max(first, second));
            return enter <= leave;
        }
    }

    /// <param name="In">Distance along the ray to where it enters the body, negative if that lies behind.</param>
    private sealed record Hit(Body Target, double In, double Out, bool ByEnd)
    {
        public double Allowed { get; init; }

        public bool InReach => Gap <= Allowed + Hair;

        /// <summary>Clear distance ahead, or behind if the end was drawn past the body.</summary>
        public double Gap => Math.Max(0, Math.Max(In, -Out));

        /// <summary>What lies beyond this is behind the body.</summary>
        public double Middle => Math.Max(0, In + Math.Min(Out - In, Target.Size) / 2);

        public static int Compare(Hit a, Hit b) =>
            (Math.Round(a.Gap, 6), -a.Target.Rank, -a.Target.Size, a.Target.Index)
                .CompareTo((Math.Round(b.Gap, 6), -b.Target.Rank, -b.Target.Size, b.Target.Index));
    }
}
