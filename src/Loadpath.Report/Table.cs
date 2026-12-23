using Loadpath.Report.Xlsx;

namespace Loadpath.Report;

internal sealed record Column(string Heading, double Width, CellStyle Style);

/// <summary>What the sheets that are one long table have in common: title, explanation, headings, filter and a note if it was cut.</summary>
/// <param name="about">One or two plain sentences on how to read the table.</param>
internal sealed class Table(string name, string about, IReadOnlyList<Column> columns)
{
    public const int HeadingRow = 4;

    public const int FirstRow = HeadingRow + 1;

    public string Name => name;

    public SheetOptions Options(ReportOptions options, string footer, int frozenColumns = 1) => new(name, [.. columns.Select(c => c.Width)])
    {
        FrozenRows = HeadingRow,
        FrozenColumns = frozenColumns,
        Paper = options.Paper,
        Footer = footer,
    };

    public CellStyle Style(int column) => columns[column - 1].Style;

    public void Start(SheetWriter sheet)
    {
        sheet.WriteTitle(name, about);
        sheet.GoTo(HeadingRow, columns.Any(c => c.Heading.Length > c.Width) ? 30 : null);
        for (int i = 0; i < columns.Count; i++)
        {
            sheet.Write(i + 1, columns[i].Heading, Look.HeadingFor(columns[i].Style));
        }
    }

    /// <param name="rows">Rows written since <see cref="Start"/>.</param>
    /// <param name="leftOut">Rows for which there was no room.</param>
    public void End(SheetWriter sheet, int rows, int leftOut)
    {
        if (rows > 0)
        {
            sheet.Filter = Address.Range(1, HeadingRow, columns.Count, HeadingRow + rows);
        }

        if (rows == 0 || leftOut > 0)
        {
            sheet.GoTo(HeadingRow + rows + (rows == 0 ? 1 : 2));
            sheet.Write(1, rows == 0 ? "None." : FormattableString.Invariant($"{leftOut:N0} more rows were left out to keep the file usable."),
                rows == 0 ? Look.Muted : Look.Strong);
        }
    }
}

internal static class SheetWriterExtensions
{
    /// <summary>The first two rows of every sheet.</summary>
    public static void WriteTitle(this SheetWriter sheet, string title, string about)
    {
        sheet.NextRow(24);
        sheet.Write(1, title, Look.Title);
        sheet.NextRow();
        sheet.Write(1, about, Look.Muted);
    }

    /// <summary>A sentence over several columns, in a row high enough for it.</summary>
    /// <param name="width">Of the columns together, in characters.</param>
    public static void WriteSentence(this SheetWriter sheet, int row, int from, int to, double width, string text, CellStyle style)
    {
        // Programs do not adjust the height of joined cells themselves. Words do not fill lines completely, hence the 0.9.
        int lines = CellText.Clean(text).Split('\n').Sum(line => 1 + (int)(line.Length / (0.9 * width)));
        sheet.GoTo(row, 15 * Math.Min(lines, 27));
        sheet.Write(from, text, style with { Wrap = true });
        for (int column = from + 1; column <= to; column++)
        {
            sheet.Write(column, "", style);
        }

        sheet.Merge(from, to);
    }

    /// <summary>Writes a number that may be missing.</summary>
    public static void WriteOptional(this SheetWriter sheet, int column, double? value, CellStyle style)
    {
        if (value is double number)
        {
            sheet.Write(column, number, style);
        }
    }
}
