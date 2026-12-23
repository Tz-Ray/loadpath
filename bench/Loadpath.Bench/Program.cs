using System.Diagnostics;
using Loadpath.Numerics;

static SparseSymmetric Grid(int nx, int ny, int nz)
{
    SymmetricBuilder b = new(nx * ny * nz);
    for (int i = 0; i < nx * ny * nz; i++)
    {
        int x = i % nx, y = i / nx % ny, z = i / nx / ny;
        b.Add(i, i, 6);
        if (x + 1 < nx) { b.Add(i, i + 1, -1); }
        if (y + 1 < ny) { b.Add(i, i + nx, -1); }
        if (z + 1 < nz) { b.Add(i, i + nx * ny, -1); }
    }
    return b.Build();
}

foreach ((int nx, int ny, int nz) in new[] { (10, 10, 10), (300, 300, 1), (30, 30, 30), (45, 45, 45) })
{
    for (int round = 0; round < 2; round++)
    {
        Stopwatch w = Stopwatch.StartNew();
        SparseSymmetric a = Grid(nx, ny, nz);
        double build = w.Elapsed.TotalSeconds; w.Restart();
        Symbolic s = Symbolic.Analyze(a);
        double analyze = w.Elapsed.TotalSeconds; w.Restart();
        TimeSpan cpu = Process.GetCurrentProcess().TotalProcessorTime;
        Factorization f = Factorization.Of(a, s);
        double factor = w.Elapsed.TotalSeconds; cpu = Process.GetCurrentProcess().TotalProcessorTime - cpu; w.Restart();
        f.Solve(new double[a.Size]);
        double solve = w.Elapsed.TotalSeconds;
        Console.WriteLine($"{nx}x{ny}x{nz}: build {build:F3} s, analyze {analyze:F3} s, factor {factor:F3} s ({cpu.TotalSeconds:F2} cpu, {2 * s.Work / cpu.TotalSeconds / 1e9:F1} Gflop per cpu second), solve {solve:F3} s, factor entries {s.FactorCount / 1e6:F2} M, work {s.Work / 1e9:F2} G");
    }
}
