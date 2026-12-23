using Loadpath.Joining;
using Loadpath.Report.Xlsx;

namespace Loadpath.Report;

/// <summary>What each member end was joined to and why, with the ones somebody should look at on top.</summary>
internal sealed class JointsSheet
{
    public const string Name = "Joints";

    private const int Attention = 1;
    private const string Loose = "joined to nothing";
    private const string Doubtful = "low confidence";

    private static readonly Table Table = new(Name,
        "Ends to look at come first, least sure on top. Confidence is the part of the allowed gap that was not needed: 1 if the bodies touch, near 0 "
            + "at the limit. For an end joined to nothing, 1 means that nothing came near. It is not a probability.",
        [
            new("Look at", 18, Look.Text), new("Member", 26, Look.Text), new("End", 7, Look.Text), new("Joined to", 26, Look.Text),
            new("How", 21, Look.Text), new("Gap, mm", 10, Look.Millimetres), new("Confidence", 12, Look.Ratio), new("Explanation", 76, Look.Text),
            new("Bending", 9, Look.Text), new("Because", 28, Look.Text), new("Lengthened, mm", 12, Look.Millimetres),
            new("Off axis, mm", 10, Look.Millimetres), new("Also near", 26, Look.Text), new("Gap to that, mm", 11, Look.Millimetres),
            new("Node", 8, Look.Text), new("Member identifier", 28, Look.Muted), new("Joined to identifier", 28, Look.Muted),
        ]);

    private readonly (string Attention, JointDecision Decision)[] _lines;
    private readonly MemberIndex _index;
    private readonly int _shown;

    public JointsSheet(JoinedModel joined, MemberIndex index, ReportOptions options)
    {
        _index = index;

        // Sorting is stable, so ends that need no look stay in the order of the members.
        _lines =
        [
            .. joined.Decisions
                .Select(d => (Attention: d.Rule == JointRule.Loose ? Loose : d.Confidence < options.DoubtfulBelow ? Doubtful : "", Decision: d))
                .OrderBy(line => line.Attention.Length > 0 ? line.Decision.Confidence : double.PositiveInfinity),
        ];
        _shown = Math.Min(_lines.Length, options.MostRows);
    }

    public int Ends => _lines.Length;

    /// <summary>Joined, but only just.</summary>
    public int DoubtfulEnds => _lines.Count(line => line.Attention == Doubtful);

    public int LooseEnds => _lines.Count(line => line.Attention == Loose);

    public void Write(WorkbookWriter workbook, ReportOptions options, string footer) => workbook.Sheet(Table.Options(options, footer, frozenColumns: 2), sheet =>
    {
        Table.Start(sheet);
        foreach ((string attention, JointDecision d) in _lines.Take(_shown))
        {
            sheet.NextRow();
            sheet.Write(Attention, attention, Look.Text);
            sheet.Write(2, _index.Name(d.Member), Look.Text);
            sheet.Write(3, d.End == MemberEnd.Start ? "start" : "end", Look.Text);
            sheet.Write(4, d.Rule == JointRule.Ground ? "the ground" : _index.Name(d.JoinedTo), Look.Text);
            sheet.Write(5, Words.Of(d.Rule), Look.Text);
            bool joined = d.Rule != JointRule.Loose;
            sheet.WriteOptional(6, joined ? Millimetres(d.Gap) : null, Look.Millimetres);
            sheet.Write(7, d.Confidence, Look.Ratio);
            sheet.Write(8, _index.WithNames(d.Explanation), Look.Text);
            sheet.Write(9, d.Fixity == Fixity.Rigid ? "rigid" : "pinned", Look.Text);
            sheet.Write(10, Words.Of(d.FixityRule), Look.Text);
            sheet.WriteOptional(11, joined ? Millimetres(d.Extension) : null, Look.Millimetres);
            sheet.WriteOptional(12, joined ? Millimetres(d.Offset) : null, Look.Millimetres);
            sheet.Write(13, _index.Name(d.RunnerUp), Look.Text);
            sheet.WriteOptional(14, d.RunnerUp is null ? null : Millimetres(d.RunnerUpGap), Look.Millimetres);
            sheet.Write(15, d.Node, Look.Text);
            sheet.Write(16, d.Member, Look.Muted);
            sheet.Write(17, d.JoinedTo ?? "", Look.Muted);
        }

        Table.End(sheet, _shown, _lines.Length - _shown);
        if (_shown > 0)
        {
            string attention = Address.Range(Attention, Table.FirstRow, Attention, Table.FirstRow + _shown - 1);
            sheet.Mark(attention, Test.Equal, $"\"{Loose}\"", Look.Open);
            sheet.Mark(attention, Test.Equal, $"\"{Doubtful}\"", Look.Open);
        }
    });

    /// <summary>Rounded to a thousandth, so that rounding errors do not show as minus zero.</summary>
    private static double Millimetres(double metres) => Math.Round(1e3 * metres, 3);
}
