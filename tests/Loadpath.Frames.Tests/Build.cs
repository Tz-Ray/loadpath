using Loadpath.Model;

namespace Loadpath.Frames.Tests;

/// <summary>Short ways to write down small frames. Any consistent units will do.</summary>
internal static class Build
{
    /// <summary>Fixes what a frame in the X-Z plane does not need.</summary>
    public const Freedoms Plane = Freedoms.Y | Freedoms.RotX | Freedoms.RotZ;

    public static Material Material(double e, double g = 0, double density = 0) => new("test", e, g > 0 ? g : e / 2.6, density);

    /// <summary>A section for frames in one plane: very stiff out of it.</summary>
    public static Section Flat(double area, double i, double shear = 0) => new("test", area, i, 1e4 * i, 1e4 * i, 0, shear);

    public static Section Section(double area, double iy, double iz, double j, double shearY = 0, double shearZ = 0) =>
        new("test", area, iy, iz, j, shearY, shearZ);

    public static Node Node(string id, double x, double z, Freedoms held = Freedoms.None) => new(id, new Vec3(x, 0, z), held | Plane);

    public static Member Member(string id, Node a, Node b, Section section, Material material)
    {
        Vec3 along = (b.Position - a.Position).Normalized();
        return new Member(id, a.Id, b.Id, section, material, Math.Abs(along.Z) > 0.999 ? Vec3.UnitX : Vec3.UnitZ);
    }

    public static AnalysisModel Structure(IEnumerable<Node> nodes, IEnumerable<Member> members, params LoadCase[] cases) =>
        new([.. nodes], [.. members], cases, []);

    public static LoadCase Case(string name, params Load[] loads) => new(name, loads);

    public static Combination Only(string name) => new(name, new Dictionary<string, double> { [name] = 1 });

    public static AnalysisResult First(this FrameAnalysis analysis, string name = "load") => analysis.Linear().First(r => r.Name == name);

    /// <summary>The same structure turned about an axis, for checking that no direction is special.</summary>
    public static AnalysisModel Turned(this AnalysisModel m, Vec3 axis, double angle)
    {
        return new AnalysisModel(
            [.. m.Nodes.Select(n => n with { Position = Turn(n.Position) })],
            [.. m.Members.Select(b => b with { Up = Turn(b.Up), StartOffset = Turn(b.StartOffset), EndOffset = Turn(b.EndOffset) })],
            [.. m.Cases.Select(c => c with { Loads = [.. c.Loads.Select(TurnLoad)] })], m.Combinations);

        Vec3 Turn(Vec3 v) => Turned(v, axis, angle);

        Load TurnLoad(Load load) => load switch
        {
            NodeLoad n => n with { Force = Turn(n.Force), Moment = Turn(n.Moment) },
            LineLoad l => l with { AtFrom = Turn(l.AtFrom), AtTo = Turn(l.AtTo) },
            PointLoad p => p with { Force = Turn(p.Force), Moment = Turn(p.Moment) },
            _ => throw new NotSupportedException(),
        };
    }

    public static Vec3 Turned(Vec3 v, Vec3 axis, double angle)
    {
        Vec3 k = axis.Normalized();
        return Math.Cos(angle) * v + Math.Sin(angle) * k.Cross(v) + (1 - Math.Cos(angle)) * k.Dot(v) * k;
    }

    public static double AbsMax(this IEnumerable<Station> stations, Func<Station, double> value) => stations.Max(s => Math.Abs(value(s)));

    /// <summary>Equal to within a share of the expected value.</summary>
    public static void Near(double expected, double actual, double relative) =>
        Assert.True(Math.Abs(actual - expected) <= relative * Math.Abs(expected), $"expected {expected}, got {actual}");
}
