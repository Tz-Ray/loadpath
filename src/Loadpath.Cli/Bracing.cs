using Loadpath.Frames;
using Loadpath.Model;
using Loadpath.Steel;

namespace Loadpath.Cli;

/// <summary>What was found out about one node of a line: whether it stays where it is when the line wants to buckle.</summary>
/// <param name="Joined">Whether anything besides the line itself meets here.</param>
/// <param name="Side">Held along <see cref="Line.Side"/>.</param>
/// <param name="Rise">Held along <see cref="Line.Rise"/>. For a lying line that means that it is held up.</param>
/// <param name="Firm">Whether the flange in compression stays in place, whichever it is: the end of an unbraced length of a beam.</param>
/// <param name="Turn">Whether the line cannot turn about its own axis.</param>
internal readonly record struct Hold(bool Joined, bool Side, bool Rise, bool Firm, bool Turn);

/// <summary>What was found out about a line.</summary>
/// <param name="Holds">For each of its nodes.</param>
/// <param name="Side">
/// For a standing line with joints that help it but are too soft to hold it: for each combination, how many times its forces make the
/// line buckle along <see cref="Line.Side"/>. Null if there are no such joints.
/// </param>
/// <param name="Rise">The same along <see cref="Line.Rise"/>.</param>
internal sealed record Judgement(Hold[] Holds, double[]? Side, double[]? Rise);

/// <summary>
/// Finds out which joints brace a member, after Appendix 6 of AISC 360-16: not every member that touches a column holds it, for it may be
/// just as loose. docs/supports.md explains the method.
/// </summary>
/// <remarks>
/// The appendix lets the stiffness that a brace needs follow from a buckling analysis: 2/phi times what is needed at the least (6.1).
/// Its own formulas come from Winter's model, in which the compressed member is a chain of straight links with a hinge at every brace,
/// so that nothing but the braces keeps it straight. This does the same with the whole frame. All members get their hinges at the same
/// time, for members that lean on each other do not hold each other.
/// </remarks>
internal sealed class Bracing
{
    /// <summary>
    /// Springs, in newtons per metre and newton metres per radian, that keep what the hinges set loose from being without any
    /// solution. A brace is a thousand times as stiff.
    /// </summary>
    private const double Faint = 100;

    /// <summary>A compression, as a strain, that is always assumed. Without it anything would hold a member that has no load yet.</summary>
    private const double LeastStrain = 1e-5;

    /// <summary>
    /// The flange of a beam needs 10 where a column needs 8 (A-6-8 and A-6-4), because a load on top of the beam pushes it over as well.
    /// </summary>
    private const double OnTop = 10.0 / 8;

    /// <summary>A flexibility, in metres per newton, below which a point does not move at all.</summary>
    private const double Solid = 1e-13;

    /// <summary>Part of the stiffness that is counted on where the members themselves resist buckling, as in the analysis (C2.3).</summary>
    private const double Softened = 0.8;

    /// <summary>Two directions that differ by less than 18 degrees count as one here.</summary>
    public const double Same = 0.95;

    private readonly AnalysisModel model;
    private readonly IReadOnlyList<Line> lines;
    private readonly Dictionary<string, Node> nodes;
    private readonly Dictionary<string, Vec3> at;
    private readonly Dictionary<string, int> number;
    private readonly Dictionary<string, string> plates;
    private readonly HashSet<string> springs;
    private readonly ILookup<string, (Member Piece, Vec3 Axis, int Line)> meeting;
    private readonly bool[] lies;

    /// <summary>How many times the stiffness that is needed at the least: against movement, 2/phi or 2 Omega, and against twist (A-6-11).</summary>
    private readonly double needed, twist;

    /// <summary>For each strength combination and piece: greatest compression, and that of a flange from bending about the strong axis.</summary>
    private readonly (double Whole, double Flange)[][] compression;

    /// <summary>The greatest moment about the strong axis in each piece.</summary>
    private readonly double[] bending;

    /// <summary>With a hinge at every joint and at the ends of the lines. What holds here holds without any help from the members' own stiffness.</summary>
    private readonly FrameAnalysis? hinged;

    /// <summary>The same, but the standing lines go through their joints without hinges, as they do in reality.</summary>
    private readonly FrameAnalysis? straight;

    /// <summary>
    /// With hinges in the lying lines only. A column that a beam rests on holds it by its bending, since it does not buckle along with
    /// the beam's flange. Other beams may do so.
    /// </summary>
    private readonly FrameAnalysis? upright;

    /// <summary>The frame as it is.</summary>
    private readonly FrameAnalysis? whole;

    /// <param name="strength">Second-order results for the strength combinations.</param>
    public Bracing(AnalysisModel model, IReadOnlyList<Line> lines, IReadOnlyList<AnalysisResult> strength, DesignMethod method)
    {
        (this.model, this.lines) = (model, lines);
        (needed, twist) = method == DesignMethod.Lrfd ? (2 / 0.75, 1 / 0.75) : (2 * 2.0, 3.0);
        nodes = model.Nodes.ToDictionary(n => n.Id);
        at = model.Nodes.ToDictionary(n => n.Id, n => n.Position);
        number = model.Members.Select((m, i) => (m.Id, i)).ToDictionary(p => p.Id, p => p.i);
        plates = model.Diaphragms.SelectMany(d => d.Nodes.Select(n => (Node: n, d.Id))).ToDictionary(p => p.Node, p => p.Id);
        springs = [.. model.Springs.Select(s => s.Node)];
        meeting = lines.SelectMany((line, i) => line.Links.SelectMany(l => new[] { l.Piece.Start, l.Piece.End }
            .Select(node => (Node: node, Item: (l.Piece, Line.Axis(l.Piece, at).Normalized(), i))))).ToLookup(p => p.Node, p => p.Item);
        lies = new bool[model.Members.Count];
        compression = [.. strength.Select(_ => new (double, double)[model.Members.Count])];
        bending = [.. model.Members.Select(m => strength.Select(r => r.Members[m.Id].Stations.Max(s => Math.Abs(s.Forces.My))).DefaultIfEmpty(0).Max())];
        foreach (Line line in lines)
        {
            foreach (Link link in line.Links)
            {
                lies[number[link.Piece.Id]] = line.Lies;
            }
            for (int c = 0; c < compression.Length; c++)
            {
                Compress(line, strength[c], compression[c]);
            }
        }
        (hinged, straight, upright) = Hinged();
        whole = With([]);
    }

    /// <summary>
    /// Whether something else than the line itself meets it at one of its nodes. A floor plate takes hold of a column. But a floor lies on
    /// a beam everywhere and not just where the beam happens to be spliced, so there it is up to the setting for that.
    /// </summary>
    private bool Joined(int line, string node) =>
        (plates.ContainsKey(node) && !lines[line].Lies) || springs.Contains(node) || nodes[node].Fixed != Freedoms.None || meeting[node].Any(m => m.Line != line);

    /// <summary>Finds the greatest compression in every piece of a line.</summary>
    private void Compress(Line line, AnalysisResult result, (double, double)[] into)
    {
        double[] moments = [.. line.Links.SelectMany(l => result.Members[l.Piece.Id].Stations).Select(s => s.Forces.My)];
        (double one, double other) = (Math.Max(0, moments.Max()), Math.Max(0, -moments.Min()));
        // Where the moment changes its sign, the flange that is held is in tension on part of the way: Cd in C-A-6-7.
        double both = one + other > 0 ? 1 + Math.Pow(Math.Min(one, other) / Math.Max(one, other), 2) : 1;
        foreach (Link link in line.Links)
        {
            IReadOnlyList<Station> stations = result.Members[link.Piece.Id].Stations;
            double arm = link.Piece.Section.Shape switch
            {
                IShape s => s.Depth - s.Flange,
                ChannelShape s => s.Depth - s.Flange,
                TeeShape s => s.Depth,
                _ => double.PositiveInfinity, // closed and solid sections hardly buckle sideways in bending
            };
            into[number[link.Piece.Id]] = (Math.Max(0, -stations.Min(s => s.Forces.N)), OnTop * both * stations.Max(s => Math.Abs(s.Forces.My)) / arm);
        }
    }

    private (FrameAnalysis? All, FrameAnalysis? Ends, FrameAnalysis? Lying) Hinged()
    {
        Dictionary<(string Piece, bool End), Freedoms> all = [], ends = [], lying = [];
        for (int l = 0; l < lines.Count; l++)
        {
            Line line = lines[l];
            // A rigid end would make a cantilever of the last link, which is the member's own stiffness again. So there is a hinge as well.
            Hinge(line.Links[0].Piece, line.Links[0].Turned, inside: false);
            Hinge(line.Links[^1].Piece, !line.Links[^1].Turned, inside: false);
            foreach (Link link in line.Links.Where((_, i) => i > 0 && Joined(l, line.Nodes[i])))
            {
                Hinge(link.Piece, link.Turned, inside: true);
            }

            void Hinge(Member piece, bool end, bool inside)
            {
                Freedoms bends = Bends(line, piece);
                all[(piece.Id, end)] = bends;
                if (line.Lies)
                {
                    lying[(piece.Id, end)] = bends;
                }
                if (line.Lies || !inside)
                {
                    ends[(piece.Id, end)] = bends;
                }
            }
        }
        return (With(all), With(ends), With(lying));
    }

    /// <summary>
    /// The ways in which a piece bends as its line gives way. A lying line is hinged only for movement to the side, for whether it is held
    /// up is another question, and a girder would lose what it carries.
    /// </summary>
    private Freedoms Bends(Line line, Member piece)
    {
        if (!line.Lies)
        {
            return Freedoms.RotY | Freedoms.RotZ;
        }
        Vec3 x = Line.Axis(piece, at).Normalized();
        Vec3 y = piece.Up.Cross(x).Normalized();
        return (Math.Abs(y.Dot(line.Rise)) > Same ? Freedoms.RotY : Freedoms.None) | (Math.Abs(x.Cross(y).Dot(line.Rise)) > Same ? Freedoms.RotZ : Freedoms.None);
    }

    /// <summary>
    /// Whether a member that meets a line resists its turning about an axis: it has to be rigidly joined, bend and not twist when the line
    /// turns, and be joined to something else.
    /// </summary>
    private bool Turns(Member piece, Vec3 axis, int line, string node, Vec3 about) =>
        (Release(piece, node) & Freedoms.Rotations) == 0 && axis.Cross(about).Length > 0.5 && lines[line].Nodes.Count(n => Joined(line, n)) > 1;

    private FrameAnalysis? With(Dictionary<(string Piece, bool End), Freedoms> hinges)
    {
        AnalysisModel changed = model with
        {
            Members =
            [
                .. model.Members.Select(m => m with
                {
                    StartRelease = m.StartRelease | hinges.GetValueOrDefault((m.Id, false)),
                    EndRelease = m.EndRelease | hinges.GetValueOrDefault((m.Id, true)),
                }),
            ],
            Springs = [.. model.Springs, .. model.Nodes.Select(n => new Spring(n.Id, Where(n, 0), Where(n, 3)))],
            Cases = [],
            Combinations = [],
        };
        try
        {
            return new FrameAnalysis(changed, 1);
        }
        catch (FrameException)
        {
            return null; // then nothing counts as held, which errs on the safe side
        }

        static Vec3 Where(Node node, int first) => new(Free(node, first), Free(node, first + 1), Free(node, first + 2));

        static double Free(Node node, int direction) => ((int)node.Fixed >> direction & 1) == 0 ? Faint : 0;
    }

    /// <summary>Judges every node of a line.</summary>
    /// <param name="supports">For a lying line, which nodes hold it up.</param>
    public Judgement Judge(int index, bool[] supports)
    {
        Line line = lines[index];
        bool[] joined = [.. line.Nodes.Select(n => Joined(index, n))];
        int[] joints = [.. Enumerable.Range(0, joined.Length).Where(i => joined[i])];
        if (joints.Length == 0)
        {
            return new(new Hold[joined.Length], null, null);
        }
        bool[] grips = [.. line.Nodes.Select(Grips)];
        if (!line.Lies)
        {
            ((HashSet<int> side, double[]? sideways), (HashSet<int> rise, double[]? upwards)) = (Column(index, joints, line.Side), Column(index, joints, line.Rise));
            return new([.. joined.Select((j, i) => new Hold(j, side.Contains(i), rise.Contains(i), side.Contains(i) && grips[i], grips[i] && (side.Contains(i) || rise.Contains(i))))], sideways, upwards);
        }
        (HashSet<int> still, HashSet<int> flange) = Beam(line, joints);
        HashSet<int> untwisted = Untwisted(line, joints);
        return new([.. joined.Select((j, i) =>
        {
            bool firm = untwisted.Contains(i) || (flange.Contains(i) && grips[i]);
            // Where nothing prevents twist, the same brace has to hold back the whole member and its flange (6.4).
            bool side = still.Contains(i) && (i == joints[0] || i == joints[^1] || untwisted.Contains(i) || flange.Contains(i));
            return new Hold(j, side, supports[i], firm, firm);
        })], null, null);

        // A post that is pinned to a beam holds one flange at the most, and lets the beam roll over.
        bool Grips(string node) => meeting[node].Any(m => m.Line != index && Math.Abs(m.Axis.Dot(line.Side.Cross(line.Rise))) < 0.87
            && (!line.Lies || lines[m.Line].Lies || (Release(m.Piece, node) & Freedoms.Rotations) == 0));
    }

    private static Freedoms Release(Member piece, string node) => piece.Start == node ? piece.StartRelease : piece.EndRelease;

    /// <summary>The greatest compression in a piece under each combination.</summary>
    public double[] Compression(Member piece) => [.. compression.Select(c => c[number[piece.Id]].Whole)];

    /// <summary>
    /// Finds the nodes that hold a standing line in one direction. Its outermost joints do: how they move against each other, with what
    /// that does to the column, is part of the second-order analysis, for which chapter C allows K = 1. If joints in between do not
    /// hold it, it also finds how many times the forces of each combination make the line buckle with what help it has.
    /// </summary>
    private (HashSet<int> Held, double[]? Critical) Column(int index, int[] joints, Vec3 d)
    {
        Line line = lines[index];
        HashSet<int> held = [joints[0], joints[^1], .. joints.Where(i => Grounded(line.Nodes[i]))];
        int[] open = [.. joints.Where(i => !held.Contains(i))];
        if (open.Length == 0)
        {
            return (held, null);
        }
        (double, double)[][] squeeze = [.. compression.Select(c => Squeeze(line, c, flanges: true))];
        held.UnionWith(hinged is null ? [] : Strong(open, some => Apart(hinged, some), squeeze));
        if (open.All(held.Contains) || hinged is null || straight is null)
        {
            return (held, null);
        }

        // The column's own stiffness, and with it that of the others that move along, is what the hinges take away. The rest is braces, which
        // have to have the same reserve here as those that hold.
        double[] critical = Winter.Critical(Apart(straight, open), Apart(hinged, open).Flexibility, squeeze, Softened, 1 / needed);
        Vec3 about = line.Side.Cross(line.Rise).Cross(d);
        if (whole is not null && open.Any(i => !held.Contains(i) && meeting[line.Nodes[i]].Any(m => m.Line != index && Turns(m.Piece, m.Axis, m.Line, line.Nodes[i], about))))
        {
            // In a rigid frame the beams bend with the column, and hold its ends too.
            critical = [.. Winter.Critical(Apart(whole, open), null, squeeze, Softened, Softened).Zip(critical, Math.Max)];
        }
        return (held, critical);

        // Pushes at some nodes, with the outermost joints pushing back.
        Pushes Apart(FrameAnalysis frame, int[] some) => frame.Push([.. some.Select(i =>
        {
            double part = Part(line, joints, i);
            return new NodeLoad[] { new(line.Nodes[i], d), new(line.Nodes[joints[0]], (part - 1) * d), new(line.Nodes[joints[^1]], -part * d) };
        })]);
    }

    /// <summary>
    /// Finds the nodes that hold a lying line sideways against its axial compression, and those that do so against the compression in
    /// its flange as well.
    /// </summary>
    private (HashSet<int> Still, HashSet<int> Flange) Beam(Line line, int[] joints)
    {
        HashSet<int> still = [joints[0], joints[^1], .. joints.Where(i => Grounded(line.Nodes[i]) || (OnPlate(joints[0], i) && OnPlate(joints[^1], i)))];
        if (upright is null)
        {
            return (still, []);
        }
        // Angles have their axes inclined and get no hinges, so their own stiffness would count as a brace.
        bool folds = line.Links.All(k => Bends(line, k.Piece) != Freedoms.None);
        Pushes alone = upright.Push([.. joints.Select(i => new[] { new NodeLoad(line.Nodes[i], line.Side) })]);

        int[] open = [.. joints.Where(i => folds && !still.Contains(i))];
        if (open.Length > 0)
        {
            still.UnionWith(Strong(open, some => alone.Mixed([.. some.Select(i => Shares(i, (0, 1 - Part(line, joints, i)), (joints.Length - 1, Part(line, joints, i))))]),
                [.. compression.Select(c => Squeeze(line, c, flanges: false))]));
        }

        // The analysis knows nothing of the flanges, so here the ends have to prove themselves too. But that a floor sways as a whole does
        // not matter to a beam. So movement is measured from the joint that moves least, on a floor plate if there is one.
        int first = Enumerable.Range(0, joints.Length).OrderByDescending(k => joints.Count(i => OnPlate(joints[k], i))).ThenBy(k => alone.Flexibility[k][k]).First();
        HashSet<int> flange = [joints[first], .. joints.Where(i => Grounded(line.Nodes[i]) || OnPlate(joints[first], i))];
        open = [.. joints.Where(i => folds && !flange.Contains(i))];
        if (open.Length > 0)
        {
            flange.UnionWith(Strong(open, some => alone.Mixed([.. some.Select(i => Shares(i, (first, 1)))]), [.. compression.Select(c => Squeeze(line, c, flanges: true))]));
        }
        return (still, flange);

        bool OnPlate(int a, int b) => plates.TryGetValue(line.Nodes[a], out string? plate) && plates.GetValueOrDefault(line.Nodes[b]) == plate;

        double[] Shares(int node, params (int Joint, double Part)[] back)
        {
            double[] shares = new double[joints.Length];
            shares[Array.IndexOf(joints, node)] = 1;
            foreach ((int joint, double part) in back)
            {
                shares[joint] -= part;
            }
            return shares;
        }
    }

    /// <summary>How far a node is on the way from the first joint to the last, between 0 and 1.</summary>
    private static double Part(Line line, int[] joints, int node) => (line.At[node] - line.At[joints[0]]) / (line.At[joints[^1]] - line.At[joints[0]]);

    /// <summary>
    /// Finds the joints that keep a beam from twisting, as a column does that it is connected to: equation A-6-11, with the two lengths
    /// beside a joint as the length that it has to serve, and Cb = 1.
    /// </summary>
    private HashSet<int> Untwisted(Line line, int[] joints)
    {
        Vec3 along = line.Side.Cross(line.Rise);
        List<int> stay = [.. joints];
        if (upright is null)
        {
            return [];
        }
        Pushes turns = upright.Push([.. joints.Select(i => new[] { new NodeLoad(line.Nodes[i], default, along) })]);
        Dictionary<int, double> stiffness = joints.Select((i, k) => (i, Value: 1 / Math.Max(turns.Flexibility[k][k], 1e-30))).ToDictionary(p => p.i, p => p.Value);
        while (stay.Count > 0)
        {
            (int weakest, double ratio) = stay.Select((node, k) =>
            {
                (int from, int to) = (k == 0 ? 0 : stay[k - 1], k == stay.Count - 1 ? line.Links.Count : stay[k + 1]);
                Link[] near = [.. line.Links.Take(to).Skip(from)];
                double moment = near.Max(l => bending[number[l.Piece.Id]]);
                double needs = twist * 2.4 * (line.At[to] - line.At[from]) * moment * moment / near.Min(l => l.Piece.Material.E * l.Piece.Section.Iz);
                return (node, needs > 0 ? stiffness[node] / needs : double.PositiveInfinity);
            }).MinBy(p => p.Item2);
            if (ratio >= 1)
            {
                break;
            }
            stay.Remove(weakest);
        }
        return [.. stay];
    }

    private bool Grounded(string node) => nodes[node].Fixed.HasFlag(Freedoms.Translations);

    /// <summary>
    /// What presses each piece of the frame sideways while this line gives way: of the line itself its compression, with that in its
    /// flange from bending. Members of the same kind count too, since they may lean on the same brace: other beams likewise, other
    /// columns without their flanges, for they move as a whole and the flange in tension makes up for the one in compression.
    /// </summary>
    private (double, double)[] Squeeze(Line own, (double Whole, double Flange)[] of, bool flanges)
    {
        (double Y, double Z)[] result = new (double, double)[of.Length];
        for (int m = 0; m < result.Length; m++)
        {
            result[m] = own.Lies && !lies[m] ? default : (of[m].Whole + (lies[m] && flanges ? of[m].Flange : 0), of[m].Whole);
        }
        foreach (Link link in own.Links)
        {
            int m = number[link.Piece.Id];
            double least = LeastStrain * link.Piece.Material.E * link.Piece.Section.Area;
            result[m] = (Math.Max(least, of[m].Whole + (flanges ? of[m].Flange : 0)), Math.Max(least, of[m].Whole));
        }
        return result;
    }

    /// <summary>Of some nodes, those that are stiff enough together.</summary>
    /// <param name="push">Makes the pushes at some of them.</param>
    private List<int> Strong(int[] open, Func<int[], Pushes> push, (double, double)[][] squeeze)
    {
        Pushes given = push(open);
        // What does not move at all needs no further look, and would divide by zero.
        int[] rest = [.. open.Where((_, k) => given.Flexibility[k][k] >= Solid)];
        if (rest.Length == 0)
        {
            return [.. open];
        }
        given = rest.Length == open.Length ? given : push(rest);
        return [.. open.Except(rest), .. Winter.Hold(given, squeeze, needed).Select(k => rest[k])];
    }
}

/// <summary>
/// Winter's model of a braced column, for any number of braces with any stiffness that may depend on each other: see 6.1 (b) and the
/// commentary on 6.2 of appendix 6. For one brace and for many it gives the 2P/L and 4P/L of equation C-A-6-5.
/// </summary>
/// <remarks>
/// With E for the stiffness of the braces and S for the softening by compression, both for movements of the braced points, the braces
/// hold up to the smallest factor f for which E - f S is no longer positive definite. The other points are free to move then, which is
/// awkward in E and S but leaves their inverses as they are: F, the flexibility, and H. In these the condition is that H - f F is
/// positive definite.
/// </remarks>
internal static class Winter
{
    /// <summary>Finds the braces that are stiff enough together, by leaving out the weakest until the rest is.</summary>
    /// <param name="pushes">One at each brace.</param>
    /// <param name="squeeze">The compression in each member of the frame, for each combination of loads.</param>
    /// <param name="needed">How many times the least stiffness is asked for.</param>
    /// <returns>Numbers of pushes.</returns>
    public static List<int> Hold(Pushes pushes, (double, double)[][] squeeze, double needed)
    {
        if (Softness(pushes, squeeze) is not (double[][] stiffness, double[][][] soft))
        {
            return [];
        }
        // Most do not get as far as they would have to if all others were fixed. That is quickly seen.
        List<int> stay = [.. Enumerable.Range(0, stiffness.Length).Where(k => soft.All(h => h[k][k] * stiffness[k][k] >= needed))];
        while (stay.Count > 0)
        {
            double[][] f = Part(pushes.Flexibility, stay);
            (double Share, int Weakest) worst = (0, -1);
            foreach (double[][] all in soft)
            {
                double[][] h = Part(all, stay);
                double[][] margin = [.. h.Select((row, i) => row.Select((v, j) => v - needed * f[i][j]).ToArray())];
                if (Root(margin) is null)
                {
                    (double Share, int Weakest) one = Weakest(f, h);
                    worst = one.Share > worst.Share ? one : worst;
                }
            }
            if (worst.Weakest < 0)
            {
                break;
            }
            stay.RemoveAt(worst.Weakest);
        }
        return stay;
    }

    /// <summary>For each combination, how many times its forces make a line buckle in a mix of the movements that the pushes cause.</summary>
    /// <param name="pushes">On the line without hinges.</param>
    /// <param name="hinged">The flexibility with hinges, when only the braces resist. Null if it makes no difference what resists.</param>
    /// <param name="own">What part of the members' own stiffness counts.</param>
    /// <param name="braces">What part of the braces' stiffness counts.</param>
    public static double[] Critical(Pushes pushes, double[][]? hinged, (double, double)[][] squeeze, double own, double braces)
    {
        if (Softness(pushes, squeeze) is (double[][] all, double[][][] soft) && Inverse(hinged ?? pushes.Flexibility) is double[][] bracing
            && Inverse([.. all.Select((row, i) => row.Select((v, j) => own * v + (braces - own) * bracing[i][j]).ToArray())]) is double[][] f)
        {
            return [.. soft.Select(h => 1 / Weakest(f, h).Share)];
        }
        return [.. squeeze.Select(_ => 0.0)];
    }

    /// <summary>
    /// E for all braces, and H for each combination. Null if the numbers make no sense, which cannot be for a line that is itself given
    /// some compression.
    /// </summary>
    private static (double[][] Stiffness, double[][][] Softness)? Softness(Pushes pushes, (double, double)[][] squeeze)
    {
        if (Inverse(pushes.Flexibility) is not double[][] stiffness)
        {
            return null;
        }
        // Movements that take one brace along by a metre and leave the others where they are.
        Pushes steps = pushes.Mixed(stiffness);
        double[][]?[] soft = [.. squeeze.Select(c => Inverse(steps.Softening(c)))];
        return soft.Contains(null) ? null : (stiffness, [.. soft.Select(h => h!)]);
    }

    /// <summary>
    /// The way in which the braces give way first, by repeated multiplication: the inverse of its factor, and the brace that has the
    /// greatest part in it.
    /// </summary>
    private static (double Share, int Weakest) Weakest(double[][] f, double[][] h)
    {
        double[][] root = Root(h)!;
        double[] x = [.. f.Select((row, i) => row[i] / h[i][i])];
        double[] moved = x;
        for (int step = 0; step < 15; step++)
        {
            moved = Times(f, x);
            x = Backward(root, Forward(root, [.. moved]));
            double size = x.Max(Math.Abs);
            x = [.. x.Select(v => v / size)];
        }
        moved = Times(f, x);
        double[] part = [.. x.Select((v, i) => v * moved[i])];
        return (part.Sum() / x.Zip(Times(h, x), (a, b) => a * b).Sum(), Array.IndexOf(part, part.Max()));
    }

    private static double[] Times(double[][] a, double[] x) => [.. a.Select(row => row.Zip(x, (p, q) => p * q).Sum())];

    private static double[][] Part(double[][] of, List<int> stay) => [.. stay.Select(r => stay.Select(c => of[r][c]).ToArray())];

    /// <summary>The inverse of a positive definite matrix, or null if it is not one.</summary>
    private static double[][]? Inverse(double[][] a)
    {
        if (Root(a) is not double[][] root)
        {
            return null;
        }
        return [.. a.Select((_, c) => Backward(root, Forward(root, [.. a.Select((_, r) => r == c ? 1.0 : 0)])))];
    }

    /// <summary>The lower triangle R with a = R R^T (Cholesky), or null if a is not positive definite.</summary>
    private static double[][]? Root(double[][] a)
    {
        int n = a.Length;
        double[][] root = [.. a.Select(_ => new double[n])];
        for (int i = 0; i < n; i++)
        {
            for (int j = 0; j <= i; j++)
            {
                double sum = a[i][j];
                for (int k = 0; k < j; k++)
                {
                    sum -= root[i][k] * root[j][k];
                }
                if (i != j)
                {
                    root[i][j] = sum / root[j][j];
                }
                else if (sum > 1e-14 * a[i][i])
                {
                    root[i][i] = Math.Sqrt(sum);
                }
                else
                {
                    return null;
                }
            }
        }
        return root;
    }

    private static double[] Forward(double[][] root, double[] b)
    {
        for (int i = 0; i < b.Length; i++)
        {
            for (int k = 0; k < i; k++)
            {
                b[i] -= root[i][k] * b[k];
            }
            b[i] /= root[i][i];
        }
        return b;
    }

    private static double[] Backward(double[][] root, double[] b)
    {
        double[] x = [.. b];
        for (int i = x.Length - 1; i >= 0; i--)
        {
            for (int k = i + 1; k < x.Length; k++)
            {
                x[i] -= root[k][i] * x[k];
            }
            x[i] /= root[i][i];
        }
        return x;
    }
}
