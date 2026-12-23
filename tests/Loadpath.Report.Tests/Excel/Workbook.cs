using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Loadpath.Report.Tests.Excel;

/// <summary>An error value such as #DIV/0!.</summary>
internal sealed record ExcelError(string Code);

/// <param name="Formula">Without the equals sign, or null.</param>
/// <param name="Value">What is stored: a double, a string, an <see cref="ExcelError"/>, or null for an empty cell.</param>
/// <param name="Style">Index into the cell formats.</param>
internal sealed record Cell(string? Formula, object? Value, int Style);

/// <summary>
/// A workbook read back from its file, written without a look at the code that wrote it. It takes the file as strictly as Excel
/// does where that is known, and fails otherwise.
/// </summary>
internal sealed partial class Workbook
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Package = "http://schemas.openxmlformats.org/package/2006/relationships";

    private Workbook(Dictionary<string, XDocument> parts) => Parts = parts;

    /// <summary>All parts of the file by their path in the archive.</summary>
    public IReadOnlyDictionary<string, XDocument> Parts { get; }

    /// <summary>Path of the part of each sheet, in the order of the tabs.</summary>
    public List<(string Name, string Part)> SheetParts { get; } = [];

    public Dictionary<string, SortedDictionary<(int Row, int Column), Cell>> Sheets { get; } = new(StringComparer.OrdinalIgnoreCase);

    public static Workbook Read(byte[] file)
    {
        var parts = new Dictionary<string, XDocument>();
        using (var zip = new ZipArchive(new MemoryStream(file), ZipArchiveMode.Read))
        {
            foreach (ZipArchiveEntry entry in zip.Entries)
            {
                using Stream stream = entry.Open();
                parts.Add(entry.FullName, XDocument.Load(stream, LoadOptions.PreserveWhitespace));
            }
        }

        var workbook = new Workbook(parts);
        string[] strings = [.. parts["xl/sharedStrings.xml"].Root!.Elements(Main + "si").Select(si => Decode(si.Element(Main + "t")!.Value))];
        Dictionary<string, string> targets = parts["xl/_rels/workbook.xml.rels"].Root!.Elements(Package + "Relationship")
            .ToDictionary(r => r.Attribute("Id")!.Value, r => r.Attribute("Target")!.Value);
        foreach (XElement sheet in parts["xl/workbook.xml"].Root!.Element(Main + "sheets")!.Elements())
        {
            string name = sheet.Attribute("name")!.Value;
            string part = "xl/" + targets[sheet.Attribute(Relationships + "id")!.Value];
            workbook.SheetParts.Add((name, part));
            workbook.Sheets.Add(name, Cells(parts[part], strings));
        }

        return workbook;
    }

    public Cell? At(string sheet, string address) => Sheets[sheet].GetValueOrDefault(Position(address));

    /// <summary>The text of a cell, or an empty one.</summary>
    public string Text(string sheet, int row, int column) => Sheets[sheet].GetValueOrDefault((row, column))?.Value switch
    {
        null => "",
        double number => number.ToString(CultureInfo.InvariantCulture),
        object other => other.ToString()!,
    };

    public static (int Row, int Column) Position(string address)
    {
        Match match = CellAddress().Match(address);
        Assert.True(match.Success, $"{address} is no cell address");
        int column = match.Groups[1].Value.Aggregate(0, (sum, letter) => 26 * sum + letter - 'A' + 1);
        int row = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        Assert.InRange(row, 1, 1_048_576);
        Assert.InRange(column, 1, 16_384);
        return (row, column);
    }

    private static SortedDictionary<(int Row, int Column), Cell> Cells(XDocument sheet, string[] strings)
    {
        var cells = new SortedDictionary<(int Row, int Column), Cell>();
        int lastRow = 0;
        foreach (XElement row in sheet.Root!.Element(Main + "sheetData")!.Elements(Main + "row"))
        {
            int number = int.Parse(row.Attribute("r")!.Value, CultureInfo.InvariantCulture);
            Assert.True(number > lastRow, $"row {number} comes after row {lastRow}");
            lastRow = number;
            int lastColumn = 0;
            foreach (XElement c in row.Elements(Main + "c"))
            {
                (int Row, int Column) at = Position(c.Attribute("r")!.Value);
                Assert.Equal(number, at.Row);
                Assert.True(at.Column > lastColumn, $"cell {c.Attribute("r")!.Value} is out of order");
                lastColumn = at.Column;
                string? formula = c.Element(Main + "f")?.Value;
                string? value = c.Element(Main + "v")?.Value;
                object? read = (c.Attribute("t")?.Value, value) switch
                {
                    (_, null) => null,
                    (null, _) => double.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture),
                    ("s", _) => strings[int.Parse(value, CultureInfo.InvariantCulture)],
                    ("str", _) => Decode(value),
                    ("e", _) => new ExcelError(value),
                    (string type, _) => throw new NotSupportedException($"cell type {type}"),
                };
                cells.Add(at, new Cell(formula, read, int.Parse(c.Attribute("s")?.Value ?? "0", CultureInfo.InvariantCulture)));
            }
        }

        return cells;
    }

    private static string Decode(string stored) =>
        EncodedCharacter().Replace(stored, m => ((char)int.Parse(m.Groups[1].ValueSpan, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToString());

    [GeneratedRegex("^([A-Z]{1,3})([1-9][0-9]*)$")]
    private static partial Regex CellAddress();

    [GeneratedRegex("_x([0-9A-Fa-f]{4})_")]
    private static partial Regex EncodedCharacter();
}
