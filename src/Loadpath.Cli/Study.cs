using System.Diagnostics;
using Loadpath.Frames;
using Loadpath.Joining;
using Loadpath.Loads;
using Loadpath.Model;
using Loadpath.Steel;

namespace Loadpath.Cli;

/// <summary>Everything found out about a building.</summary>
/// <param name="Results">
/// First-order results for the load cases and the service combinations, then second-order results for the strength combinations.
/// </param>
/// <param name="Unstable">Strength combinations under which the structure buckles, which leaves them without a result.</param>
internal sealed record StudyResult(
    string Title, PhysicalModel Building, JoinedModel Joined, AnalysisModel Model, IReadOnlyList<Level> Levels, IReadOnlyList<AnalysisResult> Results,
    IReadOnlyList<Run> Runs, IReadOnlyList<MemberCheck> Checks, IReadOnlyList<VibrationMode> Vibration, IReadOnlyList<BucklingMode> Buckling,
    string BucklingUnder, IReadOnlyList<string> Unstable, IReadOnlyList<string> Notes, IReadOnlyList<Finding> Findings)
{
    /// <summary>What came out for every member that could be read.</summary>
    public IReadOnlyDictionary<string, Verdict> Verdicts => Cli.Verdicts.Of(Building, Runs, Checks);

    /// <summary>
    /// Whether every member in the file was read, analysed under every combination, checked and passed. One that was left out, for
    /// whatever reason, stands in the way of that, also if it is only drawn twice: the file then says two things about one place. So does
    /// a wrong unit of length, with which nothing that was worked out means anything.
    /// </summary>
    public bool AllPassed => Unstable.Count == 0 && Building.Members.Count == Building.Read && Verdicts.Values.All(v => v == Verdict.Passed)
        && Advice.Units(Building) is null
        && Building.Findings.Concat(Joined.Findings).Concat(Findings).All(f => f.Severity != Severity.Error);

    /// <summary>
    /// The slowest way in which the building as a whole swings sideways, or null if no mode that was looked at moves enough of its mass.
    /// <see cref="Vibration"/> has the slowest of all modes instead, which are mostly those of single slack members.
    /// </summary>
    public VibrationMode? Sway { get; init; }
}

/// <summary>Takes a building from its drawn members to checked ones.</summary>
internal sealed class Study
{
    public const string ServicePrefix = "Service: ";

    /// <summary>Stiffness for strength checks, as a share of the elastic one: C2.3 of AISC 360-16.</summary>
    private const double Softened = 0.8;

    /// <summary>How often joints are made rigid before the rest is reported as unstable.</summary>
    private const int MostRounds = 30;

    /// <summary>
    /// Springs, in newtons per metre and newton metres per radian, that hold every node of a loose frame just enough for a calculation. What is loose then goes
    /// metres under its loads, while the rest hardly moves.
    /// </summary>
    private const double Barely = 1e3;

    /// <summary>Members that turn by more than this against each other, in radians, are loose. Under loads it is a hundredth of it at most.</summary>
    private const double Loose = 0.05;

    /// <summary>Stiffness of an imaginary prop, in newtons per metre: about that of a light brace.</summary>
    private const double PropStiffness = 1e7;

    /// <summary>Weight of a lattice member of which only the outline is known, in kilograms per metre: a light bar joist.</summary>
    private const double LatticeWeight = 10;

    /// <summary>A mode is one of the building if at least this share of its mass takes part, along X or Y.</summary>
    public const double RealShare = 0.1;

    /// <summary>How many of the slowest sideways modes are searched for one of the building.</summary>
    public const int SwayModes = 12;

    private readonly PhysicalModel building;
    private readonly Project project;
    private readonly Action<string> progress;
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly Materials materials;
    private readonly Dictionary<string, MaterialChoice> madeOf = [];
    private readonly Dictionary<(string, SectionShape), PrincipalSection> sections = [];
    private readonly Dictionary<string, double> turned = [];
    private readonly HashSet<string> openwork = [];
    private readonly List<Finding> findings = [];
    private readonly List<string> notes = [];
    private readonly List<(string Node, Freedoms Direction)> props = [];
    private HashSet<(string Member, MemberEnd End)> rigid = [];

    private Study(PhysicalModel building, Project project, Action<string> progress)
    {
        this.building = building;
        this.project = project;
        this.progress = progress;
        materials = new Materials(project.Materials);
    }

    /// <exception cref="UserException">The building cannot be analysed. The message says what to look at.</exception>
    public static StudyResult Run(PhysicalModel building, Project project, Action<string>? progress = null)
    {
        try
        {
            return new Study(building, project, progress ?? (_ => { })).Run();
        }
        catch (FrameException e)
        {
            throw Advice.For(e, building);
        }
        catch (AggregateException e) when (e.Flatten().InnerExceptions is [FrameException first, ..]) // from work done in parallel
        {
            throw Advice.For(first, building);
        }
    }

    /// <summary>Only reads and joins: what the connectivity report needs.</summary>
    public static JoinedModel Join(PhysicalModel building, Project project) =>
        new Study(building, project, _ => { }).Join();

    private StudyResult Run()
    {
        (JoinedModel joined, LoadedFrame loaded, FrameAnalysis stiff, FrameAnalysis soft) = MakeStable();
        rigid = [.. joined.Decisions.Where(d => d.Fixity == Fixity.Rigid).Select(d => (d.Member, d.End))];
        AnalysisModel model = loaded.Model;
        Step($"{model.Nodes.Count} nodes, {model.Members.Count} pieces, {stiff.Unknowns} unknowns, {model.Cases.Count} load cases, {model.Combinations.Count} combinations");

        List<AnalysisResult> results = [.. stiff.Linear(IsService)];
        Step("first-order analysis");

        Combination[] strength = [.. model.Combinations.Where(c => !IsService(c.Name))];
        AnalysisResult[] second = SecondOrder(soft, model, strength, out List<string> unstable);
        results.AddRange(second);
        ReportProps(model, second);
        Step("second-order analysis");

        AnalysisResult[] gravity = [.. results.Where(r => r.Name is "D" or "L" or "Lr")];
        List<Run> runs = Cli.Runs.Of(building, model, loaded.Levels, second, gravity, project.Method, IsChecked, findings);
        Step($"{runs.Count} stretches between supports and braces");
        List<MemberCheck> checks = Check(model, runs, results, second);
        Step($"{checks.Count} members checked");

        Dictionary<string, double> weight = new() { ["D"] = 1 };
        IReadOnlyList<VibrationMode> vibration = Try(() => stiff.Vibration(6, weight), "vibration");
        VibrationMode? sway = Try(() => stiff.Sway(SwayModes, weight), "sway").FirstOrDefault(m => Math.Max(m.MassShare.X, m.MassShare.Y) >= RealShare);
        (string bucklingUnder, IReadOnlyList<BucklingMode> buckling) = FirstToBuckle(stiff, strength);
        Step("vibration and buckling");

        notes.AddRange(loaded.Notes);
        AddNotes(strength.Length);
        findings.AddRange(loaded.Findings);
        return new(
            project.Title ?? Path.GetFileNameWithoutExtension(building.Source), building, joined, model, loaded.Levels, results, runs, checks, vibration,
            buckling, bucklingUnder, unstable, notes, findings)
        {
            Sway = sway,
        };
    }

    public static bool IsService(string combination) => combination.StartsWith(ServicePrefix, StringComparison.Ordinal);

    private JoinedModel Join()
    {
        JoiningOptions options = new(Properties)
        {
            BeamToColumn = Start(project.Joints.BeamToColumn),
            BeamToBeam = Start(project.Joints.BeamToBeam),
            ColumnBase = Start(project.Joints.ColumnBase),
            Slack = project.Joints.Slack,
        };
        JoinedModel joined = Joiner.Join(building, options);
        // Angles and the like bend about axes that are not parallel to their legs.
        return joined with { Members = [.. joined.Members.Select(m => turned.TryGetValue(m.Source!, out double angle) ? Turn(m, angle) : m)] };

        static Fixity Start(JointChoice choice) => choice == JointChoice.Rigid ? Fixity.Rigid : Fixity.Pinned;

        Member Turn(Member m, double angle)
        {
            Dictionary<string, Vec3> at = joined.Nodes.Where(n => n.Id == m.Start || n.Id == m.End).ToDictionary(n => n.Id, n => n.Position);
            Vec3 x = (at[m.End] + m.EndOffset - at[m.Start] - m.StartOffset).Normalized();
            Vec3 y = m.Up.Cross(x).Normalized();
            return m with { Up = Math.Cos(angle) * x.Cross(y) - Math.Sin(angle) * y };
        }
    }

    /// <summary>
    /// A rough section for a lattice girder: about 27 % of the material in each chord, 0.44 of the depth from the middle. For a
    /// 14K1 bar joist this is near what the Steel Joist Institute's load tables imply.
    /// </summary>
    private static Section Lattice(string name, SectionShape outline, double area)
    {
        IReadOnlyList<(double Y, double Z)> points = Sections.Outline(outline).Points;
        double depth = points.Max(p => p.Z) - points.Min(p => p.Z);
        double width = points.Max(p => p.Y) - points.Min(p => p.Y);
        double bending = 2 * 0.27 * area * Math.Pow(0.44 * depth, 2);
        double sideways = area * width * width / 16;
        return new Section(name, area, bending, sideways, sideways / 10, Shape: outline);
    }

    private (Section, Material) Properties(PhysicalMember member)
    {
        MaterialChoice choice = materials.Of(member.Material, member.Shape);
        madeOf[member.Id] = choice;
        string name = SectionNames.Of(member);
        if (member.OpenworkArea is double area)
        {
            openwork.Add(member.Id);
            return (Lattice(name, member.Shape, area > 0 ? area : LatticeWeight / choice.Material.Density), choice.Material);
        }
        if (!sections.TryGetValue((name, member.Shape), out PrincipalSection? section))
        {
            sections[(name, member.Shape)] = section = Sections.Principal(name, member.Shape);
        }
        if (section.Rotation != 0)
        {
            turned[member.Id] = section.Rotation;
        }
        return (section.Section, choice.Material);
    }

    /// <summary>
    /// Joins the building and finds joints with which it stands. Joints start out pinned where the project leaves the choice open.
    /// Where a part could then move freely, or would buckle under its loads, the joints of that part become rigid and a finding
    /// says so. A structure that falls over even so is left out.
    /// </summary>
    /// <returns>Also the analysis of the frame as it is, and of the softer one that strength is checked with.</returns>
    private (JoinedModel, LoadedFrame, FrameAnalysis, FrameAnalysis) MakeStable()
    {
        JoinedModel joined = Join();
        Step($"{building.Members.Count} members joined into {joined.Structures.Count(s => s.Bases > 0)} structures");
        Stiffener stiffener = new(project.Joints, building);
        HashSet<SeparateStructure> dropped = [];
        for (int round = 1; ; round++)
        {
            SeparateStructure[] standing = [.. joined.Structures.Where(s => s.Bases > 0 && !dropped.Contains(s))];
            if (standing.Length == 0)
            {
                string why = findings.LastOrDefault(f => f.Severity == Severity.Error)?.Message ?? "none of its members reaches the ground";
                throw new UserException($"nothing in this building can be analysed: {why}{(Advice.Units(building) is string units ? $". {units}" : "")}");
            }
            HashSet<string> nodes = [.. standing.SelectMany(s => s.Nodes)];
            AnalysisModel frame = new([.. joined.Nodes.Where(n => nodes.Contains(n.Id))], [.. joined.Members.Where(m => nodes.Contains(m.Start))], [], [])
            {
                Springs = [.. props.Where(p => nodes.Contains(p.Node)).Select(p => new Spring(p.Node, PropStiffness * Unit(p.Direction)))],
            };
            LoadedFrame loaded = Load(frame);
            try
            {
                FrameAnalysis analysis = new(loaded.Model);
                BucklingMode[] weak = round > MostRounds ? [] : Weak(analysis, loaded.Model);
                if (stiffener.Stiffen(joined, weak.Select(m => Swing.Of(m, loaded.Model)), null, "would buckle under its loads", findings) is JoinedModel stronger)
                {
                    joined = stronger;
                }
                else if (!weak.Select(PropFor).ToArray().Any(AddProp))
                {
                    // Where a frame only just holds, the softer one may not. That has to come out here, where something can be done.
                    return (joined, loaded, analysis, new FrameAnalysis(Soften(loaded.Model)));
                }
            }
            catch (FrameException e) when (e.Problem == FrameProblem.Mechanism)
            {
                HashSet<string> loose = [.. e.Loose.Select(l => l.Subject)];
                HashSet<string> members = [.. frame.Members.Where(m => loose.Contains(m.Id) || loose.Contains(m.Start) || loose.Contains(m.End)).Select(m => m.Source!)];
                if (round <= MostRounds && stiffener.Stiffen(joined, Fall(loaded.Model), Loose, "could move freely", findings) is JoinedModel stronger)
                {
                    joined = stronger;
                }
                else if (round > MostRounds || !AddProp(PropFor(e, loaded.Model)))
                {
                    SeparateStructure falls = standing.First(s => s.Members.Any(members.Contains));
                    dropped.Add(falls);
                    findings.Add(new(Severity.Error, "mechanism", members.First(), $"A structure of {falls.Members.Count} members is left out, because nothing keeps it from falling over: {e.Message}."));
                }
            }
            Step($"round {round}: stiffened where the frame was too loose");
        }
    }

    /// <summary>How a frame that is loose somewhere goes under each of its loads.</summary>
    private static Swing[] Fall(AnalysisModel model)
    {
        ILookup<string, Spring> given = model.Springs.ToLookup(s => s.Node);
        AnalysisModel held = model with
        {
            Springs = [.. model.Nodes.Select(n => new Spring(n.Id, Where(n, 0) + Sum(given[n.Id], s => s.Stiffness), Where(n, 3) + Sum(given[n.Id], s => s.Turning)))],
            Combinations = [],
        };
        try
        {
            return [.. new FrameAnalysis(held).Linear().Select(r => Swing.Of(r, held))];
        }
        catch (FrameException)
        {
            return []; // loose in a way that springs do not hold; then a prop has to
        }

        // Springs may only act where the node is not fixed.
        static Vec3 Where(Node node, int first) => new(Free(node, first), Free(node, first + 1), Free(node, first + 2));

        static double Free(Node node, int direction) => ((int)node.Fixed >> direction & 1) == 0 ? Barely : 0;

        static Vec3 Sum(IEnumerable<Spring> springs, Func<Spring, Vec3> part) => springs.Aggregate(Vec3.Zero, (sum, s) => sum + part(s));
    }

    /// <summary>Shapes in which the frame would buckle before the strength combinations are reached.</summary>
    private BucklingMode[] Weak(FrameAnalysis analysis, AnalysisModel model)
    {
        double needed = (project.Method == DesignMethod.Asd ? 1.6 : 1) / Softened;
        (Combination Combination, int Modes)[] found =
            [.. model.Combinations.Where(c => !IsService(c.Name)).AsParallel().AsOrdered().Select(c => (c, analysis.BucklingModesBelow(c, needed)))];
        (Combination worst, int modes) = found.MaxBy(f => f.Modes);
        return modes == 0 ? [] : [.. Try(() => analysis.Buckling(worst, Math.Min(modes, 4)), "buckling")];
    }

    /// <summary>
    /// Where a prop would stop this buckling: at the node that moves most, along X or Y. None if it is a member that bows out
    /// between nodes that stay, for that is the member's own weakness.
    /// </summary>
    private static (string, Freedoms)? PropFor(BucklingMode mode)
    {
        (string node, Movement moved) = mode.Shape.Nodes.MaxBy(n => Math.Max(Math.Abs(n.Value.Translation.X), Math.Abs(n.Value.Translation.Y)));
        (double x, double y) = (Math.Abs(moved.Translation.X), Math.Abs(moved.Translation.Y));
        double most = mode.Shape.Members.Values.Max(m => m.Max(v => v.Length));
        return Math.Max(x, y) < 0.5 * most ? null : (node, x > y ? Freedoms.X : Freedoms.Y);
    }

    private static (string, Freedoms)? PropFor(FrameException mechanism, AnalysisModel model)
    {
        HashSet<string> nodes = [.. model.Nodes.Select(n => n.Id)];
        Dictionary<string, Diaphragm> floors = model.Diaphragms.ToDictionary(d => d.Id);
        foreach ((string subject, Freedoms direction) in mechanism.Loose)
        {
            foreach (Freedoms d in new[] { Freedoms.X, Freedoms.Y, Freedoms.Z }.Where(d => direction.HasFlag(d)))
            {
                if (nodes.Contains(subject))
                {
                    return (subject, d);
                }
                if (floors.TryGetValue(subject, out Diaphragm? floor))
                {
                    return (floor.Nodes[0], d);
                }
            }
        }
        return null;
    }

    private bool AddProp((string Node, Freedoms Direction)? prop)
    {
        if (prop is not { } p || props.Contains(p))
        {
            return false;
        }
        props.Add(p);
        return true;
    }

    private static Vec3 Unit(Freedoms direction) => direction switch { Freedoms.X => Vec3.UnitX, Freedoms.Y => Vec3.UnitY, _ => Vec3.UnitZ };

    /// <summary>Says where imaginary props had to help, and how hard they push.</summary>
    private void ReportProps(AnalysisModel model, AnalysisResult[] strength)
    {
        foreach ((string node, Freedoms direction) in props)
        {
            if (model.Nodes.FirstOrDefault(n => n.Id == node) is not Node at)
            {
                continue;
            }
            double most = strength.Select(r => Math.Abs(r.Reactions[node].Force.Dot(Unit(direction)))).DefaultIfEmpty(0).Max();
            Member by = model.Members.First(m => m.Start == node || m.End == node);
            string name = building.Members.First(m => m.Id == by.Source).Name;
            findings.Add(new(Severity.Error, "prop", by.Source!, FormattableString.Invariant(
                $"An imaginary prop holds {name} at ({at.Position.X:0.00}, {at.Position.Y:0.00}, {at.Position.Z:0.00}) along {direction}, because the frame is not stable there even with rigid joints. It takes up to {most / 1000:0.0} kN. Something that braces this place is missing, in the file or in the building.")));
        }
    }

    /// <summary>The strength combination that needs the least to make the frame buckle, with the shapes.</summary>
    private (string Combination, IReadOnlyList<BucklingMode> Modes) FirstToBuckle(FrameAnalysis analysis, Combination[] strength)
    {
        (string worst, IReadOnlyList<BucklingMode> modes) = (strength[0].Name, []);
        string? failure = null;
        // To count the modes below a factor is far quicker than to find them. The likeliest combination comes first, so that few have to be searched.
        foreach (Combination c in strength.OrderByDescending(c => c.Factors.Where(f => f.Key is "D" or "L" or "Lr").Sum(f => f.Value)))
        {
            try
            {
                if (modes.Count > 0 && analysis.BucklingModesBelow(c, (1 - 1e-6) * modes[0].Factor) == 0)
                {
                    continue;
                }
                IReadOnlyList<BucklingMode> found = analysis.Buckling(c, 3);
                if (found.Count > 0 && (modes.Count == 0 || found[0].Factor < modes[0].Factor))
                {
                    (worst, modes) = (c.Name, found);
                }
            }
            catch (FrameException e)
            {
                failure ??= $"{c.Name}: {e.Message}";
            }
        }
        if (failure is not null)
        {
            findings.Add(new(Severity.Warning, "no-modes", "", $"The buckling modes could not be found for every combination, among them {failure}."));
        }
        return (worst, modes);
    }

    private LoadedFrame Load(AnalysisModel frame)
    {
        Dictionary<string, PhysicalMember> physical = building.Members.ToDictionary(m => m.Id);
        ProjectLoads p = project.Loads;
        LoadedFrame loaded = Loading.Apply(frame, m => physical[m.Source!].Role == MemberRole.Beam, m => physical[m.Source!].Storey, new LoadingOptions
        {
            FloorDead = p.FloorDeadKPa * 1000,
            FloorLive = p.FloorLiveKPa * 1000,
            RoofDead = p.RoofDeadKPa * 1000,
            RoofLive = p.RoofLiveKPa * 1000,
            Wind = p.WindKPa * 1000,
            SeismicCoefficient = p.SeismicCoefficient,
            SeismicExponent = p.SeismicExponent,
            Notional = p.Notional,
            Span = p.Span,
            RigidFloors = p.RigidFloors,
            FloorsHeld = project.Joints.FloorsHeld,
            Openings = [.. p.Openings.Select(o => new Vec3(o[0], o[1], o[2]))],
            Design = project.Method == DesignMethod.Lrfd ? Loadpath.Loads.Design.Lrfd : Loadpath.Loads.Design.Asd,
        }, m => physical[m.Source!].Name);
        List<Combination> all = [.. loaded.Model.Combinations];
        foreach (string[] cases in new string[][] { ["L"], ["Lr"], ["D", "L"], ["D", "Lr"], ["D"] })
        {
            if (cases.All(c => loaded.Model.Cases.Any(l => l.Name == c)) && (cases is not ["D"] || all.All(c => c.Name != ServicePrefix + "D + L")))
            {
                all.Add(new(ServicePrefix + string.Join(" + ", cases), cases.ToDictionary(c => c, _ => 1.0)));
            }
        }
        AnalysisModel model = loaded.Model with { Combinations = all };
        if (project.Joints.FloorsHeld)
        {
            Dictionary<string, Vec3> at = model.Nodes.ToDictionary(n => n.Id, n => n.Position);
            model = model with { Springs = [.. model.Springs, .. model.Diaphragms.SelectMany(d => Walls(d, at)).Where(s => model.Springs.All(p => p.Node != s.Node))] };
        }
        return loaded with { Model = model };
    }

    /// <summary>Stands for the walls or the core that keep a floor in place: stiff supports at two far corners.</summary>
    private static Spring[] Walls(Diaphragm floor, Dictionary<string, Vec3> at)
    {
        const double Stiffness = 1e9;
        string one = floor.Nodes.MinBy(n => at[n].X + at[n].Y)!, other = floor.Nodes.MaxBy(n => (at[n] - at[one]).Length)!;
        return [new(one, new(Stiffness, Stiffness, 0)), new(other, new(Stiffness, Stiffness, 0))];
    }

    /// <summary>
    /// The direct analysis method of chapter C: softened stiffness, loads on the deflected structure, and for ASD 1.6 times the
    /// loads with the results divided by 1.6 again.
    /// </summary>
    /// <param name="analysis">Of the softened model.</param>
    private AnalysisResult[] SecondOrder(FrameAnalysis analysis, AnalysisModel model, Combination[] strength, out List<string> unstable)
    {
        double alpha = project.Method == DesignMethod.Asd ? 1.6 : 1;
        AnalysisModel softened = Soften(model) with
        {
            Combinations = [.. strength.Select(c => c with { Factors = c.Factors.ToDictionary(f => f.Key, f => alpha * f.Value) })],
        };
        Dictionary<string, double> yields = model.Members.Where(m => madeOf[m.Source!].Kind == MaterialKind.Steel && !openwork.Contains(m.Source!))
            .ToDictionary(m => m.Id, m => SteelChecks.CrossSectionStrength(m.Section, m.Material));
        AnalysisResult?[] results = new AnalysisResult?[strength.Length];
        IReadOnlyDictionary<string, double>[] reduced = new IReadOnlyDictionary<string, double>[strength.Length];
        string?[] failures = new string?[strength.Length];
        Parallel.For(0, strength.Length, i =>
        {
            try
            {
                results[i] = Scale(Yielding.SecondOrder(analysis, softened, softened.Combinations[i], yields, out reduced[i]), 1 / alpha);
            }
            catch (FrameException e)
            {
                failures[i] = e.Message;
            }
        });
        foreach (IGrouping<string, (string Source, double Tau)> member in model.Members
            .SelectMany(m => reduced.Where((_, i) => results[i] is not null).Where(r => r.ContainsKey(m.Id)).Select(r => (m.Source!, r[m.Id]))).GroupBy(m => m.Item1))
        {
            findings.Add(new(Severity.Note, "tau-b", member.Key, FormattableString.Invariant(
                $"{building.Members.First(m => m.Id == member.Key).Name} carries more than half of what its cross-section can in compression. The strength analysis takes {member.Min(m => m.Tau):0.00} of its bending stiffness for that, on top of the {Softened:0.0} for every member (tau_b of C2.3).")));
        }
        unstable = [.. strength.Where((_, i) => failures[i] is not null).Select(c => c.Name)];
        if (unstable.Count > 0)
        {
            findings.Add(new(Severity.Error, "unstable", "", $"The structure is unstable under {Listed(unstable)}: {failures.First(f => f is not null)}. {Weakest(analysis, softened, softened.Combinations[Array.FindIndex(failures, f => f is not null)])}The member checks leave these combinations out, so a member that passes them is not proven safe."));
        }
        return [.. results.OfType<AnalysisResult>()];
    }

    private static AnalysisModel Soften(AnalysisModel model)
    {
        Dictionary<Material, Material> soft = model.Members.Select(m => m.Material).Distinct()
            .ToDictionary(m => m, m => m with { E = Softened * m.E, G = Softened * m.G });
        return model with { Members = [.. model.Members.Select(m => m with { Material = soft[m.Material] })] };
    }

    /// <summary>Names the member that gives way first, as a sentence, or says nothing if that cannot be found out.</summary>
    private string Weakest(FrameAnalysis analysis, AnalysisModel model, Combination combination)
    {
        try
        {
            BucklingMode mode = analysis.Buckling(combination, 1)[0];
            string piece = mode.Shape.Members.MaxBy(m => m.Value.Max(v => v.Length)).Key;
            string source = model.Members.First(m => m.Id == piece).Source!;
            // The factor goes with the forces before the frame has moved. If they grow as it does, it gives way earlier.
            string growing = mode.Factor > 1 ? ", but they grow as the frame moves" : "";
            return FormattableString.Invariant($"{building.Members.First(m => m.Id == source).Name} gives way first: at {mode.Factor:0.00} times the forces of the frame before it moves{growing}. ");
        }
        catch (FrameException)
        {
            return "";
        }
    }

    private static AnalysisResult Scale(AnalysisResult r, double by) => by == 1 ? r : r with
    {
        Nodes = r.Nodes.ToDictionary(n => n.Key, n => new Movement(by * n.Value.Translation, by * n.Value.Rotation)),
        Reactions = r.Reactions.ToDictionary(n => n.Key, n => (by * n.Value.Force, by * n.Value.Moment)),
        Members = r.Members.ToDictionary(m => m.Key, m => m.Value with
        {
            Stations = [.. m.Value.Stations.Select(s => new Station(s.At, new(by * s.Forces.N, by * s.Forces.Vy, by * s.Forces.Vz, by * s.Forces.T, by * s.Forces.My, by * s.Forces.Mz), by * s.Displacement))],
        }),
    };

    private List<MemberCheck> Check(AnalysisModel model, List<Run> runs, List<AnalysisResult> all, AnalysisResult[] strength)
    {
        if (strength.Length == 0)
        {
            return [];
        }
        AnalysisResult[] service = [.. all.Where(r => IsService(r.Name))];
        Run[] steel = [.. runs.Where(r => IsChecked(r.Source.Id))];
        Dictionary<string, string> plate = model.Diaphragms.SelectMany(d => d.Nodes.Select(n => (n, d.Id))).ToDictionary(p => p.n, p => p.Id);
        MemberCheck?[] checks = new MemberCheck?[steel.Length];
        string?[] refused = new string?[steel.Length];
        Parallel.For(0, steel.Length, i =>
        {
            Run run = steel[i];
            // Two nodes of a rigid floor keep their distance, so a member between them has no axial force in the model, whatever it has in truth.
            bool hidden = run.Pieces.Any(p => plate.TryGetValue(p.Start, out string? floor) && floor == plate.GetValueOrDefault(p.End));
            string? unknown = hidden ? $"the rigid floor hides the force along this {(run.Source.Role == MemberRole.Beam ? "beam" : "member")}" : null;
            try
            {
                checks[i] = Check(run, service, strength, unknown);
                if (run.Mirror is not null)
                {
                    checks[i] = Doubt(checks[i]!, Check(run.Mirror, service, strength, unknown));
                }
            }
            catch (ArgumentException e)
            {
                refused[i] = e.Message;
            }
        });
        for (int i = 0; i < steel.Length; i++)
        {
            if (refused[i] is string why)
            {
                findings.Add(new(Severity.Error, "check-refused", steel[i].Source.Id, $"{steel[i].Source.Name} was not checked: {why}."));
            }
        }
        return [.. checks.OfType<MemberCheck>()];
    }

    /// <param name="unknown">Why the force along the member is not known, if that is so.</param>
    private MemberCheck Check(Run run, AnalysisResult[] service, AnalysisResult[] strength, string? unknown)
    {
        Demand[] demands = [.. strength.Select(r => new Demand(r.Name, run.Stations(r)))];
        (SteelMember member, Demand[] sagging) = Describe(run, demands, service);
        MemberCheck check = SteelChecks.Check(member with { AxialForceUnknown = unknown }, project.Method, demands, sagging);
        return Differs(run.Source) is string why ? check with { Checks = [.. check.Checks, Open("Section as drawn", "", why)] } : check;
    }

    /// <summary>Why the member that was checked is not the one that the file draws, or null if it is.</summary>
    private string? Differs(PhysicalMember member)
    {
        List<string> why = member.NotAsDrawn is string drawn ? [drawn] : [];
        foreach ((MemberEnd end, bool coped) in new[] { (MemberEnd.Start, member.StartCoped), (MemberEnd.End, member.EndCoped) })
        {
            if (coped && rigid.Contains((member.Id, end)))
            {
                why.Add($"its flanges are cut away at the {end.ToString().ToLowerInvariant()}, where the joint is taken as rigid");
            }
        }
        return why.Count > 0 ? string.Join("; ", why) : null;
    }

    /// <summary>A check that was needed and not made.</summary>
    private static Check Open(string name, string clause, string reason) => new(name, clause, null, Outcome.NotChecked, reason, null, null, default, null, "", 0, []);

    /// <summary>
    /// A member with an end that is not held well enough. If it is too weak even with a held end, that is all there is to say. If it is only
    /// too weak without any hold there, nothing is proven either way, for a hold that is too soft still helps.
    /// </summary>
    private static MemberCheck Doubt(MemberCheck held, MemberCheck loose)
    {
        // By name: where another clause decides without the hold, it is still the same check.
        Check[] worse = [.. loose.Checks.Where(c => c.Outcome is Outcome.Failed or Outcome.NotChecked && held.Checks.Any(h => (h.Name, h.Outcome) == (c.Name, Outcome.Passed)))];
        return worse.Length == 0 ? held : held with
        {
            Checks =
            [
                .. held.Checks,
                Open("Hold of the ends", "Appendix 6",
                    $"what an end is joined to does not hold it well enough. The other results are for ends that are held. Going on beyond that end for as long again, the member would not pass: {string.Join(", ", worse.Select(c => FormattableString.Invariant($"{c.Name} {(c.Ratio is null ? "not checked" : $"{c.Ratio:0.00}")}")))}"),
            ],
        };
    }

    /// <summary>Lattices and other materials carry load but are not checked.</summary>
    private bool IsChecked(string member) => madeOf[member].Kind == MaterialKind.Steel && !openwork.Contains(member);

    /// <summary>What the checks need to know about a run, and how it sags under the service combinations.</summary>
    private (SteelMember Member, Demand[] Sagging) Describe(Run run, Demand[] demands, AnalysisResult[] service)
    {
        IReadOnlyList<double> braces = run.Braces;
        double sideways = run.LengthAlongY;
        Member first = run.Pieces[0];
        if (project.Design.FloorsHoldBeams && run.Floored && first.Up.Z > 0.9 && run.Free is null)
        {
            // The floor holds the top flange only, which helps where that is the one in compression.
            double lowest = demands.Min(d => d.Stations.Min(s => s.Forces.My));
            double highest = demands.Max(d => d.Stations.Max(s => s.Forces.My));
            if (highest <= -0.01 * lowest)
            {
                int parts = Math.Max(1, (int)Math.Ceiling(run.Length / 0.6));
                braces = [.. Enumerable.Range(1, parts - 1).Select(i => i * run.Length / parts)];
                sideways = Cli.Runs.Longest(braces, run.Length);
            }
        }
        List<DeflectionLimit> limits = [];
        List<Demand> sagging = [];
        if (run.Source.Role == MemberRole.Beam)
        {
            Limit(project.Design.LiveDeflection, "L", "Lr");
            Limit(project.Design.TotalDeflection, "D + L", "D + Lr", "D");
        }
        return (new SteelMember(run.Id, first.Section, first.Material, run.Length)
        {
            Lx = run.LengthAlongZ,
            Ly = sideways,
            Lz = Cli.Runs.Longest(run.HeldFromTurning, run.Length),
            Braces = braces,
            Cb = run.Free is null && !run.Mirrored ? null : 1,
            EffectiveNetArea = project.Design.NetAreaRatio * first.Section.Area,
            DeflectionLimits = limits,
        }, [.. sagging]);

        void Limit(double? spanOver, params string[] combinations)
        {
            AnalysisResult[] present = [.. service.Where(r => combinations.Contains(r.Name[ServicePrefix.Length..]))];
            if (spanOver is double over && present.Length > 0)
            {
                // The check divides the length of the run. Where the span is another one, the divisor makes up for it.
                SagSpan span = run.WorstSpan(present);
                double ratio = run.Length / span.Reference;
                DeflectionFrom from = !span.HeldTo ? DeflectionFrom.Start : !span.HeldFrom ? DeflectionFrom.End : DeflectionFrom.Chord;
                limits.Add(new(over * (Math.Abs(ratio - 1) < 1e-9 ? 1 : ratio), from, [.. present.Select(r => r.Name)]));
                sagging.AddRange(present.Select(r => new Demand(r.Name, run.Sag(r, span))));
            }
        }
    }

    private void AddNotes(int combinations)
    {
        notes.Add($"Strength: {combinations} combinations of ASCE/SEI 7-16 for {(project.Method == DesignMethod.Lrfd ? "LRFD" : "ASD")}, analysed on the deflected structure with 80 % of the elastic stiffness, and less in bending for members that carry more than half of what their cross-section can (direct analysis method, chapter C of AISC 360-16), effective length factors of 1.");
        notes.Add($"Members are checked between the points where something holds them, through splices. A joint counts as a brace only if what is joined there is stiff enough, by {(project.Method == DesignMethod.Lrfd ? "2/0.75" : "2 times 2")} times what is needed at the least (appendix 6 of AISC 360-16, 6.1 b). Columns with joints that are too soft for this get the length that goes with the load at which they buckle in the frame. A beam is held up where its neighbours push it up under gravity loads, and its deflection is measured from there. The strength of braces, 1 to 2 % of the force they hold back, is not checked.");
        if (project.Joints.FloorsHeld)
        {
            notes.Add("Walls or a core that are not part of the model are taken to hold every rigid floor in place. What they have to resist is listed with the reactions.");
        }
        if (project.Design.FloorsHoldBeams)
        {
            notes.Add("A floor is taken to hold the top flange of the beams under it against moving sideways, but only for beams whose bottom flange is never in compression.");
        }
        notes.Add(FormattableString.Invariant($"The effective net area at connections is taken as {project.Design.NetAreaRatio:0.##} of the gross area. Connections themselves are not checked."));
        // One name can have several strengths, as round and square tubes do.
        foreach (MaterialChoice m in madeOf.Values.Distinct().OrderBy(m => m.Material.Name, StringComparer.Ordinal))
        {
            int count = madeOf.Values.Count(v => v == m);
            string strength = m.Kind == MaterialKind.Steel ? FormattableString.Invariant($", yields at {m.Material.Fy / 1e6:0} MPa") : ", analysed with its full section but not checked";
            notes.Add(FormattableString.Invariant($"{m.Material.Name} ({count} members): {m.Kind.ToString().ToLowerInvariant()}, E = {m.Material.E / 1e9:0.#} GPa, {m.Material.Density:0} kg/m³{strength}."));
            if (m.Guess is string guess)
            {
                findings.Add(new(Severity.Warning, "strength-guessed", "", FormattableString.Invariant($"The name \"{m.Material.Name}\" does not say for certain how strong it is ({count} members). It is taken as {guess}, which yields at {m.Material.Fy / 1e6:0} MPa. Give its strength in the project file.")));
            }
        }
        if (openwork.Count > 0)
        {
            notes.Add($"{openwork.Count} members are lattices such as bar joists, of which the file gives little more than the outline. They carry load with a rough weight and stiffness and are not checked.");
        }
        if (turned.Count > 0)
        {
            notes.Add("Angles and other sections without an axis of symmetry bend about their principal axes. The twist from loads that miss their shear centre is not included.");
        }
        notes.Add("This is a study of what a building file contains, not a sealed design.");
    }

    private IReadOnlyList<T> Try<T>(Func<IReadOnlyList<T>> work, string what)
    {
        try
        {
            return work();
        }
        catch (FrameException e)
        {
            findings.Add(new(Severity.Warning, "no-modes", "", $"The {what} modes could not be found: {e.Message}."));
            return [];
        }
    }

    private void Step(string what) => progress(FormattableString.Invariant($"{clock.Elapsed.TotalSeconds,7:0.00} s  {what}"));

    private static string Listed(List<string> names) => names.Count <= 3 ? string.Join(", ", names) : $"{string.Join(", ", names.Take(3))} and {names.Count - 3} more";
}
