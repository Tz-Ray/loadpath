using System.Globalization;
using System.Xml;

namespace Loadpath.Report.Xlsx;

/// <summary>The texts of the whole workbook. Cells refer to them by number, so that repeated text is stored once.</summary>
internal sealed class SharedStrings
{
    private readonly Dictionary<string, int> _numbers = new(StringComparer.Ordinal);
    private readonly List<string> _all = [];
    private long _uses;

    /// <param name="clean">See <see cref="CellText.Clean"/>.</param>
    public int Of(string clean)
    {
        _uses++;
        if (!_numbers.TryGetValue(clean, out int number))
        {
            _numbers.Add(clean, number = _all.Count);
            _all.Add(clean);
        }

        return number;
    }

    public void Write(XmlWriter xml)
    {
        xml.WriteStartElement("sst", Names.Main);
        xml.WriteAttributeString("count", _uses.ToString(CultureInfo.InvariantCulture));
        xml.WriteAttributeString("uniqueCount", _all.Count.ToString(CultureInfo.InvariantCulture));
        foreach (string text in _all)
        {
            xml.WriteStartElement("si");
            xml.WriteStartElement("t");
            xml.WriteAttributeString("xml", "space", null, "preserve");
            xml.WriteString(CellText.Encode(text));
            xml.WriteEndElement();
            xml.WriteEndElement();
        }

        xml.WriteEndElement();
    }
}
