using Loadpath.Report.Tests.Excel;
using Loadpath.Report.Xlsx;

namespace Loadpath.Report.Tests;

/// <summary>The other tests lean on the calculator, so it is held against results that Excel is known to give.</summary>
public class CalculatorTests
{
    private static readonly Calculator Calculator = new(Workbook.Read(Small()));

    [Theory]
    [InlineData("-2^2", 4.0)]
    [InlineData("0-2^2", -4.0)]
    [InlineData("2^3^2", 64.0)]
    [InlineData("2^-1", 0.5)]
    [InlineData("1-2-3", -4.0)]
    [InlineData("12/2/3", 2.0)]
    [InlineData("2+3*4", 14.0)]
    [InlineData("(2+3)*4", 20.0)]
    [InlineData("1.5E+3+1E-05", 1500.00001)]
    [InlineData("SQRT(16)+ABS(-3)", 7.0)]
    [InlineData("ROUND(-2.5,0)", -3.0)]
    [InlineData("MIN(3,1,2)+MAX(3,1,2)", 4.0)]
    [InlineData("SUM(A1:B2)", 6.0)]
    [InlineData("MAX(A1:B3)", 3.0)]
    [InlineData("SUMPRODUCT(A1:B1,A2:B2)", 2.0)]
    [InlineData("IF(1+1=2,5,1/0)", 5.0)]
    [InlineData("IF(AND(1<2,2<=1),5,6)", 6.0)]
    [InlineData("COUNTIF(A1:B3,\"TEXT\")", 1.0)]
    [InlineData("INDEX(A1:A3,MATCH(3,A1:A3,0))", 3.0)]
    [InlineData("INDEX(A1:A3,2)&\"\"", null)]
    [InlineData("'The other''s'!A1*2", 14.0)]
    [InlineData("$A$1+C9", 1.0)]
    public void Gives_what_Excel_gives(string formula, double? expected)
    {
        if (expected is null)
        {
            Assert.ThrowsAny<Exception>(() => Calculator.Evaluate(formula, "Data"));
            return;
        }

        Assert.Equal(expected.Value, Assert.IsType<double>(Calculator.Evaluate(formula, "Data")), 1e-9);
    }

    [Theory]
    [InlineData("1/0", "#DIV/0!")]
    [InlineData("1/0+1", "#DIV/0!")]
    [InlineData("SQRT(-1)", "#NUM!")]
    [InlineData("(-8)^0.5", "#NUM!")]
    [InlineData("0^0", "#NUM!")]
    [InlineData("10^400", "#NUM!")]
    [InlineData("B3+1", "#VALUE!")]
    [InlineData("MATCH(99,A1:A3,0)", "#N/A")]
    public void Gives_the_errors_Excel_gives(string formula, string error) =>
        Assert.Equal(new ExcelError(error), Calculator.Evaluate(formula, "Data"));

    [Theory]
    [InlineData("\"a\">5", true)]
    [InlineData("\"a\"=\"A\"", true)]
    [InlineData("C9=0", true)]
    [InlineData("C9=\"\"", true)]
    public void Compares_as_Excel_does(string formula, bool expected) => Assert.Equal(expected, Calculator.Evaluate(formula, "Data"));

    [Fact]
    public void A_changed_cell_reaches_everything_that_depends_on_it()
    {
        var calculator = new Calculator(Workbook.Read(Small()));
        Assert.Equal(2.0, calculator.Value("Data", "D1"));
        calculator.Set("Data", "A1", 10.0);
        Assert.Equal(20.0, calculator.Value("Data", "D1"));
        Assert.Equal(21.0, calculator.Value("Data", "D2"));
    }

    /// <summary>A1:B3 holds 1, 0; 2, 3 with the rest as below, and D1 and D2 formulas.</summary>
    private static byte[] Small()
    {
        using var stream = new MemoryStream();
        using (var workbook = new WorkbookWriter(stream, new DocumentProperties("t", "p", null)))
        {
            workbook.Sheet(new SheetOptions("Data", []), sheet =>
            {
                sheet.NextRow();
                sheet.Write(1, 1, CellStyle.Normal);
                sheet.Write(2, 0, CellStyle.Normal);
                sheet.Formula(4, "A1*2", 2, CellStyle.Normal);
                sheet.NextRow();
                sheet.Write(1, 2, CellStyle.Normal);
                sheet.Write(2, 3, CellStyle.Normal);
                sheet.Formula(4, "D1+1", 3, CellStyle.Normal);
                sheet.NextRow();
                sheet.Write(1, 3, CellStyle.Normal);
                sheet.Write(2, "text", CellStyle.Normal);
            });
            workbook.Sheet(new SheetOptions("The other's", []), sheet =>
            {
                sheet.NextRow();
                sheet.Write(1, 7, CellStyle.Normal);
            });
            workbook.Finish();
        }

        return stream.ToArray();
    }
}
