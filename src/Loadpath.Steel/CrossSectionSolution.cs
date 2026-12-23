namespace Loadpath.Steel;

/// <summary>
/// Torsion, warping and shear of a cross-section of any outline, by finite elements over the section itself: Saint-Venant's
/// problem for J, the warping function for Cw and the shear centre, and the shear stress function (Poisson's ratio 0) for the
/// shear areas.
/// </summary>
/// <remarks>
/// Six-node triangles, about three across the mean wall thickness. The elements hold the parabola across a straight wall
/// exactly, so what error there is comes from corners. J from the stress function can only come out too small.
/// </remarks>
internal sealed class CrossSectionSolution
{
    public CrossSectionSolution(Region exact)
    {
        double perimeter = exact.Loops.Sum(loop => loop.Select((p, i) => Distance(p, loop[(i + 1) % loop.Count])).Sum());
        double thickness = 2 * exact.Area / perimeter;
        Region region = exact.Simplified(0.002 * thickness);
        var mesh = new SectionMesh(region, thickness / 3);

        // Stress function: nothing on the outer edge, one unknown constant on the edge of each hole.
        int inside = 0, holes = region.Loops.Count - 1;
        int[] tied = [.. mesh.LoopOf.Select(loop => loop < 0 ? inside++ : -1)];
        for (int node = 0; node < tied.Length; node++)
        {
            tied[node] = mesh.LoopOf[node] > 0 ? inside + mesh.LoopOf[node] - 1 : tied[node];
        }

        double[] load = mesh.Integrate(tied, inside + holes, (_, _) => (2, 0, 0));
        for (int hole = 0; hole < holes; hole++)
        {
            load[inside + hole] += 2 * Math.Abs(SignedArea(region.Loops[hole + 1]));
        }

        J = Dot(load, mesh.Factor(tied, inside + holes, holes).Solve(load));

        (double iy, double iz, double iyz) = (region.Iy, region.Iz, region.Iyz);
        double determinant = iy * iz - iyz * iyz;

        // Everything below is fixed only up to a constant, so one node is held.
        int count = mesh.LoopOf.Length - 1;
        int[] free = [.. Enumerable.Range(-1, count + 1)];
        EnvelopeCholesky laplace = mesh.Factor(free, count, 0);
        if (laplace.Pieces > 1)
        {
            throw new ArgumentException("the outline falls into separate pieces, or a hole cuts it apart", nameof(exact));
        }

        ShearZ = 1 / ShearFlexibility((y, z) => (iz * z - iyz * y) / determinant);
        ShearY = 1 / ShearFlexibility((y, z) => (iy * y - iyz * z) / determinant);

        // Warping about the centroid; taking out the part linear in y and z moves the pole to the shear centre.
        double[] warping = laplace.Solve(mesh.Integrate(free, count, (y, z) => (0, z, -y)));
        double[] one = mesh.Integrate(free, count, (_, _) => (1, 0, 0));
        double mean = Dot(one, warping) / region.Area;
        double withY = Dot(mesh.Integrate(free, count, (y, _) => (y, 0, 0)), warping);
        double withZ = Dot(mesh.Integrate(free, count, (_, z) => (z, 0, 0)), warping);
        CentreZ = (iy * withY - iyz * withZ) / determinant;
        CentreY = -(iz * withZ - iyz * withY) / determinant;
        Cw = Math.Max(0, mesh.SquareIntegral(free, warping) - mean * mean * region.Area - CentreZ * withY + CentreY * withZ);

        double ShearFlexibility(Func<double, double, double> stress)
        {
            double[] force = mesh.Integrate(free, count, (y, z) => (stress(y, z), 0, 0));
            return Dot(force, laplace.Solve(force));
        }
    }

    public double J { get; }

    public double Cw { get; }

    public double ShearY { get; }

    public double ShearZ { get; }

    /// <summary>Shear centre, from the centroid.</summary>
    public double CentreY { get; }

    public double CentreZ { get; }

    private static double Dot(double[] a, double[] b) => a.Zip(b, (x, y) => x * y).Sum();

    private static double Distance((double Y, double Z) a, (double Y, double Z) b)
        => Math.Sqrt(Math.Pow(a.Y - b.Y, 2) + Math.Pow(a.Z - b.Z, 2));

    private static double SignedArea(IReadOnlyList<(double Y, double Z)> loop)
        => loop.Select((p, i) => (p, q: loop[(i + 1) % loop.Count])).Sum(e => e.p.Y * e.q.Z - e.q.Y * e.p.Z) / 2;
}
