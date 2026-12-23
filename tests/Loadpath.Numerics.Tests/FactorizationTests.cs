using Loadpath.Numerics;

namespace Loadpath.Numerics.Tests;

public class FactorizationTests
{
    /// <summary>Random sparse matrix. A large shift makes it positive definite; zero leaves it indefinite.</summary>
    private static SparseSymmetric RandomMatrix(Random random, int size, double density, double shift)
    {
        SymmetricBuilder b = new(size);
        for (int i = 0; i < size; i++)
        {
            b.Add(i, i, shift + random.NextDouble() - 0.5);
            for (int k = 0; k < density * size; k++)
            {
                b.Add(i, random.Next(size), random.NextDouble() - 0.5);
            }
        }
        return b.Build();
    }

    internal static double[][] Dense(SparseSymmetric a)
    {
        double[][] full = new double[a.Size][];
        for (int j = 0; j < a.Size; j++)
        {
            double[] unit = new double[a.Size];
            unit[j] = 1;
            full[j] = a.Multiply(unit);
        }
        return full;
    }

    /// <summary>The seven-point finite-difference Laplacian on a box, whose eigenvalues are known.</summary>
    internal static SparseSymmetric Grid(int nx, int ny, int nz)
    {
        SymmetricBuilder b = new(nx * ny * nz);
        for (int z = 0; z < nz; z++)
        {
            for (int y = 0; y < ny; y++)
            {
                for (int x = 0; x < nx; x++)
                {
                    int i = x + nx * (y + ny * z);
                    b.Add(i, i, 6);
                    if (x + 1 < nx)
                    {
                        b.Add(i, i + 1, -1);
                    }
                    if (y + 1 < ny)
                    {
                        b.Add(i, i + nx, -1);
                    }
                    if (z + 1 < nz)
                    {
                        b.Add(i, i + nx * ny, -1);
                    }
                }
            }
        }
        return b.Build();
    }

    private static double RelativeError(SparseSymmetric a, double[] x, double[] b)
    {
        double[] back = a.Multiply(x);
        return back.Zip(b, (p, q) => Math.Abs(p - q)).Max() / b.Max(Math.Abs);
    }

    [Fact]
    public void Solves_random_systems_of_every_size()
    {
        Random random = new(1);
        for (int size = 1; size <= 150; size++)
        {
            SparseSymmetric a = RandomMatrix(random, size, random.NextDouble() * 0.1, 10 + size);
            double[] b = [.. Enumerable.Range(0, size).Select(_ => random.NextDouble() - 0.5)];
            Factorization f = Factorization.Of(a);
            Assert.InRange(RelativeError(a, f.Solve(b), b), 0, 1e-12);
            Assert.Equal(0, f.NegativeCount);
        }
    }

    /// <summary>Large enough for the blocked update, the tiles at the edges and the parallel branches.</summary>
    [Theory]
    [InlineData(700, 1, 1)]
    [InlineData(60, 50, 1)]
    [InlineData(17, 16, 15)]
    [InlineData(28, 27, 26)]
    public void Solves_grids(int nx, int ny, int nz)
    {
        SparseSymmetric a = Grid(nx, ny, nz);
        Random random = new(2);
        double[] b = [.. Enumerable.Range(0, a.Size).Select(_ => random.NextDouble() - 0.5)];
        double[] x = Factorization.Of(a).Solve(b);
        Assert.InRange(RelativeError(a, x, b), 0, 1e-12);
    }

    [Fact]
    public void Solves_a_dense_matrix()
    {
        SymmetricBuilder b = new(203);
        for (int i = 0; i < 203; i++)
        {
            for (int j = 0; j <= i; j++)
            {
                b.Add(i, j, 1.0 / (1 + i + j) + (i == j ? 1 : 0));
            }
        }
        SparseSymmetric a = b.Build();
        double[] ones = new double[203];
        Array.Fill(ones, 1);
        Assert.InRange(RelativeError(a, Factorization.Of(a).Solve(ones), ones), 0, 1e-13);
    }

    [Fact]
    public void Counts_negative_eigenvalues()
    {
        Random random = new(3);
        for (int round = 0; round < 60; round++)
        {
            SparseSymmetric a = RandomMatrix(random, 5 + 2 * round, 0.03, 0);
            int expected = DenseEigen.Solve(Dense(a)).Values.Count(v => v < 0);
            Assert.Equal(expected, Factorization.Of(a).NegativeCount);
        }
    }

    [Fact]
    public void Gives_the_same_bits_every_time_and_when_the_analysis_is_reused()
    {
        SparseSymmetric a = Grid(20, 20, 20);
        double[] b = [.. Enumerable.Range(0, a.Size).Select(i => Math.Sin(i))];
        Factorization first = Factorization.Of(a);
        double[] x = first.Solve(b);
        for (int i = 0; i < 5; i++)
        {
            Assert.Equal(x, Factorization.Of(a, first.Symbolic).Solve(b));
        }
    }

    [Fact]
    public void Names_the_unknown_that_makes_a_matrix_singular()
    {
        // Two chains of springs. The second one is not attached to anything.
        SymmetricBuilder b = new(8);
        b.Add(0, 0, 1);
        foreach (int i in new[] { 0, 1, 2, 4, 5, 6 })
        {
            b.Add(i, i, 1);
            b.Add(i + 1, i + 1, 1);
            b.Add(i, i + 1, -1);
        }
        SingularMatrixException e = Assert.Throws<SingularMatrixException>(() => Factorization.Of(b.Build()));
        Assert.InRange(e.Unknown, 4, 7);
    }

    [Fact]
    public void Adds_up_entries_given_twice_and_from_either_side()
    {
        SymmetricBuilder b = new(3);
        b.Add(0, 2, 1);
        b.Add(2, 0, 2);
        b.Add(1, 1, 5);
        Assert.Equal([[0, 0, 3], [0, 5, 0], [3, 0, 0]], Dense(b.Build()));
        Assert.Throws<ArgumentOutOfRangeException>(() => b.Add(3, 0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => b.Add(0, -1, 1));
    }

    /// <summary>Guards the quality of the ordering. A 3-D grid of n^3 has a factor of roughly 10 n^4 entries when ordered well.</summary>
    [Fact]
    public void Keeps_the_factor_sparse()
    {
        Assert.InRange(Symbolic.Analyze(Grid(1000, 1, 1)).FactorCount, 1999, 8000);
        Assert.InRange(Symbolic.Analyze(Grid(20, 20, 20)).FactorCount, 0, 10 * 20 * 20 * 20 * 20);
        Assert.InRange(Symbolic.Analyze(Grid(100, 100, 1)).FactorCount, 0, 31 * 100 * 100);
    }
}
