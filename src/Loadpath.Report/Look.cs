using Loadpath.Report.Xlsx;
using Loadpath.Steel;

namespace Loadpath.Report;

/// <summary>
/// The few styles of the report. Colour is kept for what a reader has to notice: what may be changed, what fails, what was not checked.
/// </summary>
internal static class Look
{
    private const string Grey = "6B6B6B";
    private const string RuleLine = "9A9A9A";

    public const string Bar = "A9C4E0";

    public static readonly CellStyle Text = new() { AtTop = true };
    public static readonly CellStyle Wrapped = Text with { Wrap = true };
    public static readonly CellStyle Strong = Text with { Bold = true };
    public static readonly CellStyle Muted = Text with { Color = Grey };
    public static readonly CellStyle Title = new() { Bold = true, Size = 16 };
    public static readonly CellStyle Heading = new() { Bold = true, Size = 13, LineBelow = RuleLine };
    public static readonly CellStyle Subheading = new() { Bold = true };
    public static readonly CellStyle Link = Text with { Color = "1F4E9E", Underline = true };
    public static readonly CellStyle ColumnHeading = new() { Bold = true, Wrap = true, Fill = "F0F0F0", LineBelow = RuleLine };

    /// <summary>The number of a formula, set apart from the units next to it.</summary>
    public static readonly CellStyle Equation = Text with { Color = Grey, Horizontal = Horizontal.Left };

    public static readonly CellStyle Whole = Number("#,##0");
    public static readonly CellStyle Ratio = Number("0.000");
    public static readonly CellStyle Factor = Number("0.0##");
    public static readonly CellStyle Metres = Number("0.000");
    public static readonly CellStyle Millimetres = Number("#,##0.0");

    /// <summary>Most components of most forces are 0. A dash keeps them from hiding the others.</summary>
    public static readonly CellStyle Force = Number("#,##0.00;-#,##0.00;–");
    public static readonly CellStyle Tiny = Number("0.0E+00;-0.0E+00;0");

    /// <summary>All SI values look the same: they are there to calculate with, not to read.</summary>
    public static readonly CellStyle Si = Number("0.0000E+00") with { Color = Grey };

    public static readonly Highlight Failed = new("9C0006", "F8D3D3", Bold: true);
    public static readonly Highlight Open = new("7A5200", "FCEBC2");

    /// <summary>
    /// A calculated value in its display unit. Values of one kind have the same number of decimals, and the blanks after them
    /// bring the decimal points of all kinds into one line.
    /// </summary>
    public static CellStyle Value(Unit unit) => Number(unit switch
    {
        Unit.None => "0.000",
        Unit.Newton or Unit.NewtonMetre => "#,##0.00_0",
        Unit.SquareMetre or Unit.Metre6 => "#,##0_._0_0_0",
        _ => "#,##0.0_0_0",
    });

    /// <summary>A value the reader may change.</summary>
    public static CellStyle Input(Unit unit) => Value(unit) with { Fill = "FFF9DB", Color = "1F3FBF" };

    /// <summary>The heading of a column of numbers stands above the numbers.</summary>
    public static CellStyle HeadingFor(CellStyle column) =>
        column.Format == "General" ? ColumnHeading : ColumnHeading with { Horizontal = Horizontal.Right };

    private static CellStyle Number(string format) => new() { Format = format, AtTop = true };
}
