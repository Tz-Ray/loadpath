using Loadpath.Model;

namespace Loadpath.Loads.Tests;

public class LoadingTests
{
    /// <summary>Two storeys of 3 and 4 m on a bay of 6 by 8 m.</summary>
    private static AnalysisModel Tower()
    {
        Section section = new("any", 0.01, 1e-4, 1e-5, 1e-6);
        Material steel = new("steel", 200e9, 77e9, 7850);
        List<Node> nodes = [];
        List<Member> members = [];
        double[] heights = [0, 3, 7];
        for (int f = 0; f < 3; f++)
        {
            for (int c = 0; c < 4; c++)
            {
                nodes.Add(new Node($"{f}{c}", new Vec3(c is 1 or 2 ? 6 : 0, c >= 2 ? 8 : 0, heights[f]), f == 0 ? Freedoms.All : Freedoms.None));
                if (f > 0)
                {
                    members.Add(new Member($"c{f}{c}", $"{f - 1}{c}", $"{f}{c}", section, steel, Vec3.UnitX));
                    members.Add(new Member($"b{f}{c}", $"{f}{c}", $"{f}{(c + 1) % 4}", section, steel, Vec3.UnitZ));
                }
            }
        }
        return new AnalysisModel(nodes, members, [], []);
    }

    private static LoadedFrame Apply(LoadingOptions options) => Loading.Apply(Tower(), m => m.Id[0] == 'b', _ => null, options);

    private static Vec3 Sum(LoadedFrame frame, string name)
    {
        Vec3 sum = Vec3.Zero;
        foreach (Load load in frame.Model.Cases.Single(c => c.Name == name).Loads)
        {
            sum += load switch
            {
                NodeLoad n => n.Force,
                LineLoad l => (l.To - l.From) / 2 * (l.AtFrom + l.AtTo),
                _ => throw new NotSupportedException(),
            };
        }
        return sum;
    }

    [Fact]
    public void Loads_add_up_to_pressure_times_area()
    {
        LoadedFrame frame = Apply(new() { FloorDead = 3000, FloorLive = 2400, RoofDead = 1000, RoofLive = 960, Wind = 800, SeismicCoefficient = 0.1 });
        Assert.Equal(-(3000 + 1000) * 48, Sum(frame, "D").Z, 1e-6);
        Assert.Equal(-2400 * 48, Sum(frame, "L").Z, 1e-6);
        Assert.Equal(-960 * 48, Sum(frame, "Lr").Z, 1e-6);

        // Wind along X meets the 8 m side. The lowest metre and a half goes straight to the ground.
        Assert.Equal(800 * 8 * (7 - 1.5), Sum(frame, "WX").X, 1e-6);
        Assert.Equal(800 * 6 * (7 - 1.5), Sum(frame, "WY").Y, 1e-6);

        // All dead weight except the lower half of the lowest columns.
        double weight = 4000 * 48 + 7850 * 9.80665 * 0.01 * (2 * 28 + 4 * (7 - 1.5));
        Assert.Equal(0.1 * weight, Sum(frame, "EX").X, 1e-6);
        Assert.Equal(0.002 * weight, Sum(frame, "NY(D)").Y, 1e-6);
        Assert.Equal(1, frame.Model.Cases.Single(c => c.Name == "D").SelfWeight);
    }

    [Fact]
    public void Earthquakes_shake_the_top_more()
    {
        LoadedFrame frame = Apply(new() { FloorDead = 3000, RoofDead = 3000, SeismicCoefficient = 0.1, SeismicExponent = 2 });
        ILookup<char, NodeLoad> byStorey = frame.Model.Cases.Single(c => c.Name == "EX").Loads.Cast<NodeLoad>().ToLookup(l => l.Node[0]);
        double low = byStorey['1'].Sum(l => l.Force.X), high = byStorey['2'].Sum(l => l.Force.X);
        double column = 7850 * 9.80665 * 0.01 * 4, beams = 7850 * 9.80665 * 0.01 * 28, floor = 3000 * 48;
        Assert.Equal((floor + beams + column * 2) * 49 / ((floor + beams + column * 3.5) * 9), high / low, 1e-9);
    }

    [Fact]
    public void Flat_floors_are_plates()
    {
        LoadedFrame frame = Apply(new() { FloorLive = 1000 });
        Assert.Equal(2, frame.Model.Diaphragms.Count);
        Assert.Equal(["10", "11", "12", "13"], frame.Model.Diaphragms[0].Nodes);
        Assert.Empty(Apply(new() { FloorLive = 1000, RigidFloors = false }).Model.Diaphragms);
        Assert.Contains(frame.Notes, n => n.Contains("rigid plates", StringComparison.Ordinal));
    }

    [Fact]
    public void Combines_what_there_is()
    {
        Assert.Equal(["1.4D", "1.2D + 1.6L", "1.2D + L"], Names(Design.Lrfd, "D", "L"));
        Assert.Equal(
            ["1.4D", "1.2D + 1.6L + 0.5Lr", "1.2D + L + 1.6Lr", "1.2D + 1.6Lr + 0.5WX", "1.2D + 1.6Lr - 0.5WX", "1.2D + L + 0.5Lr + WX", "1.2D + L + 0.5Lr - WX", "0.9D + WX", "0.9D - WX"],
            Names(Design.Lrfd, "D", "L", "Lr", "WX"));
        Assert.Equal(["1.4D", "1.2D + 1.6L", "1.2D + L", "1.2D + L + EX", "1.2D + L - EX", "0.9D + EX", "0.9D - EX"], Names(Design.Lrfd, "D", "L", "EX"));
        Assert.Equal(["D", "D + L", "D + 0.75L", "D + 0.7EY", "D - 0.7EY", "D + 0.75L + 0.525EY", "D + 0.75L - 0.525EY", "0.6D + 0.7EY", "0.6D - 0.7EY"], Names(Design.Asd, "D", "L", "EY"));
    }

    private static IEnumerable<string> Names(Design design, params string[] cases) => Loading.Combine(cases, design).Select(c => c.Name);

    [Fact]
    public void Notional_loads_go_with_the_gravity_they_stem_from()
    {
        LoadedFrame frame = Apply(new() { FloorDead = 3000, FloorLive = 2000 });
        Combination c = frame.Model.Combinations.Single(c => c.Name == "1.2D + 1.6L - NY");
        Assert.Equal(-1.6, c.Factors["NY(L)"]);
        Assert.Equal(-1.2, c.Factors["NY(D)"]);
        Assert.DoesNotContain("NX(D)", c.Factors.Keys);
    }

    /// <summary>C2.2b(d) of AISC 360-16 wants them beside wind and earthquake where the frame is slender, pushing the same way.</summary>
    [Fact]
    public void Notional_loads_push_with_the_wind()
    {
        LoadedFrame frame = Apply(new() { FloorDead = 3000, FloorLive = 2000, Wind = 500, SeismicCoefficient = 0.1 });
        Combination[] lateral = [.. frame.Model.Combinations.Where(c => c.Factors.Keys.Any(k => k[0] is 'W' or 'E'))];
        Assert.Equal(20, lateral.Length); // three with wind and two with earthquake, each from four sides
        foreach (Combination c in lateral)
        {
            (string push, double by) = c.Factors.Single(f => f.Key[0] is 'W' or 'E');
            Assert.Equal(Math.Sign(by) * c.Factors["D"], c.Factors[$"N{push[1]}(D)"]);
            Assert.Equal(Math.Sign(by) * c.Factors.GetValueOrDefault("L"), c.Factors.GetValueOrDefault($"N{push[1]}(L)"));
            Assert.DoesNotContain(c.Factors.Keys, k => k[0] == 'N' && k[1] != push[1]);
        }
        Assert.Equal(lateral.Length, lateral.Select(c => c.Name).Distinct().Count());
        Assert.Contains(frame.Notes, n => n.Contains("wind", StringComparison.Ordinal) && n.StartsWith("Out-of-plumb", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false, "floor-not-rigid", Severity.Note)]
    [InlineData(true, "floor-not-held", Severity.Warning)] // Somebody relies on walls that do nothing here.
    public void Says_which_floors_are_no_plates(bool held, string code, Severity severity)
    {
        AnalysisModel tower = Tower();
        (double top, double far) = (tower.Nodes.Max(n => n.Position.Z), tower.Nodes.Max(n => n.Position.X));
        AnalysisModel sloping = tower with { Nodes = [.. tower.Nodes.Select(n => n.Position.Z == top && n.Position.X == far ? n with { Position = new(far, n.Position.Y, top + 0.4) } : n)] };
        LoadingOptions options = new() { FloorLive = 1000, RoofLive = 1000, FloorsHeld = held };
        LoadedFrame frame = Loading.Apply(sloping, m => m.Id[0] == 'b', _ => null, options);
        Finding finding = Assert.Single(frame.Findings, f => f.Code.StartsWith("floor-not", StringComparison.Ordinal));
        Assert.Equal((code, severity), (finding.Code, finding.Severity));
        Assert.Equal(frame.Levels.Count(l => l.IsFlat), frame.Model.Diaphragms.Count);
        Assert.DoesNotContain(Loading.Apply(tower, m => m.Id[0] == 'b', _ => null, options).Findings, f => f.Code == code);
    }

    [Fact]
    public void Says_when_there_is_no_floor()
    {
        AnalysisModel tower = Tower();
        LoadedFrame bare = Loading.Apply(tower with { Members = [.. tower.Members.Where(m => m.Id[0] == 'c')] }, m => m.Id[0] == 'b', _ => null, new() { FloorLive = 1000 });
        Assert.Contains(bare.Findings, f => f.Code == "no-bays");
        Assert.DoesNotContain(bare.Model.Cases, c => c.Name == "L");
    }
}
