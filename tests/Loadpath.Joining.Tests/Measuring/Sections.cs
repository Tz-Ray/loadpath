using Loadpath.Model;

namespace Loadpath.Joining.Tests.Measuring;

/// <summary>Sections with the proportions of common European rolled shapes, in metres.</summary>
internal static class Sections
{
    private static readonly IShape[] Wide =
    [
        new(0.200, 0.200, 0.009, 0.015), new(0.260, 0.260, 0.010, 0.0175), new(0.300, 0.300, 0.011, 0.019),
        new(0.360, 0.300, 0.0125, 0.0225), new(0.400, 0.300, 0.0135, 0.024),
    ];

    private static readonly IShape[] Narrow =
    [
        new(0.160, 0.082, 0.005, 0.0074), new(0.200, 0.100, 0.0056, 0.0085), new(0.240, 0.120, 0.0062, 0.0098),
        new(0.300, 0.150, 0.0071, 0.0107), new(0.360, 0.170, 0.008, 0.0127), new(0.400, 0.180, 0.0086, 0.0135),
        new(0.450, 0.190, 0.0094, 0.0146), new(0.500, 0.200, 0.0102, 0.016), new(0.600, 0.220, 0.012, 0.019),
        new(0.700, 0.250, 0.015, 0.024),
    ];

    public static IShape Column(Random random) => random.Pick(Wide);

    /// <summary>A beam about a twentieth of its span deep, give or take a size.</summary>
    public static IShape Beam(Random random, double span, int lighter = 0)
    {
        int size = Array.FindIndex(Narrow, s => s.Depth >= span / 20);
        size = (size < 0 ? Narrow.Length - 1 : size) + random.Next(-1, 2) - lighter;
        return Narrow[Math.Clamp(size, 0, Narrow.Length - 1)];
    }

    public static SectionShape Brace(Random random)
    {
        double size = random.Pick(0.08, 0.10, 0.12, 0.15, 0.20);
        return random.Next(3) switch
        {
            0 => new BoxShape(size, size, 0.008),
            1 => new PipeShape(size, 0.008),
            _ => new AngleShape(size, size, 0.010),
        };
    }

    /// <summary>The larger of depth and width of the shapes used here.</summary>
    public static double Size(SectionShape shape) => shape switch
    {
        IShape s => Math.Max(s.Depth, s.Width),
        BoxShape s => Math.Max(s.Depth, s.Width),
        AngleShape s => Math.Max(s.Depth, s.Width),
        PipeShape s => s.Diameter,
        _ => throw new ArgumentException("not used in generated buildings", nameof(shape)),
    };
}
