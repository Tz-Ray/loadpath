using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Loadpath.Report.Tests.Excel;
using Loadpath.Report.Xlsx;
using Cell = Loadpath.Report.Tests.Excel.Cell;

namespace Loadpath.Report.Tests;

/// <summary>Whether the file is one that Excel opens without offering to repair it.</summary>
public class FileTests
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace Package = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Types = "http://schemas.openxmlformats.org/package/2006/content-types";

    /// <summary>The order in which the schema (ECMA-376, CT_Worksheet and others) wants the children of an element.</summary>
    private static readonly Dictionary<string, string[]> Order = new()
    {
        ["worksheet"] =
        [
            "sheetPr", "dimension", "sheetViews", "sheetFormatPr", "cols", "sheetData", "sheetCalcPr", "sheetProtection", "protectedRanges", "scenarios",
            "autoFilter", "sortState", "dataConsolidate", "customSheetViews", "mergeCells", "phoneticPr", "conditionalFormatting", "dataValidations",
            "hyperlinks", "printOptions", "pageMargins", "pageSetup", "headerFooter", "rowBreaks", "colBreaks", "customProperties", "cellWatches",
            "ignoredErrors",
        ],
        ["workbook"] = ["fileVersion", "workbookPr", "workbookProtection", "bookViews", "sheets", "functionGroups", "externalReferences", "definedNames", "calcPr"],
        ["styleSheet"] = ["numFmts", "fonts", "fills", "borders", "cellStyleXfs", "cellXfs", "cellStyles", "dxfs", "tableStyles"],
        ["font"] = ["b", "i", "strike", "u", "vertAlign", "sz", "color", "name", "family"],
        ["border"] = ["left", "right", "top", "bottom", "diagonal"],
        ["dxf"] = ["font", "numFmt", "fill", "alignment", "border"],
        ["xf"] = ["alignment", "protection"],
        ["sheetView"] = ["pane", "selection"],
        ["c"] = ["f", "v", "is"],
    };

    public static TheoryData<string> Files => ["building", "members", "empty"];

    [Theory]
    [MemberData(nameof(Files))]
    public void Elements_stand_in_the_order_of_the_schema(string which)
    {
        foreach ((string part, XDocument xml) in Read(which).Parts)
        {
            foreach (XElement element in xml.Descendants().Where(e => Order.ContainsKey(e.Name.LocalName) && e.Name.Namespace == Main))
            {
                string[] order = Order[element.Name.LocalName];
                int[] places = [.. element.Elements().Select(child => Array.IndexOf(order, child.Name.LocalName))];
                Assert.True(places.All(p => p >= 0) && places.SequenceEqual(places.Order()),
                    $"{part}: <{element.Name.LocalName}> holds {string.Join(", ", element.Elements().Select(e => e.Name.LocalName))}");
            }
        }
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Every_relationship_leads_to_a_part_and_every_part_has_a_type(string which)
    {
        Workbook workbook = Read(which);
        var reached = new HashSet<string> { "[Content_Types].xml" };
        foreach ((string part, XDocument xml) in workbook.Parts.Where(p => p.Key.EndsWith(".rels", StringComparison.Ordinal)))
        {
            reached.Add(part);
            string folder = part[..part.IndexOf("_rels/", StringComparison.Ordinal)];
            string[] ids = [.. xml.Root!.Elements(Package + "Relationship").Select(r => r.Attribute("Id")!.Value)];
            Assert.Equal(ids.Length, ids.Distinct().Count());
            foreach (XElement relationship in xml.Root.Elements(Package + "Relationship"))
            {
                Assert.Null(relationship.Attribute("TargetMode"));
                string target = folder + relationship.Attribute("Target")!.Value;
                Assert.Contains(target, workbook.Parts.Keys);
                reached.Add(target);
            }
        }

        Assert.Equal(workbook.Parts.Keys.Order(), reached.Order());
        XElement types = workbook.Parts["[Content_Types].xml"].Root!;
        string[] overridden = [.. types.Elements(Types + "Override").Select(o => o.Attribute("PartName")!.Value.TrimStart('/'))];
        Assert.Equal(workbook.Parts.Keys.Where(p => !p.EndsWith(".rels", StringComparison.Ordinal) && p != "[Content_Types].xml").Order(), overridden.Order());
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void References_inside_the_file_hold(string which)
    {
        Workbook workbook = Read(which);
        XElement styles = workbook.Parts["xl/styles.xml"].Root!;
        int formats = styles.Element(Main + "cellXfs")!.Elements().Count();
        foreach (string list in new[] { "numFmts", "fonts", "fills", "borders", "cellXfs", "dxfs" })
        {
            Assert.Equal(styles.Element(Main + list)?.Attribute("count")?.Value, styles.Element(Main + list)?.Elements().Count().ToString());
        }

        foreach (XElement format in styles.Element(Main + "cellXfs")!.Elements())
        {
            Assert.InRange(Number(format, "fontId"), 0, styles.Element(Main + "fonts")!.Elements().Count() - 1);
            Assert.InRange(Number(format, "fillId"), 0, styles.Element(Main + "fills")!.Elements().Count() - 1);
            Assert.InRange(Number(format, "borderId"), 0, styles.Element(Main + "borders")!.Elements().Count() - 1);
            Assert.True(Number(format, "numFmtId") == 0 || styles.Element(Main + "numFmts")!.Elements().Any(f => Number(f, "numFmtId") == Number(format, "numFmtId")));
        }

        foreach ((string name, string part) in workbook.SheetParts)
        {
            XElement sheet = workbook.Parts[part].Root!;
            Assert.All(workbook.Sheets[name].Values, cell => Assert.InRange(cell.Style, 0, formats - 1));
            Assert.All(sheet.Descendants(Main + "cfRule"), rule => Assert.True(
                rule.Attribute("dxfId") is null || Number(rule, "dxfId") < styles.Element(Main + "dxfs")!.Elements().Count()));
            string[] priorities = [.. sheet.Descendants(Main + "cfRule").Select(rule => rule.Attribute("priority")!.Value)];
            Assert.Equal(priorities.Length, priorities.Distinct().Count());
            foreach (XElement link in sheet.Descendants(Main + "hyperlink"))
            {
                string target = link.Attribute("location")!.Value;
                int end = target.LastIndexOf('!');
                string there = target[1..(end - 1)].Replace("''", "'", StringComparison.Ordinal);
                Assert.True(workbook.Sheets.ContainsKey(there), $"{name}: a link to {target}");
                Assert.NotNull(workbook.At(there, target[(end + 1)..])?.Value);
                Assert.NotNull(workbook.At(name, link.Attribute("ref")!.Value)?.Value);
            }

            Assert.True(sheet.Descendants(Main + "hyperlink").Count() <= 65_530);
            Assert.True(sheet.Descendants(Main + "brk").Count() <= 1_026);
        }

        static int Number(XElement element, string attribute) => int.Parse(element.Attribute(attribute)!.Value);
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Names_are_legal(string which)
    {
        Workbook workbook = Read(which);
        string[] sheets = [.. workbook.SheetParts.Select(s => s.Name)];
        Assert.Equal(sheets.Length, sheets.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(sheets, name => Assert.True(name.Length is > 0 and <= 31 && name.IndexOfAny([.. @"\/?*[]:"]) < 0));
        foreach (XElement defined in workbook.Parts["xl/workbook.xml"].Descendants(Main + "definedName"))
        {
            string sheet = sheets[int.Parse(defined.Attribute("localSheetId")!.Value)];
            Assert.StartsWith($"'{sheet}'!$", defined.Value, StringComparison.Ordinal);
            Assert.True(defined.Attribute("name")!.Value is "_xlnm.Print_Titles" or "_xlnm._FilterDatabase");
        }
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Formulas_are_within_the_limits_and_none_is_an_error(string which)
    {
        foreach ((string sheet, SortedDictionary<(int Row, int Column), Cell> cells) in Read(which).Sheets)
        {
            foreach (((int row, int column), Cell cell) in cells)
            {
                Assert.False(cell.Value is ExcelError, $"{sheet} R{row}C{column} holds {cell.Value}");
                Assert.True((cell.Formula?.Length ?? 0) <= 8_192);
                Assert.False(cell.Formula?.StartsWith('=') ?? false);
            }
        }
    }

    [Fact]
    public void Text_from_the_building_file_is_never_a_formula()
    {
        Workbook workbook = Workbook.Read(Samples.BuildingFile);
        Cell[] cells = [.. workbook.Sheets.Values.SelectMany(s => s.Values)];
        Assert.DoesNotContain(cells, cell => cell.Formula?.Contains("HYPERLINK", StringComparison.OrdinalIgnoreCase) ?? false);
        Cell[] hostile = [.. cells.Where(cell => cell.Value is string text && text.Length > 0 && text[0] is '=' or '+' or '-' or '@')];
        Assert.True(hostile.Length > 3);
        XElement[] formats = [.. workbook.Parts["xl/styles.xml"].Root!.Element(Main + "cellXfs")!.Elements()];
        Assert.All(hostile.Where(cell => cell.Formula is null), cell => Assert.Equal("1", formats[cell.Style].Attribute("quotePrefix")?.Value));
    }

    [Theory]
    [InlineData("=1+1")]
    [InlineData("+1")]
    [InlineData("-1")]
    [InlineData("@SUM(A1)")]
    [InlineData(" two  spaces ")]
    [InlineData("<a & \"b\">]]>")]
    [InlineData("line\nbreak\tand tab")]
    [InlineData("0Bm_x0041_00_x005F_")]
    [InlineData("𝛷 φ Ω ² 漢字")]
    [InlineData("")]
    public void Text_comes_back_as_it_was(string text) => Assert.Equal(text, RoundTrip(text));

    [Theory]
    [InlineData("a\u0000b\u0001\u001f", "a\uFFFDb\uFFFD\uFFFD")]
    [InlineData("a\r\nb\rc", "a\nb\nc")]
    [InlineData("\uFFFE\uFFFF", "\uFFFD\uFFFD")]
    public void What_cannot_be_stored_is_replaced(string text, string expected) => Assert.Equal(expected, RoundTrip(text));

    [Fact]
    public void Half_of_a_surrogate_pair_is_replaced() // not among the cases above, since attributes cannot hold it either
        => Assert.Equal("half \uFFFD of a pair \uFFFD", RoundTrip("half \uD83D of a pair \uDE00"));

    [Fact]
    public void Text_too_long_for_a_cell_is_cut()
    {
        string read = RoundTrip(new string('x', 32_765) + "😀 and more");
        Assert.Equal(32_766, read.Length);
        Assert.EndsWith("x…", read, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("12345678901234567890123456789012")]
    [InlineData("a/b")]
    [InlineData("a:b")]
    [InlineData("[a]")]
    [InlineData("'a")]
    [InlineData("a\u0001")]
    [InlineData("first")]
    [InlineData("History")]
    public void Sheet_names_that_Excel_refuses_are_refused(string name)
    {
        using var workbook = new WorkbookWriter(new MemoryStream(), new DocumentProperties("t", "p", null));
        workbook.Sheet(new SheetOptions("First", []), _ => { });
        Assert.Throws<ArgumentException>(() => workbook.Sheet(new SheetOptions(name, []), _ => { }));
    }

    [Fact]
    public void Cells_out_of_order_or_out_of_bounds_are_refused()
    {
        using var workbook = new WorkbookWriter(new MemoryStream(), new DocumentProperties("t", "p", null));
        workbook.Sheet(new SheetOptions("First", []), sheet =>
        {
            Assert.Throws<InvalidOperationException>(() => sheet.Write(1, 1, CellStyle.Normal));
            sheet.GoTo(5);
            sheet.Write(3, 1, CellStyle.Normal);
            Assert.Throws<InvalidOperationException>(() => sheet.Write(3, 1, CellStyle.Normal));
            Assert.Throws<InvalidOperationException>(() => sheet.GoTo(5));
            Assert.Throws<ArgumentOutOfRangeException>(() => sheet.Write(16_385, 1, CellStyle.Normal));
            Assert.Throws<ArgumentException>(() => sheet.Formula(4, new string('1', 8_193), 1, CellStyle.Normal));
            sheet.GoTo(1_048_576);
            Assert.Throws<InvalidOperationException>(() => sheet.NextRow());
        });
    }

    [Fact]
    public void Numbers_that_are_none_become_error_values()
    {
        Workbook workbook = One(sheet =>
        {
            sheet.Write(1, double.PositiveInfinity, CellStyle.Normal);
            sheet.Formula(2, "SQRT(-1)", double.NaN, CellStyle.Normal);
            sheet.Write(3, -0.0, CellStyle.Normal);
        });
        Assert.Equal(new ExcelError("#DIV/0!"), workbook.At("One", "A1")!.Value);
        Assert.Equal(new ExcelError("#NUM!"), workbook.At("One", "B1")!.Value);
        Assert.Equal("0", workbook.Parts["xl/worksheets/sheet1.xml"].Descendants(Main + "v").Last().Value);
    }

    [Fact]
    public void The_same_data_give_the_same_bytes_and_need_no_seekable_stream()
    {
        byte[] again = Samples.Written(Samples.Building, new ReportOptions { InFull = 6 }).File;
        Assert.Equal(Samples.BuildingFile, again);

        using var target = new MemoryStream();
        using (var oneWay = new BufferedStream(new GZipStream(target, CompressionLevel.NoCompression, leaveOpen: true)))
        {
            CalculationReport.Write(oneWay, Samples.Building, new ReportOptions { InFull = 6 });
        }

        target.Position = 0;
        using var unpacked = new MemoryStream();
        new GZipStream(target, CompressionMode.Decompress).CopyTo(unpacked);
        Assert.Equal(Workbook.Read(Samples.BuildingFile).SheetParts, Workbook.Read(unpacked.ToArray()).SheetParts);
    }

    [Fact]
    public void Nothing_personal_is_in_the_file()
    {
        Workbook workbook = Workbook.Read(Samples.BuildingFile);
        string all = string.Concat(workbook.Parts.Values.Select(p => p.ToString()));
        Assert.DoesNotContain("/some/folder", all, StringComparison.Ordinal);
        Assert.DoesNotContain(Environment.UserName, workbook.Parts["docProps/core.xml"].ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(["title", "creator", "created"], workbook.Parts["docProps/core.xml"].Root!.Elements().Select(e => e.Name.LocalName));
        Assert.Equal(["Application"], workbook.Parts["docProps/app.xml"].Root!.Elements().Select(e => e.Name.LocalName));
    }

    [Fact]
    public void Parts_are_plain_UTF_8_without_a_mark()
    {
        using var zip = new ZipArchive(new MemoryStream(Samples.BuildingFile));
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            using Stream stream = entry.Open();
            byte[] start = new byte[60];
            stream.ReadExactly(start);
            Assert.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?>", Encoding.UTF8.GetString(start), StringComparison.Ordinal);
        }
    }

    private static Workbook Read(string which) => which switch
    {
        "building" => Workbook.Read(Samples.BuildingFile),
        "members" => Workbook.Read(Samples.MembersFile),
        _ => Samples.Read(Samples.Only()),
    };

    private static string RoundTrip(string text) => One(sheet => sheet.Write(1, text, CellStyle.Normal)).Text("One", 1, 1);

    private static Workbook One(Action<SheetWriter> row)
    {
        using var stream = new MemoryStream();
        using (var workbook = new WorkbookWriter(stream, new DocumentProperties("t", "p", null)))
        {
            workbook.Sheet(new SheetOptions("One", []), sheet =>
            {
                sheet.NextRow();
                row(sheet);
            });
            workbook.Finish();
        }

        return Workbook.Read(stream.ToArray());
    }
}
