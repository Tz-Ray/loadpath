using System.Globalization;
using System.Xml;
using static Loadpath.Report.Xlsx.StyleSheet;

namespace Loadpath.Report.Xlsx;

internal enum Test
{
    Equal,
    GreaterThan,
}

/// <summary>
/// Writes one sheet from top to bottom, straight to the file. Only what the format puts after the cells is kept in memory.
/// </summary>
/// <remarks>The order in which <see cref="Start"/> and <see cref="End"/> write is that of the schema; Excel insists on it.</remarks>
internal sealed class SheetWriter(XmlWriter xml, SheetOptions options, StyleSheet styles, SharedStrings strings)
{
    /// <summary>Excel repairs files with more links on a sheet than this, by deleting links.</summary>
    public const int MaxLinks = 65_530;

    /// <summary>The most page breaks Excel accepts on a sheet.</summary>
    public const int MaxBreaks = 1_026;

    /// <summary>The longest formula Excel accepts.</summary>
    public const int MaxFormula = 8_192;

    private readonly List<(string Cell, string Target)> _links = [];
    private readonly List<string> _merged = [];
    private readonly List<int> _breaks = [];
    private readonly List<(string Range, Action<int> Write)> _rules = [];
    private int _column;

    /// <summary>The row being written; 0 before the first.</summary>
    public int Row { get; private set; }

    /// <summary>The range with filter buttons on its first row, or null.</summary>
    public string? Filter { get; set; }

    /// <summary>Starts a row, leaving those in between empty.</summary>
    /// <param name="height">In points; null leaves it to the program that opens the file.</param>
    public void GoTo(int row, double? height = null)
    {
        if (row <= Row || row > Address.MaxRows)
        {
            throw new InvalidOperationException($"row {row} cannot follow row {Row}");
        }

        if (Row > 0)
        {
            xml.WriteEndElement();
        }

        (Row, _column) = (row, 0);
        xml.WriteStartElement("row");
        xml.WriteAttributeString("r", Text(row));
        if (height is double points)
        {
            xml.WriteAttributeString("ht", Text(points));
            xml.WriteAttributeString("customHeight", "1");
        }
    }

    public void NextRow(double? height = null) => GoTo(Row + 1, height);

    /// <summary>A cell with text. Whatever the text says, it is never a formula.</summary>
    public void Write(int column, string text, CellStyle style)
    {
        string clean = CellText.Clean(text);
        Start(column, CellText.LooksLikeFormula(clean) ? style with { KeepAsText = true } : style, clean.Length > 0 ? "s" : null);
        if (clean.Length > 0)
        {
            xml.WriteElementString("v", Text(strings.Of(clean)));
        }

        xml.WriteEndElement();
    }

    /// <summary>A cell with a number. The file format has no infinite numbers, so those become an error value.</summary>
    public void Write(int column, double value, CellStyle style)
    {
        Start(column, style, double.IsFinite(value) ? null : "e");
        Value(value);
        xml.WriteEndElement();
    }

    /// <summary>A cell with a formula.</summary>
    /// <param name="formula">Without the leading equals sign.</param>
    /// <param name="value">What it comes to, for programs that show the file without calculating.</param>
    public void Formula(int column, string formula, double value, CellStyle style)
    {
        Start(column, style, double.IsFinite(value) ? null : "e", formula);
        Value(value);
        xml.WriteEndElement();
    }

    /// <inheritdoc cref="Formula(int, string, double, CellStyle)"/>
    public void Formula(int column, string formula, string value, CellStyle style)
    {
        Start(column, style, "str", formula);
        xml.WriteElementString("v", CellText.Encode(CellText.Clean(value)));
        xml.WriteEndElement();
    }

    /// <summary>Makes a cell of this row a link to a place in the workbook.</summary>
    public void Link(int column, string target)
    {
        if (_links.Count < MaxLinks)
        {
            _links.Add((Address.Cell(column, Row), target));
        }
    }

    /// <summary>Joins cells of this row into one.</summary>
    public void Merge(int from, int to) => _merged.Add(Address.Range(from, Row, to, Row));

    /// <summary>Starts a new page with this row when printing.</summary>
    public void BreakPage()
    {
        if (Row > 1 && _breaks.Count < MaxBreaks)
        {
            _breaks.Add(Row - 1);
        }
    }

    /// <summary>Changes the look of cells for as long as they compare with a value as told.</summary>
    /// <param name="operand">A number, or a text in quotes, as in a formula.</param>
    public void Mark(string range, Test test, string operand, Highlight highlight)
    {
        int look = styles.Of(highlight);
        _rules.Add((range, priority =>
        {
            xml.WriteStartElement("cfRule");
            xml.WriteAttributeString("type", "cellIs");
            xml.WriteAttributeString("dxfId", Text(look));
            xml.WriteAttributeString("priority", Text(priority));
            xml.WriteAttributeString("operator", test == Test.Equal ? "equal" : "greaterThan");
            xml.WriteElementString("formula", operand);
            xml.WriteEndElement();
        }
        ));
    }

    /// <summary>Draws a bar in each cell, as long as its number between 0 and <paramref name="full"/>.</summary>
    public void Bars(string range, double full, string color) => _rules.Add((range, priority =>
    {
        xml.WriteStartElement("cfRule");
        xml.WriteAttributeString("type", "dataBar");
        xml.WriteAttributeString("priority", Text(priority));
        xml.WriteStartElement("dataBar");
        xml.WriteAttributeString("minLength", "0");
        xml.WriteAttributeString("maxLength", "100");
        Element(xml, "cfvo", ("type", "num"), ("val", "0"));
        Element(xml, "cfvo", ("type", "num"), ("val", Text(full)));
        Element(xml, "color", ("rgb", "FF" + color));
        xml.WriteEndElement();
        xml.WriteEndElement();
    }
    ));

    /// <param name="first">Whether this is the sheet shown when the file is opened.</param>
    internal void Start(bool first)
    {
        xml.WriteStartElement("worksheet", Names.Main);
        xml.WriteStartElement("sheetPr");
        Element(xml, "pageSetUpPr", ("fitToPage", "1"));
        xml.WriteEndElement();

        xml.WriteStartElement("sheetViews");
        xml.WriteStartElement("sheetView");
        if (!options.GridLines)
        {
            xml.WriteAttributeString("showGridLines", "0");
        }

        if (first)
        {
            xml.WriteAttributeString("tabSelected", "1");
        }

        xml.WriteAttributeString("workbookViewId", "0");
        Freeze(options.FrozenColumns, options.FrozenRows);
        xml.WriteEndElement();
        xml.WriteEndElement();

        Element(xml, "sheetFormatPr", ("defaultRowHeight", "15"));
        if (options.Widths.Count > 0)
        {
            xml.WriteStartElement("cols");
            for (int i = 0; i < options.Widths.Count; i++)
            {
                Element(xml, "col", ("min", Text(i + 1)), ("max", Text(i + 1)), ("width", Text(options.Widths[i])), ("customWidth", "1"));
            }

            xml.WriteEndElement();
        }

        xml.WriteStartElement("sheetData");
    }

    internal void End()
    {
        if (Row > 0)
        {
            xml.WriteEndElement();
        }

        xml.WriteEndElement();
        if (Filter is not null)
        {
            Element(xml, "autoFilter", ("ref", Filter));
        }

        if (_merged.Count > 0)
        {
            xml.WriteStartElement("mergeCells");
            xml.WriteAttributeString("count", Text(_merged.Count));
            foreach (string range in _merged)
            {
                Element(xml, "mergeCell", ("ref", range));
            }

            xml.WriteEndElement();
        }

        for (int i = 0; i < _rules.Count; i++)
        {
            xml.WriteStartElement("conditionalFormatting");
            xml.WriteAttributeString("sqref", _rules[i].Range);
            _rules[i].Write(i + 1);
            xml.WriteEndElement();
        }

        if (_links.Count > 0)
        {
            xml.WriteStartElement("hyperlinks");
            foreach ((string cell, string target) in _links)
            {
                Element(xml, "hyperlink", ("ref", cell), ("location", target));
            }

            xml.WriteEndElement();
        }

        Element(xml, "pageMargins", ("left", "0.5"), ("right", "0.5"), ("top", "0.6"), ("bottom", "0.7"), ("header", "0.3"), ("footer", "0.3"));
        Element(xml, "pageSetup", ("paperSize", options.Paper == PaperSize.Letter ? "1" : "9"), ("fitToHeight", "0"), ("orientation", "landscape"));
        xml.WriteStartElement("headerFooter");
        xml.WriteElementString("oddFooter", $"&L{Footer(options.Footer)}&RPage &P of &N");
        xml.WriteEndElement();
        if (_breaks.Count > 0)
        {
            xml.WriteStartElement("rowBreaks");
            xml.WriteAttributeString("count", Text(_breaks.Count));
            xml.WriteAttributeString("manualBreakCount", Text(_breaks.Count));
            foreach (int row in _breaks)
            {
                Element(xml, "brk", ("id", Text(row)), ("max", Text(Address.MaxColumns - 1)), ("man", "1"));
            }

            xml.WriteEndElement();
        }

        // Names such as "12" are meant as text, and neighbouring lines of a calculation are meant to differ.
        xml.WriteStartElement("ignoredErrors");
        Element(xml, "ignoredError", ("sqref", Address.Range(1, 1, Address.MaxColumns, Address.MaxRows)), ("numberStoredAsText", "1"), ("formula", "1"));
        xml.WriteEndElement();
        xml.WriteEndElement();
    }

    /// <summary>The format allows 255 characters in all, and uses the ampersand for its own codes.</summary>
    private static string Footer(string text)
    {
        string clean = CellText.Clean(text).ReplaceLineEndings(" ");
        return (clean.Length > 100 ? CellText.Clean(clean[..99]) + "…" : clean).Replace("&", "&&", StringComparison.Ordinal);
    }

    private void Freeze(int columns, int rows)
    {
        if (columns == 0 && rows == 0)
        {
            return;
        }

        string pane = (columns, rows) switch
        {
            (0, _) => "bottomLeft",
            (_, 0) => "topRight",
            _ => "bottomRight",
        };
        string corner = Address.Cell(columns + 1, rows + 1);
        xml.WriteStartElement("pane");
        if (columns > 0)
        {
            xml.WriteAttributeString("xSplit", Text(columns));
        }

        if (rows > 0)
        {
            xml.WriteAttributeString("ySplit", Text(rows));
        }

        xml.WriteAttributeString("topLeftCell", corner);
        xml.WriteAttributeString("activePane", pane);
        xml.WriteAttributeString("state", "frozen");
        xml.WriteEndElement();
        Element(xml, "selection", ("pane", pane), ("activeCell", corner), ("sqref", corner));
    }

    private void Start(int column, CellStyle style, string? type, string? formula = null)
    {
        if (Row == 0 || column <= _column)
        {
            throw new InvalidOperationException($"column {column} cannot follow column {_column} of row {Row}");
        }

        if (formula?.Length > MaxFormula)
        {
            throw new ArgumentException($"a formula of {formula.Length} characters is too long for Excel", nameof(formula));
        }

        string address = Address.Cell(column, Row);
        _column = column;
        xml.WriteStartElement("c");
        xml.WriteAttributeString("r", address);
        xml.WriteAttributeString("s", Text(styles.Of(style)));
        if (type is not null)
        {
            xml.WriteAttributeString("t", type);
        }

        if (formula is not null)
        {
            xml.WriteElementString("f", formula);
        }
    }

    private void Value(double value) => xml.WriteElementString("v", double.IsNaN(value) ? "#NUM!" : double.IsInfinity(value) ? "#DIV/0!" : Text(value));

    private static string Text(double number) => (number == 0 ? 0 : number).ToString("R", CultureInfo.InvariantCulture);
}
