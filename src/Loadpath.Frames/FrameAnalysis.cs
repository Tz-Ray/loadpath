using Loadpath.Model;
using Loadpath.Numerics;

namespace Loadpath.Frames;

/// <summary>
/// Elastic analysis of space frames: first order, second order (P-Delta), buckling and free vibration.
/// </summary>
/// <remarks>
/// First-order results are exact for the beam theory used, whatever the number of pieces. In the other analyses the error
/// falls with the fourth power of the number of pieces. Lateral-torsional and torsional buckling of members and the
/// stiffness of joints are not part of the analysis.
/// </remarks>
public sealed partial class FrameAnalysis
{
    /// <summary>Pivots smaller than this, relative to the original diagonal, mean that something is loose.</summary>
    private const double Loose = 1e-12;

    private readonly Mesh mesh;
    private readonly Dictionary<string, LoadVector> cases = [];
    private readonly SparseSymmetric stiffness;
    private readonly Factorization factors;

    /// <param name="pieces">Elements per member.</param>
    /// <exception cref="FrameException">The model is inconsistent, or a mechanism.</exception>
    public FrameAnalysis(AnalysisModel model, int pieces = 4)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pieces);
        mesh = new Mesh(model, pieces);
        foreach (LoadCase load in model.Cases)
        {
            if (!cases.TryAdd(load.Name, new LoadVector(mesh, load)))
            {
                throw Mesh.Bad($"there are two load cases called {load.Name}");
            }
        }
        foreach (string name in model.Combinations.SelectMany(c => c.Factors.Keys))
        {
            if (!cases.ContainsKey(name))
            {
                throw Mesh.Bad($"a combination uses load case {name}, which does not exist");
            }
        }
        if (mesh.Free == 0)
        {
            throw Mesh.Bad("nothing in the model can move");
        }
        stiffness = mesh.Assemble(p => (1, p.Owner.Element.Stiffness), sum =>
        {
            mesh.AddSprings(sum);
            HoldFreeRotations(sum);
        });
        try
        {
            factors = Factorization.Of(stiffness);
        }
        catch (SingularMatrixException)
        {
            throw Mechanism();
        }
        if (factors.WeakestRatio < Loose || factors.NegativeCount > 0)
        {
            throw Mechanism();
        }
    }

    /// <summary>Unknowns in the equations.</summary>
    public int Unknowns => mesh.Free;

    /// <summary>First-order results for every load case and then every combination of the model.</summary>
    /// <param name="wanted">Picks combinations by name; null for all.</param>
    public IReadOnlyList<AnalysisResult> Linear(Func<string, bool>? wanted = null)
    {
        Dictionary<string, double[]> solved = cases.AsParallel().ToDictionary(c => c.Key, c => Solve(factors, Sum([(1, c.Value)])));
        Combination[] all = [.. mesh.Model.Cases.Select(Alone), .. mesh.Model.Combinations.Where(c => wanted?.Invoke(c.Name) ?? true)];
        AnalysisResult[] results = new AnalysisResult[all.Length];
        Parallel.For(0, all.Length, i =>
        {
            double[] u = new double[mesh.Count];
            foreach ((string name, double factor) in all[i].Factors)
            {
                double[] part = solved[name];
                for (int k = 0; k < u.Length; k++)
                {
                    u[k] += factor * part[k];
                }
            }
            results[i] = Report(all[i].Name, u, Parts(all[i]), null);
        });
        return results;
    }

    /// <summary>
    /// Results with the loads acting on the deflected structure, so that axial forces cause moments as members bend and
    /// storeys lean.
    /// </summary>
    public AnalysisResult SecondOrder(Combination combination)
    {
        (double, LoadVector)[] parts = Parts(combination);
        Loading loading = Sum(parts);
        double[] tension = Tension(Solve(factors, loading), parts, null);
        for (int round = 0; round < 50; round++)
        {
            Factorization now = Stiffened(tension, combination.Name);
            double[] u = Solve(now, loading, tension);
            double[] next = Tension(u, parts, tension);
            double largest = Math.Max(next.Max(Math.Abs), 1e-300);
            bool settled = next.Zip(tension, (a, b) => Math.Abs(a - b)).Max() <= 1e-9 * largest;
            if (settled)
            {
                return Report(combination.Name, u, parts, tension);
            }
            tension = next;
        }
        throw new FrameException(FrameProblem.NotConverged, $"the second-order analysis of {combination.Name} does not settle");
    }

    /// <summary>In how many ways the structure would buckle before the loads have grown by a factor. Far quicker than <see cref="Buckling"/>.</summary>
    public int BucklingModesBelow(Combination combination, double factor)
    {
        (double, LoadVector)[] parts = Parts(combination);
        return Below(Geometric(Tension(Solve(factors, Sum(parts)), parts, null), -1), factor);
    }

    /// <summary>The smallest factors by which the loads must grow for the structure to buckle, with the shapes.</summary>
    /// <returns>Fewer than asked for if there are no more, as when everything is in tension.</returns>
    public IReadOnlyList<BucklingMode> Buckling(Combination combination, int count)
    {
        (double, LoadVector)[] parts = Parts(combination);
        double[] tension = Tension(Solve(factors, Sum(parts)), parts, null);
        SparseSymmetric geometric = Geometric(tension, -1);
        EigenPair[] pairs = Smallest(geometric, count);
        return [.. pairs.Select(p => new BucklingMode(p.Value, Shape(p.Vector)))];
    }

    /// <summary>The slowest free vibrations.</summary>
    /// <param name="massFrom">
    /// Load cases whose downward loads are weights that move along, each with a factor. The members' own mass always counts.
    /// </param>
    /// <param name="directions">Directions in which those weights resist being moved.</param>
    public IReadOnlyList<VibrationMode> Vibration(
        int count, IReadOnlyDictionary<string, double>? massFrom = null, Freedoms directions = Freedoms.Translations) =>
        Vibration(count, massFrom, directions, atNodes: false);

    /// <summary>
    /// The slowest ways in which the structure as a whole swings sideways. All mass is gathered at the nodes, half of each member at
    /// either end, and resists only sideways movement. Members then bend along with their nodes but do not vibrate by themselves,
    /// which would otherwise hide the structure behind hundreds of slack beams.
    /// </summary>
    /// <param name="massFrom">As for <see cref="Vibration(int, IReadOnlyDictionary{string, double}?, Freedoms)"/>.</param>
    public IReadOnlyList<VibrationMode> Sway(int count, IReadOnlyDictionary<string, double>? massFrom = null) =>
        Vibration(count, massFrom, Freedoms.X | Freedoms.Y, atNodes: true);

    private IReadOnlyList<VibrationMode> Vibration(int count, IReadOnlyDictionary<string, double>? massFrom, Freedoms directions, bool atNodes)
    {
        List<(int I, int J, double Value)> coupled = [];
        foreach ((string name, double factor) in massFrom ?? new Dictionary<string, double>())
        {
            AddWeights(mesh.Model.Cases.FirstOrDefault(c => c.Name == name) ?? throw Mesh.Bad($"there is no load case called {name}"), factor);
        }
        if (atNodes)
        {
            foreach (MeshMember m in mesh.Members)
            {
                Share(m, m.Element.Material.Density * m.Element.Section.Area * m.Length, 0.5);
            }
        }
        double[] none = new double[Element.Size * Element.Size];
        Dictionary<Element, double[]> own = mesh.Members.ToDictionary(m => m.Element, m => atNodes ? none : m.Element.Mass());
        SparseSymmetric mass = mesh.Assemble(p => (1, own[p.Owner.Element]), sum =>
        {
            foreach ((int i, int j, double value) in coupled.Where(c => c.I < mesh.Free && c.J < mesh.Free))
            {
                sum.Add(i, j, value);
            }
        });
        EigenPair[] pairs = Smallest(mass, count);

        // What it takes to push the whole structure, supports included, along X, Y and Z.
        double[][] rigid = [.. new[] { Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ }.Select(Rigid)];
        double[][] pushed = [.. rigid.Select(Push)];
        double[] total = [.. rigid.Zip(pushed, Dot)];
        return [.. pairs.Select(p => new VibrationMode(
            Math.Sqrt(p.Value) / (2 * Math.PI), new Vec3(Moved(p.Vector, 0), Moved(p.Vector, 1), Moved(p.Vector, 2)), Shape(p.Vector)))];

        double Moved(double[] shape, int d) => total[d] > 0 ? Math.Pow(Dot(shape, pushed[d]), 2) / total[d] : 0;

        double[] Push(double[] r)
        {
            double[] f = new double[mesh.Count];
            foreach (Piece piece in mesh.All)
            {
                double[] move = piece.LocalMovement(r);
                double[] m = own[piece.Owner.Element];
                piece.Push([.. Enumerable.Range(0, Element.Size).Select(row => Dot(move, m[(row * Element.Size)..]))], 1, f);
            }
            foreach ((int i, int j, double value) in coupled)
            {
                f[i] += value * r[j];
                if (i != j)
                {
                    f[j] += value * r[i];
                }
            }
            return f;
        }

        void AddWeights(LoadCase load, double factor)
        {
            foreach (NodeLoad n in load.Loads.OfType<NodeLoad>())
            {
                AddMass(d => mesh.Terms(mesh.NodeIndex(n.Node), d), -factor * n.Force.Z / LoadVector.Gravity);
            }
            // Not the members' own weight, which is in their mass already.
            foreach ((Piece piece, ElementLoad on) in new LoadVector(mesh, load with { SelfWeight = 0 }).OnPieces)
            {
                double length = atNodes ? piece.Owner.Length : piece.Owner.Element.Length;
                double before = atNodes ? piece.From : 0;
                double atStart = 0;
                double atEnd = 0;
                foreach ((double at, Vec3 force, _) in on.Points)
                {
                    Lever(piece.Owner.ToGlobal(force).Z, before + at);
                }
                foreach ((double from, double to, Vec3 a, Vec3 b) in on.Lines)
                {
                    double qa = piece.Owner.ToGlobal(a).Z;
                    double qb = piece.Owner.ToGlobal(b).Z;
                    double sum = (qa + qb) / 2 * (to - from);
                    if (sum != 0)
                    {
                        Lever(sum, before + from + (to - from) * (qa + 2 * qb) / (3 * (qa + qb)));
                    }
                }
                double weight = -(atStart + atEnd);
                if (atNodes && weight != 0)
                {
                    Share(piece.Owner, factor * weight / LoadVector.Gravity, atEnd / (atStart + atEnd));
                }
                else if (!atNodes)
                {
                    AddMass(d => EndTerms(piece, 0, d), -factor * atStart / LoadVector.Gravity);
                    AddMass(d => EndTerms(piece, 6, d), -factor * atEnd / LoadVector.Gravity);
                }

                void Lever(double weight, double at)
                {
                    atEnd += weight * at / length;
                    atStart += weight * (1 - at / length);
                }
            }
        }

        // The part of a mass that goes to the node at a member's end, and the rest to the one at its start.
        void Share(MeshMember m, double value, double toEnd)
        {
            AddMass(d => mesh.Terms(mesh.NodeIndex(m.Member.Start), d), value * (1 - toEnd));
            AddMass(d => mesh.Terms(mesh.NodeIndex(m.Member.End), d), value * toEnd);
        }

        void AddMass(Func<int, (int Unknown, double Factor)[]> terms, double value)
        {
            if (value < 0)
            {
                throw Mesh.Bad("a load that counts as mass pulls upwards");
            }
            for (int d = 0; d < 3; d++)
            {
                if (value > 0 && ((int)directions >> d & 1) != 0)
                {
                    (int Unknown, double Factor)[] list = terms(d);
                    foreach ((int i, double a) in list)
                    {
                        foreach ((int j, double b) in list)
                        {
                            if (j <= i)
                            {
                                coupled.Add((i, j, value * a * b));
                            }
                        }
                    }
                }
            }
        }
    }

    /// <summary>The global movement along axis <paramref name="d"/> of one end of a piece.</summary>
    private static (int, double)[] EndTerms(Piece piece, int end, int d)
    {
        Vec3 axis = d == 0 ? Vec3.UnitX : d == 1 ? Vec3.UnitY : Vec3.UnitZ;
        Vec3 local = piece.Owner.ToLocal(axis);
        double[] pick = new double[Element.Size];
        (pick[end], pick[end + 1], pick[end + 2]) = (local.X, local.Y, local.Z);
        double[] row = piece.Along(pick);
        return [.. piece.Unknowns.Select((u, c) => (u, row[c])).Where(t => t.Item2 != 0)];
    }

    /// <summary>The movement of all unknowns when the whole structure shifts by one along a direction.</summary>
    private double[] Rigid(Vec3 direction)
    {
        double[] r = new double[mesh.Count];
        for (int u = 0; u < r.Length; u++)
        {
            (_, Freedoms way) = mesh.Name(u);
            Vec3 axis = way switch
            {
                Freedoms.X => Vec3.UnitX,
                Freedoms.Y => Vec3.UnitY,
                Freedoms.Z => Vec3.UnitZ,
                _ => Vec3.Zero,
            };
            r[u] = (mesh.OwnerOf(u)?.ToGlobal(axis) ?? axis).Dot(direction);
        }
        return r;
    }

    private static Combination Alone(LoadCase load) => new(load.Name, new Dictionary<string, double> { [load.Name] = 1 });

    private (double Factor, LoadVector Load)[] Parts(Combination c) =>
        [.. c.Factors.Where(f => f.Value != 0).Select(f => (f.Value, cases.TryGetValue(f.Key, out LoadVector? load) ? load : throw Mesh.Bad($"there is no load case called {f.Key}")))];

    private static double Dot(double[] a, double[] b)
    {
        double sum = 0;
        for (int i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            sum += a[i] * b[i];
        }
        return sum;
    }

    private readonly record struct Loading(double[] Force, double[] Prescribed);

    private Loading Sum((double Factor, LoadVector Load)[] parts)
    {
        double[] f = new double[mesh.Count];
        double[] d = new double[mesh.Count];
        foreach ((double factor, LoadVector load) in parts)
        {
            double[] total = load.Total();
            for (int i = 0; i < f.Length; i++)
            {
                f[i] += factor * total[i];
                d[i] += factor * load.Prescribed[i];
            }
        }
        return new Loading(f, d);
    }

    /// <summary>Returns the movements of all unknowns.</summary>
    private double[] Solve(Factorization with, Loading loading, double[]? tension = null)
    {
        double[] f = [.. loading.Force];
        double[] u = [.. loading.Prescribed];
        if (u.Any(v => v != 0))
        {
            for (int p = 0; p < mesh.All.Length; p++)
            {
                Piece piece = mesh.All[p];
                if (piece.Unknowns.Any(k => u[k] != 0))
                {
                    piece.Push(EndForces(piece, u, tension?[p] ?? 0), -1, f);
                }
            }
        }
        with.Solve(f.AsSpan(0, mesh.Free)).CopyTo(u, 0);
        return u;
    }

    /// <summary>What the ends of a piece must be pushed with to move them so, in local axes.</summary>
    private static double[] EndForces(Piece piece, double[] u, double tension)
    {
        double[] d = piece.LocalMovement(u);
        Element e = piece.Owner.Element;
        double[] f = new double[Element.Size];
        for (int r = 0; r < f.Length; r++)
        {
            for (int c = 0; c < f.Length; c++)
            {
                f[r] += (e.Stiffness[r * Element.Size + c] + tension * e.Geometric[r * Element.Size + c]) * d[c];
            }
        }
        return f;
    }

    private double[] Tension(double[] u, (double Factor, LoadVector Load)[] parts, double[]? tension)
    {
        double[] result = new double[mesh.All.Length];
        for (int p = 0; p < result.Length; p++)
        {
            double[] f = AllEndForces(p, u, parts, tension);
            result[p] = (f[6] - f[0]) / 2;
        }
        return result;
    }

    /// <summary>End forces with the effect of loads between the ends.</summary>
    private double[] AllEndForces(int p, double[] u, (double Factor, LoadVector Load)[] parts, double[]? tension)
    {
        double[] f = EndForces(mesh.All[p], u, tension?[p] ?? 0);
        foreach ((double factor, LoadVector load) in parts)
        {
            if (load.Holding(mesh.All[p]) is { } hold)
            {
                for (int k = 0; k < f.Length; k++)
                {
                    f[k] += factor * hold[k];
                }
            }
        }
        return f;
    }

    private SparseSymmetric Geometric(double[] tension, double sign)
    {
        Dictionary<Piece, int> index = mesh.All.Select((p, i) => (p, i)).ToDictionary(t => t.p, t => t.i);
        return mesh.Assemble(p => (sign * tension[index[p]], p.Owner.Element.Geometric));
    }

    private Factorization Stiffened(double[] tension, string name)
    {
        Factorization? result = null;
        try
        {
            result = Factorization.Of(stiffness.Plus(1, Geometric(tension, 1)), factors.Symbolic);
        }
        catch (SingularMatrixException)
        {
            // exactly at the buckling load
        }
        return result is { NegativeCount: 0 }
            ? result
            : throw new FrameException(FrameProblem.Buckled, $"the structure buckles before the loads of {name} are reached");
    }

    private int Below(SparseSymmetric a, double value)
    {
        // Right on an eigenvalue the matrix is singular. A hair further it is not.
        for (int i = 0; i < 6; i++)
        {
            try
            {
                return Factorization.Of(stiffness.Plus(-value, a), factors.Symbolic).NegativeCount;
            }
            catch (SingularMatrixException)
            {
                value *= 1 + 1e-9;
            }
        }
        throw new FrameException(FrameProblem.NotConverged, "the modes lie too close together to be counted");
    }

    private EigenPair[] Smallest(SparseSymmetric a, int count)
    {
        try
        {
            return EigenSolver.Smallest(factors, a, count, v => Below(a, v));
        }
        catch (InvalidOperationException e)
        {
            throw new FrameException(FrameProblem.NotConverged, e.Message);
        }
    }

    private AnalysisResult Report(string name, double[] u, (double Factor, LoadVector Load)[] parts, double[]? tension)
    {
        double[] unbalanced = new double[mesh.Count];
        double largest = 0;
        foreach ((double factor, LoadVector load) in parts)
        {
            for (int k = 0; k < unbalanced.Length; k++)
            {
                unbalanced[k] -= factor * load.OnNodes[k];
                largest = Math.Max(largest, Math.Abs(factor * load.OnNodes[k]));
            }
        }
        Dictionary<string, MemberResult> members = new(mesh.Members.Length);
        int p = 0;
        foreach (MeshMember m in mesh.Members)
        {
            List<Station> stations = [];
            foreach (Piece piece in m.Pieces)
            {
                double[] f = AllEndForces(p, u, parts, tension);
                piece.Push(f, 1, unbalanced);
                largest = Math.Max(largest, f.Max(Math.Abs));
                double[] d = piece.LocalMovement(u);
                Cut start = new(new InnerForces(-f[0], -f[1], -f[2], -f[3], -f[4], -f[5]), new Vec3(d[0], d[1], d[2]), new Vec3(d[3], d[4], d[5]));
                (double, ElementLoad)[] loads =
                    [.. parts.Where(t => t.Load.OnPieces.ContainsKey(piece)).Select(t => (t.Factor, t.Load.OnPieces[piece]))];
                Deflection shape = new(m.Element, loads, start, tension?[p] ?? 0);
                foreach ((double at, Cut cut) in shape.Stations(last: piece.Index == m.Pieces.Length - 1))
                {
                    stations.Add(new Station(piece.From + at, cut.Forces, m.ToGlobal(cut.Move)));
                }
                p++;
            }
            members.Add(m.Member.Id, new MemberResult(m.Member.Id, m.Length, stations));
        }

        Dictionary<string, Movement> nodes = new(mesh.Model.Nodes.Count);
        Dictionary<string, (Vec3 Force, Vec3 Moment)> reactions = [];
        for (int i = 0; i < mesh.Model.Nodes.Count; i++)
        {
            Node node = mesh.Model.Nodes[i];
            nodes.Add(node.Id, mesh.NodeMovement(i, u));
            if (node.Fixed != Freedoms.None)
            {
                double[] r = [.. Enumerable.Range(0, 6).Select(d => mesh.Terms(i, d)[0].Unknown).Select(k => k >= mesh.Free ? unbalanced[k] : 0)];
                reactions.Add(node.Id, (new Vec3(r[0], r[1], r[2]), new Vec3(r[3], r[4], r[5])));
            }
        }
        foreach (Spring spring in mesh.Model.Springs)
        {
            (Vec3 moved, Vec3 turned) = nodes[spring.Node];
            (Vec3 force, Vec3 moment) = (Against(spring.Stiffness, moved), Against(spring.Turning, turned));
            mesh.Push(mesh.NodeIndex(spring.Node), -force, -moment, unbalanced);
            (Vec3 already, Vec3 before) = reactions.GetValueOrDefault(spring.Node);
            reactions[spring.Node] = (already + force, before + moment);
        }

        static Vec3 Against(Vec3 stiffness, Vec3 by) => new(-stiffness.X * by.X, -stiffness.Y * by.Y, -stiffness.Z * by.Z);
        double worst = unbalanced.Take(mesh.Free).Max(Math.Abs);
        return new AnalysisResult(name, tension is not null, nodes, reactions, members, largest > 0 ? worst / largest : 0);
    }

    private ModeShape Shape(double[] free)
    {
        double[] u = new double[mesh.Count];
        free.CopyTo(u, 0);
        Dictionary<string, IReadOnlyList<Vec3>> members = [];
        double largest = 0;
        foreach (MeshMember m in mesh.Members)
        {
            List<Vec3> points = [];
            foreach (Piece piece in m.Pieces)
            {
                double[] d = piece.LocalMovement(u);
                if (piece.Index == 0)
                {
                    points.Add(m.ToGlobal(new Vec3(d[0], d[1], d[2])));
                }
                points.Add(m.ToGlobal(new Vec3(d[6], d[7], d[8])));
            }
            members.Add(m.Member.Id, points);
            largest = Math.Max(largest, points.Max(q => q.Length));
        }
        double scale = largest > 0 ? 1 / largest : 1;
        Dictionary<string, Movement> nodes = [];
        for (int i = 0; i < mesh.Model.Nodes.Count; i++)
        {
            Movement v = mesh.NodeMovement(i, u);
            nodes.Add(mesh.Model.Nodes[i].Id, new Movement(scale * v.Translation, scale * v.Rotation));
        }
        return new ModeShape(nodes, members.ToDictionary(m => m.Key, m => (IReadOnlyList<Vec3>)[.. m.Value.Select(q => scale * q)]));
    }

    /// <summary>
    /// Where only pinned members meet, nothing resists the turning of the node itself, at least about some axis. That is
    /// harmless, for nothing follows the node, but it makes the equations singular. A spring about just that axis cures it
    /// without changing any result.
    /// </summary>
    private void HoldFreeRotations(SymmetricBuilder sum)
    {
        // For each unknown that is a node's rotation: which node and which place in its block.
        Dictionary<int, (int Node, int Place)> places = [];
        int[][] own = new int[mesh.Model.Nodes.Count][];
        for (int i = 0; i < own.Length; i++)
        {
            own[i] = [.. Enumerable.Range(3, 3).Select(d => mesh.Terms(i, d)[0].Unknown).Where(k => k < mesh.Free && mesh.Name(k).Subject == mesh.Model.Nodes[i].Id)];
            for (int k = 0; k < own[i].Length; k++)
            {
                places[own[i][k]] = (i, k);
            }
        }
        double[][][] blocks = [.. own.Select(o => o.Select(_ => new double[o.Length]).ToArray())];
        double typical = 0;
        foreach (Piece piece in mesh.All)
        {
            Element e = piece.Owner.Element;
            typical = Math.Max(typical, e.Material.E * Math.Max(e.Section.Iy, e.Section.Iz) / e.Length);
            if (!piece.Unknowns.Any(places.ContainsKey))
            {
                continue;
            }
            double[] global = piece.ToGlobal(e.Stiffness);
            int m = piece.Unknowns.Length;
            for (int r = 0; r < m; r++)
            {
                for (int c = 0; c < m; c++)
                {
                    if (places.TryGetValue(piece.Unknowns[r], out var a) && places.TryGetValue(piece.Unknowns[c], out var b) && a.Node == b.Node)
                    {
                        blocks[a.Node][a.Place][b.Place] += global[r * m + c];
                    }
                }
            }
        }
        for (int i = 0; i < blocks.Length; i++)
        {
            if (blocks[i].Length == 0)
            {
                continue;
            }
            (double[] values, double[][] vectors) = DenseEigen.Solve(blocks[i]);
            double scale = values[^1] > 1e-12 * typical ? values[^1] : typical;
            for (int v = 0; v < values.Length; v++)
            {
                if (values[v] < 1e-12 * scale)
                {
                    Forbid(i, vectors[v]);
                    for (int r = 0; r < vectors[v].Length; r++)
                    {
                        for (int c = 0; c <= r; c++)
                        {
                            (int high, int low) = own[i][r] > own[i][c] ? (own[i][r], own[i][c]) : (own[i][c], own[i][r]);
                            sum.Add(high, low, scale * vectors[v][r] * vectors[v][c]);
                        }
                    }
                }
            }
        }

        void Forbid(int node, double[] axis)
        {
            foreach ((string name, LoadVector load) in cases)
            {
                double moment = 0;
                for (int k = 0; k < axis.Length; k++)
                {
                    moment += axis[k] * load.OnNodes[own[node][k]];
                }
                if (Math.Abs(moment) > 1e-9 * load.OnNodes.Max(Math.Abs))
                {
                    throw new FrameException(FrameProblem.Mechanism,
                        $"load case {name} twists node {mesh.Model.Nodes[node].Id}, but every member there is pinned", [(mesh.Model.Nodes[node].Id, Freedoms.Rotations)]);
                }
            }
        }
    }

    /// <summary>Finds out what moves most easily, by letting a slightly stiffened structure follow its softest mode.</summary>
    private FrameException Mechanism()
    {
        SymmetricBuilder diagonal = new(mesh.Free);
        for (int i = 0; i < mesh.Free; i++)
        {
            diagonal.Add(i, i, stiffness.Diagonal(i) > 0 ? stiffness.Diagonal(i) : 1);
        }
        SparseSymmetric d = diagonal.Build();
        Factorization held = Factorization.Of(stiffness.Plus(1e-8, d));
        Random random = new(1);
        double[] x = [.. Enumerable.Range(0, mesh.Free).Select(i => (random.NextDouble() - 0.5) / Math.Sqrt(d.Diagonal(i)))];
        for (int round = 0; round < 4; round++)
        {
            x = held.Solve(d.Multiply(x));
            double length = Math.Sqrt(Dot(x, d.Multiply(x)));
            x = [.. x.Select(v => v / length)];
        }
        double[] weight = [.. x.Select((v, i) => Math.Abs(v) * Math.Sqrt(d.Diagonal(i)))];
        double top = weight.Max();
        (string Subject, Freedoms Direction)[] loose =
        [
            .. Enumerable.Range(0, mesh.Free).Where(i => weight[i] > 0.3 * top).OrderByDescending(i => weight[i])
                .Select(mesh.Name).GroupBy(n => n.Subject).Select(g => (g.Key, g.Aggregate(Freedoms.None, (all, n) => all | n.Direction))),
        ];
        string more = loose.Length > 1 ? $", and so can {loose.Length - 1} more" : "";
        return new FrameException(FrameProblem.Mechanism, $"{loose[0].Subject} can move freely ({loose[0].Direction}){more}", loose);
    }
}
