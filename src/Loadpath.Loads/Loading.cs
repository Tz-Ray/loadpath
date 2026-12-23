using System.Globalization;
using Loadpath.Model;

namespace Loadpath.Loads;

public enum Design
{
    /// <summary>Load and resistance factor design: factored loads.</summary>
    Lrfd,

    /// <summary>Allowable strength design: loads as they are.</summary>
    Asd,
}

/// <summary>What stands on the building and pushes against it. Pressures are in pascals; 0 leaves a load out.</summary>
public sealed record LoadingOptions
{
    /// <summary>Permanent load of a floor without the frame's own weight, which is always included.</summary>
    public double FloorDead { get; init; }

    public double FloorLive { get; init; }

    public double RoofDead { get; init; }

    public double RoofLive { get; init; }

    /// <summary>Pressure on the outline of the building, windward and leeward together.</summary>
    public double Wind { get; init; }

    /// <summary>Earthquake base shear as a share of the dead weight.</summary>
    public double SeismicCoefficient { get; init; }

    /// <summary>How much more the upper storeys are shaken: 1 for stiff buildings to 2 for slender ones.</summary>
    public double SeismicExponent { get; init; } = 1;

    /// <summary>
    /// Sideways share of the gravity loads that stands for a frame that is not perfectly plumb. 0.002 follows C2.2b of
    /// AISC 360-16. Applied where no other sideways load acts.
    /// </summary>
    public double Notional { get; init; } = 0.002;

    public Span Span { get; init; }

    /// <summary>Whether flat floors with bays move sideways as rigid plates.</summary>
    public bool RigidFloors { get; init; } = true;

    /// <summary>Points in bays without a floor; see <see cref="Floors.Find"/>.</summary>
    public IReadOnlyList<Vec3> Openings { get; init; } = [];

    public Design Design { get; init; }
}

/// <param name="Notes">What was assumed, for the report.</param>
public sealed record LoadedFrame(AnalysisModel Model, IReadOnlyList<Level> Levels, IReadOnlyList<Finding> Findings, IReadOnlyList<string> Notes);

/// <summary>Puts loads on a frame and combines them.</summary>
public static class Loading
{
    private const double Gravity = 9.80665;

    /// <param name="storey">Name of the storey a member belongs to, or null.</param>
    /// <param name="name">What people call a member, for messages.</param>
    public static LoadedFrame Apply(
        AnalysisModel frame, Func<Member, bool> isBeam, Func<Member, string?> storey, LoadingOptions options, Func<Member, string>? name = null)
    {
        IReadOnlyList<Level> levels = Floors.Find(frame, isBeam, storey, options.Span, options.Openings);
        List<Finding> findings = [.. new FloorFindings(frame, levels, options, name ?? (m => m.Source ?? m.Id)).Of(isBeam)];

        List<LoadCase> cases = [new LoadCase("D", Pressure(levels, options.FloorDead, options.RoofDead), SelfWeight: 1)];
        Add("L", Pressure(levels, options.FloorLive, 0));
        Add("Lr", Pressure(levels, 0, options.RoofLive));
        LoadCase[] gravity = [.. cases];

        Weights weights = new(frame);
        Dictionary<string, double> dead = weights.Of(cases[0]);
        string[] directions = ["X", "Y"];
        foreach (string d in directions)
        {
            Add("W" + d, Wind(frame, levels, dead, options.Wind, Unit(d)));
        }
        foreach (string d in directions)
        {
            Add("E" + d, Earthquake(frame, dead, options, Unit(d)));
        }
        if (options.Notional > 0)
        {
            foreach (LoadCase g in gravity)
            {
                foreach (string d in directions)
                {
                    Add($"N{d}({g.Name})", [.. weights.Of(g).Select(w => new NodeLoad(w.Key, options.Notional * w.Value * Unit(d)))]);
                }
            }
        }

        List<Diaphragm> floors = [];
        if (options.RigidFloors)
        {
            HashSet<string> held = [.. frame.Nodes.Where(n => n.Fixed != Freedoms.None).Select(n => n.Id)];
            foreach (Level level in levels.Where(l => l.IsFlat && l.Bays.Count > 0))
            {
                string[] nodes = [.. level.Nodes.Where(n => !held.Contains(n))];
                if (nodes.Length > 1)
                {
                    floors.Add(new Diaphragm($"{level.Name} (floor {floors.Count + 1})", nodes));
                }
            }
        }
        AnalysisModel model = frame with { Cases = cases, Combinations = Combine([.. cases.Select(c => c.Name)], options.Design), Diaphragms = floors };
        return new LoadedFrame(model, levels, findings, Notes(options, floors.Count));

        void Add(string name, IReadOnlyList<Load> loads)
        {
            if (loads.Count > 0)
            {
                cases.Add(new LoadCase(name, loads));
            }
        }
    }

    private static Vec3 Unit(string direction) => direction == "X" ? Vec3.UnitX : Vec3.UnitY;

    private static List<Load> Pressure(IReadOnlyList<Level> levels, double onFloors, double onRoofs)
    {
        List<Load> loads = [];
        foreach (Bay bay in levels.SelectMany(l => l.Bays))
        {
            double p = bay.IsRoof ? onRoofs : onFloors;
            if (p != 0)
            {
                loads.AddRange(bay.Shares.Select(s => new LineLoad(s.Member, new Vec3(0, 0, -p * s.WidthFrom), new Vec3(0, 0, -p * s.WidthTo), s.From, s.To)));
            }
        }
        return loads;
    }

    /// <summary>
    /// Each level takes the wind on half the storey above and half the one below, over the width it presents, and passes it to
    /// its nodes in proportion to their weight.
    /// </summary>
    private static List<Load> Wind(AnalysisModel frame, IReadOnlyList<Level> levels, Dictionary<string, double> dead, double pressure, Vec3 direction)
    {
        Dictionary<string, Vec3> at = frame.Nodes.ToDictionary(n => n.Id, n => n.Position);
        Level[] floors = [.. levels.Where(l => l.Bays.Count > 0)];
        if (pressure == 0 || floors.Length == 0)
        {
            return [];
        }
        double ground = frame.Nodes.Min(n => n.Position.Z);
        Vec3 across = Vec3.UnitZ.Cross(direction);
        List<Load> loads = [];
        foreach (Level level in floors.Where(l => l.Elevation > ground + 0.5))
        {
            Level[] near = [.. floors.Where(l => Overlap(l, level))];
            double above = near.Where(l => l.Elevation > level.Elevation + 1).Select(l => l.Elevation).DefaultIfEmpty(level.Elevation).Min();
            double below = near.Where(l => l.Elevation < level.Elevation - 1).Select(l => l.Elevation).DefaultIfEmpty(ground).Max();
            double[] places = [.. level.Nodes.Select(n => at[n].Dot(across))];
            double force = pressure * (above - below) / 2 * (places.Max() - places.Min());
            string[] free = [.. level.Nodes.Where(dead.ContainsKey)];
            double weight = free.Sum(n => dead[n]);
            loads.AddRange(free.Select(n => new NodeLoad(n, force * dead[n] / weight * direction)));
        }
        return loads;

        bool Overlap(Level a, Level b)
        {
            foreach (Vec3 axis in new[] { Vec3.UnitX, Vec3.UnitY })
            {
                if (a.Nodes.Max(n => at[n].Dot(axis)) <= b.Nodes.Min(n => at[n].Dot(axis)) || b.Nodes.Max(n => at[n].Dot(axis)) <= a.Nodes.Min(n => at[n].Dot(axis)))
                {
                    return false;
                }
            }
            return true;
        }
    }

    /// <summary>The equivalent static forces: base shear spread by weight times a power of height.</summary>
    private static List<Load> Earthquake(AnalysisModel frame, Dictionary<string, double> dead, LoadingOptions options, Vec3 direction)
    {
        if (options.SeismicCoefficient == 0)
        {
            return [];
        }
        double ground = frame.Nodes.Min(n => n.Position.Z);
        Dictionary<string, double> share = frame.Nodes.Where(n => dead.ContainsKey(n.Id))
            .ToDictionary(n => n.Id, n => dead[n.Id] * Math.Pow(n.Position.Z - ground, options.SeismicExponent));
        double shear = options.SeismicCoefficient * dead.Values.Sum();
        double sum = share.Values.Sum();
        return [.. share.Where(s => s.Value > 0).Select(s => new NodeLoad(s.Key, shear * s.Value / sum * direction))];
    }

    /// <summary>Works out how much of a gravity load each node above the ground carries, by the lever rule.</summary>
    private sealed class Weights(AnalysisModel frame)
    {
        private readonly Dictionary<string, Vec3> at = frame.Nodes.ToDictionary(n => n.Id, n => n.Position);
        private readonly HashSet<string> held = [.. frame.Nodes.Where(n => n.Fixed != Freedoms.None).Select(n => n.Id)];
        private readonly Dictionary<string, Member> members = frame.Members.ToDictionary(m => m.Id);

        public Dictionary<string, double> Of(LoadCase load)
        {
            Dictionary<string, double> weight = [];
            foreach (LineLoad l in load.Loads.OfType<LineLoad>())
            {
                Member m = members[l.Member];
                double total = -(l.AtFrom.Z + l.AtTo.Z) / 2 * (l.To - l.From);
                if (total != 0)
                {
                    double place = l.From + (l.To - l.From) * (l.AtFrom.Z + 2 * l.AtTo.Z) / (3 * (l.AtFrom.Z + l.AtTo.Z));
                    Put(m, total, place / Length(m));
                }
            }
            if (load.SelfWeight != 0)
            {
                foreach (Member m in frame.Members)
                {
                    Put(m, load.SelfWeight * Gravity * m.Material.Density * m.Section.Area * Length(m), 0.5);
                }
            }
            return weight;

            void Put(Member m, double total, double place)
            {
                foreach ((string node, double part) in new[] { (m.Start, total * (1 - place)), (m.End, total * place) })
                {
                    if (part > 0 && !held.Contains(node))
                    {
                        weight[node] = weight.GetValueOrDefault(node) + part;
                    }
                }
            }
        }

        private double Length(Member m) => (at[m.End] + m.EndOffset - at[m.Start] - m.StartOffset).Length;
    }

    /// <summary>
    /// The basic combinations for strength of ASCE/SEI 7-16, section 2.3 for LRFD and 2.4 for ASD, as far as the load cases go.
    /// Earthquake forces are taken as they are, without vertical shaking or overstrength.
    /// </summary>
    internal static IReadOnlyList<Combination> Combine(IReadOnlyCollection<string> cases, Design design)
    {
        (double D, double L, double Lr, double W, double E)[] rows = design == Design.Lrfd
            ?
            [
                (1.4, 0, 0, 0, 0), (1.2, 1.6, 0.5, 0, 0), (1.2, 1, 1.6, 0, 0), (1.2, 0, 1.6, 0.5, 0), (1.2, 1, 0.5, 1, 0), (0.9, 0, 0, 1, 0),
                (1.2, 1, 0, 0, 1), (0.9, 0, 0, 0, 1),
            ]
            :
            [
                (1, 0, 0, 0, 0), (1, 1, 0, 0, 0), (1, 0, 1, 0, 0), (1, 0.75, 0.75, 0, 0), (1, 0, 0, 0.6, 0), (1, 0.75, 0.75, 0.45, 0),
                (0.6, 0, 0, 0.6, 0), (1, 0, 0, 0, 0.7), (1, 0.75, 0, 0, 0.525), (0.6, 0, 0, 0, 0.7),
            ];
        List<Combination> result = [];
        HashSet<string> known = [];
        foreach ((double d, double l, double lr, double w, double e) in rows)
        {
            List<(string Case, double Factor)> gravity = [.. new[] { ("D", d), ("L", l), ("Lr", lr) }.Where(t => t.Item2 != 0 && cases.Contains(t.Item1))];
            if (w != 0 || e != 0)
            {
                (string kind, double factor) = w != 0 ? ("W", w) : ("E", e);
                foreach (string direction in new[] { "X", "Y" })
                {
                    if (cases.Contains(kind + direction))
                    {
                        Put([.. gravity, (kind + direction, factor)]);
                        Put([.. gravity, (kind + direction, -factor)]);
                    }
                }
            }
            else if (gravity.Any(g => cases.Contains($"NX({g.Case})")))
            {
                foreach (string direction in new[] { "X", "Y" })
                {
                    foreach (double sign in new[] { 1.0, -1.0 })
                    {
                        Put([.. gravity, .. gravity.Select(g => ($"N{direction}({g.Case})", sign * g.Factor))]);
                    }
                }
            }
            else
            {
                Put(gravity);
            }
        }
        return result;

        void Put(List<(string Case, double Factor)> parts)
        {
            string name = "";
            foreach ((string c, double factor) in parts.Where(p => p.Case[0] != 'N'))
            {
                string sign = name.Length == 0 ? "" : factor < 0 ? " - " : " + ";
                name += sign + (Math.Abs(factor) == 1 ? "" : Math.Abs(factor).ToString(CultureInfo.InvariantCulture)) + c;
            }
            (string notional, double push) = parts.FirstOrDefault(p => p.Case[0] == 'N');
            if (notional is not null)
            {
                name += $" {(push < 0 ? "-" : "+")} N{notional[1]}";
            }
            if (known.Add(name))
            {
                result.Add(new Combination(name, parts.ToDictionary(p => p.Case, p => p.Factor)));
            }
        }
    }

    private static List<string> Notes(LoadingOptions o, int rigid)
    {
        List<string> notes =
        [
            FormattableString.Invariant($"Floor loads: {o.FloorDead / 1000:0.##} kPa dead and {o.FloorLive / 1000:0.##} kPa live on floors, {o.RoofDead / 1000:0.##} kPa dead and {o.RoofLive / 1000:0.##} kPa live on roofs, besides the frame's own weight. Live load is not reduced for large areas and acts on all bays at once."),
            o.Span switch
            {
                Span.OneWay => "Floors span one way, the shorter way across each bay.",
                Span.TwoWay => "Floors rest on the nearest beam. Bays with inward corners span one way.",
                _ => "Floors span the shorter way across bays more than 1.5 times as long as wide, and otherwise rest on the nearest beam.",
            },
        ];
        if (o.Wind > 0)
        {
            notes.Add(FormattableString.Invariant($"Wind: {o.Wind / 1000:0.##} kPa on the outline of the building along X and Y, in both directions."));
        }
        if (o.SeismicCoefficient > 0)
        {
            notes.Add(FormattableString.Invariant($"Earthquake: a base shear of {o.SeismicCoefficient:0.###} times the dead weight along X and Y, spread by weight and height to the power {o.SeismicExponent:0.##}."));
        }
        if (o.Notional > 0)
        {
            notes.Add(FormattableString.Invariant($"Out-of-plumb: {o.Notional:0.####} of the gravity loads act sideways in combinations without wind or earthquake."));
        }
        if (rigid > 0)
        {
            notes.Add($"{rigid} flat {(rigid == 1 ? "floor moves" : "floors move")} sideways as rigid plates. The axial forces that beams collect from the plate are therefore not known.");
        }
        return notes;
    }
}
