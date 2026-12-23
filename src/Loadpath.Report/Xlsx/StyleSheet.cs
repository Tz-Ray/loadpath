using System.Globalization;
using System.Xml;

namespace Loadpath.Report.Xlsx;

/// <summary>Collects the styles in use and numbers them, as the file format wants it.</summary>
internal sealed class StyleSheet
{
    private const string FontName = "Calibri";

    /// <summary>Lower numbers are reserved for the formats built into Excel.</summary>
    private const int FirstOwnFormat = 164;

    private readonly Numbered<CellStyle> _cells = new();
    private readonly Numbered<Highlight> _highlights = new();
    private readonly Numbered<string> _formats = new();
    private readonly Numbered<Font> _fonts = new();
    private readonly Numbered<string?> _fills = new();
    private readonly Numbered<string?> _lines = new();

    // The first of each kind is what cells without a style get.
    public StyleSheet() => Of(CellStyle.Normal);

    public int Of(CellStyle style)
    {
        if (style.Format != "General")
        {
            _formats.Of(style.Format);
        }

        _fonts.Of(FontOf(style));
        _fills.Of(style.Fill);
        _lines.Of(style.LineBelow);
        return _cells.Of(style);
    }

    public int Of(Highlight highlight) => _highlights.Of(highlight);

    public void Write(XmlWriter xml)
    {
        xml.WriteStartElement("styleSheet", Names.Main);
        if (_formats.All.Count > 0)
        {
            Start("numFmts", _formats.All.Count);
            foreach (string format in _formats.All)
            {
                Element(xml, "numFmt", ("numFmtId", Text(FirstOwnFormat + _formats.Of(format))), ("formatCode", format));
            }

            xml.WriteEndElement();
        }

        Start("fonts", _fonts.All.Count);
        foreach (Font font in _fonts.All)
        {
            xml.WriteStartElement("font");
            Flag("b", font.Bold);
            Flag("i", font.Italic);
            Flag("u", font.Underline);
            Element(xml, "sz", ("val", Text(font.Size)));
            Element(xml, "color", ("rgb", "FF" + font.Color));
            Element(xml, "name", ("val", FontName));
            Element(xml, "family", ("val", "2"));
            xml.WriteEndElement();
        }

        xml.WriteEndElement();

        // Excel takes the first two fills for "none" and "gray125" whatever the file says.
        Start("fills", _fills.All.Count + 1);
        Fill("none", null);
        Fill("gray125", null);
        foreach (string? fill in _fills.All.Skip(1))
        {
            Fill("solid", fill);
        }

        xml.WriteEndElement();

        Start("borders", _lines.All.Count);
        foreach (string? line in _lines.All)
        {
            xml.WriteStartElement("border");
            Element(xml, "left");
            Element(xml, "right");
            Element(xml, "top");
            xml.WriteStartElement("bottom");
            if (line is not null)
            {
                xml.WriteAttributeString("style", "thin");
                Element(xml, "color", ("rgb", "FF" + line));
            }

            xml.WriteEndElement();
            Element(xml, "diagonal");
            xml.WriteEndElement();
        }

        xml.WriteEndElement();

        Start("cellStyleXfs", 1);
        Element(xml, "xf", ("numFmtId", "0"), ("fontId", "0"), ("fillId", "0"), ("borderId", "0"));
        xml.WriteEndElement();

        Start("cellXfs", _cells.All.Count);
        foreach (CellStyle style in _cells.All)
        {
            Cell(style);
        }

        xml.WriteEndElement();

        Start("cellStyles", 1);
        Element(xml, "cellStyle", ("name", "Normal"), ("xfId", "0"), ("builtinId", "0"));
        xml.WriteEndElement();

        Start("dxfs", _highlights.All.Count);
        foreach (Highlight highlight in _highlights.All)
        {
            xml.WriteStartElement("dxf");
            xml.WriteStartElement("font");
            Flag("b", highlight.Bold);
            Element(xml, "color", ("rgb", "FF" + highlight.Color));
            xml.WriteEndElement();
            Fill("solid", highlight.Fill);
            xml.WriteEndElement();
        }

        xml.WriteEndElement();
        xml.WriteEndElement();

        void Start(string name, int count)
        {
            xml.WriteStartElement(name);
            xml.WriteAttributeString("count", Text(count));
        }

        void Flag(string name, bool on)
        {
            if (on)
            {
                Element(xml, name);
            }
        }

        void Fill(string pattern, string? color)
        {
            xml.WriteStartElement("fill");
            xml.WriteStartElement("patternFill");
            xml.WriteAttributeString("patternType", pattern);
            if (color is not null)
            {
                // Cells show the foreground of a solid pattern, conditional formats its background.
                Element(xml, "fgColor", ("rgb", "FF" + color));
                Element(xml, "bgColor", ("rgb", "FF" + color));
            }

            xml.WriteEndElement();
            xml.WriteEndElement();
        }

        void Cell(CellStyle style)
        {
            int fill = _fills.Of(style.Fill);
            xml.WriteStartElement("xf");
            xml.WriteAttributeString("numFmtId", Text(style.Format == "General" ? 0 : FirstOwnFormat + _formats.Of(style.Format)));
            xml.WriteAttributeString("fontId", Text(_fonts.Of(FontOf(style))));
            xml.WriteAttributeString("fillId", Text(fill == 0 ? 0 : fill + 1));
            xml.WriteAttributeString("borderId", Text(_lines.Of(style.LineBelow)));
            xml.WriteAttributeString("xfId", "0");
            if (style.KeepAsText)
            {
                xml.WriteAttributeString("quotePrefix", "1");
            }

            foreach (string part in new[] { "NumberFormat", "Font", "Fill", "Border", "Alignment" })
            {
                xml.WriteAttributeString("apply" + part, "1");
            }

            xml.WriteStartElement("alignment");
            if (style.Horizontal != Horizontal.General)
            {
                xml.WriteAttributeString("horizontal", style.Horizontal.ToString().ToLowerInvariant());
            }

            xml.WriteAttributeString("vertical", style.AtTop ? "top" : "bottom");
            if (style.Wrap)
            {
                xml.WriteAttributeString("wrapText", "1");
            }

            xml.WriteEndElement();
            xml.WriteEndElement();
        }
    }

    internal static void Element(XmlWriter xml, string name, params ReadOnlySpan<(string Name, string Value)> attributes)
    {
        xml.WriteStartElement(name);
        foreach ((string attribute, string value) in attributes)
        {
            xml.WriteAttributeString(attribute, value);
        }

        xml.WriteEndElement();
    }

    private static string Text(double number) => number.ToString(CultureInfo.InvariantCulture);

    private static Font FontOf(CellStyle style) => new(style.Bold, style.Italic, style.Underline, style.Size, style.Color);

    private sealed record Font(bool Bold, bool Italic, bool Underline, double Size, string Color);

    /// <summary>Gives equal things the same number, counting from 0.</summary>
    private sealed class Numbered<T>
    {
        private readonly Dictionary<ValueTuple<T>, int> _numbers = [];
        private readonly List<T> _all = [];

        public IReadOnlyList<T> All => _all;

        public int Of(T item)
        {
            if (!_numbers.TryGetValue(new(item), out int number))
            {
                _numbers.Add(new(item), number = _all.Count);
                _all.Add(item);
            }

            return number;
        }
    }
}
