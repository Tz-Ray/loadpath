using Loadpath.Model;

namespace Loadpath.Loads;

/// <summary>
/// Sorts beams into those that lie on one level. Beams that share a node hang together, but a stair, a ramp or a brace that the file
/// calls a beam must not make one level of two: seen from above they would lie on top of each other, and only one would get its load.
/// </summary>
internal sealed class Layers
{
    /// <summary>Beams that slope less than this, as a share of their length in plan, are floors or flat roofs.</summary>
    private const double Flat = 0.05;

    /// <summary>What lies this much above something else is on another level.</summary>
    internal const double Storey = 0.5;

    private const double Beside = 0.1;

    private readonly AnalysisModel frame;
    private readonly Dictionary<string, Vec3> at;
    private readonly Sets<string> sets = new();
    private readonly Dictionary<string, Layer> layers = [];
    private readonly HashSet<(Layer, Layer)> apart = [];

    private Layers(AnalysisModel frame, Dictionary<string, Vec3> at)
    {
        this.frame = frame;
        this.at = at;
    }

    private sealed class Layer
    {
        public List<Member> Beams { get; } = [];

        public HashSet<string> Nodes { get; } = [];

        /// <summary>The bays between its flat beams.</summary>
        public List<(List<Edge> Face, double Height)> Bays { get; } = [];
    }

    /// <returns>The beams of each level. Sloping beams that lead from one level to another are in none.</returns>
    public static List<List<Member>> Of(AnalysisModel frame, IReadOnlyList<Member> beams, Dictionary<string, Vec3> at)
    {
        Layers all = new(frame, at);
        foreach (Member m in beams.Where(m => all.Slope(m) <= Flat))
        {
            all.sets.Join(m.Start, m.End);
        }
        foreach (IGrouping<string, Member> flat in beams.Where(m => all.Slope(m) <= Flat).GroupBy(m => all.sets.Top(m.Start)))
        {
            Layer layer = new();
            layer.Beams.AddRange(flat);
            layer.Nodes.UnionWith(flat.SelectMany(m => new[] { m.Start, m.End }));
            double height = layer.Nodes.Average(n => at[n].Z);
            layer.Bays.AddRange(PlanarGraph.Faces([.. flat.Select(m => (Floors.Plan(at[m.Start]), Floors.Plan(at[m.End])))]).Select(f => (f, height)));
            all.layers.Add(flat.Key, layer);
        }
        foreach (Member m in beams.Where(m => all.Slope(m) > Flat).OrderBy(all.Slope))
        {
            all.Add(m);
        }
        return [.. all.layers.Values.Where(l => l.Beams.Count > 0).Select(l => l.Beams)];
    }

    private double Slope(Member m) => Math.Abs(at[m.End].Z - at[m.Start].Z) / (Floors.Plan(at[m.End]) - Floors.Plan(at[m.Start])).Length;

    private void Add(Member m)
    {
        (string foot, string head) = at[m.Start].Z < at[m.End].Z ? (m.Start, m.End) : (m.End, m.Start);
        (Layer low, Layer high) = (At(foot), At(head));
        if (low != high && (apart.Contains((low, high)) || LieOver(low, high) || LieOver(high, low)))
        {
            apart.Add((low, high));
            // Rafters that stand on the edge of a floor belong to the roof, unless something goes on above their feet. Then they are braces or stairs.
            if (high.Bays.Count == 0 && !frame.Nodes.Any(n => at[n.Id].Z > at[foot].Z + Storey && (at[n.Id] - at[foot]).Cross(Vec3.UnitZ).Length < Beside))
            {
                high.Beams.Add(m);
            }
            return;
        }
        if (low != high)
        {
            layers.Remove(sets.Top(foot));
            layers.Remove(sets.Top(head));
            sets.Join(foot, head);
            layers.Add(sets.Top(foot), high);
            high.Beams.AddRange(low.Beams);
            high.Nodes.UnionWith(low.Nodes);
            high.Bays.AddRange(low.Bays);
        }
        high.Beams.Add(m);
    }

    private Layer At(string node)
    {
        if (!layers.TryGetValue(sets.Top(node), out Layer? layer))
        {
            layers.Add(sets.Top(node), layer = new());
            layer.Nodes.Add(node);
        }
        return layer;
    }

    /// <summary>Whether a node of one lies above or below something of the other.</summary>
    private bool LieOver(Layer one, Layer other)
    {
        foreach (string node in one.Nodes)
        {
            Vec3 p = at[node];
            Point plan = Floors.Plan(p);
            if (other.Bays.Any(b => Math.Abs(b.Height - p.Z) > Storey && Floors.Contains(b.Face, plan))
                || other.Nodes.Any(n => Math.Abs(at[n].Z - p.Z) > Storey && (Floors.Plan(at[n]) - plan).Length < Beside)
                || other.Beams.Any(m => Passes(m, p, plan)))
            {
                return true;
            }
        }
        return false;
    }

    private bool Passes(Member m, Vec3 p, Point plan)
    {
        Point a = Floors.Plan(at[m.Start]), along = Floors.Plan(at[m.End]) - a;
        double t = (plan - a).Dot(along) / along.Dot(along);
        return t is >= 0 and <= 1 && (a + t * along - plan).Length < Beside && Math.Abs(at[m.Start].Z + t * (at[m.End].Z - at[m.Start].Z) - p.Z) > Storey;
    }
}
