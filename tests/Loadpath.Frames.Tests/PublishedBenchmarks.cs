using Loadpath.Model;
using static Loadpath.Frames.Tests.Build;

namespace Loadpath.Frames.Tests;

/// <summary>Problems with published answers. docs/research.md has the sources and how the data were cross-checked.</summary>
public class PublishedBenchmarks
{
    /// <summary>V2: Logan, problem 5.30. Kip and inch.</summary>
    [Fact]
    public void Six_node_rigid_frame()
    {
        (Material steel, Section section) = (Material(30000), Flat(12, 200));
        Node[] n =
        [
            Node("1", 0, 0, Freedoms.All), Node("2", 0, 360), Node("3", 180, 480), Node("4", 420, 480), Node("5", 600, 360),
            Node("6", 600, 0, Freedoms.All),
        ];
        AnalysisResult r = new FrameAnalysis(Structure(
            n, Enumerable.Range(0, 5).Select(i => Member($"{i + 1}", n[i], n[i + 1], section, steel)),
            Case("load", new NodeLoad("3", new Vec3(0, 0, -30)), new NodeLoad("4", new Vec3(0, 0, -30))))).First();
        Near(11.6877, r.Reactions["1"].Force.X, 1e-5);
        Near(30, r.Reactions["1"].Force.Z, 1e-9);
        Near(1810.0745, Math.Abs(r.Reactions["1"].Moment.Y), 1e-6);
        Near(-11.6877, r.Reactions["6"].Force.X, 1e-5);
        Near(-6.666757, r.Nodes["3"].Translation.Z, 1e-6);
        Near(0.032, Math.Abs(r.Nodes["4"].Rotation.Y), 0.01);
        Assert.InRange(r.Residual, 0, 1e-9);
    }

    /// <summary>V3: code_aster SSLL14, a gabled portal for which only bending counts.</summary>
    [Theory]
    [InlineData("p", 0.0110476, -0.012422374, 18672.994, 5175.37, 24233.24)]
    [InlineData("f1", 0, -0.01497330, 41422.161, 4881.487, 10000)]
    [InlineData("f2", -0.03000956, -0.00299466, 8284.432, 5976.297, 4000)]
    [InlineData("m", 0.0273532, -0.001215646, 4916.724, 4576.394, -5000)]
    public void Gabled_portal(string load, double dx, double dz, double momentAtC, double sidewaysAtA, double upAtA)
    {
        Material steel = Material(2.1e11);
        Node a = Node("A", 0, 0, Freedoms.Translations), b = Node("B", 20, 0, Freedoms.Translations);
        Node c = Node("C", 10, 12), d = Node("D", 0, 8), e = Node("E", 20, 8);
        Section column = Flat(1e4, 5e-4), rafter = Flat(1e4, 2.5e-4);
        AnalysisResult r = new FrameAnalysis(Structure(
            [a, b, c, d, e],
            [Member("AD", a, d, column, steel), Member("DC", d, c, rafter, steel), Member("CE", c, e, rafter, steel), Member("EB", e, b, column, steel)],
            Case("p", new LineLoad("DC", new Vec3(0, 0, -3000), new Vec3(0, 0, -3000))),
            Case("f1", new NodeLoad("C", new Vec3(0, 0, -20000))),
            Case("f2", new NodeLoad("D", new Vec3(-10000, 0, 0))),
            Case("m", new NodeLoad("D", default, new Vec3(0, 100000, 0))))).First(load);
        Vec3 atC = r.Nodes["C"].Translation;
        Assert.Equal(dx, atC.X, 2e-7);
        Near(dz, atC.Z, 1e-5);
        Near(momentAtC, Math.Abs(r.Members["CE"].Stations[0].Forces.My), 1e-5);
        Near(sidewaysAtA, Math.Abs(r.Reactions["A"].Force.X), 1e-5);
        Near(upAtA, r.Reactions["A"].Force.Z, 1e-5);
    }

    /// <summary>V4: SAP2000 example 1-005, a portal whose support sinks or turns. Compared with the closed form.</summary>
    [Fact]
    public void Support_movements()
    {
        Material steel = Material(29000);
        Section section = Flat(1e9, 1728);
        Node n1 = Node("1", 0, 0, Freedoms.All), n2 = Node("2", 0, 144), n3 = Node("3", 144, 144), n4 = Node("4", 144, 0, Freedoms.Z);
        FrameAnalysis analysis = new(Structure(
            [n1, n2, n3, n4], [Member("12", n1, n2, section, steel), Member("23", n2, n3, section, steel), Member("34", n3, n4, section, steel)],
            Case("sink", new SupportMovement("4", new Vec3(0, 0, -0.5))),
            Case("turn", new SupportMovement("1", default, new Vec3(0, 0.01, 0)))));
        AnalysisResult sink = analysis.First("sink");
        Near(3 * 29000.0 * 1728 * 0.5 / (4 * Math.Pow(144, 3)), sink.Reactions["1"].Force.Z, 1e-6);
        Near(906.25, Math.Abs(sink.Reactions["1"].Moment.Y), 1e-4);
        Near(-0.5, sink.Nodes["4"].Translation.Z, 1e-12);
        AnalysisResult turn = analysis.First("turn");
        Near(18.125, Math.Abs(turn.Reactions["1"].Force.Z), 1e-4);
        Near(2610, Math.Abs(turn.Reactions["1"].Moment.Y), 1e-4);
    }

    /// <summary>V5: Frame3DD's example B, in newton, millimetre and tonne, including its geometric stiffness.</summary>
    [Fact]
    public void Pyramid()
    {
        Material steel = Material(200000, 79300);
        Section section = Section(36, 492, 492, 1000, 20, 20);
        Node[] nodes =
        [
            new("1", new Vec3(0, 0, 1000)), new("2", new Vec3(-1200, -900, 0), Freedoms.All), new("3", new Vec3(1200, -900, 0), Freedoms.All),
            new("4", new Vec3(1200, 900, 0), Freedoms.All), new("5", new Vec3(-1200, 900, 0), Freedoms.All),
        ];
        Vec3 weight = new(0, 0, -7.85e-9 * 36 * 9806.33);
        Member[] members = [.. new[] { ("2", "1"), ("1", "3"), ("1", "4"), ("5", "1") }.Select(m => new Member(m.Item1 + m.Item2, m.Item1, m.Item2, section, steel, Vec3.UnitZ))];
        FrameAnalysis analysis = new(Structure(nodes, members,
            Case("load", [new NodeLoad("1", new Vec3(100, -200, -100)), .. members.Select(m => new LineLoad(m.Id, weight, weight))])), pieces: 1);
        AnalysisResult r = analysis.SecondOrder(Only("load"));
        Vec3 moved = r.Nodes["1"].Translation;
        Near(1.41273e-2, moved.X, 1e-4);
        Near(-5.02285e-2, moved.Y, 1e-4);
        Near(-2.23738e-2, moved.Z, 1e-4);
        Near(3.74498e-5, r.Nodes["1"].Rotation.X, 1e-3);
        Near(8.66600e-6, r.Nodes["1"].Rotation.Y, 3e-3);
        (string, Vec3)[] expected =
        [
            ("2", new Vec3(74.6533, 55.9935, 64.7149)), ("3", new Vec3(-124.653, 93.4902, 106.381)),
            ("4", new Vec3(8.66722, 6.50878, -4.72408)), ("5", new Vec3(-58.6674, 44.0075, -46.3880)),
        ];
        foreach ((string node, Vec3 force) in expected)
        {
            Assert.InRange((r.Reactions[node].Force - force).Length, 0, 2e-4 * force.Length);
        }
        Near(3.587e-5, analysis.First().Nodes["1"].Rotation.X, 1e-3); // without the geometric term it is visibly different
    }

    /// <summary>V6: the two benchmark problems of the commentary to AISC 360-16, against the exact solution without shear.</summary>
    [Theory]
    [InlineData(0, 4)]
    [InlineData(150, 4)]
    [InlineData(300, 4)]
    [InlineData(450, 4)]
    [InlineData(450, 8)]
    public void Aisc_case_1(double p, int pieces)
    {
        (double length, double w, double ei) = (28 * 12, 0.2 / 12, 29000.0 * 484);
        Node a = Node("a", 0, 0, Freedoms.X | Freedoms.Z), b = Node("b", length, 0, Freedoms.Z);
        FrameAnalysis analysis = new(Structure([a, b], [Member("m", a, b, Flat(14.1, 484), Material(29000, 11200))],
            Case("load", new LineLoad("m", new Vec3(0, 0, -w), new Vec3(0, 0, -w)), new NodeLoad("b", new Vec3(-p, 0, 0)))), pieces);
        AnalysisResult r = analysis.SecondOrder(Only("load"));
        double k = Math.Sqrt(p / ei);
        double moment = p > 0 ? w / (k * k) * (1 / Math.Cos(k * length / 2) - 1) : w * length * length / 8;
        double sag = p > 0 ? (moment - w * length * length / 8) / p : 5 * w * Math.Pow(length, 4) / (384 * ei);
        IReadOnlyList<Station> stations = r.Members["m"].Stations;
        Near(moment, stations.AbsMax(s => s.Forces.My), pieces == 4 ? 2e-4 : 2e-5);
        Near(sag, stations.AbsMax(s => s.Displacement.Z), pieces == 4 ? 4e-4 : 3e-5);
    }

    [Theory]
    [InlineData(100, 469.07, 1.3307)]
    [InlineData(150, 598.65, 1.7510)]
    [InlineData(200, 848.98, 2.5649)]
    public void Aisc_case_2(double p, double moment, double tip)
    {
        Node a = Node("a", 0, 0, Freedoms.All), b = Node("b", 0, 28 * 12);
        FrameAnalysis analysis = new(Structure([a, b], [Member("m", a, b, Flat(14.1, 484), Material(29000, 11200))],
            Case("load", new NodeLoad("b", new Vec3(1, 0, -p)))));
        AnalysisResult r = analysis.SecondOrder(Only("load"));
        Near(tip, r.Nodes["b"].Translation.X, 1e-4);
        Near(moment, Math.Abs(r.Reactions["a"].Moment.Y), 1e-4);
        Near(moment, r.Members["m"].Stations.AbsMax(s => s.Forces.My), 1e-4);
    }

    /// <summary>The commentary's own table includes shear deformation and is rounded.</summary>
    [Fact]
    public void Aisc_case_2_with_shear()
    {
        Node a = Node("a", 0, 0, Freedoms.All), b = Node("b", 0, 28 * 12);
        FrameAnalysis analysis = new(Structure([a, b], [Member("m", a, b, Flat(14.1, 484, shear: 4.692), Material(29000, 11200))],
            Case("load", new NodeLoad("b", new Vec3(1, 0, -200)))));
        AnalysisResult r = analysis.SecondOrder(Only("load"));
        Near(856, Math.Abs(r.Reactions["a"].Moment.Y), 0.005);
        Near(2.60, r.Nodes["b"].Translation.X, 0.005);
        Near(857.9, Math.Abs(r.Reactions["a"].Moment.Y), 1e-4);
    }

    /// <summary>V7: SAP2000 example 18. A portal whose buckling loads follow from a small transcendental equation.</summary>
    [Fact]
    public void Portal_buckling()
    {
        (double h, double ei) = (100, 29e6 / 12);
        AnalysisModel Portal(Freedoms feet)
        {
            Node a = Node("a", 0, 0, feet), b = Node("b", 0, h), c = Node("c", h, h), d = Node("d", h, 0, feet);
            Section s = Flat(1e6, 1.0 / 12);
            Material m = Material(29e6);
            return Structure([a, b, c, d], [Member("ab", a, b, s, m), Member("bc", b, c, s, m), Member("cd", c, d, s, m)],
                Case("load", new NodeLoad("b", new Vec3(0, 0, -1)), new NodeLoad("c", new Vec3(0, 0, -1))),
                Case("beam", new PointLoad("bc", 25, new Vec3(0, 0, -1000))));
        }
        FrameAnalysis hard = new(Portal(Freedoms.All), 8);
        IReadOnlyList<BucklingMode> modes = hard.Buckling(Only("load"), 2);
        Near(2.71646 * 2.71646 * ei / (h * h), modes[0].Factor, 1e-4);
        Near(6086.8, modes[1].Factor, 1e-4);
        Assert.InRange(modes[0].Shape.Nodes["b"].Translation.X / modes[0].Shape.Nodes["c"].Translation.X, 0.999, 1.001); // it sways
        Near(1.34955 * 1.34955 * ei / (h * h), new FrameAnalysis(Portal(Freedoms.Translations), 8).Buckling(Only("load"), 1)[0].Factor, 1e-4);

        AnalysisResult beam = hard.First("beam");
        Near(1.3855, beam.Nodes["b"].Translation.X, 1e-4);
        Near(2455.4, Math.Abs(beam.Reactions["a"].Moment.Y), 1e-4);
        Near(6919.6, Math.Abs(beam.Members["bc"].Stations[0].Forces.My), 1e-4);
        Near(5580.4, Math.Abs(beam.Members["bc"].Stations[^1].Forces.My), 1e-4);
        Near(3794.6, Math.Abs(beam.Reactions["d"].Moment.Y), 1e-4);
    }

    /// <summary>V8: SAP2000 example 1-022, seven storeys with rigid floors. Kip and inch.</summary>
    [Fact]
    public void Seven_storeys()
    {
        Dictionary<string, (double A, double I)> w = new()
        {
            ["14x176"] = (51.7, 2150),
            ["14x211"] = (62.1, 2670),
            ["14x246"] = (72.3, 3230),
            ["14x287"] = (84.4, 3910),
            ["24x110"] = (32.5, 3330),
            ["24x130"] = (38.3, 4020),
            ["24x160"] = (47.1, 5120),
        };
        string[] beams = ["24x160", "24x160", "24x130", "24x130", "24x110", "24x110", "24x110"];
        string[] outer = ["14x246", "14x246", "14x246", "14x211", "14x211", "14x176", "14x176"];
        string[] inner = ["14x287", "14x287", "14x287", "14x246", "14x246", "14x211", "14x211"];
        double[] heights = [0, 162, 324, 480, 636, 792, 948, 1104];
        double[] sideways = [2.5, 5, 7.5, 10, 12.5, 15, 20];
        Material steel = Material(29500);
        Section Of(string name) => Flat(w[name].A, w[name].I);

        // The floors tie Y and the turning about Z together as well, so these stay free here. Nothing moves that way.
        Node[,] n = new Node[8, 3];
        for (int f = 0; f < 8; f++)
        {
            for (int c = 0; c < 3; c++)
            {
                n[f, c] = new Node($"{f}{c}", new Vec3(360 * c, 0, heights[f]), f == 0 ? Freedoms.All : Freedoms.None);
            }
        }
        List<Member> members = [];
        List<Load> push = [], weight = [];
        for (int f = 1; f < 8; f++)
        {
            for (int c = 0; c < 3; c++)
            {
                members.Add(Member($"c{f}{c}", n[f - 1, c], n[f, c], Of(c == 1 ? inner[f - 1] : outer[f - 1]), steel));
                weight.Add(new NodeLoad($"{f}{c}", new Vec3(0, 0, -0.49 / 3 * 9.80665)));
            }
            members.Add(Member($"b{f}0", n[f, 0], n[f, 1], Of(beams[f - 1]), steel));
            members.Add(Member($"b{f}1", n[f, 1], n[f, 2], Of(beams[f - 1]), steel));
            push.Add(new NodeLoad($"{f}0", new Vec3(sideways[f - 1], 0, 0)));
        }
        AnalysisModel model = Structure(n.Cast<Node>(), members, Case("push", [.. push]), Case("weight", [.. weight])) with
        {
            Diaphragms = [.. Enumerable.Range(1, 7).Select(f => new Diaphragm($"floor {f}", [$"{f}0", $"{f}1", $"{f}2"]))],
        };
        FrameAnalysis analysis = new(model, 1);
        AnalysisResult r = analysis.First("push");
        Assert.Equal(1.45076, r.Nodes["70"].Translation.X, 1e-5);
        Assert.Equal(69.99, r.Members["c10"].Stations[0].Forces.N, 0.01);
        Assert.Equal(2324.68, Math.Abs(r.Reactions["00"].Moment.Y), 0.01);

        IReadOnlyList<VibrationMode> modes = analysis.Vibration(7, new Dictionary<string, double> { ["weight"] = 1 }, Freedoms.X);
        double[] periods = [1.2732, 0.4313, 0.2420, 0.1602, 0.1190, 0.0951, 0.0795];
        Assert.Equal(7, modes.Count);
        for (int i = 0; i < 7; i++)
        {
            Assert.Equal(periods[i], 1 / modes[i].Frequency, 1e-4);
        }
        Assert.Equal(1, modes.Sum(m => m.MassShare.X), 1e-9); // seven floors, seven modes: together they move everything
    }

    /// <summary>V9: Bathe and Wilson's frame, ten bays and nine storeys. Foot, kip and second.</summary>
    [Fact]
    public void Bathe_and_wilson()
    {
        Material m = Material(432000);
        Section s = Flat(3, 1);
        Node[,] n = new Node[10, 11];
        List<Member> members = [];
        List<Load> weight = [];
        for (int f = 0; f < 10; f++)
        {
            for (int c = 0; c < 11; c++)
            {
                n[f, c] = Node($"{f}-{c}", 20 * c, 10 * f, f == 0 ? Freedoms.All : Freedoms.None);
                double tributary = 0;
                if (f > 0)
                {
                    members.Add(Member($"c{f}-{c}", n[f - 1, c], n[f, c], s, m));
                    tributary += f < 9 ? 10 : 5;
                }
                if (f > 0 && c > 0)
                {
                    members.Add(Member($"b{f}-{c}", n[f, c - 1], n[f, c], s, m));
                }
                tributary += c is 0 or 10 ? 10 : 20;
                weight.Add(new NodeLoad($"{f}-{c}", new Vec3(0, 0, -3 * tributary * 9.80665)));
            }
        }
        FrameAnalysis analysis = new(Structure(n.Cast<Node>(), members, Case("weight", [.. weight])), 1);
        double[] squares = [.. analysis.Vibration(3, new Dictionary<string, double> { ["weight"] = 1 }).Select(v => Math.Pow(2 * Math.PI * v.Frequency, 2))];
        Assert.Equal(0.589541, squares[0], 1e-6);
        Assert.Equal(5.52696, squares[1], 1e-5);
        Assert.Equal(16.5879, squares[2], 1e-4);
    }

    /// <summary>V10: the ASME three-dimensional pipe frame with 24 modes. Pound, inch and second.</summary>
    [Fact]
    public void Asme_pipe_frame()
    {
        double[] hertz =
        [
            111.236, 115.801, 137.169, 215.799, 404.270, 422.642, 451.599, 549.012, 733.589, 758.563, 851.354, 892.281, 893.060, 910.829,
            932.286, 956.391, 964.012, 967.267, 981.536, 1009.256, 1070.562, 1123.161, 1149.368, 1199.882,
        ];
        Vec3[] front =
        [
            new(0, 0, 0), new(27.25, 0, 0), new(0, 10, 0), new(27.25, 10, 0), new(0, 18.625, 0), new(8.625, 18.625, 0), new(18.625, 18.625, 0),
            new(27.25, 18.625, 0),
        ];
        Vec3[] places = [.. front, new(0, 18.625, 8.625), new(27.25, 18.625, 8.625), .. front.Select(p => p + new Vec3(0, 0, 17.25))];
        int[] feet = [1, 2, 11, 12];
        int[] heavy = [5, 8, 15, 18];
        (int, int)[] pipes =
        [
            (1, 3), (2, 4), (3, 5), (4, 8), (5, 6), (6, 7), (7, 8), (5, 9), (8, 10), (9, 15), (10, 18), (11, 13), (12, 14), (13, 15), (14, 18),
            (15, 16), (16, 17), (17, 18),
        ];
        Node[] nodes = [.. places.Select((p, i) => new Node($"{i + 1}", p, feet.Contains(i + 1) ? Freedoms.All : Freedoms.None))];
        Section pipe = Section(1.074532, 0.665747, 0.665747, 1.331494, 0.538985, 0.538985);
        Material steel = Material(2.79e7, 2.79e7 / 2.6);
        Load[] weights =
        [
            .. Enumerable.Range(1, 18).Except(feet).Select(i => new NodeLoad($"{i}", new Vec3(0, 0, -(heavy.Contains(i) ? 9.7973 : 3.4517) / 386.09 * 9.80665))),
        ];
        FrameAnalysis analysis = new(Structure(
            nodes, pipes.Select(p => new Member($"{p}", $"{p.Item1}", $"{p.Item2}", pipe, steel, new Vec3(0.3, 0.5, 0.7))), Case("weight", weights)));
        IReadOnlyList<VibrationMode> modes = analysis.Vibration(24, new Dictionary<string, double> { ["weight"] = 1 });
        for (int i = 0; i < 24; i++)
        {
            Near(hertz[i], modes[i].Frequency, 5e-6);
        }
    }

    /// <summary>V11: NAFEMS FV2, eight pinned arms joined in the middle, with seven frequencies almost on top of each other.</summary>
    [Fact]
    public void Nafems_double_cross()
    {
        const double Side = 0.125;
        Section square = Flat(Side * Side, Math.Pow(Side, 4) / 12);
        Material steel = Material(200e9, density: 8000);
        Node centre = Node("0", 0, 0);
        Node[] tips = [.. Enumerable.Range(0, 8).Select(i => Node($"{i + 1}", 5 * Math.Cos(i * Math.PI / 4), 5 * Math.Sin(i * Math.PI / 4), Freedoms.Translations))];
        FrameAnalysis analysis = new(Structure([centre, .. tips], tips.Select(t => Member(t.Id, centre, t, square, steel))), 8);
        double[] hertz = [.. analysis.Vibration(16).Select(m => m.Frequency)];
        Near(11.336, hertz[0], 1e-3);
        Assert.All(hertz[1..8], f => Near(17.709, f, 2.5e-3));
        Near(45.345, hertz[8], 2e-3);
        Assert.All(hertz[9..16], f => Near(57.390, f, 8e-3));
    }
}
