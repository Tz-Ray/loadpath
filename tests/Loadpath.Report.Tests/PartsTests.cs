using Loadpath.Joining;
using Loadpath.Model;
using Loadpath.Report.Tests.Excel;
using Loadpath.Steel;

namespace Loadpath.Report.Tests;

/// <summary>Members that were cut into pieces and checked piece by piece, or in runs of pieces between their braced points.</summary>
public class PartsTests
{
    private const string Cut = "0Parts$000000000000001";
    private const string Whole = "0Parts$000000000000002";
    private const string Forgotten = "0Parts$000000000000003";

    [Theory]
    [InlineData(Cut, Cut, "Beam B12")]
    [InlineData(Cut + "/2", Cut, "Beam B12, part 2")]
    [InlineData(Cut + "/2-4", Cut, "Beam B12, parts 2 to 4")]
    [InlineData(Whole, Whole, "Beam B13")]
    public void Every_form_of_identifier_leads_to_its_member(string id, string source, string name)
    {
        var index = new MemberIndex(Data());
        Assert.Equal(source, index.Source(id));
        Assert.Equal(new MemberLabel(id, source, name, "Beam", "Level 3", "Shape 0", "A992"), index.Of(id));
    }

    [Theory]
    [InlineData(Cut + "/4-2")]
    [InlineData(Cut + "/2-2")]
    [InlineData(Cut + "/2-5")]
    [InlineData(Cut + "/0-2")]
    [InlineData(Cut + "/2-")]
    [InlineData(Cut + "/-2")]
    [InlineData(Cut + "/2-+4")]
    [InlineData(Cut + "/2-3-4")]
    [InlineData(Whole + "/1-2")]
    [InlineData("unknown/1-2")]
    [InlineData("-/")]
    [InlineData("")]
    public void What_is_no_run_of_pieces_keeps_its_identifier(string id)
    {
        var index = new MemberIndex(Data());
        Assert.Equal(id, index.Source(id));
        Assert.Equal(id, index.Name(id));
    }

    [Fact]
    public void Sentences_name_parts_too() => Assert.Equal(
        "Beam B12, parts 2 to 4 is longer than Beam B12, part 1 and Beam B13.",
        new MemberIndex(Data()).WithNames($"{Cut}/2-4 is longer than {Cut}/1 and {Whole}."));

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    public void Runs_have_a_name_on_every_sheet(int inFull)
    {
        ReportData data = Data();
        Workbook workbook = Samples.Read(data, new ReportOptions { InFull = inFull });
        Dictionary<string, int> rows = workbook.Sheets["Members"].Where(c => c.Key.Column == 13 && c.Key.Row > 4)
            .ToDictionary(c => (string)c.Value.Value!, c => c.Key.Row);
        Assert.Equal([Cut + "/1", Cut + "/2-4", Whole, Forgotten], rows.Keys.Order());
        Assert.Equal(["Beam B12, parts 2 to 4", "Beam", "Level 3", "Shape 0", "A992"],
            Enumerable.Range(1, 5).Select(column => workbook.Text("Members", rows[Cut + "/2-4"], column)));

        // The member with checked parts is not listed again as a member without a check.
        Assert.Equal("The member was not checked at all.", workbook.Text("Members", rows[Forgotten], 12));
        Assert.Single(workbook.Sheets["Members"].Values, c => c.Value is "The member was not checked at all.");

        // As a heading of its calculation or in the list of those left out.
        Assert.Single(workbook.Sheets["Calculations"].Values, c => c.Value is "Beam B12, parts 2 to 4");
        Assert.Contains(workbook.Sheets["Summary"].Values, c => c.Value is "Beam B12, parts 2 to 4");
        Assert.Contains(workbook.Sheets["Summary"].Values, c => c.Value is "of 3 drawn ones, some of them in parts");
        Assert.Contains(workbook.Sheets["Findings"].Values, c => c.Value is "Beam B12, parts 2 to 4");
        foreach (string sheet in new[] { "Summary", "Calculations" })
        {
            Assert.DoesNotContain(workbook.Sheets[sheet].Values, c => c.Value is string s && s.StartsWith(Cut, StringComparison.Ordinal));
        }

        RecalculationTests.CompareAll(workbook, 10);
    }

    /// <summary>
    /// One beam cut into four pieces and checked as piece 1 and pieces 2 to 4, one checked whole, and one not checked. There is a
    /// combination, but nothing was analysed.
    /// </summary>
    internal static ReportData Data()
    {
        Section section = Samples.Cases[0].Member.Section;
        PhysicalMember[] beams = [.. new[] { (Cut, "Beam B12"), (Whole, "Beam B13"), (Forgotten, "Beam B14") }.Select((b, i) => new PhysicalMember(
            b.Item1, b.Item2, MemberRole.Beam, new(0, i, 0), new(8, i, 0), Vec3.UnitZ, section.Shape!, "S355", "Level 3", null, null, []))];
        Node[] nodes = [.. Enumerable.Range(0, 5).SelectMany(n => Enumerable.Range(0, 3).Select(beam => new Node($"N{beam}{n}", new(2 * n, beam, 0))))];
        Member[] pieces =
        [
            .. Enumerable.Range(1, 4).Select(n => new Member($"{Cut}/{n}", $"N0{n - 1}", $"N0{n}", section, Samples.Steel, Vec3.UnitZ, Cut)),
            new(Whole, "N10", "N14", section, Samples.Steel, Vec3.UnitZ, Whole),
            new(Forgotten, "N20", "N24", section, Samples.Steel, Vec3.UnitZ, Forgotten),
        ];
        MemberCheck[] passing = [.. Samples.Cases.Select(Samples.Check).Where(c => c.Governing is not null && c.Outcome != Outcome.Failed).Take(3)];
        return new ReportData("Parts", "loadpath test", new PhysicalModel("parts.ifc", "IFC4", beams, 3, []), new JoinedModel([], [], [], [], []),
            new AnalysisModel(nodes, pieces, [new("D", [])], [new("1.4D", new Dictionary<string, double> { ["D"] = 1.4 })]), [],
            [passing[0] with { Member = Cut + "/1" }, passing[1] with { Member = Cut + "/2-4" }, passing[2] with { Member = Whole }])
        {
            Findings = [new(Severity.Note, "sample", Cut + "/2-4", "Something about a part.")],
        };
    }
}
