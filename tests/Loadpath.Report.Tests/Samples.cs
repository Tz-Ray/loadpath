using Loadpath.Frames;
using Loadpath.Joining;
using Loadpath.Model;
using Loadpath.Report.Tests.Excel;
using Loadpath.Steel;

namespace Loadpath.Report.Tests;

/// <summary>Two reports: a small building taken all the way through the program, and a gallery of single members.</summary>
internal static class Samples
{
    public const string HostileName = "=HYPERLINK(\"http://example.invalid\",\"Click\")";

    private static readonly Lazy<(ReportData Data, byte[] File)> BuildingOnce = new(() => Written(MakeBuilding(), new ReportOptions { InFull = 6 }));
    private static readonly Lazy<(ReportData Data, byte[] File)> GalleryOnce =
        new(() => Written(Only([.. Cases.Select(Check)]), new ReportOptions { InFull = int.MaxValue }));

    private static readonly Lazy<MemberCase[]> CasesOnce = new(() =>
    {
        var random = new Random(3);
        return [.. Enumerable.Range(0, 70).Select(n => Case(random, n))];
    });

    public static readonly Material Steel = new("A992", 200e9, 77.2e9, 7850, 345e6, 450e6);

    public static ReportData Building => BuildingOnce.Value.Data;

    public static byte[] BuildingFile => BuildingOnce.Value.File;

    /// <summary>Members of all kinds of shape, long and short, under random forces.</summary>
    public static IReadOnlyList<MemberCase> Cases => CasesOnce.Value;

    /// <summary>The calculations of all <see cref="Cases"/>.</summary>
    public static byte[] MembersFile => GalleryOnce.Value.File;

    public static (ReportData Data, byte[] File) Written(ReportData data, ReportOptions? options = null)
    {
        using var stream = new MemoryStream();
        CalculationReport.Write(stream, data, options);
        return (data, stream.ToArray());
    }

    public static Workbook Read(ReportData data, ReportOptions? options = null) => Workbook.Read(Written(data, options).File);

    /// <summary>Two storeys of three by two columns, with a brace that stops short, a loose beam and a stray member.</summary>
    private static ReportData MakeBuilding()
    {
        var columns = new IShape(0.31, 0.306, 0.0099, 0.0157, 0.02);
        var girders = new IShape(0.403, 0.178, 0.0075, 0.0109, 0.012);
        var secondaries = new IShape(0.3, 0.15, 0.0071, 0.0107, 0.012);
        double[] xs = [0, 7, 14];
        double[] ys = [0, 6];
        double[] floors = [0, 3.8, 7.4];
        const double Gap = 0.012;
        List<PhysicalMember> members = [];
        foreach (double x in xs)
        {
            foreach (double y in ys)
            {
                Add($"Column {(char)('A' + (y > 0 ? 1 : 0))}{1 + Array.IndexOf(xs, x)}", MemberRole.Column, new(x, y, 0), new(x, y, floors[2] + 0.2), Vec3.UnitX, columns, null);
            }
        }

        for (int level = 1; level <= 2; level++)
        {
            double z = floors[level];
            string storey = $"Level {level}";
            foreach (double y in ys)
            {
                for (int i = 0; i < 2; i++)
                {
                    Add($"Girder {level}{(char)('A' + (y > 0 ? 1 : 0))}{i + 1}", MemberRole.Beam, new(xs[i] + 0.155 + Gap, y, z), new(xs[i + 1] - 0.155 - Gap, y, z), Vec3.UnitZ, girders, storey);
                }
            }

            foreach (double x in new[] { 0, 3.5, 7, 10.5, 14 })
            {
                double end = xs.Contains(x) ? 0.153 + Gap : 0.0038 + Gap;
                Add($"Beam {level}-{x}", MemberRole.Beam, new(x, end, z), new(x, 6 - end, z), Vec3.UnitZ, secondaries, storey);
            }
        }

        Vec3 along = new Vec3(7, 0, 3.8).Normalized();
        Add("Brace <1> & \"2\"", MemberRole.Brace, 0.4 * along, new Vec3(7, 0, 3.8) - 0.4 * along, Vec3.UnitZ, new BoxShape(0.1, 0.1, 0.006, 0.012), null);
        Add(HostileName, MemberRole.Beam, new(14.155 + Gap, 0, 3.8), new(15.6, 0, 3.8), Vec3.UnitZ, secondaries, "Level 1");
        Add("Stray\u0001 beam", MemberRole.Beam, new(30, 0, 3), new(34, 0, 3), Vec3.UnitZ, secondaries, "Level 1");

        var building = new PhysicalModel("/some/folder/Sample shed.ifc", "IFC4", members, members.Count + 1,
            [new(Severity.Error, "no-body", "0Lost$00000000000000_x", "It has no body, so its size is not known.")]);
        var sections = new Dictionary<SectionShape, Section>();
        var names = new Dictionary<SectionShape, string> { [columns] = "UC 305x97", [girders] = "UB 406x54", [secondaries] = "IPE 300" };
        JoinedModel joined = Joiner.Join(building, new JoiningOptions(m => (Properties(m.Shape), Steel)) { BeamToColumn = Fixity.Rigid });

        AnalysisModel bare = joined.ToAnalysisModel([], []);
        Dictionary<string, PhysicalMember> physical = members.ToDictionary(m => m.Id);
        Dictionary<string, Vec3> at = bare.Nodes.ToDictionary(n => n.Id, n => n.Position);
        Member[] beams = [.. bare.Members.Where(m => physical[m.Source!].Role == MemberRole.Beam)];
        Node foot = bare.Nodes.First(n => n.Fixed != Freedoms.None);
        LoadCase[] cases =
        [
            new("D", [.. beams.Select(b => new LineLoad(b.Id, new(0, 0, -9e3), new(0, 0, -9e3)))], SelfWeight: 1),
            new("L", [.. beams.Select(b => new LineLoad(b.Id, new(0, 0, -11e3), new(0, 0, -14e3))), new PointLoad(beams[0].Id, 0.5, new(0, 0, -20e3))]),
            new("Wx", [.. bare.Nodes.Where(n => n.Position.X < 0.1 && n.Position.Z > 1).Select(n => new NodeLoad(n.Id, new(18e3, 0, 0), new(0, 2e3, 0)))]),
            new("Settlement", [new SupportMovement(foot.Id, new(0, 0, -0.01))]),
        ];
        Combination[] combinations =
        [
            new("1.4D", new Dictionary<string, double> { ["D"] = 1.4 }),
            new("1.2D + 1.6L", new Dictionary<string, double> { ["D"] = 1.2, ["L"] = 1.6 }),
            new("1.2D + 1.0L + 1.0Wx", new Dictionary<string, double> { ["D"] = 1.2, ["L"] = 1, ["Wx"] = 1 }),
            new("0.9D - 1.0Wx + 1.0T", new Dictionary<string, double> { ["D"] = 0.9, ["Wx"] = -1, ["Settlement"] = 1 }),
        ];
        AnalysisModel model = bare with { Cases = cases, Combinations = combinations };
        var analysis = new FrameAnalysis(model);
        AnalysisResult[] results = [.. analysis.Linear().Take(cases.Length), .. combinations.Select(analysis.SecondOrder)];
        MemberCheck[] checks = [.. model.Members.Select(Check)];
        return new ReportData("Sample shed & <store>", "loadpath 0.1.0", building, joined, model, results, checks)
        {
            Notes =
            [
                "Dead load is 9 kN/m on every beam, besides the weight of the frame. Live load is 11 to 14 kN/m.",
                "Beams are rigid at columns and pinned at other beams. Column bases are pinned.",
            ],
            Findings = [new(Severity.Note, "sample", "", "+1 is no formula, and neither is this.")],
            Date = new DateTimeOffset(2026, 1, 15, 12, 0, 0, TimeSpan.Zero),
        };

        void Add(string name, MemberRole role, Vec3 from, Vec3 to, Vec3 up, SectionShape shape, string? storey) =>
            members.Add(new($"0Sample$_x0041_{members.Count:0000000}", name, role, from, to, up, shape, "S355", storey, null, null, []));

        Section Properties(SectionShape shape)
        {
            if (!sections.TryGetValue(shape, out Section? section))
            {
                sections.Add(shape, section = Sections.Of(names.GetValueOrDefault(shape, "SHS 100x6"), shape));
            }

            return section;
        }

        MemberCheck Check(Member member)
        {
            double length = (at[member.End] + member.EndOffset - at[member.Start] - member.StartOffset).Length;
            var steel = new SteelMember(member.Id, member.Section, member.Material, length)
            {
                DeflectionLimits = physical[member.Source!].Role == MemberRole.Beam ? [new(360)] : [],
            };
            Demand Of(AnalysisResult r) => new(r.Name, r.Members[member.Id].Stations);
            return SteelChecks.Check(steel, DesignMethod.Lrfd, [.. results.Skip(cases.Length).Select(Of)], [Of(results[1])]);
        }
    }

    /// <summary>One member with everything a check of it needs.</summary>
    public sealed record MemberCase(SteelMember Member, DesignMethod Method, Demand Demand);

    public static MemberCheck Check(MemberCase one) => SteelChecks.Check(one.Member, one.Method, [one.Demand], [one.Demand]);

    /// <summary>A report on checks alone, without a building around them.</summary>
    public static ReportData Only(params MemberCheck[] checks) =>
        new("Checks", "loadpath test", new PhysicalModel("", "", [], 0, []), new JoinedModel([], [], [], [], []), new AnalysisModel([], [], [], []), [], checks);

    /// <summary>Kinds of shape take turns.</summary>
    private static MemberCase Case(Random random, int n)
    {
        double depth = Between(0.15, 0.6);
        double width = depth * Between(0.4, 1);
        double flange = width / Between(10, 34);
        double web = depth / Between(25, 75);
        SectionShape shape = (n % 7) switch
        {
            0 or 1 => new IShape(depth, width, web, flange, 0.012),
            2 => new IShape(depth, width, web, flange),
            3 => new BoxShape(depth, width, width / Between(12, 40), 0),
            4 => new PipeShape(depth, depth / Between(15, 90)),
            5 => new ChannelShape(depth, depth * 0.3, depth / Between(20, 40), depth * 0.3 / Between(5, 9), 0.01),
            _ => new TeeShape(depth, width, web, flange, 0.01),
        };
        Section section = Sections.Of($"Shape {n}", shape);
        double length = section.Area > 0 ? Math.Sqrt(section.Iz / section.Area) * Between(20, 170) : 1;
        double force = Between(-0.4, 0.25) * section.Area * Steel.Fy;
        double strong = Between(0.05, 0.5) * section.Sy * Steel.Fy;
        double weak = n % 3 == 0 ? 0 : Between(0, 0.3) * section.Sz * Steel.Fy;
        const int Pieces = 8;
        Station[] stations =
        [
            .. Enumerable.Range(0, Pieces + 1).Select(i => (double)i / Pieces).Select(s => new Station(s * length,
                new InnerForces(force, weak / length * (1 - 2 * s), 4 * strong / length * (1 - 2 * s), 0, -4 * strong * s * (1 - s), weak * s),
                new Vec3(0, 0, -length / 500 * Math.Sin(Math.PI * s)))),
        ];
        var member = new SteelMember($"M{n}", section, Steel, length)
        {
            Kx = n % 2 == 0 ? 1 : 1.3,
            Ky = Between(0.7, 1),
            EffectiveNetArea = n % 4 == 0 ? null : 0.8 * section.Area,
            DeflectionLimits = [new(240), new(360)],
        };
        return new MemberCase(member, n % 5 == 0 ? DesignMethod.Asd : DesignMethod.Lrfd, new Demand("1.2D + 1.6L", stations));

        double Between(double low, double high) => low + random.NextDouble() * (high - low);
    }
}
