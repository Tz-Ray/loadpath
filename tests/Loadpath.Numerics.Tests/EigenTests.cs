using Loadpath.Numerics;

namespace Loadpath.Numerics.Tests;

public class EigenTests
{
    private static SparseSymmetric Identity(int n, Func<int, double> value)
    {
        SymmetricBuilder b = new(n);
        for (int i = 0; i < n; i++)
        {
            b.Add(i, i, value(i));
        }
        return b.Build();
    }

    private static int CountBelow(SparseSymmetric k, SparseSymmetric a, double value) =>
        Factorization.Of(k.Plus(-value, a)).NegativeCount;

    [Fact]
    public void Dense_solver_reproduces_the_matrix()
    {
        Random random = new(4);
        foreach (int n in new[] { 1, 2, 3, 10, 57 })
        {
            double[][] a = [.. Enumerable.Range(0, n).Select(i => Enumerable.Range(0, n).Select(_ => random.NextDouble() - 0.5).ToArray())];
            (double[] values, double[][] vectors) = DenseEigen.Solve(a);
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j <= i; j++)
                {
                    double sum = Enumerable.Range(0, n).Sum(k => values[k] * vectors[k][i] * vectors[k][j]);
                    Assert.Equal(a[i][j], sum, 1e-12);
                    double product = Enumerable.Range(0, n).Sum(k => vectors[i][k] * vectors[j][k]);
                    Assert.Equal(i == j ? 1 : 0, product, 1e-12);
                }
            }
        }
    }

    [Fact]
    public void Dense_solver_handles_repeated_and_zero_eigenvalues()
    {
        Assert.Equal([0, 0, 0], DenseEigen.Solve([[0, 0, 0], [0, 0, 0], [0, 0, 0]]).Values);
        double[] values = DenseEigen.Solve([[2, 0, 0, 0], [1, 2, 0, 0], [1, 1, 2, 0], [1, 1, 1, 2]]).Values;
        Assert.Equal(5, values[3], 1e-14);
        Assert.All(values[..3], v => Assert.Equal(1, v, 1e-14));
    }

    /// <summary>A cube has many threefold and sixfold eigenvalues, which are easy to miss.</summary>
    [Fact]
    public void Finds_repeated_eigenvalues_of_a_cube()
    {
        const int N = 12;
        SparseSymmetric k = FactorizationTests.Grid(N, N, N);
        SparseSymmetric a = Identity(k.Size, _ => 1);
        double[] line = [.. Enumerable.Range(1, N).Select(i => 2 - 2 * Math.Cos(i * Math.PI / (N + 1)))];
        double[] expected = [.. (from x in line from y in line from z in line orderby x + y + z select x + y + z).Take(40)];
        EigenPair[] found = EigenSolver.Smallest(Factorization.Of(k), a, 40, v => CountBelow(k, a, v));
        Assert.Equal(40, found.Length);
        for (int i = 0; i < 40; i++)
        {
            Assert.Equal(expected[i], found[i].Value, 1e-10);
            double[] left = k.Multiply(found[i].Vector);
            Assert.All(left.Zip(found[i].Vector), p => Assert.Equal(found[i].Value * p.Second, p.First, 1e-7));
        }
    }

    /// <summary>With mass on three places only there are exactly three modes.</summary>
    [Fact]
    public void Stops_when_there_are_no_more()
    {
        SparseSymmetric k = FactorizationTests.Grid(30, 1, 1);
        SparseSymmetric a = Identity(30, i => i is 3 or 11 or 20 ? 1 : 0);
        EigenPair[] found = EigenSolver.Smallest(Factorization.Of(k), a, 10, v => CountBelow(k, a, v));
        Assert.Equal(3, found.Length);
        Assert.All(found, p => Assert.Equal(1, p.Vector[3] * p.Vector[3] + p.Vector[11] * p.Vector[11] + p.Vector[20] * p.Vector[20], 1e-10));
        Assert.Empty(EigenSolver.Smallest(Factorization.Of(k), Identity(30, _ => 0), 2, _ => 0));
    }

    /// <summary>With an indefinite right-hand side, as in buckling, only positive values count.</summary>
    [Fact]
    public void Ignores_negative_eigenvalues()
    {
        SparseSymmetric k = Identity(50, _ => 1);
        SparseSymmetric a = Identity(50, i => i % 2 == 0 ? -1.0 - i : 1.0 / (1 + i));
        EigenPair[] found = EigenSolver.Smallest(Factorization.Of(k), a, 4, v => CountBelow(k, a, v));
        Assert.Equal([2, 4, 6, 8], found.Select(p => Math.Round(p.Value, 9)));
    }
}
