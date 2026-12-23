using Loadpath.Model;
using static Loadpath.Frames.Tests.Build;

namespace Loadpath.Frames.Tests;

public class FrameTests
{
    private static readonly Material Steel = Material(200e9, 77e9, 7850);

    /// <summary>A small space frame in which everything happens at once.</summary>
    private static AnalysisModel Messy()
    {
        Section beam = Section(8e-3, 1.2e-4, 9e-6, 6e-7, 3e-3, 2e-3);
        Section column = Section(1.2e-2, 1.5e-4, 5e-5, 1e-6, 5e-3, 3e-3);
        Node[] nodes =
        [
            new("a", new Vec3(0, 0, 0), Freedoms.All), new("b", new Vec3(6, 0, 0), Freedoms.Translations), new("c", new Vec3(0, 5, 0), Freedoms.All),
            new("d", new Vec3(0, 0, 4)), new("e", new Vec3(6, 0, 4.2)), new("f", new Vec3(0, 5, 3.8)), new("g", new Vec3(6, 5, 4)),
        ];
        Member[] members =
        [
            new("ad", "a", "d", column, Steel, new Vec3(1, 0.2, 0)), new("be", "b", "e", column, Steel, new Vec3(0, 1, 0)),
            new("cf", "c", "f", column, Steel, new Vec3(1, 0, 0)),
            new("de", "d", "e", beam, Steel, new Vec3(0, 0.1, 1)) { StartOffset = new Vec3(0.2, 0.05, -0.1), EndRelease = Freedoms.RotY },
            new("df", "d", "f", beam, Steel, new Vec3(0, 0, 1)), new("fg", "f", "g", beam, Steel, new Vec3(0, 0, 1)),
            new("eg", "e", "g", beam, Steel, new Vec3(0, 0, 1)) { StartRelease = Freedoms.RotY | Freedoms.RotZ, EndRelease = Freedoms.RotY | Freedoms.RotZ },
        ];
        return Structure(nodes, members, Case("load",
            new NodeLoad("g", new Vec3(3e3, -2e3, -2e4), new Vec3(100, 2e3, -300)),
            new LineLoad("de", new Vec3(0, 100, -5e3), new Vec3(500, 0, -9e3), 0.7, 4.1),
            new LineLoad("df", new Vec3(0, 0, -4e3), new Vec3(0, 0, -4e3)),
            new PointLoad("fg", 2.3, new Vec3(1e3, 1e3, -8e3), new Vec3(0, 500, 200)),
            new PointLoad("ad", 1.5, new Vec3(2e3, 0, 0))));
    }

    /// <summary>First-order results must not depend on how finely members are cut up: the element is exact.</summary>
    [Fact]
    public void One_piece_is_as_good_as_many()
    {
        AnalysisResult one = new FrameAnalysis(Messy(), 1).First();
        AnalysisResult many = new FrameAnalysis(Messy(), 7).First();
        Assert.InRange(one.Residual, 0, 1e-10);
        Assert.InRange(many.Residual, 0, 1e-10);
        foreach (string node in one.Nodes.Keys)
        {
            Assert.InRange((one.Nodes[node].Translation - many.Nodes[node].Translation).Length, 0, 1e-12);
        }
        foreach (MemberResult m in one.Members.Values)
        {
            foreach (Func<Station, double> part in new Func<Station, double>[]
                { s => s.Forces.My, s => s.Forces.Mz, s => s.Forces.Vy, s => s.Forces.Vz, s => s.Forces.N, s => s.Forces.T })
            {
                IReadOnlyList<Station> fine = many.Members[m.Member].Stations;
                Assert.Equal(m.Stations.Max(part), fine.Max(part), 1e-6);
                Assert.Equal(m.Stations.Min(part), fine.Min(part), 1e-6);
            }
        }
    }

    [Fact]
    public void Nothing_depends_on_the_direction()
    {
        AnalysisModel turned = Messy().Turned(new Vec3(1, 2, -1.5), 1.1);
        // Fixities are along the global axes, so only full ones survive being turned.
        turned = turned with { Nodes = [.. turned.Nodes.Select(n => n.Id == "b" ? n with { Fixed = Freedoms.All } : n)] };
        AnalysisModel plain = Messy();
        plain = plain with { Nodes = [.. plain.Nodes.Select(n => n.Id == "b" ? n with { Fixed = Freedoms.All } : n)] };
        FrameAnalysis a = new(plain), b = new(turned);
        foreach ((AnalysisResult x, AnalysisResult y) in new[] { (a.First(), b.First()), (a.SecondOrder(Only("load")), b.SecondOrder(Only("load"))) })
        {
            foreach (string node in x.Nodes.Keys)
            {
                Vec3 expected = Turned(x.Nodes[node].Translation, new Vec3(1, 2, -1.5), 1.1);
                Assert.InRange((expected - y.Nodes[node].Translation).Length, 0, 1e-11);
            }
        }
        Near(a.Buckling(Only("load"), 1)[0].Factor, b.Buckling(Only("load"), 1)[0].Factor, 1e-8);
        Near(a.Vibration(3)[2].Frequency, b.Vibration(3)[2].Frequency, 1e-8);
    }

    [Fact]
    public void Ground_carries_exactly_what_is_applied()
    {
        AnalysisModel model = Messy();
        model = model with { Cases = [model.Cases[0] with { SelfWeight = 1 }] };
        foreach (AnalysisResult r in new[] { new FrameAnalysis(model).First(), new FrameAnalysis(model).SecondOrder(Only("load")) })
        {
            Vec3 up = r.Reactions.Values.Aggregate(Vec3.Zero, (sum, f) => sum + f.Force);
            double weight = model.Members.Sum(m => m.Section.Area * r.Members[m.Id].Length * Steel.Density * 9.80665);
            double line = 7e3 * 3.4;
            Assert.Equal(-(3e3 + 1e3 + 2e3 + 250 * 3.4), up.X, 1e-3);
            Assert.Equal(-(-2e3 + 1e3 + 50 * 3.4), up.Y, 1e-3);
            Assert.Equal(2e4 + 8e3 + line + 4e3 * r.Members["df"].Length + weight, up.Z, 1e-3);
        }
    }

    [Fact]
    public void Closed_forms_for_a_cantilever_and_a_bent()
    {
        Section s = Section(0.01, 8e-6, 8e-6, 16e-6);
        Node a = new("a", Vec3.Zero, Freedoms.All), b = new("b", new Vec3(3, 0, 0)), c = new("c", new Vec3(3, 2, 0));
        AnalysisResult r = new FrameAnalysis(Structure([a, b, c],
            [new Member("ab", "a", "b", s, Steel, Vec3.UnitZ), new Member("bc", "b", "c", s, Steel, Vec3.UnitZ)],
            Case("load", new NodeLoad("c", new Vec3(0, 0, -1e4))))).First();
        Near(-0.170319, r.Nodes["c"].Translation.Z, 1e-5);
        Assert.Equal(3e4, Math.Abs(r.Reactions["a"].Moment.Y), 1e-5);
        Assert.Equal(2e4, Math.Abs(r.Reactions["a"].Moment.X), 1e-5);

        // Shear deformation adds P L / (G As).
        Section weak = Section(0.01, 8e-6, 8e-6, 16e-6, shearZ: 1e-5);
        AnalysisResult deep = new FrameAnalysis(Structure([a, b], [new Member("ab", "a", "b", weak, Steel, Vec3.UnitZ)],
            Case("load", new NodeLoad("b", new Vec3(0, 0, -1e4))))).First();
        Near(1e4 * 27 / (3 * 200e9 * 8e-6) + 1e4 * 3 / (77e9 * 1e-5), -deep.Nodes["b"].Translation.Z, 1e-9);
    }

    /// <summary>Gravity on a simple beam puts its top, the +z side, in compression.</summary>
    [Fact]
    public void Signs_are_as_documented()
    {
        Section s = Section(0.01, 8e-6, 8e-6, 16e-6);
        Node a = new("a", Vec3.Zero, Freedoms.Translations | Freedoms.RotX), b = new("b", new Vec3(8, 0, 0), Freedoms.Y | Freedoms.Z);
        AnalysisResult r = new FrameAnalysis(Structure([a, b], [new Member("ab", "a", "b", s, Steel, Vec3.UnitZ)],
            Case("load", new LineLoad("ab", new Vec3(0, 0, -1e3), new Vec3(0, 0, -1e3)), new NodeLoad("b", new Vec3(500, 0, 0))),
            Case("sideways", new LineLoad("ab", new Vec3(0, 1e3, 0), new Vec3(0, 1e3, 0))))).First();
        IReadOnlyList<Station> stations = r.Members["ab"].Stations;
        Station middle = stations.MinBy(q => Math.Abs(q.At - 4));
        Assert.Equal(-8000, middle.Forces.My, 1e-6);
        Assert.Equal(500, middle.Forces.N, 1e-6);
        Assert.Equal(-5 * 1e3 * Math.Pow(8, 4) / (384 * 200e9 * 8e-6), middle.Displacement.Z, 1e-10);
        // The part to the right pushes the part to the left down at the left support... and up at the right one.
        Assert.Equal(-4000, stations[0].Forces.Vz, 1e-6);
        Assert.Equal(4000, stations[^1].Forces.Vz, 1e-6);
    }

    [Fact]
    public void Euler_columns_converge_from_above_as_predicted()
    {
        double pinned = Math.PI * Math.PI * 200e9 * 8e-6 / 25;
        (Freedoms, Freedoms, int, double)[] cases =
        [
            (Freedoms.X | Freedoms.Z, Freedoms.X, 1, 1.21585), (Freedoms.X | Freedoms.Z, Freedoms.X, 4, 1.00051),
            (Freedoms.All, Freedoms.X | Freedoms.RotY, 2, 4.05285), (Freedoms.All, Freedoms.X | Freedoms.RotY, 8, 4.00205),
            (Freedoms.All, Freedoms.X, 4, 2.04995), (Freedoms.All, Freedoms.None, 1, 0.25188), (Freedoms.All, Freedoms.None, 8, 0.25),
        ];
        foreach ((Freedoms foot, Freedoms head, int pieces, double factor) in cases)
        {
            Node a = Node("a", 0, 0, foot), b = Node("b", 0, 5, head);
            FrameAnalysis analysis = new(Structure([a, b], [Member("m", a, b, Flat(0.01, 8e-6), Steel)], Case("load", new NodeLoad("b", new Vec3(0, 0, -1)))), pieces);
            Near(factor * pinned, analysis.Buckling(Only("load"), 1)[0].Factor, 1e-4);
        }
    }

    [Fact]
    public void Columns_buckle_about_the_weak_axis()
    {
        Node a = new("a", Vec3.Zero, Freedoms.Translations | Freedoms.RotZ), b = new("b", new Vec3(0, 0, 5), Freedoms.X | Freedoms.Y);
        FrameAnalysis analysis = new(Structure([a, b], [new Member("m", "a", "b", Section(0.01, 8e-5, 8e-6, 1e-6), Steel, Vec3.UnitX)],
            Case("load", new NodeLoad("b", new Vec3(0, 0, -1)))), 8);
        BucklingMode mode = analysis.Buckling(Only("load"), 1)[0];
        Near(Math.PI * Math.PI * 200e9 * 8e-6 / 25, mode.Factor, 1e-4);
        Vec3 middle = mode.Shape.Members["m"][4];
        Assert.Equal(0, middle.X, 1e-9); // the web stands along X, so the column goes out along Y
        Assert.Equal(1, Math.Abs(middle.Y), 1e-9);
    }

    /// <summary>
    /// A push F at the tip of a cantilever bends it by L^3/(3 E I), with slopes whose squares add up to 2 L^5/(15 E^2 I^2). Their quotient
    /// 2.5 E I/L^2 is Rayleigh's estimate of the buckling load, whose exact value is pi^2/4 = 2.467. All of this for one element and four.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void Pushes_tell_stiffness_and_softening(int pieces)
    {
        const double Length = 5, Stiff = 200e9 * 8e-6;
        Node a = Node("a", 0, 0, Freedoms.All), b = Node("b", 0, Length), c = Node("c", 1, Length);
        FrameAnalysis analysis = new(Structure([a, b, c], [Member("m", a, b, Flat(0.01, 8e-6), Steel), Member("n", b, c, Flat(0.01, 8e-6), Steel)]), pieces);
        Pushes pushes = analysis.Push([[new NodeLoad("b", Vec3.UnitX)], [new NodeLoad("b", new Vec3(0, 0, 1))]]);
        double moved = Length * Length * Length / (3 * Stiff);
        Near(moved, pushes.Flexibility[0][0], 1e-9);
        Near(Length / (200e9 * 0.01), pushes.Flexibility[1][1], 1e-9);
        Assert.Equal(0, pushes.Flexibility[0][1] / moved, 1e-9);

        // The column stands with its z along X. The beam at its top turns with it by L^2/(2 E I), as a rigid body.
        double[][] column = pushes.Softening([(0, 1), (0, 0)]), beam = pushes.Softening([(0, 0), (0, 1)]);
        Near(2 * Math.Pow(Length, 5) / (15 * Stiff * Stiff), column[0][0], 1e-9);
        Near(Math.Pow(Length * Length / (2 * Stiff), 2), beam[0][0], 1e-9);
        Near(2.5 * Stiff / (Length * Length), pushes.Flexibility[0][0] / column[0][0], 1e-9);

        // Twice the push moves everything twice as far.
        Pushes twice = pushes.Mixed([[2, 0]]);
        Near(4 * moved, twice.Flexibility[0][0], 1e-9);
        Near(4 * column[0][0], twice.Softening([(0, 1), (0, 0)])[0][0], 1e-9);
    }

    [Fact]
    public void Tension_does_not_buckle()
    {
        Node a = Node("a", 0, 0, Freedoms.All), b = Node("b", 0, 5);
        FrameAnalysis analysis = new(Structure([a, b], [Member("m", a, b, Flat(0.01, 8e-6), Steel)], Case("load", new NodeLoad("b", new Vec3(0, 0, 1)))));
        Assert.Empty(analysis.Buckling(Only("load"), 2));
    }

    [Fact]
    public void Says_so_when_loads_exceed_the_buckling_load()
    {
        Node a = Node("a", 0, 0, Freedoms.All), b = Node("b", 0, 5);
        double critical = Math.PI * Math.PI * 200e9 * 8e-6 / 100;
        AnalysisModel With(double p) => Structure([a, b], [Member("m", a, b, Flat(0.01, 8e-6), Steel)], Case("load", new NodeLoad("b", new Vec3(1, 0, -p))));
        Assert.True(new FrameAnalysis(With(0.99 * critical)).SecondOrder(Only("load")).Nodes["b"].Translation.X > 0);
        FrameException e = Assert.Throws<FrameException>(() => new FrameAnalysis(With(1.01 * critical)).SecondOrder(Only("load")));
        Assert.Equal(FrameProblem.Buckled, e.Problem);
    }

    [Fact]
    public void Cantilever_frequencies()
    {
        Node a = Node("a", 0, 0, Freedoms.All), b = Node("b", 20, 0);
        FrameAnalysis analysis = new(Structure([a, b], [Member("m", a, b, Flat(0.01, 8.33e-6), Material(200e9, density: 7800))]), 12);
        VibrationMode[] modes = [.. analysis.Vibration(3)];
        Near(0.20446, modes[0].Frequency, 1e-4);
        Near(1.28131, modes[1].Frequency, 2e-4);
        Near(3.58770, modes[2].Frequency, 5e-4);
        Near(0.6131, modes[0].MassShare.Z, 1e-3); // textbook share of the first bending mode
        Assert.Equal(0, modes[0].MassShare.X, 1e-9);
    }

    /// <summary>Two masts joined by a slack beam under a heavy load: the beam bounces slowly, but that is not how the structure moves.</summary>
    [Fact]
    public void The_sway_of_a_structure_is_told_from_the_vibration_of_a_member()
    {
        const double H = 5, L = 10, I = 1e-5, Load = 1000, G = 9.80665;
        Node a = Node("a", 0, 0, Freedoms.All), b = Node("b", 0, H), c = Node("c", L, H), d = Node("d", L, 0, Freedoms.All);
        Member beam = Member("beam", b, c, Flat(0.01, 1e-8), Steel) with { StartRelease = Freedoms.RotY, EndRelease = Freedoms.RotY };
        AnalysisModel model = Structure([a, b, c, d], [Member("left", a, b, Flat(0.01, I), Steel), beam, Member("right", d, c, Flat(0.01, I), Steel)],
            Case("weight", new LineLoad("beam", new Vec3(0, 0, -Load), new Vec3(0, 0, -Load))));
        FrameAnalysis analysis = new(model);
        Dictionary<string, double> weight = new() { ["weight"] = 1 };

        double mass = Load * L / G + Steel.Density * 0.01 * (L + 2 * H / 2); // the load, the beam and the upper halves of the masts
        double sway = Math.Sqrt(2 * 3 * Steel.E * I / Math.Pow(H, 3) / mass) / (2 * Math.PI);
        VibrationMode slowest = analysis.Vibration(1, weight)[0], building = analysis.Sway(1, weight)[0];
        Assert.True(slowest.Frequency < 0.1 * sway);
        Assert.True(slowest.Shape.IsLocal);
        Assert.False(building.Shape.IsLocal);
        Near(sway, building.Frequency, 2e-3);
        Near(mass / (mass + Steel.Density * 0.01 * H), building.MassShare.X, 1e-6);

        // Half of a member's own mass goes to each end. What is at the foot stays there.
        AnalysisModel mast = Structure([a, b], [Member("mast", a, b, Flat(0.01, I), Material(200e9, density: 7850))]);
        VibrationMode own = Assert.Single(new FrameAnalysis(mast).Sway(3));
        Near(Math.Sqrt(3 * 200e9 * I / Math.Pow(H, 3) / (7850 * 0.01 * H / 2)) / (2 * Math.PI), own.Frequency, 1e-6);
        Assert.Equal(0.5, own.MassShare.X, 1e-6);
    }

    [Fact]
    public void Released_ends_carry_no_moment_and_offsets_carry_theirs()
    {
        AnalysisResult r = new FrameAnalysis(Messy()).First();
        IReadOnlyList<Station> pinned = r.Members["eg"].Stations;
        Assert.Equal(0, pinned[0].Forces.My, 1e-6);
        Assert.Equal(0, pinned[^1].Forces.Mz, 1e-6);
        Assert.Equal(0, r.Members["de"].Stations[^1].Forces.My, 1e-6);

        // A post under an eccentric bracket: moment = force times eccentricity.
        Section s = Section(0.01, 8e-6, 8e-6, 16e-6);
        Node a = new("a", Vec3.Zero, Freedoms.All), b = new("b", new Vec3(0.3, 0, 4));
        AnalysisResult post = new FrameAnalysis(Structure([a, b],
            [new Member("m", "a", "b", s, Steel, Vec3.UnitX) { EndOffset = new Vec3(-0.3, 0, 0) }],
            Case("load", new NodeLoad("b", new Vec3(0, 0, -1000))))).First();
        Assert.Equal(300, post.Members["m"].Stations.AbsMax(q => q.Forces.My), 1e-6);
        Assert.Equal(-1000, post.Members["m"].Stations[0].Forces.N, 1e-6);
        Assert.Equal(4, post.Members["m"].Length, 1e-12);
    }

    [Fact]
    public void Floors_move_as_one()
    {
        AnalysisModel model = Messy() with { Diaphragms = [new Diaphragm("floor", ["d", "e", "f", "g"])] };
        AnalysisResult r = new FrameAnalysis(model).First();
        Dictionary<string, Vec3> at = model.Nodes.ToDictionary(n => n.Id, n => n.Position);
        double turn = r.Nodes["d"].Rotation.Z;
        foreach (string id in new[] { "e", "f", "g" })
        {
            Vec3 arm = at[id] - at["d"];
            Vec3 expected = r.Nodes["d"].Translation + new Vec3(-turn * arm.Y, turn * arm.X, 0);
            Assert.Equal(expected.X, r.Nodes[id].Translation.X, 1e-12);
            Assert.Equal(expected.Y, r.Nodes[id].Translation.Y, 1e-12);
            Assert.Equal(turn, r.Nodes[id].Rotation.Z, 1e-12);
        }
        Assert.InRange(r.Residual, 0, 1e-9);
        AnalysisModel held = model with { Diaphragms = [new Diaphragm("floor", ["a", "d"])] };
        Assert.Equal(FrameProblem.BadModel, Assert.Throws<FrameException>(() => new FrameAnalysis(held)).Problem);
    }

    /// <summary>A cantilever with a spring under its tip, against the closed form, and the load at which a hinged post tips over: k L.</summary>
    [Fact]
    public void Springs_push_back()
    {
        const double E = 200e9, I = 8e-6, L = 5, K = 4e4, P = 1000;
        Section section = new("s", 1e-2, I, I, 1e-5);
        Material steel = new("steel", E, 77e9, 0);
        AnalysisModel tip = new(
            [new("a", Vec3.Zero, Freedoms.All), new("b", new(L, 0, 0))], [new("m", "a", "b", section, steel, Vec3.UnitZ)],
            [new("load", [new NodeLoad("b", new(0, 0, -P))])], [])
        {
            Springs = [new("b", new(0, 0, K))],
        };
        AnalysisResult result = new FrameAnalysis(tip).Linear()[0];
        double sag = P / (3 * E * I / (L * L * L) + K);
        Near(-sag, result.Nodes["b"].Translation.Z, 1e-9);
        Near(K * sag, result.Reactions["b"].Force.Z, 1e-9);
        Near(P - K * sag, result.Reactions["a"].Force.Z, 1e-9);
        Assert.True(result.Residual < 1e-9);

        AnalysisModel post = new(
            [new("a", Vec3.Zero, Freedoms.Translations | Freedoms.RotZ), new("b", new(0, 0, L), Freedoms.Y)],
            [new("m", "a", "b", section with { Iy = 1, Iz = 1 }, steel, Vec3.UnitX)], [new("load", [new NodeLoad("b", new(0, 0, -1))])],
            [Only("load")])
        {
            Springs = [new("b", new(K, 0, 0))],
        };
        Near(K * L, new FrameAnalysis(post).Buckling(Only("load"), 1)[0].Factor, 1e-3);
    }

    /// <summary>One spring at the edge of a floor holds all of it, turning included.</summary>
    [Fact]
    public void Springs_hold_whole_floors()
    {
        Section section = new("s", 1e-2, 8e-6, 8e-6, 1e-5);
        Material steel = new("steel", 200e9, 77e9, 0);
        Vec3[] corners = [new(0, 0, 0), new(6, 0, 0), new(6, 4, 0), new(0, 4, 0)];
        AnalysisModel table = new(
            [.. corners.Select((c, i) => new Node($"f{i}", c, Freedoms.All)), .. corners.Select((c, i) => new Node($"t{i}", c + new Vec3(0, 0, 3)))],
            [.. corners.Select((_, i) => new Member($"m{i}", $"f{i}", $"t{i}", section, steel, Vec3.UnitX))],
            [new("load", [new NodeLoad("t1", new(5000, 3000, 0))])], [])
        {
            Diaphragms = [new("floor", ["t0", "t1", "t2", "t3"])],
            Springs = [new("t2", new(2e5, 3e5, 0))],
        };
        AnalysisResult result = new FrameAnalysis(table).Linear()[0];
        Vec3 sum = result.Reactions.Values.Aggregate(Vec3.Zero, (total, r) => total + r.Force);
        Near(-5000, sum.X, 1e-9);
        Near(-3000, sum.Y, 1e-9);
        Near(-2e5 * result.Nodes["t2"].Translation.X, result.Reactions["t2"].Force.X, 1e-12);
        Assert.True(result.Residual < 1e-9);
        Assert.Throws<FrameException>(() => new FrameAnalysis(table with { Springs = [new("f0", new(1, 0, 0))] }));
    }

    /// <summary>A cantilever whose foot can turn against a spring: the tip goes P L² / C further.</summary>
    [Fact]
    public void Springs_turn_back()
    {
        const double E = 200e9, I = 8e-6, L = 5, C = 3e5, P = 1000;
        AnalysisModel model = new(
            [new("a", Vec3.Zero, Freedoms.All & ~Freedoms.RotY), new("b", new(L, 0, 0))],
            [new("m", "a", "b", new("s", 1e-2, I, I, 1e-5), new("steel", E, 77e9, 0), Vec3.UnitZ)], [new("load", [new NodeLoad("b", new(0, 0, -P))])], [])
        {
            Springs = [new("a", Vec3.Zero, new(0, C, 0))],
        };
        AnalysisResult result = new FrameAnalysis(model).Linear()[0];
        Near(-P * L * L * L / (3 * E * I) - P * L * L / C, result.Nodes["b"].Translation.Z, 1e-9);
        Near(-P * L, result.Reactions["a"].Moment.Y, 1e-9);
        Assert.True(result.Residual < 1e-9);
    }

    /// <summary>A truss: nothing holds the nodes' own rotations, which must not matter.</summary>
    [Fact]
    public void Trusses_need_no_special_care()
    {
        Section bar = Section(1e-3, 1e-7, 1e-7, 1e-7);
        Node a = new("a", new Vec3(0, 0, 0), Freedoms.Translations), b = new("b", new Vec3(4, 0, 0), Freedoms.Translations);
        Node c = new("c", new Vec3(2, 3, 0), Freedoms.Translations), top = new("top", new Vec3(2, 1, 2));
        Member Bar(Node from, Freedoms top = Freedoms.RotY | Freedoms.RotZ) => new(from.Id, from.Id, "top", bar, Steel, new Vec3(0.1, 0.2, 1))
        {
            StartRelease = Freedoms.RotY | Freedoms.RotZ,
            EndRelease = top,
        };
        AnalysisModel model = Structure([a, b, c, top], [Bar(a), Bar(b), Bar(c)], Case("load", new NodeLoad("top", new Vec3(0, 0, -6000))));
        // Each foot is free to spin with its bar, so hold that. The top is left to the analysis.
        model = model with { Nodes = [.. model.Nodes.Select(n => n.Id == "top" ? n : n with { Fixed = Freedoms.All })] };
        AnalysisResult r = new FrameAnalysis(model).First();
        Vec3 pull = Vec3.Zero;
        foreach (Node foot in new[] { a, b, c })
        {
            Station s = r.Members[foot.Id].Stations[^1];
            Assert.InRange(s.Forces.N, -6000, -1);
            Assert.Equal(0, s.Forces.My, 1e-6);
            pull += s.Forces.N * (top.Position - foot.Position).Normalized();
        }
        Assert.InRange((pull - new Vec3(0, 0, -6000)).Length, 0, 1e-6);
        Assert.InRange(r.Residual, 0, 1e-9);

        // With torsion let go as well, nothing at all turns with the node. A moment on it then has nowhere to go.
        AnalysisModel loose = model with { Members = [.. new[] { a, b, c }.Select(n => Bar(n, Freedoms.Rotations))] };
        Assert.Equal(r.Nodes["top"].Translation.Z, new FrameAnalysis(loose).First().Nodes["top"].Translation.Z, 1e-15);
        AnalysisModel twisted = loose with { Cases = [Case("load", new NodeLoad("top", default, new Vec3(0, 0, 10)))] };
        FrameException e = Assert.Throws<FrameException>(() => new FrameAnalysis(twisted));
        Assert.Equal(FrameProblem.Mechanism, e.Problem);
        Assert.Contains("top", e.Message);
    }

    [Fact]
    public void Names_what_is_loose()
    {
        Section s = Section(0.01, 8e-6, 8e-6, 16e-6);
        Node[] nodes =
        [
            new("a", Vec3.Zero, Freedoms.All), new("b", new Vec3(0, 0, 3)), new("c", new Vec3(5, 0, 0), Freedoms.All), new("d", new Vec3(5, 0, 3)),
        ];
        Freedoms pin = Freedoms.RotY | Freedoms.RotZ;
        Member ab = new("ab", "a", "b", s, Steel, Vec3.UnitX), cd = new("cd", "c", "d", s, Steel, Vec3.UnitX), bd = new("bd", "b", "d", s, Steel, Vec3.UnitZ);

        // Both columns hinged at the foot and the beam hinged too: everything leans over along X or Y.
        AnalysisModel lean = Structure(nodes, [ab with { StartRelease = pin }, cd with { StartRelease = pin }, bd with { StartRelease = pin, EndRelease = pin }]);
        FrameException e = Assert.Throws<FrameException>(() => new FrameAnalysis(lean));
        Assert.Equal(FrameProblem.Mechanism, e.Problem);
        Assert.Contains(e.Loose, l => l.Subject is "b" or "d" && (l.Direction & (Freedoms.X | Freedoms.Y)) != 0);

        // A beam whose torsion is let go at both ends spins about its own axis.
        Freedoms all = Freedoms.Rotations;
        e = Assert.Throws<FrameException>(() => new FrameAnalysis(Structure(nodes, [ab, cd, bd with { StartRelease = all, EndRelease = all }])));
        Assert.All(e.Loose, l => Assert.Equal(("bd", Freedoms.RotX), l));
        Assert.NotEmpty(e.Loose);

        // Nothing at all holds this one.
        e = Assert.Throws<FrameException>(() => new FrameAnalysis(Structure([nodes[1], nodes[3]], [bd])));
        Assert.Equal(FrameProblem.Mechanism, e.Problem);
    }

    [Fact]
    public void Refuses_models_that_make_no_sense()
    {
        AnalysisModel good = Messy();
        AnalysisModel[] bad =
        [
            good with { Nodes = [.. good.Nodes, good.Nodes[0]] },
            good with { Members = [.. good.Members, good.Members[0]] },
            good with { Members = [good.Members[0] with { End = "nowhere" }] },
            good with { Members = [good.Members[0] with { End = "a" }] },
            good with { Members = [good.Members[0] with { Up = Vec3.UnitZ }] },
            good with { Members = [good.Members[0] with { Section = Section(0, 1, 1, 1) }] },
            good with { Cases = [Case("load", new PointLoad("ad", 40, Vec3.UnitX))] },
            good with { Cases = [Case("load", new NodeLoad("nowhere", Vec3.UnitX))] },
            good with { Cases = [Case("load", new LineLoad("nowhere", Vec3.UnitX, Vec3.UnitX))] },
            good with { Cases = [Case("load", new SupportMovement("d", Vec3.UnitX))] },
            good with { Combinations = [Only("nothing")] },
        ];
        foreach (AnalysisModel model in bad)
        {
            Assert.Equal(FrameProblem.BadModel, Assert.Throws<FrameException>(() => new FrameAnalysis(model)).Problem);
        }
    }

    [Fact]
    public void Combinations_add_up()
    {
        AnalysisModel model = Messy();
        model = model with
        {
            Cases = [model.Cases[0], Case("other", new NodeLoad("d", new Vec3(0, 5e3, 0)), new SupportMovement("a", new Vec3(0, 0, -0.01)))],
            Combinations = [new Combination("both", new Dictionary<string, double> { ["load"] = 1.2, ["other"] = -0.5 })],
        };
        IReadOnlyList<AnalysisResult> r = new FrameAnalysis(model).Linear();
        Assert.Equal(["load", "other", "both"], r.Select(q => q.Name));
        Vec3 expected = 1.2 * r[0].Nodes["g"].Translation - 0.5 * r[1].Nodes["g"].Translation;
        Assert.InRange((expected - r[2].Nodes["g"].Translation).Length, 0, 1e-13);
        Assert.Equal(1.2 * r[0].Members["fg"].Stations[0].Forces.My - 0.5 * r[1].Members["fg"].Stations[0].Forces.My, r[2].Members["fg"].Stations[0].Forces.My, 1e-6);
    }
}
