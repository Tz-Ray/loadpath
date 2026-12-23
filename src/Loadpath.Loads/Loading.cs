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
    /// AISC 360-16. It acts in every combination; where there is wind or earthquake, in the same direction.
    /// </summary>
    public double Notional { get; init; } = 0.002;

    public Span Span { get; init; }

    /// <summary>Whether flat floors with bays move sideways as rigid plates.</summary>
    public bool RigidFloors { get; init; } = true;

    /// <summary>Whether something outside the frame will keep the rigid floors in place. Only for messages.</summary>
    public bool FloorsHeld { get; init; }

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

    private static readonly string[] Directions = ["X", "Y"];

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
        Wind[] wind = options.Wind == 0 ? [] : [.. Directions.Select(d => Wind.Of(frame, levels, dead, options.Wind, Unit(d)))];
        foreach ((string d, Wind w) in Directions.Zip(wind))
        {
            Add("W" + d, w.Loads);
        }
        if (wind.Length > 0 && wind.All(w => w.Loads.Count == 0))
        {
            findings.Add(new(Severity.Error, "no-wind", "", "No beams lie above the ground, so no wind load could be placed."));
        }
        foreach (string d in Directions)
        {
            Add("E" + d, Earthquake(frame, dead, options, Unit(d)));
        }
        if (options.Notional > 0)
        {
            foreach (LoadCase g in gravity)
            {
                foreach (string d in Directions)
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
        return new LoadedFrame(model, levels, findings, Notes(options, floors.Count, wind));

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
    /// <remarks>
    /// C2.2b(4) of AISC 360-16 lets notional loads be left out beside wind and earthquake if the frame drifts at most 1.7 times as far
    /// on the deflected structure as in first order. They are always added here. That is allowed, it is on the safe side, and it
    /// needs no second set of combinations that depends on the outcome of the first. In a stiff frame they are small beside the wind.
    /// </remarks>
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
                foreach (string direction in Directions.Where(d => cases.Contains(kind + d)))
                {
                    foreach (int sign in new[] { 1, -1 })
                    {
                        Put([.. gravity, (kind + direction, sign * factor), .. Notional(gravity, direction, sign)]);
                    }
                }
            }
            else if (gravity.Any(g => cases.Contains($"NX({g.Case})")))
            {
                foreach (string direction in Directions)
                {
                    foreach (int sign in new[] { 1, -1 })
                    {
                        Put([.. gravity, .. Notional(gravity, direction, sign)]);
                    }
                }
            }
            else
            {
                Put(gravity);
            }
        }
        return result;

        IEnumerable<(string Case, double Factor)> Notional(List<(string Case, double Factor)> gravity, string direction, int sign) =>
            gravity.Select(g => ($"N{direction}({g.Case})", sign * g.Factor)).Where(n => cases.Contains(n.Item1));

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

    private static List<string> Notes(LoadingOptions o, int rigid, Wind[] wind)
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
        if (wind is [Wind x, Wind y])
        {
            notes.Add(FormattableString.Invariant($"Wind: {o.Wind / 1000:0.##} kPa on the outline of the frame along X and Y, in both Directions. Along X it meets {x.Outline:0} m² and along Y {y.Outline:0} m². The lower half of the lowest storey, {x.ToGround:0} and {y.ToGround:0} m², passes its load to the ground directly."));
        }
        if (o.SeismicCoefficient > 0)
        {
            notes.Add(FormattableString.Invariant($"Earthquake: a base shear of {o.SeismicCoefficient:0.###} times the dead weight along X and Y, spread by weight and height to the power {o.SeismicExponent:0.##}."));
        }
        if (o.Notional > 0)
        {
            notes.Add(FormattableString.Invariant($"Out-of-plumb: {o.Notional:0.####} of the gravity loads act sideways in every combination, in the direction of the wind or the earthquake if there is one."));
        }
        if (rigid > 0)
        {
            notes.Add($"{rigid} flat {(rigid == 1 ? "floor moves" : "floors move")} sideways as rigid plates. The axial forces that beams collect from the plate are therefore not known.");
        }
        return notes;
    }
}
