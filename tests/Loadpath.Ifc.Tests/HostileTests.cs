using System.Text;
using System.Text.RegularExpressions;
using Loadpath.Model;

namespace Loadpath.Ifc.Tests;

/// <summary>Files made to hurt: they may be refused in part, but never crash the reader or keep it busy for long.</summary>
public partial class HostileTests
{
    private const int Mutations = 150;

    /// <summary>
    /// Far more than any of these takes, because the machine may be busy; what matters is that they end at all.
    /// </summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    private static Task<PhysicalModel> Read(string file) => InTime(() => Ifc.Read(file));

    private static Task<T> InTime<T>(Func<T> work)
    {
        CancellationToken stop = TestContext.Current.CancellationToken;
        return Task.Run(work, stop).WaitAsync(Limit, stop);
    }

    private static string Chain(int count, Func<int, string> record) =>
        string.Concat(Enumerable.Range(0, count).Select(i => record(1000 + i)));

    [Fact]
    public async Task Shapes_that_double_at_every_level_are_stopped()
    {
        // Every representation shows the next one twice: 2^60 solids.
        string data = Ifc.Element("#30=IFCMAPPEDITEM(#1000,#31);#31=IFCCARTESIANTRANSFORMATIONOPERATOR3D($,$,#5,1.,$);")
            + Chain(60, i => $"#{i}=IFCREPRESENTATIONMAP(#9,#{i + 100});"
                + $"#{i + 100}=IFCSHAPEREPRESENTATION(#12,'Body','',(#{i + 200},#{i + 200}));"
                + $"#{i + 200}=IFCMAPPEDITEM(#{i + 1},#31);");

        Assert.Empty((await Read(Ifc.File(data))).Members);
    }

    [Fact]
    public async Task Curves_that_double_at_every_level_are_stopped()
    {
        string data = Ifc.Extruded("IFCARBITRARYCLOSEDPROFILEDEF(.AREA.,'X',#1000)")
            + Chain(12, i => $"#{i}=IFCCOMPOSITECURVE((#{i + 100},#{i + 100},#{i + 100},#{i + 100}),.F.);"
                + $"#{i + 100}=IFCCOMPOSITECURVESEGMENT(.CONTINUOUS.,.T.,#{i + 1});")
            + "#1012=IFCPOLYLINE((#5,#1200));#1200=IFCCARTESIANPOINT((1.,1.));";

        Assert.Equal("too-complex", Assert.Single((await Read(Ifc.File(data))).Findings, f => f.Severity == Severity.Error).Code);
    }

    [Theory]
    [InlineData("IFCMIRROREDPROFILEDEF(.AREA.,'',#{0},*,$)", "nested-too-deeply")]
    [InlineData("IFCCOMPOSITEPROFILEDEF(.AREA.,'',(#{0}),$)", "nested-too-deeply")]
    public async Task Long_chains_of_profiles_are_stopped(string link, string code)
    {
        string data = Ifc.Extruded("IFCMIRROREDPROFILEDEF(.AREA.,'',#1000,*,$)")
            + Chain(50_000, i => $"#{i}={link.Replace("{0}", $"{i + 1}", StringComparison.Ordinal)};");

        Assert.Equal(code, Assert.Single((await Read(Ifc.File(data))).Findings, f => f.Severity == Severity.Error).Code);
    }

    [Fact]
    public async Task Long_chains_of_placements_are_followed()
    {
        const int Count = 100_000;
        string data =
            Ifc.Element("#30=IFCEXTRUDEDAREASOLID(#31,$,#6,3.);#31=IFCRECTANGLEPROFILEDEF(.AREA.,$,$,1.,1.);", placement: "#1000")
            + Chain(Count, i => $"#{i}=IFCLOCALPLACEMENT({(i == 1000 + Count - 1 ? "$" : $"#{i + 1}")},#900);")
            + "#900=IFCAXIS2PLACEMENT3D(#901,$,$);#901=IFCCARTESIANPOINT((0.001,0.,0.));";

        PhysicalModel model = await Read(Ifc.File(data, Ifc.Metres));

        Ifc.Near(new(100, 0, 0), Assert.Single(model.Members).Start, 1e-6);
    }

    [Fact]
    public async Task Long_chains_of_cuts_do_not_recurse()
    {
        string data = Ifc.Element("#30=IFCBOOLEANRESULT(.DIFFERENCE.,#1000,#9);")
            + Chain(100_000, i => $"#{i}=IFCBOOLEANRESULT(.DIFFERENCE.,#{i + 1},#9);");

        Assert.Empty((await Read(Ifc.File(data))).Members);
    }

    [Fact]
    public async Task Deeply_nested_lists_do_not_recurse()
    {
        string deep = new('(', 1_000_000);

        PhysicalModel model = await Read(Ifc.File($"#20=IFCBEAM({deep});#21=IFCBEAM({deep}{new string(')', 1_000_000)});"));

        Assert.Equal(0, model.Read);
        Assert.Contains(model.Findings, f => f.Code == "broken-record");
    }

    [Fact]
    public async Task Many_members_of_one_very_long_outline_do_not_add_up()
    {
        // A star of 20,000 points, used by 2,000 columns that are all cut by the same 20 planes.
        string points = string.Join(',', Enumerable.Range(0, 20_000).Select(i =>
        {
            double radius = i % 2 == 0 ? 100 : 90;
            double angle = 2 * Math.PI * i / 20_000;
            return $"({Ifc.Number(radius * Math.Cos(angle))},{Ifc.Number(radius * Math.Sin(angle))})";
        }));
        string data = Ifc.Element("#30=IFCBOOLEANRESULT(.DIFFERENCE.,#1000,#900);")
            + Chain(20, i => $"#{i}=IFCBOOLEANRESULT(.DIFFERENCE.,#{(i == 1019 ? 31 : i + 1)},#900);")
            + "#31=IFCEXTRUDEDAREASOLID(#32,$,#6,3000.);#32=IFCARBITRARYCLOSEDPROFILEDEF(.AREA.,$,#33);"
            + $"#33=IFCINDEXEDPOLYCURVE(#34,$,.F.);#34=IFCCARTESIANPOINTLIST2D(({points}));"
            + "#900=IFCHALFSPACESOLID(#901,.F.);#901=IFCPLANE(#902);#902=IFCAXIS2PLACEMENT3D(#903,$,$);"
            + "#903=IFCCARTESIANPOINT((0.,0.,2900.));"
            + Chain(2000, i => $"#{i + 1000}=IFCCOLUMN('{i}',$,$,$,$,#10,#21,$,$);");

        PhysicalModel model = await Read(Ifc.File(data));

        Assert.Equal(2001, model.Read);
    }

    [Fact]
    public async Task A_hundred_thousand_points_on_one_spot_are_harmless()
    {
        string points = string.Join(',', Enumerable.Repeat("(1.,1.,1.)", 100_000));
        string faces = string.Join(',', Enumerable.Range(1, 99_998).Select(i => $"({i},{i + 1},{i + 2})"));
        string data = Ifc.Element($"#30=IFCTRIANGULATEDFACESET(#31,$,.T.,({faces}),$);#31=IFCCARTESIANPOINTLIST3D(({points}));");

        Assert.Equal("mesh-flat", Assert.Single((await Read(Ifc.File(data))).Findings, f => f.Severity == Severity.Error).Code);
    }

    [Theory]
    [InlineData("portal.ifc")]
    [InlineData("shapes.ifc")]
    public async Task Damaged_files_never_crash_the_reader(string name)
    {
        string original = await File.ReadAllTextAsync(Ifc.PathOf(name), TestContext.Current.CancellationToken);
        await InTime(() => Parallel.For(0, Mutations, new ParallelOptions { MaxDegreeOfParallelism = 4 }, seed =>
        {
            string damaged = Damage(original, new Random(seed));
            try
            {
                Ifc.Read(damaged);
            }
            catch (Exception problem)
            {
                throw new InvalidOperationException($"{name}, seed {seed}: {problem.Message}", problem);
            }
        }));
    }

    /// <summary>
    /// Changes a file in one to four places, sometimes in ways a careless program would and sometimes at random.
    /// </summary>
    private static string Damage(string file, Random random)
    {
        string[] odd =
        [
            "0.", "-1.", "1.E300", "-1.E-300", "1.E-9", "1.E7", "2147483648", "$", "*", "()", "'x'", ".T.", ".F.", ".DIFFERENCE.",
            "#1", "#999",
        ];
        var text = new StringBuilder(file);
        for (int change = random.Next(1, 5); change > 0; change--)
        {
            string now = text.ToString();
            int data = Math.Max(0, now.IndexOf("DATA;", StringComparison.Ordinal));
            MatchCollection tokens = Token().Matches(now, data);
            MatchCollection references = Reference().Matches(now, data);
            Match token = tokens.Count > 0 ? tokens[random.Next(tokens.Count)] : Match.Empty;
            switch (random.Next(8))
            {
                case 0 or 1 or 2:
                    text.Remove(token.Index, token.Length).Insert(token.Index, odd[random.Next(odd.Length)]);
                    break;
                case 3 or 4 when references.Count > 0:
                    Match from = references[random.Next(references.Count)];
                    text.Remove(from.Index, from.Length).Insert(from.Index, references[random.Next(references.Count)].Value);
                    break;
                case 5:
                    text.Remove(random.Next(text.Length), 1);
                    break;
                case 6:
                    text[random.Next(text.Length)] = (char)random.Next(1, 256);
                    break;
                default:
                    int start = random.Next(text.Length);
                    text.Remove(start, random.Next(Math.Min(200, text.Length - start)));
                    break;
            }
        }

        return text.ToString();
    }

    [GeneratedRegex(@"(?<=[(,])[^(),;]+(?=[),])")]
    private static partial Regex Token();

    [GeneratedRegex(@"(?<=[(,])#\d+")]
    private static partial Regex Reference();
}
