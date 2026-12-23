using System.Globalization;

namespace Loadpath.Steel.Tests;

/// <summary>Works out a formula the way Excel does, for the small part of its language that calculations use.</summary>
internal sealed class ExcelFormula
{
    private readonly string _text;
    private readonly Func<string, double> _cell;
    private int _at;

    private ExcelFormula(string text, Func<string, double> cell) => (_text, _cell) = (text, cell);

    public static double Evaluate(string text, Func<string, double> cell)
    {
        var formula = new ExcelFormula(text, cell);
        double value = formula.Comparison();
        Assert.True(formula._at == text.Length, $"cannot read '{text[formula._at..]}' in {text}");
        return value;
    }

    private double Comparison()
    {
        double left = Sum();
        foreach (string sign in new[] { "<=", ">=", "<", ">" })
        {
            if (Take(sign))
            {
                double right = Sum();
                return sign switch { "<=" => left <= right, ">=" => left >= right, "<" => left < right, _ => left > right } ? 1 : 0;
            }
        }

        return left;
    }

    private double Sum()
    {
        double value = Product();
        while (true)
        {
            if (Take("+"))
            {
                value += Product();
            }
            else if (Take("-"))
            {
                value -= Product();
            }
            else
            {
                return value;
            }
        }
    }

    private double Product()
    {
        double value = Power();
        while (true)
        {
            if (Take("*"))
            {
                value *= Power();
            }
            else if (Take("/"))
            {
                value /= Power();
            }
            else
            {
                return value;
            }
        }
    }

    /// <summary>In Excel powers are taken from left to right, and a minus sign binds more tightly than they do.</summary>
    private double Power()
    {
        double value = Signed();
        while (Take("^"))
        {
            value = Math.Pow(value, Signed());
        }

        return value;
    }

    private double Signed() => Take("-") ? -Signed() : Atom();

    private double Atom()
    {
        if (Take("("))
        {
            double value = Comparison();
            Expect(")");
            return value;
        }

        int start = _at;
        if (char.IsAsciiDigit(_text[_at]))
        {
            while (_at < _text.Length && (char.IsAsciiDigit(_text[_at]) || _text[_at] is '.' or 'E'
                || (_text[_at] is '-' or '+' && _text[_at - 1] == 'E')))
            {
                _at++;
            }

            return double.Parse(_text[start.._at], CultureInfo.InvariantCulture);
        }

        while (_at < _text.Length && char.IsAsciiLetterOrDigit(_text[_at]))
        {
            _at++;
        }

        string name = _text[start.._at];
        return Take("(") ? Function(name) : _cell(name);
    }

    private double Function(string name)
    {
        var arguments = new List<double>();
        while (!Take(")"))
        {
            arguments.Add(Comparison());
            Take(",");
        }

        return name switch
        {
            "PI" => Math.PI,
            "SQRT" => Math.Sqrt(Assert.Single(arguments)),
            "MIN" => arguments.Min(),
            "MAX" => arguments.Max(),
            "IF" when arguments.Count == 3 => arguments[0] != 0 ? arguments[1] : arguments[2],
            _ => throw new FormatException($"{name} with {arguments.Count} arguments"),
        };
    }

    private bool Take(string token)
    {
        bool here = string.CompareOrdinal(_text, _at, token, 0, token.Length) == 0;
        _at += here ? token.Length : 0;
        return here;
    }

    private void Expect(string token) => Assert.True(Take(token), $"no '{token}' at {_at} in {_text}");
}
