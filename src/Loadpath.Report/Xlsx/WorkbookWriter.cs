using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using static Loadpath.Report.Xlsx.StyleSheet;

namespace Loadpath.Report.Xlsx;

/// <param name="Program">Named as the author, since no person is.</param>
/// <param name="Created">Left out if null.</param>
internal sealed record DocumentProperties(string Title, string Program, DateTimeOffset? Created);

/// <summary>Writes an Excel workbook sheet by sheet. The same content always gives the same bytes.</summary>
/// <remarks>A file on which <see cref="Finish"/> was not called has no list of sheets and cannot be opened.</remarks>
internal sealed class WorkbookWriter : IDisposable
{
    private static readonly XmlWriterSettings Settings = new()
    {
        Encoding = new UTF8Encoding(false),
        CloseOutput = true,

        // Line feeds in texts have to arrive as they are.
        NewLineHandling = NewLineHandling.None,
    };

    private readonly ZipArchive _zip;
    private readonly StyleSheet _styles = new();
    private readonly SharedStrings _strings = new();
    private readonly List<string> _sheets = [];
    private readonly List<(string Name, int Sheet, string Refers, bool Hidden)> _names = [];

    /// <param name="stream">Left open at the end.</param>
    public WorkbookWriter(Stream stream, DocumentProperties properties)
    {
        _zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);
        Part("_rels/.rels", xml => Relationships(xml,
        [
            (Names.Relationships + "/officeDocument", "xl/workbook.xml"),
            ("http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties", "docProps/core.xml"),
            (Names.Relationships + "/extended-properties", "docProps/app.xml"),
        ]));
        Part("docProps/core.xml", xml => Core(xml, properties));
        Part("docProps/app.xml", xml =>
        {
            xml.WriteStartElement("Properties", Names.ExtendedProperties);
            xml.WriteElementString("Application", CellText.Clean(properties.Program));
            xml.WriteEndElement();
        });
    }

    /// <summary>Adds a sheet after the ones already there.</summary>
    public void Sheet(SheetOptions options, Action<SheetWriter> write)
    {
        SheetOptions.Check(options.Name, _sheets);
        int index = _sheets.Count;
        _sheets.Add(options.Name);
        Part($"xl/worksheets/sheet{_sheets.Count}.xml", xml =>
        {
            var sheet = new SheetWriter(xml, options, _styles, _strings);
            sheet.Start(first: index == 0);
            write(sheet);
            sheet.End();
            if (sheet.Filter is string filter)
            {
                string[] corners = filter.Split(':');
                _names.Add(("_xlnm._FilterDatabase", index, Address.On(options.Name, Fixed(corners[0]) + ":" + Fixed(corners[^1])), true));
            }
        });
        if (options.FrozenRows > 0)
        {
            string row = options.FrozenRows.ToString(CultureInfo.InvariantCulture);
            _names.Add(("_xlnm.Print_Titles", index, Address.On(options.Name, $"${row}:${row}"), false));
        }
    }

    public void Finish()
    {
        if (_sheets.Count == 0)
        {
            throw new InvalidOperationException("a workbook needs at least one sheet");
        }

        Part("xl/styles.xml", _styles.Write);
        Part("xl/sharedStrings.xml", _strings.Write);
        Part("xl/_rels/workbook.xml.rels", xml => Relationships(xml,
        [
            .. _sheets.Select((_, i) => (Names.Relationships + "/worksheet", $"worksheets/sheet{i + 1}.xml")),
            (Names.Relationships + "/styles", "styles.xml"),
            (Names.Relationships + "/sharedStrings", "sharedStrings.xml"),
        ]));
        Part("xl/workbook.xml", Workbook);
        Part("[Content_Types].xml", ContentTypes);
    }

    public void Dispose() => _zip.Dispose();

    private static string Fixed(string cell)
    {
        int digits = cell.AsSpan().IndexOfAnyInRange('0', '9');
        return $"${cell[..digits]}${cell[digits..]}";
    }

    private static void Relationships(XmlWriter xml, IEnumerable<(string Type, string Target)> all)
    {
        xml.WriteStartElement("Relationships", Names.PackageRelationships);
        int number = 0;
        foreach ((string type, string target) in all)
        {
            Element(xml, "Relationship", ("Id", $"rId{++number}"), ("Type", type), ("Target", target));
        }

        xml.WriteEndElement();
    }

    private static void Core(XmlWriter xml, DocumentProperties properties)
    {
        xml.WriteStartElement("cp", "coreProperties", Names.CoreProperties);
        xml.WriteAttributeString("xmlns", "dc", null, Names.DublinCore);
        xml.WriteAttributeString("xmlns", "dcterms", null, Names.DublinCoreTerms);
        xml.WriteAttributeString("xmlns", "xsi", null, Names.SchemaInstance);
        xml.WriteElementString("title", Names.DublinCore, CellText.Clean(properties.Title));
        xml.WriteElementString("creator", Names.DublinCore, CellText.Clean(properties.Program));
        if (properties.Created is DateTimeOffset created)
        {
            xml.WriteStartElement("created", Names.DublinCoreTerms);
            xml.WriteAttributeString("type", Names.SchemaInstance, "dcterms:W3CDTF");
            xml.WriteString(created.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
            xml.WriteEndElement();
        }

        xml.WriteEndElement();
    }

    private void Workbook(XmlWriter xml)
    {
        xml.WriteStartElement("workbook", Names.Main);
        xml.WriteAttributeString("xmlns", "r", null, Names.Relationships);
        xml.WriteStartElement("bookViews");
        Element(xml, "workbookView");
        xml.WriteEndElement();
        xml.WriteStartElement("sheets");
        for (int i = 0; i < _sheets.Count; i++)
        {
            string number = (i + 1).ToString(CultureInfo.InvariantCulture);
            xml.WriteStartElement("sheet");
            xml.WriteAttributeString("name", _sheets[i]);
            xml.WriteAttributeString("sheetId", number);
            xml.WriteAttributeString("id", Names.Relationships, $"rId{number}");
            xml.WriteEndElement();
        }

        xml.WriteEndElement();
        if (_names.Count > 0)
        {
            xml.WriteStartElement("definedNames");
            foreach ((string name, int sheet, string refers, bool hidden) in _names)
            {
                xml.WriteStartElement("definedName");
                xml.WriteAttributeString("name", name);
                xml.WriteAttributeString("localSheetId", sheet.ToString(CultureInfo.InvariantCulture));
                if (hidden)
                {
                    xml.WriteAttributeString("hidden", "1");
                }

                xml.WriteString(refers);
                xml.WriteEndElement();
            }

            xml.WriteEndElement();
        }

        // The values stored with the formulas are ours; Excel is asked to work them out again itself.
        Element(xml, "calcPr", ("calcId", "191029"), ("fullCalcOnLoad", "1"));
        xml.WriteEndElement();
    }

    private void ContentTypes(XmlWriter xml)
    {
        xml.WriteStartElement("Types", Names.ContentTypes);
        Element(xml, "Default", ("Extension", "rels"), ("ContentType", "application/vnd.openxmlformats-package.relationships+xml"));
        Element(xml, "Default", ("Extension", "xml"), ("ContentType", "application/xml"));
        Override("/xl/workbook.xml", Names.SpreadsheetPart + "sheet.main+xml");
        for (int i = 1; i <= _sheets.Count; i++)
        {
            Override($"/xl/worksheets/sheet{i}.xml", Names.SpreadsheetPart + "worksheet+xml");
        }

        Override("/xl/styles.xml", Names.SpreadsheetPart + "styles+xml");
        Override("/xl/sharedStrings.xml", Names.SpreadsheetPart + "sharedStrings+xml");
        Override("/docProps/core.xml", "application/vnd.openxmlformats-package.core-properties+xml");
        Override("/docProps/app.xml", "application/vnd.openxmlformats-officedocument.extended-properties+xml");
        xml.WriteEndElement();

        void Override(string part, string type) => Element(xml, "Override", ("PartName", part), ("ContentType", type));
    }

    private void Part(string name, Action<XmlWriter> write)
    {
        ZipArchiveEntry entry = _zip.CreateEntry(name, CompressionLevel.Optimal);

        // The earliest date the archive format knows, so that nothing depends on when the file is written.
        entry.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
        using var xml = XmlWriter.Create(entry.Open(), Settings);
        xml.WriteStartDocument(standalone: true);
        write(xml);
        xml.WriteEndDocument();
    }
}
