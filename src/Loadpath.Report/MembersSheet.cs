using Loadpath.Model;
using Loadpath.Report.Xlsx;
using Loadpath.Steel;

namespace Loadpath.Report;

/// <summary>One line for every checked member, worst first, and after them the members without a check.</summary>
internal sealed class MembersSheet
{
    public const string Name = "Members";

    private const int Ratio = 6;
    private const int Result = 7;
    private const int Governing = 8;
    private const int Clause = 9;
    private const int Place = 10;
    private const int Calculation = 11;
    private const int Remark = 12;
    private const int Id = 13;

    private static readonly Table Table = new(Name,
        "Highest ratio first. A ratio above 1 fails. Ratios of members with a calculation follow when an input there is changed; the others are fixed. "
            + "Places are measured from the start of the member or part.",
        [
            new("Member", 26, Look.Strong), new("Role", 9, Look.Text), new("Storey", 14, Look.Text), new("Section", 16, Look.Text),
            new("Material", 12, Look.Text), new("Ratio", 10, Look.Ratio), new("Result", 12, Look.Text), new("Governing check", 38, Look.Text),
            new("Clause", 8, Look.Text), new("Worst case", 34, Look.Text), new("Calculation", 12, Look.Text), new("Not checked", 64, Look.Text),
            new("Identifier", 28, Look.Muted),
        ]);

    private readonly CalculationSheets _calculations;
    private readonly (MemberCheck? Check, MemberLabel Label)[] _rows;
    private readonly int _shown;

    /// <param name="checks">In the order in which they are to be listed.</param>
    /// <param name="unchecked">Members nobody checked.</param>
    public MembersSheet(
        IReadOnlyList<(MemberCheck Check, MemberLabel Label)> checks, IReadOnlyList<MemberLabel> @unchecked, CalculationSheets calculations, int mostRows)
    {
        _calculations = calculations;
        _rows = [.. checks.Select(c => ((MemberCheck?)c.Check, c.Label)), .. @unchecked.Select(label => ((MemberCheck?)null, label))];
        _shown = Math.Min(_rows.Length, mostRows);
    }

    /// <summary>The check of every member; null for members nobody checked.</summary>
    public IReadOnlyList<MemberCheck?> All => [.. _rows.Select(row => row.Check)];

    /// <summary>How many members of the building the lines are about. Some may be there in parts.</summary>
    public int Drawn => _rows.Select(row => row.Label.Source).Distinct().Count();

    /// <summary>The members with the highest ratios, as rows of this sheet.</summary>
    public IEnumerable<(int Row, MemberCheck Check, MemberLabel Label)> Worst(int count) =>
        _rows.Take(Math.Min(count, _shown)).Select((row, i) => (Table.FirstRow + i, row.Check!, row.Label)).Where(row => row.Item2?.Governing is not null);

    /// <summary>A formula for the number of members with a result, or null if the table was cut.</summary>
    public string? CountOf(string result) => _shown < _rows.Length || _shown == 0 ? null : $"COUNTIF({Column(Result)},\"{result}\")";

    /// <summary>A formula for the highest ratio, or null if the table was cut or there is none.</summary>
    public string? Highest => _shown < _rows.Length || !_rows.Any(row => row.Check?.Governing is not null) ? null : $"MAX({Column(Ratio)})";

    public static string NameCell(int row) => Address.On(Name, Address.Cell(1, row));

    public static string GoverningCell(int row) => Address.On(Name, Address.Cell(Governing, row));

    public static string PlaceCell(int row) => Address.On(Name, Address.Cell(Place, row));

    public static string RatioCell(int row) => Address.On(Name, Address.Cell(Ratio, row));

    public static string ResultCell(int row) => Address.On(Name, Address.Cell(Result, row));

    public void Write(WorkbookWriter workbook, ReportOptions options, string footer) => workbook.Sheet(Table.Options(options, footer), sheet =>
    {
        Table.Start(sheet);
        foreach ((MemberCheck? check, MemberLabel label) in _rows.Take(_shown))
        {
            sheet.NextRow();
            WriteRow(sheet, check, label);
        }

        Table.End(sheet, _shown, _rows.Length - _shown);
        if (_shown > 0)
        {
            string ratios = Address.Range(Ratio, Table.FirstRow, Ratio, Table.FirstRow + _shown - 1);
            string results = Address.Range(Result, Table.FirstRow, Result, Table.FirstRow + _shown - 1);
            sheet.Mark(ratios, Test.GreaterThan, "1", Look.Failed);
            sheet.Bars(ratios, 1, Look.Bar);
            sheet.Mark(results, Test.Equal, $"\"{Words.Failed}\"", Look.Failed);
            sheet.Mark(results, Test.Equal, $"\"{Words.NotChecked}\"", Look.Open);
        }
    });

    private void WriteRow(SheetWriter sheet, MemberCheck? check, MemberLabel label)
    {
        MemberBlock? block = check is null ? null : _calculations.Of(check);
        sheet.Write(1, label.Name, block is null ? Look.Text : Look.Link);
        sheet.Write(2, label.Role, Look.Text);
        sheet.Write(3, label.Storey, Look.Text);
        sheet.Write(4, label.Section, Look.Text);
        sheet.Write(5, label.Material, Look.Text);

        string result = Words.Of(check?.Outcome ?? Outcome.NotChecked);
        if (block is null)
        {
            sheet.WriteOptional(Ratio, check?.Governing?.Ratio, Look.Ratio);
            sheet.Write(Result, result, Look.Text);
            sheet.Write(Governing, check?.Governing?.Name ?? "", Look.Text);
            sheet.Write(Clause, check?.Governing?.Clause ?? "", Look.Text);
            sheet.Write(Place, check?.Governing is Check fixedCheck ? Words.Place(fixedCheck) : "", Look.Text);
            sheet.Write(Calculation, check is null ? "" : "left out", Look.Muted);
        }
        else
        {
            // Only members with a governing check are shown in full. A changed input can make another check the governing one, so
            // its name has to be looked up.
            Check governing = check!.Governing!;
            string row = $"MATCH({Address.Cell(Ratio, sheet.Row)},{InBlock(CalculationSheets.RatioColumn)},0)";
            string target = Address.On(block.Sheet, Address.Cell(1, block.FirstRow));
            sheet.Formula(Ratio, Address.On(block.Sheet, Address.Cell(CalculationSheets.RatioColumn, block.FirstRow)), governing.Ratio ?? 0, Look.Ratio);
            sheet.Formula(Result, Address.On(block.Sheet, Address.Cell(CalculationSheets.ResultColumn, block.FirstRow)), result, Look.Text);
            sheet.Formula(Governing, $"INDEX({InBlock(CalculationSheets.CheckColumn)},{row})", governing.Name, Look.Text);
            sheet.Formula(Clause, $"INDEX({InBlock(1)},{row})", governing.Clause, Look.Text);
            sheet.Formula(Place, $"INDEX({InBlock(CalculationSheets.PlaceColumn)},{row})", Words.Place(governing), Look.Text);
            sheet.Write(Calculation, "show", Look.Link);
            sheet.Link(1, target);
            sheet.Link(Calculation, target);
        }

        sheet.Write(Remark, check is null
            ? "The member was not checked at all."
            : string.Join("; ", check.Checks.Where(c => c.Outcome == Outcome.NotChecked).Select(c => $"{c.Name}: {c.Reason}")), Look.Text);
        sheet.Write(Id, label.Id, Look.Muted);

        string InBlock(int column) => Address.On(block!.Sheet, Address.Range(column, block.ChecksFrom, column, block.ChecksTo));
    }

    private string Column(int column) => Address.On(Name, Address.Range(column, Table.FirstRow, column, Table.FirstRow + _shown - 1));
}
