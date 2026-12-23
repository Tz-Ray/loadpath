using Loadpath.Model;

namespace Loadpath.Joining.Tests.Measuring;

/// <summary>How the buildings are drawn and joined for a measurement.</summary>
internal sealed record Setting(double Sloppiness)
{
    public double Slack { get; init; } = 1;

    public bool CutBack { get; init; } = true;

    public bool WithBaseline { get; init; }
}

/// <summary>What was measured on a number of generated buildings.</summary>
internal sealed class Measurement
{
    private readonly Dictionary<double, Tally> ends = [], endsAndAxes = [], endsJoints = [], endsAndAxesJoints = [];

    public int Members { get; private set; }

    public Tally Connections { get; private set; }

    public Tally Joints { get; private set; }

    public Tally Bases { get; private set; }

    /// <summary>Connections by the roles of the two members.</summary>
    public SortedDictionary<string, Tally> ByRoles { get; } = [];

    /// <summary>Pairs that must stay apart: how many there were, and how many were joined all the same.</summary>
    public (int Joined, int All) Strangers { get; private set; }

    /// <summary>Decisions that name a member or none, by tenths of confidence: how many were right, of how many.</summary>
    public (int Right, int All)[] ByConfidence { get; } = new (int, int)[10];

    public List<string> Mistakes { get; } = [];

    public static Measurement Of(Action<Sketch> family, IEnumerable<int> seeds, Setting setting)
    {
        var measurement = new Measurement();
        foreach (int seed in seeds)
            measurement.Add(Buildings.Draw(family, seed, setting.Sloppiness, setting.CutBack), setting, seed);
        return measurement;
    }

    public static Measurement operator +(Measurement a, Measurement b)
    {
        var sum = new Measurement();
        foreach (Measurement m in new[] { a, b })
        {
            sum.Members += m.Members;
            sum.Connections += m.Connections;
            sum.Joints += m.Joints;
            sum.Bases += m.Bases;
            sum.Strangers = (sum.Strangers.Joined + m.Strangers.Joined, sum.Strangers.All + m.Strangers.All);
            sum.Mistakes.AddRange(m.Mistakes);
            Pour(m.ends, sum.ends);
            Pour(m.endsAndAxes, sum.endsAndAxes);
            Pour(m.endsJoints, sum.endsJoints);
            Pour(m.endsAndAxesJoints, sum.endsAndAxesJoints);
            foreach ((string roles, Tally tally) in m.ByRoles)
                sum.ByRoles[roles] = sum.ByRoles.GetValueOrDefault(roles) + tally;
            for (int i = 0; i < 10; i++)
                sum.ByConfidence[i] = (
                    sum.ByConfidence[i].Right + m.ByConfidence[i].Right, sum.ByConfidence[i].All + m.ByConfidence[i].All);
        }

        return sum;
    }

    /// <summary>The baseline with the tolerance that turned out best for its connections.</summary>
    public (double Tolerance, Tally Connections, Tally Joints) Best(bool snapToAxes)
    {
        (Dictionary<double, Tally> connections, Dictionary<double, Tally> joints) = snapToAxes ? (endsAndAxes, endsAndAxesJoints)
            : (ends, endsJoints);
        (double tolerance, Tally best) = connections.MaxBy(t => t.Value.F1);
        return (tolerance, best, joints[tolerance]);
    }

    /// <summary>F1 of the connections that snapping to axes finds with a given tolerance.</summary>
    public double Snapping(double tolerance) => endsAndAxes[tolerance].F1;

    private static void Pour(Dictionary<double, Tally> from, Dictionary<double, Tally> into)
    {
        foreach ((double tolerance, Tally tally) in from)
            into[tolerance] = into.GetValueOrDefault(tolerance) + tally;
    }

    private void Add(Drawing drawing, Setting setting, int seed)
    {
        JoinedModel joined = Joiner.Join(drawing.Model, Make.Options with { Slack = setting.Slack });
        Score score = Score.Of(joined, drawing.Truth);
        Members += drawing.Model.Members.Count;
        Connections += score.Connections;
        Joints += score.Joints;
        Bases += score.Bases;

        Dictionary<string, MemberRole> role = drawing.Model.Members.ToDictionary(m => m.Id, m => m.Role);
        HashSet<(string, string)> there = Score.Pairs(drawing.Truth), found = Score.Pairs(Truth.Draft(joined));
        foreach ((string a, string b) in there.Union(found))
        {
            bool isThere = there.Contains((a, b)), isFound = found.Contains((a, b));
            string roles = Roles(role[a], role[b]);
            ByRoles[roles] = ByRoles.GetValueOrDefault(roles) + new Tally(
                isThere && isFound ? 1 : 0, isThere ? 0 : 1, isFound ? 0 : 1);
            if (isThere != isFound)
                Mistakes.Add($"seed {seed}: {roles} {a} {b} {(isThere ? "missed" : "extra")}");
        }

        foreach (string based in Truth.Draft(joined).Bases.Except(drawing.Truth.Bases))
            Mistakes.Add($"seed {seed}: base {based} extra");
        foreach (string based in drawing.Truth.Bases.Except(Truth.Draft(joined).Bases))
            Mistakes.Add($"seed {seed}: base {based} missed");

        int wrong = drawing.Strangers.Count(
            s => found.Contains(string.CompareOrdinal(s.Item1, s.Item2) < 0 ? s : (s.Item2, s.Item1)));
        Strangers = (Strangers.Joined + wrong, Strangers.All + drawing.Strangers.Count);

        foreach (JointDecision decision in joined.Decisions.Where(d => d.JoinedTo is not null))
        {
            (string, string) pair = string.CompareOrdinal(decision.Member, decision.JoinedTo) < 0
                ? (decision.Member, decision.JoinedTo!) : (decision.JoinedTo!, decision.Member);
            ref (int Right, int All) bin = ref ByConfidence[Math.Min(9, (int)(10 * decision.Confidence))];
            bin = (bin.Right + (there.Contains(pair) ? 1 : 0), bin.All + 1);
        }

        if (!setting.WithBaseline)
            return;
        var scripts = new Baseline(drawing.Model);
        foreach (double tolerance in Baseline.Tolerances)
        {
            Score plain = Score.Of(scripts.Join(tolerance, snapToAxes: false), drawing.Truth);
            Score better = Score.Of(scripts.Join(tolerance, snapToAxes: true), drawing.Truth);
            ends[tolerance] = ends.GetValueOrDefault(tolerance) + plain.Connections;
            endsJoints[tolerance] = endsJoints.GetValueOrDefault(tolerance) + plain.Joints;
            endsAndAxes[tolerance] = endsAndAxes.GetValueOrDefault(tolerance) + better.Connections;
            endsAndAxesJoints[tolerance] = endsAndAxesJoints.GetValueOrDefault(tolerance) + better.Joints;
        }
    }

    private static string Roles(MemberRole a, MemberRole b) => (a, b) switch
    {
        (MemberRole.Brace, _) or (_, MemberRole.Brace) => "brace to any",
        (MemberRole.Column, MemberRole.Column) => "column to column",
        (MemberRole.Beam, MemberRole.Beam) => "beam to beam",
        _ => "beam to column",
    };
}
