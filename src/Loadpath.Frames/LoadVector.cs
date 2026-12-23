using Loadpath.Model;

namespace Loadpath.Frames;

/// <summary>A load case spread over the mesh.</summary>
internal sealed class LoadVector
{
    public const double Gravity = 9.80665;

    private readonly Mesh mesh;

    /// <summary>For each loaded piece, the forces on its ends that would hold them still, in local axes.</summary>
    private readonly Dictionary<Piece, double[]> holding = [];

    public LoadVector(Mesh mesh, LoadCase load)
    {
        this.mesh = mesh;
        OnNodes = new double[mesh.Count];
        Prescribed = new double[mesh.Count];
        Dictionary<string, MeshMember> members = mesh.Members.ToDictionary(m => m.Member.Id);
        foreach (Load item in load.Loads)
        {
            switch (item)
            {
                case NodeLoad n:
                    mesh.Push(mesh.NodeIndex(n.Node), n.Force, n.Moment, OnNodes);
                    break;
                case SupportMovement s:
                    Prescribe(s);
                    break;
                case PointLoad p:
                    Point(Find(p.Member), p);
                    break;
                case LineLoad l:
                    Line(Find(l.Member), l);
                    break;
            }
        }
        if (load.SelfWeight != 0)
        {
            foreach (MeshMember m in mesh.Members)
            {
                Vec3 q = new(0, 0, -load.SelfWeight * Gravity * m.Element.Section.Area * m.Element.Material.Density);
                Line(m, new LineLoad(m.Member.Id, q, q));
            }
        }
        foreach ((Piece piece, ElementLoad on) in OnPieces)
        {
            holding[piece] = Hold(piece.Owner.Element, on);
        }

        MeshMember Find(string id) =>
            members.TryGetValue(id, out MeshMember? m) ? m : throw Mesh.Bad($"load case {load.Name} loads member {id}, which does not exist");
    }

    /// <summary>Forces applied to nodes, over all unknowns.</summary>
    public double[] OnNodes { get; }

    /// <summary>Prescribed movements, over all unknowns; 0 for the free ones.</summary>
    public double[] Prescribed { get; }

    public Dictionary<Piece, ElementLoad> OnPieces { get; } = [];

    public double[]? Holding(Piece piece) => holding.GetValueOrDefault(piece);

    /// <summary>Everything that pushes on the unknowns, loads on members included.</summary>
    public double[] Total()
    {
        double[] f = [.. OnNodes];
        foreach ((Piece piece, double[] ends) in holding)
        {
            piece.Push(ends, -1, f);
        }
        return f;
    }

    private void Prescribe(SupportMovement s)
    {
        int node = mesh.NodeIndex(s.Node);
        double[] d = [s.Translation.X, s.Translation.Y, s.Translation.Z, s.Rotation.X, s.Rotation.Y, s.Rotation.Z];
        for (int k = 0; k < 6; k++)
        {
            if (d[k] != 0)
            {
                (int unknown, _) = mesh.Terms(node, k)[0];
                if (unknown < mesh.Free)
                {
                    throw Mesh.Bad($"node {s.Node} is moved in a direction in which nothing holds it");
                }
                Prescribed[unknown] += d[k];
            }
        }
    }

    private ElementLoad On(Piece piece)
    {
        if (!OnPieces.TryGetValue(piece, out ElementLoad? load))
        {
            OnPieces.Add(piece, load = new ElementLoad());
        }
        return load;
    }

    private void Point(MeshMember m, PointLoad p)
    {
        double at = Within(m, p.At);
        double step = m.Element.Length;
        int index = Math.Min((int)(at / step), m.Pieces.Length - 1);
        On(m.Pieces[index]).Points.Add((Math.Min(at - index * step, step), m.ToLocal(p.Force), m.ToLocal(p.Moment)));
    }

    private void Line(MeshMember m, LineLoad l)
    {
        double from = Within(m, l.From);
        double to = double.IsPositiveInfinity(l.To) ? m.Length : Within(m, l.To);
        if (to < from)
        {
            throw Mesh.Bad($"a load on member {m.Member.Id} ends before it begins");
        }
        double step = m.Element.Length;
        foreach (Piece piece in m.Pieces)
        {
            double a = Math.Max(from, piece.From);
            double b = Math.Min(to, piece.From + step);
            if (b - a > 1e-12 * m.Length)
            {
                On(piece).Lines.Add((Math.Max(0, a - piece.From), Math.Min(step, b - piece.From), At(a), At(b)));
            }
        }

        Vec3 At(double x) => m.ToLocal(l.AtFrom + (x - from) / (to - from) * (l.AtTo - l.AtFrom));
    }

    private static double Within(MeshMember m, double at)
    {
        if (!(at >= -1e-6 * m.Length && at <= (1 + 1e-6) * m.Length))
        {
            throw Mesh.Bad($"a load is {at} m along member {m.Member.Id}, which is {m.Length} m long");
        }
        return Math.Clamp(at, 0, m.Length);
    }

    /// <summary>
    /// Let the start be held in place without any force and see where the loads carry the end. The forces that bring it back
    /// are the ones that hold it. This needs no table of formulas, whatever the loads.
    /// </summary>
    private static double[] Hold(Element element, ElementLoad load)
    {
        Cut end = new Deflection(element, [(1, load)], default).End;
        double[] gone = [end.Move.X, end.Move.Y, end.Move.Z, end.Turn.X, end.Turn.Y, end.Turn.Z];
        double[] ends = new double[Element.Size];
        for (int r = 0; r < Element.Size; r++)
        {
            for (int c = 0; c < 6; c++)
            {
                ends[r] -= element.Stiffness[r * Element.Size + 6 + c] * gone[c];
            }
        }
        InnerForces f = end.Forces;
        double[] left = [f.N, f.Vy, f.Vz, f.T, f.My, f.Mz];
        for (int c = 0; c < 6; c++)
        {
            ends[6 + c] += left[c];
        }
        return ends;
    }
}
