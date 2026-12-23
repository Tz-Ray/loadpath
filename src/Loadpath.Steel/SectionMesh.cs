namespace Loadpath.Steel;

/// <summary>Six-node triangles over a cross-section, and integrals over them. Coordinates are from the centroid.</summary>
internal sealed class SectionMesh
{
    /// <summary>Dunavant's six points, exact to the fourth degree: weight and two barycentric coordinates.</summary>
    private static readonly (double Weight, double A, double B)[] Points =
        [.. Orbit(0.223381589678011, 0.445948490915965), .. Orbit(0.109951743655322, 0.091576213509771)];

    private readonly List<(double Y, double Z)> _nodes = [];
    private readonly List<int[]> _triangles = [];

    /// <summary>
    /// Cuts the region into strips at every corner and between, lines nodes up along the cuts, and fills each strip with
    /// triangles from one line of nodes to the next.
    /// </summary>
    public SectionMesh(Region region, double size)
    {
        ((double Y, double Z) A, (double Y, double Z) B, int Loop)[] edges = [.. region.Loops.SelectMany((loop, index) =>
            loop.Select((p, i) => (Centred(p), Centred(loop[(i + 1) % loop.Count]), index)))];
        (double reachY, double reachZ) = region.Reach();
        double tolerance = 1e-9 * Math.Max(reachY, reachZ);

        double[] levels = Refined(edges.Select(e => e.A.Z), size, tolerance);
        List<(double Left, double Right)>[] below = [.. levels.Select(_ => new List<(double, double)>())];
        List<(double Left, double Right)>[] above = [.. levels.Select(_ => new List<(double, double)>())];
        for (int i = 0; i + 1 < levels.Length; i++)
        {
            (double z0, double z1) = (levels[i], levels[i + 1]);
            var crossing = edges
                .Where(e => Math.Min(e.A.Z, e.B.Z) <= z0 + tolerance && Math.Max(e.A.Z, e.B.Z) >= z1 - tolerance)
                .Select(e => (Low: At(e.A, e.B, z0), High: At(e.A, e.B, z1)))
                .OrderBy(c => c.Low + c.High).ToArray();
            for (int k = 0; k + 1 < crossing.Length; k += 2)
            {
                above[i].Add((crossing[k].Low, crossing[k + 1].Low));
                below[i + 1].Add((crossing[k].High, crossing[k + 1].High));
            }
        }

        double[][] rows = [.. levels.Select((_, i) => Row([.. below[i], .. above[i]]))];
        int[] first = new int[levels.Length];
        for (int i = 0; i < levels.Length; i++)
        {
            first[i] = _nodes.Count;
            _nodes.AddRange(rows[i].Select(y => (y, levels[i])));
        }

        for (int i = 0; i + 1 < levels.Length; i++)
        {
            for (int k = 0; k < above[i].Count; k++)
            {
                Fill(Between(i, above[i][k]), Between(i + 1, below[i + 1][k]));
            }
        }

        LoopOf = AddMiddles(edges);

        (double Y, double Z) Centred((double Y, double Z) p) => (p.Y - region.CentroidY, p.Z - region.CentroidZ);

        double[] Row(List<(double Left, double Right)> spans)
            => [.. Refined(spans.SelectMany(s => new[] { s.Left, s.Right }), size, tolerance).Where(y => spans.Exists(s => Within(y, s)))];

        bool Within(double y, (double Left, double Right) span) => y >= span.Left - tolerance && y <= span.Right + tolerance;

        int[] Between(int row, (double Left, double Right) span)
            => [.. Enumerable.Range(0, rows[row].Length).Where(j => Within(rows[row][j], span)).Select(j => first[row] + j)];
    }

    /// <summary>For each node the loop whose edge it lies on, or -1 inside.</summary>
    public int[] LoopOf { get; }

    /// <summary>
    /// For each unknown, the integral of value·N + slopeY·∂N/∂y + slopeZ·∂N/∂z, where N is the function that belongs to it.
    /// </summary>
    /// <param name="unknownOf">Unknown of each node, or -1 where the solution is held at zero.</param>
    public double[] Integrate(int[] unknownOf, int unknowns, Func<double, double, (double Value, double SlopeY, double SlopeZ)> of)
    {
        double[] result = new double[unknowns];
        foreach (int[] triangle in _triangles)
        {
            foreach (var (weight, n, ny, nz) in Shape(triangle))
            {
                double y = 0, z = 0;
                for (int i = 0; i < 6; i++)
                {
                    y += n[i] * _nodes[triangle[i]].Y;
                    z += n[i] * _nodes[triangle[i]].Z;
                }

                (double value, double slopeY, double slopeZ) = of(y, z);
                for (int i = 0; i < 6; i++)
                {
                    if (unknownOf[triangle[i]] is >= 0 and int unknown)
                    {
                        result[unknown] += weight * (value * n[i] + slopeY * ny[i] + slopeZ * nz[i]);
                    }
                }
            }
        }

        return result;
    }

    public double SquareIntegral(int[] unknownOf, double[] solution) => _triangles.Sum(t => Shape(t).Sum(p => p.Weight
        * Math.Pow(Enumerable.Range(0, 6).Sum(i => unknownOf[t[i]] < 0 ? 0 : p.N[i] * solution[unknownOf[t[i]]]), 2)));

    /// <summary>The matrix of Laplace's equation for the given unknowns, factored.</summary>
    /// <param name="shared">How many unknowns at the end belong to many nodes each.</param>
    public EnvelopeCholesky Factor(int[] unknownOf, int unknowns, int shared)
    {
        var elements = new List<(int[] Unknowns, double[,] Stiffness)>(_triangles.Count);
        foreach (int[] triangle in _triangles)
        {
            double[,] stiffness = new double[6, 6];
            foreach (var (weight, _, ny, nz) in Shape(triangle))
            {
                for (int i = 0; i < 6; i++)
                {
                    for (int j = 0; j < 6; j++)
                    {
                        stiffness[i, j] += weight * (ny[i] * ny[j] + nz[i] * nz[j]);
                    }
                }
            }

            elements.Add(([.. triangle.Select(node => unknownOf[node])], stiffness));
        }

        return new EnvelopeCholesky(elements, unknowns, shared);
    }

    private static (double, double, double)[] Orbit(double weight, double a) => [(weight, a, a), (weight, a, 1 - 2 * a), (weight, 1 - 2 * a, a)];

    private static double At((double Y, double Z) a, (double Y, double Z) b, double z) => a.Y + (b.Y - a.Y) * (z - a.Z) / (b.Z - a.Z);

    /// <summary>The values in order, without repeats, and with more put between so that no gap is wider than the size.</summary>
    private static double[] Refined(IEnumerable<double> values, double size, double tolerance)
    {
        var result = new List<double>();
        foreach (double value in values.Order())
        {
            if (result.Count == 0)
            {
                result.Add(value);
            }
            else if (value - result[^1] is double gap && gap > tolerance)
            {
                double from = result[^1];
                int pieces = Math.Max(1, (int)Math.Ceiling(gap / size - 1e-6));
                result.AddRange(Enumerable.Range(1, pieces).Select(i => i == pieces ? value : from + gap * i / pieces));
            }
        }

        return [.. result];
    }

    private void Fill(int[] low, int[] high)
    {
        for (int i = 0, j = 0; i + 1 < low.Length || j + 1 < high.Length;)
        {
            bool alongLow = j + 1 == high.Length
                || (i + 1 < low.Length && Square(low[i + 1], high[j]) <= Square(low[i], high[j + 1]));
            _triangles.Add(alongLow ? [low[i], low[i + 1], high[j]] : [low[i], high[j + 1], high[j]]);
            (i, j) = alongLow ? (i + 1, j) : (i, j + 1);
        }

        double Square(int a, int b) => Math.Pow(_nodes[a].Y - _nodes[b].Y, 2) + Math.Pow(_nodes[a].Z - _nodes[b].Z, 2);
    }

    /// <summary>Gives every triangle side a node in its middle, and says which nodes lie on which loop.</summary>
    private int[] AddMiddles(((double Y, double Z) A, (double Y, double Z) B, int Loop)[] edges)
    {
        var sides = new Dictionary<(int, int), (int Middle, int Uses)>();
        for (int t = 0; t < _triangles.Count; t++)
        {
            int[] corners = _triangles[t];
            int[] middles = [.. Enumerable.Range(0, 3).Select(i => Middle(corners[i], corners[(i + 1) % 3]))];
            _triangles[t] = [.. corners, .. middles];
        }

        int[] loopOf = [.. Enumerable.Repeat(-1, _nodes.Count)];
        foreach (var ((a, b), (middle, uses)) in sides)
        {
            if (uses == 1)
            {
                loopOf[a] = loopOf[b] = loopOf[middle] = edges.MinBy(e => Region.Distance(_nodes[middle], e.A, e.B)).Loop;
            }
        }

        return loopOf;

        int Middle(int a, int b)
        {
            (int, int) side = (Math.Min(a, b), Math.Max(a, b));
            if (!sides.TryGetValue(side, out var known))
            {
                known = (_nodes.Count, 0);
                _nodes.Add(((_nodes[a].Y + _nodes[b].Y) / 2, (_nodes[a].Z + _nodes[b].Z) / 2));
            }

            sides[side] = (known.Middle, known.Uses + 1);
            return known.Middle;
        }
    }

    /// <summary>At each integration point its share of the area, and the six functions with their slopes.</summary>
    private IEnumerable<(double Weight, double[] N, double[] Ny, double[] Nz)> Shape(int[] triangle)
    {
        ((double y1, double z1), (double y2, double z2), (double y3, double z3)) =
            (_nodes[triangle[0]], _nodes[triangle[1]], _nodes[triangle[2]]);
        double twice = (y2 - y1) * (z3 - z1) - (y3 - y1) * (z2 - z1);
        double[] dy = [(z2 - z3) / twice, (z3 - z1) / twice, (z1 - z2) / twice];
        double[] dz = [(y3 - y2) / twice, (y1 - y3) / twice, (y2 - y1) / twice];
        foreach (var (weight, a, b) in Points)
        {
            double[] l = [a, b, 1 - a - b];
            double[] n = new double[6], ny = new double[6], nz = new double[6];
            for (int i = 0; i < 3; i++)
            {
                int j = (i + 1) % 3;
                n[i] = l[i] * (2 * l[i] - 1);
                ny[i] = (4 * l[i] - 1) * dy[i];
                nz[i] = (4 * l[i] - 1) * dz[i];
                n[i + 3] = 4 * l[i] * l[j];
                ny[i + 3] = 4 * (l[i] * dy[j] + l[j] * dy[i]);
                nz[i + 3] = 4 * (l[i] * dz[j] + l[j] * dz[i]);
            }

            yield return (weight * twice / 2, n, ny, nz);
        }
    }
}
