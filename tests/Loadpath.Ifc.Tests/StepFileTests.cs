using System.Text;
using Loadpath.Model;

namespace Loadpath.Ifc.Tests;

public class StepFileTests
{
    private static StepFile Read(string text, Encoding? encoding = null) =>
        StepFile.Read(new MemoryStream((encoding ?? Encoding.Latin1).GetBytes(text)));

    private static StepFile ReadData(string data) =>
        Read($"ISO-10303-21;\nHEADER;\nFILE_SCHEMA(('IFC4'));\nENDSEC;\nDATA;\n{data}\nENDSEC;\nEND-ISO-10303-21;\n");

    private static string Decoded(string raw) => ReadData($"#1=T('{raw}');").Records[1][0].Text!;

    [Fact]
    public void Every_kind_of_value_is_read()
    {
        StepFile file = ReadData(
            "#7= IFCTHING ( $, *, -12, +3., 1.5E-3, 'text', .T., .AREA., \"0FF\", #8, (1,(2.,'x')), IFCLABEL('typed'), () ) ;");

        StepRecord record = file.Records[7];
        Assert.Equal(("IFCTHING", 13), (record.Type, record.Attributes.Count));
        Assert.Equal(StepKind.Null, record[0].Kind);
        Assert.Equal(StepKind.Derived, record[1].Kind);
        Assert.Equal((-12, -12.0), (record[2].Whole, record[2].Number));
        Assert.Equal((null, 3.0), (record[3].Whole, record[3].Number));
        Assert.Equal(0.0015, record[4].Number);
        Assert.Equal("text", record[5].Text);
        Assert.True(record[6].Logical);
        Assert.Equal("AREA", record[7].Enumeration);
        Assert.Equal("0FF", record[8].Binary);
        Assert.Equal(8, record[9].Reference);
        Assert.Equal("x", record[10].Items[1].Items[1].Text);
        Assert.Equal(("IFCLABEL", "typed"), (record[11].TypeName, record[11].Text));
        Assert.Empty(record[12].Items);
        Assert.Equal(StepKind.Null, record[99].Kind);
        Assert.Empty(file.Findings);
        Assert.Equal("IFC4", file.Schema);
        Assert.Equal(["FILE_SCHEMA"], file.Header.Select(r => r.Type));
    }

    [Fact]
    public void A_complex_instance_keeps_its_parts()
    {
        StepRecord record = ReadData("#1=(LENGTH_UNIT()NAMED_UNIT(*)SI_UNIT(.MILLI.,.METRE.));").Records[1];

        Assert.Equal("", record.Type);
        Assert.Equal(["LENGTH_UNIT", "NAMED_UNIT", "SI_UNIT"], record.Parts.Select(p => p.Type));
        Assert.Equal("METRE", record.Parts[2][1].Enumeration);
    }

    [Theory]
    [InlineData("it''s", "it's")]
    [InlineData(@"a\\b", @"a\b")]
    [InlineData(@"\X\E9t\X\E9", "été")]
    [InlineData(@"\X2\00E900E8\X0\!", "éè!")]
    [InlineData(@"\X4\0001F3D7\X0\", "\U0001F3D7")]
    [InlineData(@"\X2\D83CDFD7\X0\", "\U0001F3D7")]
    [InlineData(@"\S\i", "é")]
    [InlineData(@"\PE\\S\4", "Д")]
    [InlineData(@"C:\Temp", @"C:\Temp")]
    [InlineData(@"\X2\00E9", "é")]
    [InlineData(@"\X2\D83C\X0\", "\uFFFD")]
    [InlineData(@"\X4\FFFFFFFF\X0\", "\uFFFD")]
    [InlineData(@"\X\", @"\X\")]
    [InlineData("a;b/*c*/#1=", "a;b/*c*/#1=")]
    public void Text_is_decoded(string raw, string expected) => Assert.Equal(expected, Decoded(raw));

    [Fact]
    public void Raw_characters_are_read_as_utf_8_or_latin_1()
    {
        const string Text = "ISO-10303-21;DATA;#1=T('Träger');ENDSEC;END-ISO-10303-21;";

        Assert.Equal("Träger", Read(Text, Encoding.Latin1).Records[1][0].Text);
        Assert.Equal("Träger", Read("\uFEFF" + Text, Encoding.UTF8).Records[1][0].Text);
    }

    [Fact]
    public void Comments_line_ends_and_folded_records_do_not_matter()
    {
        StepFile file = ReadData("/* #9=X(); */\r\n#1\r\n=\r\nA(/* here; too */1,\r\n2)\r\n;#2=B('fol\r\nded');");

        Assert.Equal([1, 2], file.Records.Keys);
        Assert.Equal(2, file.Records[1][1].Number);
        Assert.Equal("folded", file.Records[2][0].Text);
        Assert.Empty(file.Findings);
    }

    [Theory]
    [InlineData("#2=B(1,,2);")]
    [InlineData("#2=B(1;")]
    [InlineData("#2=B('open);")]
    [InlineData("#2=B(1")]
    [InlineData("#2=B(#);")]
    [InlineData("#2=B(1.2.3);")]
    [InlineData("#2=B(1.#QNAN);")]
    [InlineData("#2=B(1E999);")]
    [InlineData("#2=B(.OPEN);")]
    [InlineData("#2=B(\"0F);")]
    [InlineData("#2 B(1);")]
    [InlineData("#99999999999999999999=B(1);")]
    [InlineData("#2=B(IFCLABEL());")]
    [InlineData("?!%&")]
    [InlineData("#2=(A(1)B;")]
    public void A_broken_record_is_reported_with_its_line_and_the_rest_is_read(string broken)
    {
        StepFile file = ReadData($"#1=A(1);\n{broken}\n#3=C(3);\n#4=D(4);");

        Assert.Equal([1, 3, 4], file.Records.Keys);
        Finding finding = Assert.Single(file.Findings);
        Assert.Equal((Severity.Error, "broken-record"), (finding.Severity, finding.Code));
        Assert.StartsWith("line 7: ", finding.Message);
    }

    [Fact]
    public void Many_broken_records_are_counted_but_not_all_listed()
    {
        StepFile file = ReadData(string.Concat(Enumerable.Range(1, 500).Select(i => $"#{i}=A(;\n")));

        Assert.Equal(101, file.Findings.Count);
        Assert.Contains("500 records", file.Findings[^1].Message);
    }

    [Fact]
    public void A_number_used_twice_keeps_the_first_record()
    {
        StepFile file = ReadData("#1=A(1);\n#1=B(2);");

        Assert.Equal("A", file.Records[1].Type);
        Assert.Equal("repeated-record", Assert.Single(file.Findings).Code);
    }

    [Theory]
    [InlineData("ISO-10303-21;DATA;#1=A(1);")]
    [InlineData("ISO-10303-21;DATA;#1=A(1);/* never closed")]
    public void A_file_that_stops_early_is_reported(string text)
    {
        StepFile file = Read(text);

        Assert.Single(file.Records);
        Assert.Equal("truncated-file", Assert.Single(file.Findings).Code);
    }

    [Theory]
    [InlineData("PK\u0003\u0004", "zip")]
    [InlineData("<?xml version='1.0'?>", "XML")]
    [InlineData("hello", "STEP")]
    public void Another_kind_of_file_is_refused(string text, string hint)
    {
        Finding finding = Assert.Single(Read(text).Findings);

        Assert.Equal("not-a-step-file", finding.Code);
        Assert.Contains(hint, finding.Message);
    }

    [Fact]
    public void Sections_of_newer_files_are_skipped()
    {
        StepFile file = Read("""
            ISO-10303-21;
            HEADER;FILE_SCHEMA(('IFC4X3_ADD2'));ENDSEC;
            ANCHOR;<a>=#1;ENDSEC;
            REFERENCE;#5=<other.ifc#x>;ENDSEC;
            DATA('first',('IFC4X3_ADD2'));#1=A(1);ENDSEC;
            DATA('second',('IFC4X3_ADD2'));#2=A(2);ENDSEC;
            END-ISO-10303-21;
            SIGNATURE;MIIB+/=;ENDSEC;
            """);

        Assert.Equal([1, 2], file.Records.Keys);
        Assert.Empty(file.Findings);
    }

    [Fact]
    public void The_result_does_not_depend_on_how_the_stream_delivers_its_bytes()
    {
        byte[] bytes = File.ReadAllBytes(Ifc.PathOf("portal.ifc"));

        StepFile whole = StepFile.Read(new MemoryStream(bytes));
        StepFile drops = StepFile.Read(new Dripping(bytes));

        Assert.Empty(whole.Findings);
        Assert.Empty(drops.Findings);
        static IEnumerable<(long, int, string)> Outline(StepFile file) => file.Records.Values.Select(r => (r.Id, r.Line, r.Type));
        Assert.Equal(Outline(whole), Outline(drops));
    }

    /// <summary>A stream that hands out one byte at a time, as a slow connection may.</summary>
    private sealed class Dripping(byte[] bytes) : MemoryStream(bytes)
    {
        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(count, 1));
    }
}
