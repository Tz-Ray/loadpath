using Loadpath.Loads;
using Loadpath.Model;
using Loadpath.Joining;
using Loadpath.Steel;

namespace Loadpath.Cli;

/// <summary>A piece of a line, seen from a run in it.</summary>
/// <param name="From">Where it starts, from the start of the run. It may lie beyond the run's ends.</param>
/// <param name="Turned">Whether it is drawn against the direction of the run.</param>
/// <param name="X">Its own x axis in the axes of the run. Likewise y and z.</param>
internal sealed record Place(Member Piece, double From, double Length, bool Turned, Vec3 X, Vec3 Y, Vec3 Z)
{
    public double To => From + Length;

    /// <summary>Its stations in the direction and the axes of the run.</summary>
    public IEnumerable<Station> Stations(AnalysisResult result)
    {
        IEnumerable<Station> own = result.Members[Piece.Id].Stations;
        return (Turned ? own.Reverse() : own).Select(s =>
        {
            // Seen from the other end, the same cut has the opposite forces.
            int sign = Turned ? -1 : 1;
            Vec3 force = sign * (s.Forces.N * X + s.Forces.Vy * Y + s.Forces.Vz * Z), moment = sign * (s.Forces.T * X + s.Forces.My * Y + s.Forces.Mz * Z);
            return new Station(From + (Turned ? Length - s.At : s.At), new(force.X, force.Y, force.Z, moment.X, moment.Y, moment.Z), s.Displacement);
        });
    }
}

/// <summary>A stretch over which deflection is measured. At least one of its ends is held up.</summary>
internal readonly record struct SagSpan(double From, double To, bool HeldFrom, bool HeldTo)
{
    /// <summary>The length that a limit such as L/360 refers to. A cantilever may sag like half of a beam twice as long.</summary>
    public double Reference => (HeldFrom && HeldTo ? 1 : 2) * (To - From);
}

/// <summary>
/// The part of a physical member between two points where it is held in every way. Where the member ends at a mere splice, the run goes
/// on beyond it: lengths are those of the whole stretch, the section and the forces those of the member.
/// </summary>
/// <param name="Id">The physical member's identifier if this is all of it, otherwise with "/first" or "/first-last".</param>
/// <param name="Pieces">The member's own, in order. <paramref name="From"/> says how far each starts from the start of the run.</param>
/// <param name="Floored">Whether a floor rests on it all along.</param>
/// <param name="Free">The end that is joined to nothing, or null.</param>
internal sealed record Run(string Id, PhysicalMember Source, IReadOnlyList<Member> Pieces, IReadOnlyList<double> From, double Length, bool Floored, MemberEnd? Free)
{
    /// <summary>Where something keeps the member from moving along its local y, without the ends.</summary>
    public IReadOnlyList<double> HeldAlongY { get; init; } = [];

    public IReadOnlyList<double> HeldAlongZ { get; init; } = [];

    public IReadOnlyList<double> HeldFromTurning { get; init; } = [];

    /// <summary>Where the flange in compression cannot move sideways, whichever it is.</summary>
    public IReadOnlyList<double> Braces { get; init; } = [];

    /// <summary>
    /// The buckling lengths for movement along y and along z. Where joints do not hold the member but help it, they are shorter than the
    /// longest stretch between points that are held.
    /// </summary>
    public double LengthAlongY { get; init; }

    public double LengthAlongZ { get; init; }

    /// <summary>
    /// If an end is joined to something that does not stay in place: the same run going on beyond it in mirror image, as if that end were
    /// the middle of a longer member. The truth is somewhere between this and an end that is held.
    /// </summary>
    public Run? Mirror { get; init; }

    /// <summary>The part of the run that exists: all of it, unless this is the mirror image of another.</summary>
    public (double From, double To) Real { get; init; }

    public bool Mirrored => Real.To - Real.From < (1 - Slack) * Length;

    /// <summary>All pieces of the line that the run is a part of.</summary>
    public IReadOnlyList<Place> Line { get; init; } = [];

    /// <summary>The stretches of the line in which this member may sag.</summary>
    public IReadOnlyList<SagSpan> Spans { get; init; } = [];

    private const double Slack = 1e-9;

    private double OwnTo => From[^1] + Line.First(p => p.Piece.Id == Pieces[^1].Id).Length;

    /// <summary>
    /// Forces along the whole run. Beyond the member itself they only matter for the shape of the moment diagram, so they count there no
    /// more than the greatest in the member.
    /// </summary>
    public IReadOnlyList<Station> Stations(AnalysisResult result)
    {
        List<Station> own = OwnStations(result);
        double slack = Slack * Length;
        if (From[0] <= slack && OwnTo >= Length - slack)
        {
            return own;
        }
        (double least, double most) = (Math.Min(0, own.Min(s => s.Forces.N)), Math.Max(0, own.Max(s => s.Forces.N)));
        InnerForces top = new(0, Most(f => f.Vy), Most(f => f.Vz), Most(f => f.T), Most(f => f.My), Most(f => f.Mz));
        List<Station> real =
        [
            .. Line.Where(p => p.From >= Real.From - slack && p.To <= From[0] + slack).SelectMany(p => p.Stations(result)).Select(Cut),
            .. own,
            .. Line.Where(p => p.From >= OwnTo - slack && p.To <= Real.To + slack).SelectMany(p => p.Stations(result)).Select(Cut),
        ];
        IEnumerable<Station> before = real.Where(s => s.At <= 2 * Real.From + slack).Reverse().Select(s => Image(s, 2 * Real.From - s.At));
        IEnumerable<Station> after = real.Where(s => s.At >= 2 * Real.To - Length - slack).Reverse().Select(s => Image(s, 2 * Real.To - s.At));
        return InOrder((Real.From > slack ? before : []).Concat(real).Concat(Real.To < Length - slack ? after : []));

        double Most(Func<InnerForces, double> of) => own.Max(s => Math.Abs(of(s.Forces)));

        Station Cut(Station s) => s with
        {
            Forces = new(
                Math.Clamp(s.Forces.N, least, most), Math.Clamp(s.Forces.Vy, -top.Vy, top.Vy), Math.Clamp(s.Forces.Vz, -top.Vz, top.Vz),
                Math.Clamp(s.Forces.T, -top.T, top.T), Math.Clamp(s.Forces.My, -top.My, top.My), Math.Clamp(s.Forces.Mz, -top.Mz, top.Mz)),
        };

        static Station Image(Station s, double at) => s with
        {
            At = at,
            Forces = s.Forces with { Vy = -s.Forces.Vy, Vz = -s.Forces.Vz, T = -s.Forces.T },
        };
    }

    private List<Station> OwnStations(AnalysisResult result) =>
        InOrder(Pieces.SelectMany((p, i) => result.Members[p.Id].Stations.Select(s => s with { At = From[i] + s.At })));

    /// <summary>Sees to it that rounding puts no station before the last one or beyond the ends.</summary>
    private List<Station> InOrder(IEnumerable<Station> stations)
    {
        double last = 0;
        return [.. stations.Select(s => s with { At = last = Math.Clamp(s.At, last, Length) })];
    }

    /// <summary>The span in which this member sags most, measured by what is allowed there.</summary>
    public SagSpan WorstSpan(IReadOnlyList<AnalysisResult> results) =>
        Spans.MaxBy(span => results.Max(r => Sag(r, span).Max(s => s.Displacement.Length)) / span.Reference);

    /// <summary>How the member moves against the supports of a span, with a station at rest at each end of the run to measure from.</summary>
    public IReadOnlyList<Station> Sag(AnalysisResult result, SagSpan span)
    {
        (Vec3 start, Vec3 end) = (Moved(span.From), Moved(span.To));
        double slack = Slack * Length;
        IEnumerable<Station> own = OwnStations(result).Where(s => s.At >= span.From - slack && s.At <= span.To + slack).Select(s => s with { Displacement = s.Displacement - Rest(s.At) });
        return [new(0, default, Vec3.Zero), .. own, new(Length, default, Vec3.Zero)];

        Vec3 Rest(double at) => !span.HeldTo ? start : !span.HeldFrom ? end : start + (at - span.From) / (span.To - span.From) * (end - start);

        Vec3 Moved(double at)
        {
            Place place = Line.MinBy(p => Math.Min(Math.Abs(p.From - at), Math.Abs(p.To - at)))!;
            Station[] stations = [.. place.Stations(result)];
            return (Math.Abs(place.From - at) < Math.Abs(place.To - at) ? stations[0] : stations[^1]).Displacement;
        }
    }
}

/// <summary>
/// Cuts lines of members into runs that buckle by themselves, at the points where something holds them both ways. What holds a line
/// sideways is for <see cref="Bracing"/> to say, and what holds it up for <see cref="Line.Supports"/>.
/// </summary>
internal static class Runs
{
    /// <param name="strength">Second-order results for the strength combinations.</param>
    /// <param name="gravity">First-order results for the gravity loads.</param>
    /// <param name="judged">Whether a member will be checked. The others are not cut.</param>
    public static List<Run> Of(
        PhysicalModel building, AnalysisModel model, IReadOnlyList<Level> levels, IReadOnlyList<AnalysisResult> strength, IReadOnlyList<AnalysisResult> gravity,
        DesignMethod method, Func<string, bool> judged, List<Finding> findings)
    {
        Dictionary<string, PhysicalMember> physical = building.Members.ToDictionary(m => m.Id);
        Dictionary<string, Vec3> at = model.Nodes.ToDictionary(n => n.Id, n => n.Position);
        HashSet<string> floored = [.. levels.SelectMany(l => l.Bays).SelectMany(b => b.Shares).Select(s => s.Member)];
        ILookup<string, string> pieces = model.Members.ToLookup(m => m.Source!, m => m.Id);
        List<Line> lines = Line.Of(model);
        Bracing bracing = new(model, lines, strength, method);
        (List<Run> Runs, List<Finding> Findings)[] all = new (List<Run>, List<Finding>)[lines.Count];
        Parallel.For(0, lines.Count, l =>
        {
            Line line = lines[l];
            bool any = strength.Count > 0 && line.Links.Any(k => judged(k.Piece.Source!));
            bool[] supports = line.Lies ? line.Supports(gravity, at) : [];
            Judgement found = any ? bracing.Judge(l, supports)
                : new([.. line.Nodes.Select((_, i) => i == 0 || i == line.Nodes.Count - 1 ? new Hold(true, true, true, true, true) : default)], null, null);
            all[l] = ([.. Cut(line, found)], any ? [.. Doubts(line, found.Holds)] : []);
        });
        findings.AddRange(all.SelectMany(f => f.Findings));
        return [.. all.SelectMany(f => f.Runs)];

        IEnumerable<Run> Cut(Line line, Judgement found)
        {
            Hold[] holds = found.Holds;
            int start = 0;
            for (int end = 1; end < line.Nodes.Count; end++)
            {
                if (end < line.Nodes.Count - 1 && !Whole(line, holds[end]))
                {
                    continue;
                }
                foreach (var part in line.Links.Take(end).Skip(start).GroupBy(k => k.Piece.Source!))
                {
                    Run run = Stretch(line, found, start, end, physical[part.Key], [.. part], mirrored: false);
                    Run longer = Stretch(line, found, start, end, physical[part.Key], [.. part], mirrored: true);
                    yield return longer.Mirrored ? run with { Mirror = longer } : run;
                }
                start = end;
            }
        }

        // Held in every way that counts for a beam or for a column.
        static bool Whole(Line line, Hold h) => h.Side && h.Rise && (h.Firm || !line.Lies);

        Run Stretch(Line line, Judgement found, int start, int end, PhysicalMember source, Link[] own, bool mirrored)
        {
            Hold[] holds = found.Holds;
            // An end that does not stay in place counts as the middle of a longer member.
            double before = mirrored ? Beyond(start, 1) : 0, after = mirrored ? Beyond(end, -1) : 0;
            double length = before + line.At[end] - line.At[start] + after;
            bool back = own[0].Turned;
            (Vec3 x, Vec3 y, Vec3 z) = Axes(own[0].Piece);
            Dictionary<string, Place> places = line.Links.Select((k, i) =>
            {
                double from = Seen(line.At[i]), to = Seen(line.At[i + 1]);
                (Vec3 px, Vec3 py, Vec3 pz) = Axes(k.Piece);
                return new Place(k.Piece, Math.Min(from, to), line.At[i + 1] - line.At[i], k.Turned != back, In(px), In(py), In(pz));
            }).ToDictionary(p => p.Piece.Id);
            Member[] pieces_ = [.. (back ? own.Reverse() : own).Select(k => k.Piece)];
            bool looseStart = start == 0 && !holds[0].Joined, looseEnd = end == holds.Length - 1 && !holds[^1].Joined;
            (double[] heldAlongY, double[] heldAlongZ) = (Points(h => Along(y, h)), Points(h => Along(z, h)));
            return new(Name(source.Id, pieces_), source, pieces_, [.. pieces_.Select(p => Math.Max(0, places[p.Id].From))], length,
                line.Links.Take(end).Skip(start).All(k => floored.Contains(k.Piece.Id)),
                (back ? looseEnd : looseStart) ? MemberEnd.Start : (back ? looseStart : looseEnd) ? MemberEnd.End : null)
            {
                HeldAlongY = heldAlongY,
                HeldAlongZ = heldAlongZ,
                LengthAlongY = Buckling(y, heldAlongY, s => s.Iz),
                LengthAlongZ = Buckling(z, heldAlongZ, s => s.Iy),
                HeldFromTurning = Points(h => h.Turn),
                Braces = Points(h => h.Firm),
                Real = back ? (after, length - before) : (before, length - after),
                Line = [.. places.Values.OrderBy(p => p.From)],
                Spans = [.. Sagging().Where(s => s.To > places[pieces_[0].Id].From + 1e-6 && s.From < places[pieces_[^1].Id].To - 1e-6)],
            };

            // From the start of the line to the start of the run, in its direction.
            double Seen(double place) => back ? length - (before + place - line.At[start]) : before + place - line.At[start];

            Vec3 In(Vec3 v) => new(v.Dot(x), v.Dot(y), v.Dot(z));

            bool Along(Vec3 d, Hold h) => Math.Abs(d.Dot(line.Side)) > Bracing.Same ? h.Side : Math.Abs(d.Dot(line.Rise)) > Bracing.Same ? h.Rise : h.Side && h.Rise;

            // The length of a pinned column that buckles under the same force as this one does with the help it has.
            double Buckling(Vec3 d, double[] held, Func<Section, double> inertia)
            {
                double longest = Longest(held, length);
                double[][] factors = [.. new[] { (Along: line.Side, Factors: found.Side), (Along: line.Rise, Factors: found.Rise) }
                    .Where(f => f.Factors is not null && Math.Abs(f.Along.Dot(d)) > 1 - Bracing.Same).Select(f => f.Factors!)];
                if (factors.Length == 0)
                {
                    return longest;
                }
                // The check compares the greatest compression in the run with one strength, so this has to be the critical value of the same force.
                double[] press = [.. own.Select(k => bracing.Compression(k.Piece)).Aggregate((a, b) => [.. a.Zip(b, Math.Max)])];
                // Combinations that hardly press this column tell how others buckle.
                double[] forces = [.. press.SelectMany((p, c) => p > 0 && p >= press.Max() / 2 ? factors.Select(f => f[c] * p) : [])];
                double equivalent = forces.Length > 0 && forces.Min() > 0
                    ? Math.PI * Math.Sqrt(own.Min(k => k.Piece.Material.E * inertia(k.Piece.Section)) / forces.Min()) : length;
                return Math.Min(longest, Math.Max(equivalent, Longest(Points(h => h.Joined), length)));
            }

            double Beyond(int node, int step)
            {
                if (!line.Lies || (node != 0 && node != holds.Length - 1) || !holds[node].Joined || holds[node].Firm)
                {
                    return 0;
                }
                int next = node + step;
                while (next != start && next != end && !holds[next].Firm)
                {
                    next += step;
                }
                return Math.Abs(line.At[next] - line.At[node]);
            }

            double[] Points(Func<Hold, bool> held)
            {
                SortedSet<double> points = [];
                for (int i = start; i <= end; i++)
                {
                    if (held(holds[i]))
                    {
                        double place = line.At[i];
                        points.Add(Seen(place));
                        points.Add(Seen(2 * line.At[start] - place));
                        points.Add(Seen(2 * line.At[end] - place));
                    }
                }
                return [.. points.Where(p => p > 1e-6 * length && p < (1 - 1e-6) * length)];
            }

            IEnumerable<SagSpan> Sagging()
            {
                int[] up = [.. Enumerable.Range(0, holds.Length).Where(i => line.Lies ? holds[i].Rise : i == start || i == end)];
                // Supports that sink together, like those along a truss, would hide it between neighbours. So every pair counts.
                for (int a = 0; a < up.Length; a++)
                {
                    for (int b = a + 1; b < up.Length; b++)
                    {
                        yield return Between(line.At[up[a]], line.At[up[b]], true, true);
                    }
                }
                if (line.Lies && up[0] > 0)
                {
                    yield return Between(0, line.At[up[0]], false, true);
                }
                if (line.Lies && up[^1] < holds.Length - 1)
                {
                    yield return Between(line.At[up[^1]], line.Length, true, false);
                }
            }

            SagSpan Between(double from, double to, bool heldFrom, bool heldTo) =>
                back ? new(Seen(to), Seen(from), heldTo, heldFrom) : new(Seen(from), Seen(to), heldFrom, heldTo);
        }

        string Name(string source, Member[] own)
        {
            string[] all = [.. pieces[source]];
            int first = Array.IndexOf(all, own[0].Id);
            return own.Length == all.Length ? source : own.Length == 1 ? own[0].Id : $"{source}/{first + 1}-{first + own.Length}";
        }

        (Vec3, Vec3, Vec3) Axes(Member m)
        {
            Vec3 x = Line.Axis(m, at).Normalized(), y = m.Up.Cross(x).Normalized();
            return (x, y, x.Cross(y));
        }

        // What a reader would not expect from the drawing.
        IEnumerable<Finding> Doubts(Line line, Hold[] holds)
        {
            foreach (int i in new[] { 0, holds.Length - 1 })
            {
                if (line.Lies && holds[i].Joined && !holds[i].Firm)
                {
                    yield return new(Severity.Warning, "end-not-held", Member(i), FormattableString.Invariant(
                        $"What {Called(i)} is joined to at {Where(i)} neither keeps it in place sideways nor from rolling over. Its results are for an end that is held. They only count if it also passes as if it went on beyond that end for as long again."));
                }
            }
            int[] idle = [.. Enumerable.Range(1, holds.Length - 2).Where(i => holds[i].Joined && !(line.Lies ? holds[i].Firm : holds[i].Side && holds[i].Rise))];
            if (idle.Length > 0)
            {
                yield return new(Severity.Note, "joint-is-no-brace", Member(idle[0]), FormattableString.Invariant(
                    $"{Called(idle[0])} is not held sideways{(line.Lies ? "" : ", or not in both directions,")} by what joins it at {string.Join(", ", idle.Take(3).Select(Where))}{(idle.Length > 3 ? $" and {idle.Length - 3} more places" : "")}: that gives way too easily itself. {(line.Lies ? "The unbraced length goes on past it." : "The buckling length goes on past it, less as much as the joint helps.")}"));
            }

            string Member(int i) => line.Links[Math.Max(0, i - 1)].Piece.Source!;

            string Called(int i) => physical[Member(i)].Name;

            string Where(int i) => FormattableString.Invariant($"({at[line.Nodes[i]].X:0.0}, {at[line.Nodes[i]].Y:0.0}, {at[line.Nodes[i]].Z:0.0})");
        }
    }

    /// <summary>The longest stretch between points that are held, the ends included.</summary>
    public static double Longest(IReadOnlyList<double> held, double length)
    {
        double longest = 0, last = 0;
        foreach (double at in held.Append(length))
        {
            longest = Math.Max(longest, at - last);
            last = at;
        }
        return longest;
    }
}
