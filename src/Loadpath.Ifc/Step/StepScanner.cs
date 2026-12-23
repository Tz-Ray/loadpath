using System.Globalization;
using System.Text;

namespace Loadpath.Ifc;

/// <summary>
/// Reads values from the bytes of a STEP file, going forward only and holding one block of the file at a time. Nothing here
/// throws on bad input: a method returns false and leaves the reason in <see cref="Problem"/>.
/// </summary>
internal sealed class StepScanner(Stream stream)
{
    private const int BlockSize = 1 << 16;
    private const int MaxDepth = 32;

    /// <summary>How far to look for "#12 =" to tell a new record from a reference.</summary>
    private const int LookAhead = 64;

    private readonly byte[] buffer = new byte[BlockSize];
    private readonly List<byte> token = [];
    private readonly List<StepValue> values = [];
    private readonly HashSet<string> names = [];
    private int position;
    private int end;
    private bool drained;

    public const int EndOfFile = -1;

    public int Line { get; private set; } = 1;

    public string Problem { get; private set; } = "";

    /// <summary>The next byte, or one a little further on, or <see cref="EndOfFile"/>.</summary>
    public int Peek(int ahead = 0)
    {
        if (position + ahead >= end)
        {
            Fill();
        }

        return position + ahead < end ? buffer[position + ahead] : EndOfFile;
    }

    public void Advance()
    {
        int next = Peek();
        if (next != EndOfFile)
        {
            position++;
            Line += next == '\n' ? 1 : 0;
        }
    }

    /// <summary>Skips white space and comments.</summary>
    public void SkipBlanks()
    {
        while (true)
        {
            int next = Peek();
            if (next == '/' && Peek(1) == '*')
            {
                SkipComment();
            }
            else if (next is EndOfFile or > ' ')
            {
                return;
            }
            else
            {
                Advance();
            }
        }
    }

    /// <summary>Skips a character if it is the next one after blanks.</summary>
    public bool TrySkip(char expected)
    {
        SkipBlanks();
        if (Peek() != expected)
        {
            return false;
        }

        Advance();
        return true;
    }

    /// <summary>Whether a record, <c>#12 =</c>, starts here or after some blanks.</summary>
    public bool AtRecord()
    {
        int at = 0;
        while (at < LookAhead && Peek(at) is >= 0 and <= ' ')
        {
            at++;
        }

        if (Peek(at) != '#')
        {
            return false;
        }

        int digits = ++at;
        while (at < LookAhead && IsDigit(Peek(at)))
        {
            at++;
        }

        if (at == digits)
        {
            return false;
        }

        while (at < LookAhead && Peek(at) is >= 0 and <= ' ')
        {
            at++;
        }

        return Peek(at) == '=';
    }

    /// <summary>A type name or section keyword in capitals, or an empty string.</summary>
    public string ReadName()
    {
        token.Clear();
        while (Peek() is var next && (char.IsAsciiLetterOrDigit((char)next) || next is '_' or '-' or '!') && next != EndOfFile)
        {
            token.Add((byte)char.ToUpperInvariant((char)next));
            Advance();
        }

        return Interned();
    }

    /// <summary>The digits after a <c>#</c>, which is the next byte.</summary>
    public bool TryReadId(out long id)
    {
        Advance();
        token.Clear();
        while (IsDigit(Peek()))
        {
            token.Add((byte)Peek());
            Advance();
        }

        return long.TryParse(Token, NumberStyles.None, CultureInfo.InvariantCulture, out id)
            || Fail("a # without a usable number");
    }

    /// <summary>The attributes of a record: a list in brackets.</summary>
    public bool TryReadList(out StepValue[] items, int depth = 0)
    {
        items = [];
        if (depth > MaxDepth)
        {
            return Fail("lists nested too deeply");
        }

        if (!TrySkip('('))
        {
            return Fail("an opening bracket is missing");
        }

        if (TrySkip(')'))
        {
            return true;
        }

        int first = values.Count;
        do
        {
            if (!TryReadValue(depth, out StepValue value))
            {
                values.RemoveRange(first, values.Count - first);
                return false;
            }

            values.Add(value);
        }
        while (TrySkip(','));

        items = values.GetRange(first, values.Count - first).ToArray();
        values.RemoveRange(first, values.Count - first);
        return TrySkip(')')
            || Fail(Peek() == EndOfFile ? "the file ends inside a record" : "a comma or closing bracket is missing");
    }

    /// <summary>
    /// After a bad record, moves to where the next one probably starts: past a semicolon that ends a statement, or to
    /// something that can only be the start of a record.
    /// </summary>
    public void Recover()
    {
        while (Peek() != EndOfFile && !(Peek() == '#' && AtRecord()))
        {
            bool endsStatement = Peek() == ';';
            Advance();
            if (endsStatement)
            {
                SkipBlanks();
                if (Peek() is '#' or 'E' or EndOfFile)
                {
                    return;
                }
            }
        }
    }

    private ReadOnlySpan<byte> Token => System.Runtime.InteropServices.CollectionsMarshal.AsSpan(token);

    private bool TryReadValue(int depth, out StepValue value)
    {
        value = default;
        SkipBlanks();
        int next = Peek();
        switch (next)
        {
            case '$':
                Advance();
                return true;
            case '*':
                Advance();
                value = StepValue.Derived;
                return true;
            case '#':
                return TryReadReference(out value);
            case '\'':
                return TryReadText(out value);
            case '"':
                return TryReadBinary(out value);
            case '.':
                return TryReadEnumeration(out value);
            case '(':
                bool complete = TryReadList(out StepValue[] items, depth + 1);
                value = StepValue.OfList(items);
                return complete;
            case '+' or '-' or (>= '0' and <= '9'):
                return TryReadNumber(out value);
            case EndOfFile:
                return Fail("the file ends inside a record");
        }

        return char.IsAsciiLetter((char)next) ? TryReadTyped(depth, out value) : Fail($"unexpected character {Show(next)}");
    }

    private bool TryReadReference(out StepValue value)
    {
        value = default;
        if (AtRecord())
        {
            return Fail("the record is not closed");
        }

        if (!TryReadId(out long id))
        {
            return false;
        }

        value = StepValue.OfReference(id);
        return true;
    }

    private bool TryReadTyped(int depth, out StepValue value)
    {
        value = default;
        string type = ReadName();
        if (!TryReadList(out StepValue[] items, depth + 1))
        {
            return false;
        }

        if (items.Length != 1)
        {
            return Fail($"{type} should hold one value");
        }

        value = StepValue.OfTyped(type, items[0]);
        return true;
    }

    private bool TryReadText(out StepValue value)
    {
        value = default;
        token.Clear();
        Advance();
        while (true)
        {
            int next = Peek();
            if (next == EndOfFile || (next == '\n' && AtRecord()))
            {
                return Fail("a text is not closed");
            }

            Advance();
            if (next == '\'')
            {
                if (Peek() != '\'')
                {
                    break;
                }

                Advance();
            }

            token.Add((byte)next);
        }

        value = StepValue.OfText(token.Count == 0 ? "" : StepText.Decode(Token));
        return true;
    }

    private bool TryReadBinary(out StepValue value)
    {
        value = default;
        token.Clear();
        Advance();
        while (Peek() is var next && next != EndOfFile && char.IsAsciiHexDigit((char)next))
        {
            token.Add((byte)next);
            Advance();
        }

        if (Peek() != '"')
        {
            return Fail("a binary value is not closed");
        }

        Advance();
        value = StepValue.OfBinary(Encoding.ASCII.GetString(Token));
        return true;
    }

    private bool TryReadEnumeration(out StepValue value)
    {
        value = default;
        Advance();
        string name = ReadName();
        if (name.Length == 0 || Peek() != '.')
        {
            return Fail("an enumeration value is not closed");
        }

        Advance();
        value = StepValue.OfEnumeration(name);
        return true;
    }

    private bool TryReadNumber(out StepValue value)
    {
        value = default;
        token.Clear();
        while (Peek() is '+' or '-' or '.' or 'E' or 'e' or (>= '0' and <= '9'))
        {
            token.Add((byte)Peek());
            Advance();
        }

        if (long.TryParse(Token, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long integer))
        {
            value = StepValue.Of(integer);
            return true;
        }

        if (double.TryParse(Token, NumberStyles.Float, CultureInfo.InvariantCulture, out double real) && double.IsFinite(real))
        {
            value = StepValue.Of(real);
            return true;
        }

        return Fail("a number cannot be read");
    }

    private string Interned()
    {
        string name = Encoding.ASCII.GetString(Token);
        if (names.TryGetValue(name, out string? known))
        {
            return known;
        }

        names.Add(name);
        return name;
    }

    private void SkipComment()
    {
        Advance();
        Advance();
        while (Peek() != EndOfFile && !(Peek() == '*' && Peek(1) == '/'))
        {
            Advance();
        }

        Advance();
        Advance();
    }

    /// <summary>Sets the problem for a fault that the caller found.</summary>
    public bool Reject(string problem) => Fail(problem);

    private bool Fail(string problem)
    {
        Problem = problem;
        return false;
    }

    /// <summary>Moves what is left to the front of the buffer and reads on.</summary>
    private void Fill()
    {
        if (drained)
        {
            return;
        }

        int left = Math.Max(end - position, 0);
        buffer.AsSpan(position, left).CopyTo(buffer);
        position = 0;
        end = left;
        int read = stream.Read(buffer, end, buffer.Length - end);
        drained = read == 0;
        end += read;
        if (!drained && end <= LookAhead)
        {
            Fill();
        }
    }

    private static bool IsDigit(int value) => value is >= '0' and <= '9';

    private static string Show(int value) => value is > ' ' and <= '~' ? $"'{(char)value}'" : $"0x{value:X2}";
}
