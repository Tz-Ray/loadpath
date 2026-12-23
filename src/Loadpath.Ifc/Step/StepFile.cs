using Loadpath.Model;

namespace Loadpath.Ifc;

/// <summary>
/// The records of a STEP physical file (ISO 10303-21), the text format of IFC. Nothing is interpreted: every type of record is
/// kept as it stands. A record that cannot be read is left out with a finding, and reading goes on after it.
/// </summary>
public sealed class StepFile
{
    /// <summary>A file with more bad records than this gets one more finding with their number.</summary>
    private const int MaxReported = 100;

    private readonly Dictionary<long, StepRecord> records = [];
    private readonly List<StepRecord> header = [];
    private readonly List<Finding> findings = [];
    private int broken;
    private int repeated;

    private StepFile()
    {
    }

    /// <summary>The records of the header section.</summary>
    public IReadOnlyList<StepRecord> Header => header;

    /// <summary>The records of all data sections by number.</summary>
    public IReadOnlyDictionary<long, StepRecord> Records => records;

    /// <summary>What was wrong with the file, with line numbers.</summary>
    public IReadOnlyList<Finding> Findings => findings;

    /// <summary>Name of the schema the file follows, such as IFC4; empty if it does not say.</summary>
    public string Schema =>
        header.FirstOrDefault(r => r.Type == "FILE_SCHEMA")?[0].Items is [var first, ..]
            ? first.Text?.Trim().ToUpperInvariant() ?? ""
            : "";

    /// <summary>Reads a file to its end. Only the stream itself can throw.</summary>
    public static StepFile Read(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var file = new StepFile();
        file.ReadAll(new StepScanner(stream));
        return file;
    }

    private void ReadAll(StepScanner scanner)
    {
        if (scanner.Peek() == 0xEF && scanner.Peek(1) == 0xBB && scanner.Peek(2) == 0xBF)
        {
            scanner.Advance();
            scanner.Advance();
            scanner.Advance();
        }

        bool started = false;
        bool ended = false;
        while (!ended)
        {
            scanner.SkipBlanks();
            int line = scanner.Line;
            int next = scanner.Peek();
            if (next == StepScanner.EndOfFile)
            {
                break;
            }

            bool read;
            if (next == '#')
            {
                read = TryReadRecord(scanner, line);
            }
            else
            {
                string name = scanner.ReadName();
                if (!started && name is not ("ISO-10303-21" or "HEADER" or "DATA"))
                {
                    findings.Add(new Finding(Severity.Error, "not-a-step-file", "", Unlike(next)));
                    return;
                }

                started = true;
                ended = name == "END-ISO-10303-21";
                read = ended || TryReadStatement(scanner, name, line);
            }

            if (!read)
            {
                Report(ref broken, Severity.Error, "broken-record", line, $"{scanner.Problem}; the record is left out");
                scanner.Recover();
            }
        }

        Summarise(broken, "broken-record", Severity.Error, "records could not be read");
        Summarise(repeated, "repeated-record", Severity.Warning, "record numbers are used twice");
        if (!ended)
        {
            string message = $"line {scanner.Line}: the file ends without its closing line, so part of it may be missing";
            findings.Add(new Finding(Severity.Error, "truncated-file", "", message));
        }
    }

    private bool TryReadRecord(StepScanner scanner, int line)
    {
        if (!scanner.TryReadId(out long id))
        {
            return false;
        }

        if (!scanner.TrySkip('='))
        {
            return Unclosed(scanner);
        }

        scanner.SkipBlanks();
        StepRecord record;
        if (scanner.Peek() == '(')
        {
            if (!TryReadParts(scanner, id, line, out List<StepRecord> parts))
            {
                return false;
            }

            record = new StepRecord(id, line, "", []) { Parts = parts };
        }
        else
        {
            string type = scanner.ReadName();
            if (!scanner.TryReadList(out StepValue[] attributes))
            {
                return false;
            }

            record = new StepRecord(id, line, type, attributes);
        }

        if (!scanner.TrySkip(';') && !scanner.AtRecord())
        {
            return Unclosed(scanner);
        }

        if (!records.TryAdd(id, record))
        {
            Report(ref repeated, Severity.Warning, "repeated-record", line, $"#{id} was used before; the first one is kept");
        }

        return true;
    }

    /// <summary>The parts of a complex instance: records without numbers, one after the other in brackets.</summary>
    private static bool TryReadParts(StepScanner scanner, long id, int line, out List<StepRecord> parts)
    {
        parts = [];
        scanner.Advance();
        while (!scanner.TrySkip(')'))
        {
            string type = scanner.ReadName();
            if (!scanner.TryReadList(out StepValue[] attributes))
            {
                return false;
            }

            parts.Add(new StepRecord(id, line, type, attributes));
        }

        return true;
    }

    /// <summary>A header record, or the start or end of a section.</summary>
    private bool TryReadStatement(StepScanner scanner, string name, int line)
    {
        if (name is "ANCHOR" or "REFERENCE" or "SIGNATURE")
        {
            SkipSection(scanner);
            return scanner.TrySkip(';') || Unclosed(scanner);
        }

        if (name.Length == 0)
        {
            return Unclosed(scanner);
        }

        scanner.SkipBlanks();
        if (scanner.Peek() == '(')
        {
            if (!scanner.TryReadList(out StepValue[] attributes))
            {
                return false;
            }

            header.Add(new StepRecord(0, line, name, attributes));
        }

        return scanner.TrySkip(';') || Unclosed(scanner);
    }

    /// <summary>The optional sections of newer files hold links and signatures, in a syntax of their own.</summary>
    private static void SkipSection(StepScanner scanner)
    {
        while (scanner.Peek() != StepScanner.EndOfFile)
        {
            if (scanner.ReadName() == "ENDSEC")
            {
                return;
            }

            scanner.Advance();
        }
    }

    private static bool Unclosed(StepScanner scanner) => scanner.Reject("this is not a complete record");

    private void Report(ref int count, Severity severity, string code, int line, string message)
    {
        if (++count <= MaxReported)
        {
            findings.Add(new Finding(severity, code, "", $"line {line}: {message}"));
        }
    }

    private void Summarise(int count, string code, Severity severity, string what)
    {
        if (count > MaxReported)
        {
            findings.Add(new Finding(severity, code, "", $"{count} {what}; only the first {MaxReported} are listed"));
        }
    }

    private static string Unlike(int first) => first switch
    {
        'P' => "this looks like a zip archive; unpack it first",
        '<' => "this looks like XML, and only the STEP text format of IFC can be read",
        _ => "the file does not start with ISO-10303-21, so it is not a STEP file",
    };
}
