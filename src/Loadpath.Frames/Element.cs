namespace Loadpath.Frames;

/// <summary>
/// Matrices of a straight, uniform beam element in its local axes. The twelve freedoms are the translations and rotations of
/// the start, then those of the end.
/// </summary>
/// <remarks>
/// The shape functions are those of Timoshenko's beam theory. They solve the unloaded beam exactly, so that one element per
/// member is enough for first-order analysis.
/// </remarks>
internal sealed class Element
{
    public const int Size = 12;

    // Bending in the local x-y plane moves the ends along y and turns them about z; in the x-z plane, along z and about -y.
    private static readonly int[] AlongY = [1, 5, 7, 11];
    private static readonly int[] AlongZ = [2, 4, 8, 10];
    private static readonly double[] SignsY = [1, 1, 1, 1];
    private static readonly double[] SignsZ = [1, -1, 1, -1];

    // Gauss quadrature with four points, exact for the products of cubics that occur here.
    private static readonly double[] Points = [0.069431844202973712, 0.33000947820757187, 0.66999052179242813, 0.93056815579702629];
    private static readonly double[] Weights = [0.17392742256872693, 0.32607257743127307, 0.32607257743127307, 0.17392742256872693];

    private readonly double phiY;
    private readonly double phiZ;

    public Element(Model.Section section, Model.Material material, double length)
    {
        Section = section;
        Material = material;
        Length = length;
        ShearY = section.ShearY > 0 ? 1 / (material.G * section.ShearY) : 0;
        ShearZ = section.ShearZ > 0 ? 1 / (material.G * section.ShearZ) : 0;
        double square = length * length;
        phiY = 12 * material.E * section.Iz * ShearY / square;
        phiZ = 12 * material.E * section.Iy * ShearZ / square;

        Pair(Stiffness, 0, material.E * section.Area / length);
        Pair(Stiffness, 3, material.G * section.J / length);
        Bend(Stiffness, AlongY, SignsY, material.E * section.Iz, phiY);
        Bend(Stiffness, AlongZ, SignsZ, material.E * section.Iy, phiZ);

        Integrate(Geometric, AlongY, SignsY, phiY, (_, slope, _) => (slope, 1));
        Integrate(Geometric, AlongZ, SignsZ, phiZ, (_, slope, _) => (slope, 1));
    }

    public Model.Section Section { get; }

    public Model.Material Material { get; }

    public double Length { get; }

    /// <summary>Shear strain caused by a unit of shear force along y; 0 if shear deformation is ignored.</summary>
    public double ShearY { get; }

    public double ShearZ { get; }

    public double[] Stiffness { get; } = new double[Size * Size];

    /// <summary>What an axial tension of one newton adds to the stiffness.</summary>
    public double[] Geometric { get; } = new double[Size * Size];

    /// <summary>Mass matrix, with the rotary inertia of the cross-section.</summary>
    public double[] Mass()
    {
        double[] mass = new double[Size * Size];
        double line = Material.Density * Section.Area;
        double polar = Material.Density * (Section.Iy + Section.Iz);
        foreach ((int at, double value) in new[] { (0, line), (3, polar) })
        {
            mass[at * Size + at] = mass[(at + 6) * Size + at + 6] = value * Length / 3;
            mass[at * Size + at + 6] = mass[(at + 6) * Size + at] = value * Length / 6;
        }
        Integrate(mass, AlongY, SignsY, phiY, (move, _, _) => (move, line));
        Integrate(mass, AlongZ, SignsZ, phiZ, (move, _, _) => (move, line));
        Integrate(mass, AlongY, SignsY, phiY, (_, _, turn) => (turn, Material.Density * Section.Iz));
        Integrate(mass, AlongZ, SignsZ, phiZ, (_, _, turn) => (turn, Material.Density * Section.Iy));
        return mass;
    }

    private static void Pair(double[] m, int at, double value)
    {
        m[at * Size + at] = m[(at + 6) * Size + at + 6] = value;
        m[at * Size + at + 6] = m[(at + 6) * Size + at] = -value;
    }

    private void Bend(double[] m, int[] at, double[] sign, double ei, double phi)
    {
        double l = Length;
        double scale = ei / (l * l * l * (1 + phi));
        double[,] k =
        {
            { 12, 6 * l, -12, 6 * l },
            { 6 * l, (4 + phi) * l * l, -6 * l, (2 - phi) * l * l },
            { -12, -6 * l, 12, -6 * l },
            { 6 * l, (2 - phi) * l * l, -6 * l, (4 + phi) * l * l },
        };
        for (int i = 0; i < 4; i++)
        {
            for (int j = 0; j < 4; j++)
            {
                m[at[i] * Size + at[j]] += sign[i] * sign[j] * scale * k[i, j];
            }
        }
    }

    /// <summary>
    /// Adds the integral over the length of weight * f f^T, where f is chosen from the shape functions for the deflection, its
    /// slope, and the rotation of the cross-section.
    /// </summary>
    private void Integrate(
        double[] m, int[] at, double[] sign, double phi, Func<double[], double[], double[], (double[] Function, double Weight)> choose)
    {
        double l = Length;
        double mu = 1 / (1 + phi);
        for (int g = 0; g < Points.Length; g++)
        {
            double x = Points[g];
            double xx = x * x;
            double xxx = xx * x;
            double[] move =
            [
                mu * (1 - 3 * xx + 2 * xxx + phi * (1 - x)),
                mu * l * (x - 2 * xx + xxx + phi / 2 * (x - xx)),
                mu * (3 * xx - 2 * xxx + phi * x),
                mu * l * (-xx + xxx + phi / 2 * (xx - x)),
            ];
            double[] slope =
            [
                mu / l * (-6 * x + 6 * xx - phi),
                mu * (1 - 4 * x + 3 * xx + phi / 2 * (1 - 2 * x)),
                mu / l * (6 * x - 6 * xx + phi),
                mu * (-2 * x + 3 * xx + phi / 2 * (2 * x - 1)),
            ];
            double[] turn =
            [
                mu * 6 / l * (xx - x),
                mu * (1 - 4 * x + 3 * xx + phi * (1 - x)),
                mu * 6 / l * (x - xx),
                mu * (-2 * x + 3 * xx + phi * x),
            ];
            (double[] f, double weight) = choose(move, slope, turn);
            for (int i = 0; i < 4; i++)
            {
                for (int j = 0; j < 4; j++)
                {
                    m[at[i] * Size + at[j]] += sign[i] * sign[j] * Weights[g] * l * weight * f[i] * f[j];
                }
            }
        }
    }
}
