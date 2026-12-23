using System.Globalization;

namespace Loadpath.Report.Xlsx;

/// <summary>Writes cell addresses. Rows and columns count from 1, as Excel shows them.</summary>
internal static class Address
{
    public const int MaxRows = 1_048_576;

    public const int MaxColumns = 16_384;

    public static string Column(int column)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(column, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(column, MaxColumns);
        string letters = "";
        for (int rest = column; rest > 0; rest = (rest - 1) / 26)
        {
            letters = (char)('A' + (rest - 1) % 26) + letters;
        }

        return letters;
    }

    public static string Cell(int column, int row)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(row, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(row, MaxRows);
        return Column(column) + row.ToString(CultureInfo.InvariantCulture);
    }

    public static string Range(int fromColumn, int fromRow, int toColumn, int toRow) => $"{Cell(fromColumn, fromRow)}:{Cell(toColumn, toRow)}";

    /// <summary>A range that stays put when a formula is copied, as defined names need it.</summary>
    public static string Fixed(int fromColumn, int fromRow, int toColumn, int toRow)
    {
        _ = Range(fromColumn, fromRow, toColumn, toRow);
        return string.Create(CultureInfo.InvariantCulture, $"${Column(fromColumn)}${fromRow}:${Column(toColumn)}${toRow}");
    }

    /// <summary>An address on a named sheet.</summary>
    public static string On(string sheet, string address) => $"'{sheet.Replace("'", "''", StringComparison.Ordinal)}'!{address}";
}
