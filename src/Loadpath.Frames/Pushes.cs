using Loadpath.Model;

namespace Loadpath.Frames;

/// <summary>
/// What a few small pushes do to a frame, one at a time and to first order: how far they move it, and how much the forces in its
/// members help them. Together these tell whether something is stiff enough to hold a compressed member in place.
/// </summary>
public sealed class Pushes
{
    /// <summary>
    /// The movements of a piece's ends that make it lean and bow in its local x-y plane, and in the x-z plane: both turns, then both
    /// shifts, of which only the difference matters.
    /// </summary>
    private static readonly int[][] Planes = [[5, 11, 1, 7], [4, 10, 2, 8]];

    /// <summary>What adds less than this part to every sum is left out: most of a building does not notice a push on one beam.</summary>
    private const double Unnoticed = 1e-9;

    private readonly Mesh mesh;
    private readonly double[][] forces;
    private readonly double[][] moved;
    private readonly Lazy<List<(int Member, int Plane, double[] Slopes)>> leaning;

    internal Pushes(Mesh mesh, double[][] forces, double[][] moved)
    {
        (this.mesh, this.forces, this.moved) = (mesh, forces, moved);
        Flexibility = [.. forces.Select(f => moved.Select(m => Dot(f, m)).ToArray())];
        leaning = new(Leaning);

        static double Dot(double[] a, double[] b)
        {
            double sum = 0;
            for (int i = 0; i < a.Length; i++)
            {
                sum += a[i] * b[i];
            }
            return sum;
        }
    }

    /// <summary>How far push j moves what push i pushes, in the direction of push i: metres per newton.</summary>
    public double[][] Flexibility { get; }

    /// <summary>New pushes made of these: number i has <paramref name="shares"/>[i][j] of push j.</summary>
    public Pushes Mixed(double[][] shares)
    {
        return new(mesh, [.. shares.Select(s => Sum(s, forces))], [.. shares.Select(s => Sum(s, moved))]);

        static double[] Sum(double[] share, double[][] of)
        {
            double[] sum = new double[of[0].Length];
            for (int j = 0; j < share.Length; j++)
            {
                AddMultiple(share[j], of[j], sum);
            }
            return sum;
        }
    }

    /// <summary>
    /// The work that compression does as the members lean and bow: with all pushes at strengths c, it is c^T S c. A frame with this
    /// compression buckles in a mix of these movements when S has grown to the size of <see cref="Flexibility"/>.
    /// </summary>
    /// <param name="compression">
    /// For each member of the model, in order, the compression that helps it to move along its local y and along its local z.
    /// </param>
    public double[][] Softening(IReadOnlyList<(double AlongY, double AlongZ)> compression)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(compression.Count, mesh.Members.Length);
        double[][] sum = [.. moved.Select(_ => new double[moved.Length])];
        foreach ((int member, int plane, double[] slopes) in leaning.Value)
        {
            double force = plane == 0 ? compression[member].AlongY : compression[member].AlongZ;
            for (int i = 0; force != 0 && i < sum.Length; i++)
            {
                AddMultiple(force * slopes[i], slopes, sum[i]);
            }
        }
        return sum;
    }

    private static void AddMultiple(double factor, double[] x, double[] y)
    {
        for (int i = 0; factor != 0 && i < x.Length; i++)
        {
            y[i] += factor * x[i];
        }
    }

    /// <summary>
    /// The integral of slope times slope over a piece is a sum of three products, each of a number that belongs to one push and one
    /// that belongs to the other. This finds these numbers.
    /// </summary>
    private List<(int, int, double[])> Leaning()
    {
        List<(int Member, int Plane, double[] Slopes)> all = [];
        double[] total = new double[moved.Length];
        for (int m = 0; m < mesh.Members.Length; m++)
        {
            double[][] roots = [.. Planes.Select(plane => Root(mesh.Members[m].Element.Geometric, plane))];
            foreach (Piece piece in mesh.Members[m].Pieces)
            {
                double[][] ends = [.. moved.Select(piece.LocalMovement)];
                for (int plane = 0; plane < Planes.Length; plane++)
                {
                    for (int c = 0; c < 3; c++)
                    {
                        double[] slopes = new double[moved.Length];
                        for (int i = 0; i < slopes.Length; i++)
                        {
                            for (int r = c; r < 4; r++)
                            {
                                slopes[i] += roots[plane][r * 4 + c] * ends[i][Planes[plane][r]];
                            }
                            total[i] += slopes[i] * slopes[i];
                        }
                        all.Add((m, plane, slopes));
                    }
                }
            }
        }
        all.RemoveAll(a => a.Slopes.Zip(total).All(p => p.First * p.First <= Unnoticed * p.Second));
        return all;
    }

    /// <summary>The lower triangle R with R R^T = the part of a that belongs to one plane. The last movement adds nothing new, so R has three columns.</summary>
    private static double[] Root(double[] a, int[] plane)
    {
        double[] root = new double[16];
        for (int c = 0; c < 3; c++)
        {
            for (int r = c; r < 4; r++)
            {
                double rest = a[plane[r] * Element.Size + plane[c]];
                for (int k = 0; k < c; k++)
                {
                    rest -= root[r * 4 + k] * root[c * 4 + k];
                }
                root[r * 4 + c] = r == c ? Math.Sqrt(rest) : rest / root[c * 4 + c];
            }
        }
        return root;
    }
}

public sealed partial class FrameAnalysis
{
    /// <summary>Pushes on nodes of the frame, each a set of forces, without any of its loads.</summary>
    public Pushes Push(IReadOnlyList<IReadOnlyList<NodeLoad>> pushes)
    {
        double[][] forces = [.. pushes.Select(push =>
        {
            double[] f = new double[mesh.Count];
            foreach (NodeLoad n in push)
            {
                mesh.Push(mesh.NodeIndex(n.Node), n.Force, n.Moment, f);
            }
            return f;
        })];
        return new Pushes(mesh, forces, [.. forces.Select(f => Solve(factors, new Loading(f, new double[mesh.Count])))]);
    }
}
