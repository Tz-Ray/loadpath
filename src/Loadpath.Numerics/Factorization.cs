using System.Buffers;

namespace Loadpath.Numerics;

/// <summary>The matrix has no usable inverse. For a structure this means that it, or part of it, can move freely.</summary>
/// <param name="unknown">The unknown at which this was noticed.</param>
public sealed class SingularMatrixException(int unknown)
    : Exception($"the matrix is singular, or nearly so, at unknown {unknown}")
{
    public int Unknown { get; } = unknown;
}

/// <summary>
/// A sparse symmetric matrix split into L D L^T, for solving equations with it. There is no pivoting, which is safe for
/// positive definite matrices; for others the smallest pivot tells how far to trust the result.
/// </summary>
/// <remarks>
/// The multifrontal method: each supernode collects its part of the matrix and what its children leave over in a small dense
/// matrix, eliminates its own columns there, and passes the rest on. Independent branches are worked on at the same time. The
/// order of additions is fixed, so the result does not depend on the number of processors.
/// </remarks>
public sealed class Factorization
{
    /// <summary>Pivots below this fraction of the original diagonal count as zero.</summary>
    private const double Tiny = 1e-13;

    /// <summary>Branches with less work than this are not split up any further.</summary>
    private const double SmallBranch = 2e6;

    private readonly Symbolic symbolic;
    private readonly double[][] panels;

    private Factorization(Symbolic symbolic)
    {
        this.symbolic = symbolic;
        panels = new double[symbolic.Supernodes.Length][];
    }

    public Symbolic Symbolic => symbolic;

    /// <summary>
    /// How many eigenvalues of the matrix are negative: by Sylvester's law of inertia, as many as there are negative pivots.
    /// </summary>
    public int NegativeCount { get; private set; }

    /// <summary>The smallest pivot relative to the original diagonal entry of the same unknown.</summary>
    public double WeakestRatio { get; private set; } = double.PositiveInfinity;

    /// <summary>The unknown with that pivot.</summary>
    public int WeakestUnknown { get; private set; } = -1;

    /// <param name="symbolic">From an earlier matrix with entries in the same places, to save time.</param>
    /// <exception cref="SingularMatrixException">A pivot is zero or nearly so.</exception>
    public static Factorization Of(SparseSymmetric a, Symbolic? symbolic = null)
    {
        if (symbolic is null || !symbolic.Fits(a))
        {
            symbolic = Symbolic.Analyze(a);
        }
        Factorization result = new(symbolic);
        result.Run(a);
        return result;
    }

    private void Run(SparseSymmetric a)
    {
        Symbolic.Supernode[] nodes = symbolic.Supernodes;
        double[]?[] fronts = new double[]?[nodes.Length];
        Task[] finished = new Task[nodes.Length];
        int branchStart = 0;
        for (int s = 0; s < nodes.Length; s++)
        {
            bool small = nodes[s].WorkBelow < SmallBranch;
            if (small && nodes[s].Parent >= 0 && nodes[nodes[s].Parent].WorkBelow < SmallBranch)
            {
                finished[s] = Task.CompletedTask; // done as part of a larger branch
                continue;
            }
            if (small)
            {
                int from = branchStart;
                int to = s;
                finished[s] = Task.Run(() =>
                {
                    for (int k = from; k <= to; k++)
                    {
                        Front(a, k, fronts);
                    }
                });
            }
            else
            {
                finished[s] = After([.. nodes[s].Children.Select(c => finished[c])], s);
            }
            branchStart = s + 1;
        }
        Task.WhenAll(finished).GetAwaiter().GetResult();

        for (int s = 0; s < nodes.Length; s++)
        {
            for (int c = 0; c < nodes[s].Columns; c++)
            {
                double pivot = panels[s][c + c * nodes[s].Front];
                NegativeCount += pivot < 0 ? 1 : 0;
                int unknown = symbolic.Original[nodes[s].First + c];
                double ratio = Math.Abs(pivot / a.Diagonal(unknown));
                if (ratio < WeakestRatio)
                {
                    WeakestRatio = ratio;
                    WeakestUnknown = unknown;
                }
            }
        }

        async Task After(Task[] children, int s)
        {
            await Task.WhenAll(children).ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
            Front(a, s, fronts);
        }
    }

    private void Front(SparseSymmetric a, int s, double[]?[] fronts)
    {
        Symbolic.Supernode node = symbolic.Supernodes[s];
        int size = node.Front;
        double[] front = ArrayPool<double>.Shared.Rent(size * size);
        Array.Clear(front, 0, size * size);
        for (int e = symbolic.EntryStart[s]; e < symbolic.EntryStart[s + 1]; e++)
        {
            front[symbolic.EntryPlace[e]] = a.Value[symbolic.Entry[e]];
        }
        foreach (int c in node.Children)
        {
            Symbolic.Supernode child = symbolic.Supernodes[c];
            double[] from = fronts[c]!;
            int[] place = child.InParent;
            for (int j = 0; j < place.Length; j++)
            {
                int source = child.Columns + (child.Columns + j) * child.Front;
                int target = place[j] * size;
                for (int i = j; i < place.Length; i++)
                {
                    front[target + place[i]] += from[source + i];
                }
            }
            ArrayPool<double>.Shared.Return(from);
            fronts[c] = null;
        }

        double[] smallest = new double[node.Columns];
        for (int c = 0; c < smallest.Length; c++)
        {
            smallest[c] = Tiny * Math.Abs(a.Diagonal(symbolic.Original[node.First + c]));
        }
        int failed = DenseKernels.Eliminate(front, size, node.Columns, smallest);
        if (failed >= 0)
        {
            throw new SingularMatrixException(symbolic.Original[node.First + failed]);
        }
        panels[s] = front.AsSpan(0, size * node.Columns).ToArray();
        if (node.Below.Length > 0)
        {
            fronts[s] = front;
        }
        else
        {
            ArrayPool<double>.Shared.Return(front);
        }
    }

    /// <summary>Solves A x = b.</summary>
    public double[] Solve(ReadOnlySpan<double> b)
    {
        int n = symbolic.Size;
        ArgumentOutOfRangeException.ThrowIfNotEqual(b.Length, n);
        double[] y = new double[n];
        for (int k = 0; k < n; k++)
        {
            y[k] = b[symbolic.Original[k]];
        }
        double[] below = new double[symbolic.Supernodes.Max(s => s.Below.Length)];
        for (int s = 0; s < panels.Length; s++)
        {
            Symbolic.Supernode node = symbolic.Supernodes[s];
            Span<double> own = y.AsSpan(node.First, node.Columns);
            Span<double> rest = below.AsSpan(0, node.Below.Length);
            rest.Clear();
            for (int c = 0; c < node.Columns; c++)
            {
                ReadOnlySpan<double> column = panels[s].AsSpan(c * node.Front, node.Front);
                DenseKernels.AddMultiple(-own[c], column[(c + 1)..node.Columns], own[(c + 1)..]);
                DenseKernels.AddMultiple(-own[c], column[node.Columns..], rest);
                own[c] /= column[c];
            }
            for (int i = 0; i < rest.Length; i++)
            {
                y[node.Below[i]] += rest[i];
            }
        }
        for (int s = panels.Length - 1; s >= 0; s--)
        {
            Symbolic.Supernode node = symbolic.Supernodes[s];
            Span<double> own = y.AsSpan(node.First, node.Columns);
            Span<double> rest = below.AsSpan(0, node.Below.Length);
            for (int i = 0; i < rest.Length; i++)
            {
                rest[i] = y[node.Below[i]];
            }
            for (int c = node.Columns - 1; c >= 0; c--)
            {
                ReadOnlySpan<double> column = panels[s].AsSpan(c * node.Front, node.Front);
                own[c] -= DenseKernels.Dot(column[(c + 1)..node.Columns], own[(c + 1)..]) + DenseKernels.Dot(column[node.Columns..], rest);
            }
        }
        double[] x = new double[n];
        for (int k = 0; k < n; k++)
        {
            x[symbolic.Original[k]] = y[k];
        }
        return x;
    }
}
