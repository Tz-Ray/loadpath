using Loadpath.Model;

namespace Loadpath.Ifc;

/// <summary>Finds the direction that a set of vectors avoids, or prefers.</summary>
internal static class Directions
{
    /// <summary>
    /// The direction to which the vectors are most nearly perpendicular, each counted by its length. Null if no direction
    /// stands out, as for a cube.
    /// </summary>
    public static Vec3? Avoided(IEnumerable<Vec3> vectors)
    {
        (Vec3[] axes, double[] weights) = Principal(vectors.Where(v => v.Length > 0).Select(v => (v / v.Length, v.Length)));
        return weights[1] - weights[0] > 1e-3 * weights[2] ? axes[0] : null;
    }

    /// <summary>The direction in which some points spread most.</summary>
    public static Vec3 Spread(IReadOnlyList<Vec3> points)
    {
        Vec3 middle = points.Aggregate((a, b) => a + b) / points.Count;
        return Principal(points.Select(p => (p - middle, 1.0))).Axes[2];
    }

    /// <summary>Eigenvectors of the sum of weighted outer products, by Jacobi rotations, the smallest eigenvalue first.</summary>
    private static (Vec3[] Axes, double[] Weights) Principal(IEnumerable<(Vec3 Vector, double Weight)> terms)
    {
        var a = new double[3, 3];
        foreach ((Vec3 vector, double weight) in terms)
        {
            double[] v = [vector.X, vector.Y, vector.Z];
            for (int i = 0; i < 9; i++)
            {
                a[i / 3, i % 3] += weight * v[i / 3] * v[i % 3];
            }
        }

        Vec3[] axes = [Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ];
        for (int sweep = 0; sweep < 12; sweep++)
        {
            Rotate(a, axes, 0, 1);
            Rotate(a, axes, 0, 2);
            Rotate(a, axes, 1, 2);
        }

        double[] weights = [a[0, 0], a[1, 1], a[2, 2]];
        Array.Sort(weights, axes);
        return ([.. axes.Select(axis => axis.Normalized())], weights);
    }

    /// <summary>One rotation in the plane of p and q that makes the element between them zero.</summary>
    private static void Rotate(double[,] a, Vec3[] axes, int p, int q)
    {
        if (a[p, q] == 0)
        {
            return;
        }

        double angle = 0.5 * Math.Atan2(2 * a[p, q], a[q, q] - a[p, p]);
        (double s, double c) = Math.SinCos(angle);
        for (int k = 0; k < 3; k++)
        {
            (a[k, p], a[k, q]) = (c * a[k, p] - s * a[k, q], s * a[k, p] + c * a[k, q]);
        }

        for (int k = 0; k < 3; k++)
        {
            (a[p, k], a[q, k]) = (c * a[p, k] - s * a[q, k], s * a[p, k] + c * a[q, k]);
        }

        (axes[p], axes[q]) = (c * axes[p] - s * axes[q], s * axes[p] + c * axes[q]);
    }
}
