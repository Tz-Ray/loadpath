namespace Loadpath.Numerics;

/// <summary>A solution of K x = value * A x, scaled so that x' A x = 1.</summary>
public sealed record EigenPair(double Value, double[] Vector);

/// <summary>Finds a few eigenvalues of large sparse problems and checks that none was missed.</summary>
public static class EigenSolver
{
    private const int BlockSize = 6;
    private const int LargestBasis = 1200;

    /// <summary>
    /// Finds the smallest positive values for which K x = value * A x has a solution. K must be positive definite; A may be
    /// singular or indefinite.
    /// </summary>
    /// <remarks>
    /// A block Krylov method on the inverse of K, in which vectors are kept orthogonal with respect to K. Starting from several
    /// vectors at once finds repeated eigenvalues up to that many times. <paramref name="countBelow"/> then tells whether the
    /// list is complete; if not, the search goes on from fresh vectors.
    /// </remarks>
    /// <param name="countBelow">The number of solutions between zero and a given value, from the inertia of K - value * A.</param>
    /// <returns>In ascending order. Fewer than asked for if there are no more.</returns>
    public static EigenPair[] Smallest(Factorization k, SparseSymmetric a, int count, Func<double, int> countBelow, double tolerance = 1e-9)
    {
        Basis basis = new(k, a);
        Random random = new(20260101); // any fixed number, so that results repeat
        basis.AddRandom(BlockSize, random);
        int nextCheck = 0;
        while (true)
        {
            bool exhausted = !basis.Expand();
            if (!exhausted && basis.Count < nextCheck)
            {
                continue;
            }
            nextCheck = basis.Count + Math.Max(BlockSize, basis.Count / 5);
            (EigenPair[] found, bool converged, int positive) = basis.Extract(count, tolerance);
            if (!converged && !exhausted)
            {
                if (basis.Count > LargestBasis)
                {
                    throw new InvalidOperationException($"eigenvalues did not converge with {basis.Count} vectors");
                }
                continue;
            }
            if (found.Length == 0 && positive == 0)
            {
                return found;
            }
            double limit = found[^1].Value * (1 + 1e-6);
            if (countBelow(limit) <= basis.CountBelow(limit))
            {
                return found;
            }
            if (basis.AddRandom(BlockSize, random) == 0)
            {
                throw new InvalidOperationException("some eigenvalues exist but cannot be found");
            }
        }
    }

    private sealed class Basis(Factorization k, SparseSymmetric a)
    {
        private readonly List<double[]> vectors = [];
        private readonly List<double[]> timesK = [];

        /// <summary>Lower triangle of V' A V for the first vectors, those that have been multiplied by A.</summary>
        private readonly List<double[]> projected = [];

        /// <summary>For each vector multiplied by A, how much of the product points along vectors not yet multiplied.</summary>
        private readonly List<double[]> timesA = [];
        private double[] ritz = [];

        public int Count => vectors.Count;

        /// <summary>Adds random vectors, orthogonal to the present ones. Returns how many could be added.</summary>
        public int AddRandom(int wanted, Random random)
        {
            int added = 0;
            for (int i = 0; i < wanted; i++)
            {
                double[] r = new double[a.Size];
                for (int j = 0; j < r.Length; j++)
                {
                    r[j] = random.NextDouble() - 0.5;
                }
                added += Add(a.Multiply(r)) ? 1 : 0;
            }
            return added;
        }

        /// <summary>Adds the solution of K x = b to the basis, unless it already lies within it.</summary>
        private bool Add(double[] b)
        {
            double[] x = k.Solve(b);
            double before = Math.Sqrt(Math.Max(0, DenseKernels.Dot(x, b)));
            for (int pass = 0; pass < 2; pass++) // once is not enough in floating point; twice is
            {
                for (int i = 0; i < vectors.Count; i++)
                {
                    double along = DenseKernels.Dot(timesK[i], x);
                    DenseKernels.AddMultiple(-along, vectors[i], x);
                    DenseKernels.AddMultiple(-along, timesK[i], b);
                }
            }
            double left = Math.Sqrt(Math.Max(0, DenseKernels.Dot(x, b)));
            if (!(left > 1e-9 * before))
            {
                return false;
            }
            for (int i = 0; i < x.Length; i++)
            {
                x[i] /= left;
                b[i] /= left;
            }
            vectors.Add(x);
            timesK.Add(b);
            return true;
        }

        /// <summary>Multiplies the vectors that have not been multiplied yet. Returns false if that led nowhere new.</summary>
        public bool Expand()
        {
            int first = projected.Count;
            int last = vectors.Count;
            for (int j = first; j < last; j++)
            {
                double[] product = a.Multiply(vectors[j]);
                timesA.Add(product);
                double[] row = new double[j + 1];
                for (int i = 0; i <= j; i++)
                {
                    row[i] = DenseKernels.Dot(vectors[i], product);
                }
                projected.Add(row);
            }
            bool grown = false;
            for (int j = first; j < last; j++)
            {
                grown |= Add([.. timesA[j]]);
            }
            return grown;
        }

        /// <summary>The best approximations within the basis, and whether they are good enough.</summary>
        public (EigenPair[] Pairs, bool Converged, int Positive) Extract(int count, double tolerance)
        {
            (double[] values, double[][] shapes) = DenseEigen.Solve([.. projected]);
            ritz = values;
            // The largest inverse is the smallest value.
            int positive = values.Count(v => v > 1e-14 * Math.Abs(values[^1]) && v > 0);
            int wanted = Math.Min(count, positive);
            bool converged = positive >= count;
            EigenPair[] pairs = new EigenPair[wanted];
            for (int w = 0; w < wanted; w++)
            {
                double inverse = values[^(w + 1)];
                double[] shape = shapes[^(w + 1)];
                converged = converged && Residual(shape) <= tolerance * inverse;
                double[] x = new double[a.Size];
                for (int i = 0; i < shape.Length; i++)
                {
                    DenseKernels.AddMultiple(shape[i] / Math.Sqrt(inverse), vectors[i], x);
                }
                pairs[w] = new EigenPair(1 / inverse, x);
            }
            return (pairs, converged, positive);
        }

        public int CountBelow(double limit) => ritz.Count(v => v > 0 && 1 / v < limit);

        /// <summary>
        /// Length of K^-1 A x - x / value: the part of A x that leads out of the multiplied vectors, into those that wait.
        /// </summary>
        private double Residual(double[] shape)
        {
            double sum = 0;
            for (int n = projected.Count; n < vectors.Count; n++)
            {
                double along = 0;
                for (int j = Math.Max(0, projected.Count - 4 * BlockSize); j < projected.Count; j++)
                {
                    along += shape[j] * DenseKernels.Dot(vectors[n], timesA[j]);
                }
                sum += along * along;
            }
            return Math.Sqrt(sum);
        }
    }
}
