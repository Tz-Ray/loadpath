namespace Loadpath.Numerics;

/// <summary>All eigenvalues and eigenvectors of a small dense symmetric matrix.</summary>
/// <remarks>Householder reduction to tridiagonal form, then the QL method with implicit shifts (Wilkinson and Reinsch, 1971).</remarks>
public static class DenseEigen
{
    /// <param name="a">Rows of the matrix. Only the lower triangle is read.</param>
    /// <returns>Eigenvalues in ascending order, and for each its eigenvector of length one.</returns>
    public static (double[] Values, double[][] Vectors) Solve(double[][] a)
    {
        int n = a.Length;
        double[][] m = new double[n][];
        double[][] q = new double[n][]; // q[k] is column k of the accumulated transformation
        for (int i = 0; i < n; i++)
        {
            q[i] = new double[n];
            q[i][i] = 1;
            m[i] = new double[n];
            for (int j = 0; j < n; j++)
            {
                m[i][j] = j <= i ? a[i][j] : a[j][i];
            }
        }
        double[] d = new double[n];
        double[] e = new double[n + 1]; // e[i] couples i and i + 1
        Tridiagonalize(m, q);
        for (int i = 0; i < n; i++)
        {
            d[i] = m[i][i];
            e[i] = i + 1 < n ? m[i + 1][i] : 0;
        }
        for (int l = 0; l < n; l++)
        {
            Deflate(l, d, e, q);
        }
        int[] order = [.. Enumerable.Range(0, n).OrderBy(i => d[i])];
        return ([.. order.Select(i => d[i])], [.. order.Select(i => q[i])]);
    }

    private static void Tridiagonalize(double[][] m, double[][] q)
    {
        int n = m.Length;
        double[] v = new double[n];
        double[] p = new double[n];
        for (int k = 0; k + 2 < n; k++)
        {
            double norm = 0;
            for (int i = k + 1; i < n; i++)
            {
                v[i] = m[i][k];
                norm += v[i] * v[i];
            }
            norm = Math.Sqrt(norm);
            if (norm == 0)
            {
                continue;
            }
            v[k + 1] += v[k + 1] >= 0 ? norm : -norm;
            double length = Math.Sqrt(DenseKernels.Dot(v.AsSpan(k + 1), v.AsSpan(k + 1)));
            for (int i = k + 1; i < n; i++)
            {
                v[i] /= length;
            }

            // m := h m h with h = 1 - 2 v v^T
            Span<double> mirror = v.AsSpan(k + 1);
            for (int i = k; i < n; i++)
            {
                p[i] = DenseKernels.Dot(m[i].AsSpan(k + 1), mirror);
            }
            double along = DenseKernels.Dot(p.AsSpan(k + 1), mirror);
            for (int i = k; i < n; i++)
            {
                double vi = i > k ? v[i] : 0;
                DenseKernels.AddMultiple(-2 * (p[i] - 2 * along * vi), mirror, m[i].AsSpan(k + 1));
                DenseKernels.AddMultiple(-2 * vi, p.AsSpan(k), m[i].AsSpan(k));
            }

            // q := q h
            double[] product = new double[n];
            for (int i = k + 1; i < n; i++)
            {
                DenseKernels.AddMultiple(v[i], q[i], product);
            }
            for (int i = k + 1; i < n; i++)
            {
                DenseKernels.AddMultiple(-2 * v[i], product, q[i]);
            }
        }
    }

    /// <summary>Repeats QL steps until eigenvalue <paramref name="l"/> stands alone.</summary>
    private static void Deflate(int l, double[] d, double[] e, double[][] q)
    {
        int n = d.Length;
        for (int attempt = 0; attempt < 60; attempt++)
        {
            int end = l;
            while (end + 1 < n && Math.Abs(e[end]) > 1e-16 * (Math.Abs(d[end]) + Math.Abs(d[end + 1])))
            {
                end++;
            }
            if (end == l)
            {
                return;
            }
            double half = (d[l + 1] - d[l]) / (2 * e[l]);
            double shift = d[l] - e[l] / (half + Math.CopySign(double.Hypot(half, 1), half));
            double g = d[end] - shift;
            double sine = 1;
            double cosine = 1;
            double carried = 0;
            int i = end - 1;
            for (; i >= l; i--)
            {
                double f = sine * e[i];
                double b = cosine * e[i];
                double r = double.Hypot(f, g);
                e[i + 1] = r;
                if (r == 0)
                {
                    d[i + 1] -= carried;
                    break;
                }
                sine = f / r;
                cosine = g / r;
                g = d[i + 1] - carried;
                r = (d[i] - g) * sine + 2 * cosine * b;
                carried = sine * r;
                d[i + 1] = g + carried;
                g = cosine * r - b;
                double[] low = q[i];
                double[] high = q[i + 1];
                for (int k = 0; k < n; k++)
                {
                    (low[k], high[k]) = (cosine * low[k] - sine * high[k], sine * low[k] + cosine * high[k]);
                }
            }
            if (i < l)
            {
                d[l] -= carried;
                e[l] = g;
            }
            e[end] = 0;
        }
        throw new InvalidOperationException("the QL method did not converge; does the matrix contain NaN?");
    }
}
