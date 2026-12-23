using Loadpath.Model;
using Loadpath.Report.Xlsx;

namespace Loadpath.Report;

/// <summary>Everything a person should know about how the input was understood, worst first.</summary>
internal sealed class FindingsSheet
{
    public const string Name = "Findings";

    private static readonly Table Table = new(Name,
        "Error: something had to be left out. Warning: the result may be wrong and somebody should look. Note: something was decided on your behalf.",
        [
            new("Severity", 11, Look.Text), new("Kind", 28, Look.Text), new("About", 28, Look.Text), new("What was found", 110, Look.Wrapped),
            new("Identifier", 28, Look.Muted),
        ]);

    private readonly Finding[] _findings;
    private readonly MemberIndex _index;
    private readonly int _shown;

    public FindingsSheet(ReportData data, MemberIndex index, int mostRows)
    {
        _index = index;
        _findings = [.. data.Building.Findings.Concat(data.Joined.Findings).Concat(data.Findings).OrderByDescending(f => f.Severity)];
        _shown = Math.Min(_findings.Length, mostRows);
    }

    public int Count(Severity severity) => _findings.Count(f => f.Severity == severity);

    public void Write(WorkbookWriter workbook, ReportOptions options, string footer) => workbook.Sheet(Table.Options(options, footer), sheet =>
    {
        Table.Start(sheet);
        foreach (Finding finding in _findings.Take(_shown))
        {
            sheet.NextRow();
            sheet.Write(1, finding.Severity.ToString(), Look.Text);
            sheet.Write(2, finding.Code, Look.Text);
            sheet.Write(3, finding.Subject.Length == 0 ? "" : _index.Name(finding.Subject), Look.Text);
            sheet.Write(4, _index.WithNames(finding.Message), Look.Wrapped);
            sheet.Write(5, finding.Subject, Look.Muted);
        }

        Table.End(sheet, _shown, _findings.Length - _shown);
        if (_shown > 0)
        {
            string severities = Address.Range(1, Table.FirstRow, 1, Table.FirstRow + _shown - 1);
            sheet.Mark(severities, Test.Equal, $"\"{Severity.Error}\"", Look.Failed);
            sheet.Mark(severities, Test.Equal, $"\"{Severity.Warning}\"", Look.Open);
        }
    });
}
