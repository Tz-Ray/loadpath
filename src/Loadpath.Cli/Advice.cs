using Loadpath.Frames;
using Loadpath.Model;

namespace Loadpath.Cli;

/// <summary>Turns trouble inside the analysis into something a person with a building file can act on.</summary>
internal static class Advice
{
    /// <summary>In metres. Half of the members of a real building are longer than the first, and half are shorter than the second.</summary>
    private const double Short = 0.2, Long = 100;

    public static UserException For(FrameException trouble, PhysicalModel building)
    {
        string hint = Units(building) ?? trouble.Problem switch
        {
            FrameProblem.BadModel => $"{Size(Typical(building))}. If that is wrong, look at the unit of length in the file; otherwise at the members named here",
            FrameProblem.Mechanism => "Something that braces this place is missing, in the file or in the building. In the project file, joints can be made \"rigid\", or \"floorsHeld\" says that walls hold the floors",
            FrameProblem.Buckled => "The frame is too weak for these loads. Look at the loads and at \"joints\" in the project file",
            _ => "The frame is close to falling over, or stiff and very soft parts meet in it. Look at the sections in the file and at \"joints\" in the project file",
        };
        return new UserException($"this building cannot be analysed: {trouble.Message}. {hint}");
    }

    /// <summary>That the file seems to state the wrong unit of length, or null if its members have the size of members.</summary>
    public static string? Units(PhysicalModel building) => Typical(building) is double typical and (< Short or > Long)
        ? $"{Size(typical)}, so the file most likely states another unit of length than its coordinates are in" : null;

    private static double Typical(PhysicalModel building) =>
        building.Members.Select(m => (m.End - m.Start).Length).Order().DefaultIfEmpty(1).ElementAt(building.Members.Count / 2);

    private static string Size(double typical) => FormattableString.Invariant($"As read, half of the members are longer than {typical:0.####} m");
}
