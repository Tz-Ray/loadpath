using Loadpath.Model;
using Loadpath.Numerics;

namespace Loadpath.Frames;

/// <summary>
/// The structure cut into elements, with a number for every way in which it can move. Free unknowns come first, then those
/// that supports prescribe.
/// </summary>
internal sealed class Mesh
{
    private static readonly Freedoms[] Each = [Freedoms.X, Freedoms.Y, Freedoms.Z, Freedoms.RotX, Freedoms.RotY, Freedoms.RotZ];

    private readonly List<(string Subject, Freedoms Direction)> names = [];
    private readonly Dictionary<string, int> nodeIndex = [];
    private readonly MeshMember?[] owners;

    /// <summary>For each node, the unknowns and factors that add up to each of its six movements.</summary>
    private readonly (int Unknown, double Factor)[][][] terms;

    public Mesh(AnalysisModel model, int pieces)
    {
        Model = model;
        Pieces = pieces;
        for (int i = 0; i < model.Nodes.Count; i++)
        {
            Check(nodeIndex.TryAdd(model.Nodes[i].Id, i), $"there are two nodes called {model.Nodes[i].Id}");
        }
        terms = Unknowns();
        Members = [.. model.Members.Select(Cut)];
        Check(Members.Select(m => m.Member.Id).Distinct().Count() == Members.Length, "two members have the same name");
        Free = Renumber();
        All = [.. Members.SelectMany(m => m.Pieces)];
        Dictionary<string, MeshMember> byName = Members.ToDictionary(m => m.Member.Id);
        HashSet<int> shared = [.. terms.SelectMany(t => t).SelectMany(t => t).Select(t => t.Unknown)];
        owners = [.. names.Select((n, u) => shared.Contains(u) ? null : byName[n.Subject])];
        foreach (Spring spring in model.Springs)
        {
            Vec3 k = spring.Stiffness;
            Check(k.X >= 0 && k.Y >= 0 && k.Z >= 0 && double.IsFinite(k.X + k.Y + k.Z), $"the spring at node {spring.Node} has no sensible stiffness");
            int node = NodeIndex(spring.Node);
            Check((model.Nodes[node].Fixed & ((k.X > 0 ? Freedoms.X : 0) | (k.Y > 0 ? Freedoms.Y : 0) | (k.Z > 0 ? Freedoms.Z : 0))) == 0,
                $"the spring at node {spring.Node} acts in a direction in which the node is fixed");
        }
    }

    public AnalysisModel Model { get; }

    /// <summary>Elements per member.</summary>
    public int Pieces { get; }

    public MeshMember[] Members { get; }

    public Piece[] All { get; }

    /// <summary>Number of free unknowns.</summary>
    public int Free { get; }

    /// <summary>Number of unknowns with those that are prescribed.</summary>
    public int Count => names.Count;

    /// <summary>What an unknown moves and in which direction: global for nodes and floors, local for members.</summary>
    public (string Subject, Freedoms Direction) Name(int unknown) => names[unknown];

    /// <summary>The member an unknown belongs to, or null for those of nodes and floors.</summary>
    public MeshMember? OwnerOf(int unknown) => owners[unknown];

    public int NodeIndex(string id) =>
        nodeIndex.TryGetValue(id, out int i) ? i : throw Bad($"there is no node called {id}");

    public static FrameException Bad(string message) => new(FrameProblem.BadModel, message);

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw Bad(message);
        }
    }

    private int New(string subject, Freedoms direction)
    {
        names.Add((subject, direction));
        return names.Count - 1;
    }

    private (int, double)[][][] Unknowns()
    {
        (int, double)[][][] result = new (int, double)[Model.Nodes.Count][][];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = new (int, double)[6][];
        }
        HashSet<string> taken = [];
        foreach (Diaphragm floor in Model.Diaphragms)
        {
            Node[] nodes = [.. floor.Nodes.Select(id => Model.Nodes[NodeIndex(id)])];
            Check(nodes.Length > 0, $"floor {floor.Id} has no nodes");
            Vec3 centre = nodes.Aggregate(Vec3.Zero, (sum, n) => sum + n.Position) / nodes.Length;
            int x = New(floor.Id, Freedoms.X);
            int y = New(floor.Id, Freedoms.Y);
            int turn = New(floor.Id, Freedoms.RotZ);
            foreach (Node node in nodes)
            {
                Check(taken.Add(node.Id), $"node {node.Id} is in two floors");
                Check((node.Fixed & (Freedoms.X | Freedoms.Y | Freedoms.RotZ)) == 0,
                    $"node {node.Id} is in floor {floor.Id} and also held by the ground sideways; leave it out of the floor");
                Vec3 arm = node.Position - centre;
                (int, double)[][] own = result[NodeIndex(node.Id)];
                own[0] = [(x, 1), (turn, -arm.Y)];
                own[1] = [(y, 1), (turn, arm.X)];
                own[5] = [(turn, 1)];
            }
        }
        for (int i = 0; i < result.Length; i++)
        {
            for (int d = 0; d < 6; d++)
            {
                result[i][d] ??= [(New(Model.Nodes[i].Id, Each[d]), 1)];
            }
        }
        return result;
    }

    private MeshMember Cut(Member member)
    {
        Vec3 start = Model.Nodes[NodeIndex(member.Start)].Position + member.StartOffset;
        Vec3 end = Model.Nodes[NodeIndex(member.End)].Position + member.EndOffset;
        double length = (end - start).Length;
        Check(length > 1e-9, $"member {member.Id} has no length");
        Section s = member.Section;
        Material m = member.Material;
        Check(s.Area > 0 && s.Iy > 0 && s.Iz > 0 && s.J > 0 && s.ShearY >= 0 && s.ShearZ >= 0, $"section {s.Name} of member {member.Id} lacks area or stiffness");
        Check(m.E > 0 && m.G > 0 && m.Density >= 0, $"material {m.Name} of member {member.Id} lacks stiffness");
        Vec3 x = (end - start) / length;
        Vec3 across = member.Up - member.Up.Dot(x) * x;
        Check(across.Length > 1e-6 * member.Up.Length && member.Up.Length > 0, $"the up direction of member {member.Id} runs along the member");
        Vec3 z = across.Normalized();
        Vec3[] axes = [x, z.Cross(x), z];

        MeshMember result = new(member, axes, length, new Element(s, m, length / Pieces));
        double[][] at = new double[Pieces + 1][];
        int[][] unknowns = new int[Pieces + 1][];
        (unknowns[0], at[0]) = Attach(member.Start, member.StartOffset, member.StartRelease);
        (unknowns[Pieces], at[Pieces]) = Attach(member.End, member.EndOffset, member.EndRelease);
        for (int p = 1; p < Pieces; p++)
        {
            unknowns[p] = [.. Each.Select(d => New(member.Id, d))];
            at[p] = new double[36];
            for (int d = 0; d < 6; d++)
            {
                at[p][d * 7] = 1;
            }
        }
        result.Pieces = [.. Enumerable.Range(0, Pieces).Select(p => new Piece(result, p, unknowns[p], at[p], unknowns[p + 1], at[p + 1]))];
        return result;

        // Local movements of a member's end (rows) from the unknowns of its node (columns).
        (int[] Unknowns, double[] Matrix) Attach(string node, Vec3 offset, Freedoms release)
        {
            (int Unknown, double Factor)[][] of = terms[NodeIndex(node)];
            List<int> found = [];
            List<double[]> columns = [];
            for (int d = 0; d < 3; d++)
            {
                Vec3 lever = offset.Cross(axes[d]);
                AddRow(d, axes[d], lever);
                AddRow(d + 3, Vec3.Zero, axes[d]);
            }
            double[] matrix = new double[6 * found.Count];
            for (int c = 0; c < found.Count; c++)
            {
                for (int r = 0; r < 6; r++)
                {
                    matrix[r * found.Count + c] = columns[c][r];
                }
            }
            return ([.. found], matrix);

            void AddRow(int row, Vec3 move, Vec3 turn)
            {
                if ((release & Each[row]) != 0)
                {
                    Put(row, New(member.Id, Each[row]), 1); // moves on its own, whatever the node does
                    return;
                }
                double[] factors = [move.X, move.Y, move.Z, turn.X, turn.Y, turn.Z];
                for (int d = 0; d < 6; d++)
                {
                    if (Math.Abs(factors[d]) > 1e-14)
                    {
                        foreach ((int unknown, double factor) in of[d])
                        {
                            Put(row, unknown, factors[d] * factor);
                        }
                    }
                }
            }

            void Put(int row, int unknown, double value)
            {
                int c = found.IndexOf(unknown);
                if (c < 0)
                {
                    c = found.Count;
                    found.Add(unknown);
                    columns.Add(new double[6]);
                }
                columns[c][row] += value;
            }
        }
    }

    /// <summary>Moves the prescribed unknowns to the end. Returns the number of the others.</summary>
    private int Renumber()
    {
        bool[] held = new bool[names.Count];
        for (int i = 0; i < Model.Nodes.Count; i++)
        {
            for (int d = 0; d < 6; d++)
            {
                if ((Model.Nodes[i].Fixed & Each[d]) != 0)
                {
                    held[terms[i][d][0].Unknown] = true;
                }
            }
        }
        int[] order = [.. Enumerable.Range(0, held.Length).OrderBy(u => held[u])];
        int[] number = new int[order.Length];
        for (int k = 0; k < order.Length; k++)
        {
            number[order[k]] = k;
        }
        (string, Freedoms)[] old = [.. names];
        for (int u = 0; u < old.Length; u++)
        {
            names[number[u]] = old[u];
        }
        foreach ((int Unknown, double Factor)[] list in terms.SelectMany(t => t).Distinct())
        {
            for (int k = 0; k < list.Length; k++)
            {
                list[k].Unknown = number[list[k].Unknown];
            }
        }
        foreach (Piece piece in Members.SelectMany(m => m.Pieces))
        {
            for (int k = 0; k < piece.Unknowns.Length; k++)
            {
                piece.Unknowns[k] = number[piece.Unknowns[k]];
            }
        }
        return held.Count(h => !h);
    }

    /// <summary>The unknowns for the movements of a node, by direction.</summary>
    public (int Unknown, double Factor)[] Terms(int node, int direction) => terms[node][direction];

    public Movement NodeMovement(int node, double[] u)
    {
        Span<double> d = stackalloc double[6];
        for (int k = 0; k < 6; k++)
        {
            foreach ((int unknown, double factor) in terms[node][k])
            {
                d[k] += factor * u[unknown];
            }
        }
        return new Movement(new Vec3(d[0], d[1], d[2]), new Vec3(d[3], d[4], d[5]));
    }

    /// <summary>Adds a force and moment on a node to a vector over the unknowns.</summary>
    public void Push(int node, Vec3 force, Vec3 moment, double[] to)
    {
        double[] f = [force.X, force.Y, force.Z, moment.X, moment.Y, moment.Z];
        for (int k = 0; k < 6; k++)
        {
            foreach ((int unknown, double factor) in terms[node][k])
            {
                to[unknown] += factor * f[k];
            }
        }
    }

    public void AddSprings(SymmetricBuilder sum)
    {
        foreach (Spring spring in Model.Springs)
        {
            double[] k = [spring.Stiffness.X, spring.Stiffness.Y, spring.Stiffness.Z];
            for (int d = 0; d < 3; d++)
            {
                (int Unknown, double Factor)[] of = Terms(NodeIndex(spring.Node), d);
                for (int a = 0; a < of.Length && k[d] > 0; a++)
                {
                    for (int b = 0; b <= a; b++)
                    {
                        sum.Add(of[a].Unknown, of[b].Unknown, k[d] * of[a].Factor * of[b].Factor);
                    }
                }
            }
        }
    }

    /// <summary>Adds up a matrix over the free unknowns from the local matrix of each piece.</summary>
    public SparseSymmetric Assemble(Func<Piece, (double Factor, double[] Matrix)> local, Action<SymmetricBuilder>? more = null)
    {
        SymmetricBuilder sum = new(Free, All.Length * 100);
        foreach (Piece piece in All)
        {
            (double factor, double[] matrix) = local(piece);
            double[] global = piece.ToGlobal(matrix);
            int m = piece.Unknowns.Length;
            for (int i = 0; i < m; i++)
            {
                for (int j = 0; j <= i; j++)
                {
                    if (piece.Unknowns[i] < Free && piece.Unknowns[j] < Free)
                    {
                        sum.Add(piece.Unknowns[i], piece.Unknowns[j], factor * global[i * m + j]);
                    }
                }
            }
        }
        more?.Invoke(sum);
        return sum.Build();
    }
}

internal sealed class MeshMember(Member member, Vec3[] axes, double length, Element element)
{
    public Member Member { get; } = member;

    /// <summary>Directions of the local x, y and z axes.</summary>
    public Vec3[] Axes { get; } = axes;

    public double Length { get; } = length;

    /// <summary>All pieces of a member are alike.</summary>
    public Element Element { get; } = element;

    public Piece[] Pieces { get; set; } = [];

    public Vec3 ToLocal(Vec3 v) => new(Axes[0].Dot(v), Axes[1].Dot(v), Axes[2].Dot(v));

    public Vec3 ToGlobal(Vec3 v) => v.X * Axes[0] + v.Y * Axes[1] + v.Z * Axes[2];
}

/// <summary>One element of a member.</summary>
internal sealed class Piece
{
    /// <summary>Local movements (12 rows) from the unknowns (columns).</summary>
    private readonly double[] map;

    public Piece(MeshMember member, int index, int[] start, double[] startMap, int[] end, double[] endMap)
    {
        Owner = member;
        Index = index;
        int[] distinct = [.. start.Union(end)];
        Unknowns = distinct;
        map = new double[Element.Size * distinct.Length];
        Fill(0, start, startMap);
        Fill(6, end, endMap);

        void Fill(int firstRow, int[] unknowns, double[] part)
        {
            for (int c = 0; c < unknowns.Length; c++)
            {
                int column = Array.IndexOf(distinct, unknowns[c]);
                for (int r = 0; r < 6; r++)
                {
                    map[(firstRow + r) * distinct.Length + column] = part[r * unknowns.Length + c];
                }
            }
        }
    }

    public MeshMember Owner { get; }

    public int Index { get; }

    /// <summary>Distance from the start of the member.</summary>
    public double From => Index * Owner.Element.Length;

    public int[] Unknowns { get; }

    public double[] ToGlobal(double[] local)
    {
        int m = Unknowns.Length;
        double[] half = new double[Element.Size * m];
        for (int i = 0; i < Element.Size; i++)
        {
            for (int k = 0; k < Element.Size; k++)
            {
                double value = local[i * Element.Size + k];
                if (value != 0)
                {
                    for (int c = 0; c < m; c++)
                    {
                        half[i * m + c] += value * map[k * m + c];
                    }
                }
            }
        }
        double[] global = new double[m * m];
        for (int k = 0; k < Element.Size; k++)
        {
            for (int r = 0; r < m; r++)
            {
                double value = map[k * m + r];
                if (value != 0)
                {
                    for (int c = 0; c < m; c++)
                    {
                        global[r * m + c] += value * half[k * m + c];
                    }
                }
            }
        }
        return global;
    }

    public double[] LocalMovement(double[] u)
    {
        double[] d = new double[Element.Size];
        for (int r = 0; r < d.Length; r++)
        {
            for (int c = 0; c < Unknowns.Length; c++)
            {
                d[r] += map[r * Unknowns.Length + c] * u[Unknowns[c]];
            }
        }
        return d;
    }

    /// <summary>The combination of local movements given by the factors, as factors of the unknowns.</summary>
    public double[] Along(double[] factors)
    {
        double[] row = new double[Unknowns.Length];
        for (int r = 0; r < factors.Length; r++)
        {
            for (int c = 0; c < row.Length; c++)
            {
                row[c] += factors[r] * map[r * row.Length + c];
            }
        }
        return row;
    }

    /// <summary>Adds local end forces to a vector over the unknowns.</summary>
    public void Push(double[] local, double factor, double[] to)
    {
        for (int r = 0; r < local.Length; r++)
        {
            for (int c = 0; c < Unknowns.Length; c++)
            {
                to[Unknowns[c]] += factor * map[r * Unknowns.Length + c] * local[r];
            }
        }
    }
}
