using System.Globalization;

namespace Loadpath.Report.Tests.Excel;

/// <summary>
/// Works out the formulas of a workbook the way Excel does. It knows what the report uses and throws at anything else, so that a
/// new function cannot slip through unchecked.
/// </summary>
/// <remarks>
/// Order of operations as documented by Microsoft: minus sign, power (from the left), times and divided by, plus and minus,
/// comparisons. So =-2^2 is 4.
/// </remarks>
internal sealed class Calculator(Workbook workbook)
{
    private readonly Dictionary<(string Sheet, int Row, int Column), object?> _known = [];
    private readonly HashSet<(string Sheet, int Row, int Column)> _open = [];
    private readonly Dictionary<(string Sheet, int Row, int Column), object?> _changed = [];

    private Workbook Workbook { get; } = workbook;

    /// <summary>Types a value over a cell. Everything that depends on it is worked out again.</summary>
    public void Set(string sheet, string address, object? value)
    {
        (int row, int column) = Workbook.Position(address);
        _changed[(sheet.ToUpperInvariant(), row, column)] = value;
        _known.Clear();
    }

    /// <summary>The value of a cell: a double, a string, a bool, an <see cref="ExcelError"/>, or null if it is empty.</summary>
    public object? Value(string sheet, int row, int column)
    {
        var key = (sheet.ToUpperInvariant(), row, column);
        if (_changed.TryGetValue(key, out object? changed))
        {
            return changed;
        }

        if (_known.TryGetValue(key, out object? known))
        {
            return known;
        }

        Cell? cell = Workbook.Sheets[sheet].GetValueOrDefault((row, column));
        object? value = cell?.Value;
        if (cell?.Formula is string formula)
        {
            Assert.True(_open.Add(key), $"{sheet} row {row} column {column} depends on itself");
            value = Evaluate(formula, sheet) ?? 0.0;
            _open.Remove(key);
        }

        return _known[key] = value;
    }

    public object? Value(string sheet, string address)
    {
        (int row, int column) = Workbook.Position(address);
        return Value(sheet, row, column);
    }

    /// <param name="sheet">Where references without a sheet name point to.</param>
    public object? Evaluate(string formula, string sheet)
    {
        var parser = new Parser(this, formula, sheet);
        return parser.Whole();
    }

    private sealed record Area(string Sheet, int FromRow, int FromColumn, int ToRow, int ToColumn)
    {
        public int Count => (ToRow - FromRow + 1) * (ToColumn - FromColumn + 1);

        public IEnumerable<object?> Values(Calculator calculator)
        {
            for (int row = FromRow; row <= ToRow; row++)
            {
                for (int column = FromColumn; column <= ToColumn; column++)
                {
                    yield return calculator.Value(Sheet, row, column);
                }
            }
        }
    }

    /// <summary>Reads a formula from left to right and works it out on the way.</summary>
    private sealed class Parser(Calculator calculator, string text, string sheet)
    {
        private int _at;

        public object? Whole()
        {
            object? value = Single(Comparison());
            Assert.True(_at == text.Length, $"cannot read \"{text}\" from position {_at}");
            return value;
        }

        private object? Comparison()
        {
            object? left = Sum();
            while (Take("<=", ">=", "<>", "<", ">", "=") is string op)
            {
                left = Combine(left, Sum(), (a, b) =>
                {
                    int order = Compare(a, b);
                    return op switch
                    {
                        "<=" => order <= 0,
                        ">=" => order >= 0,
                        "<>" => order != 0,
                        "<" => order < 0,
                        ">" => order > 0,
                        _ => order == 0,
                    };
                });
            }

            return left;
        }

        private object? Sum()
        {
            object? left = Product();
            while (Take("+", "-") is string op)
            {
                left = Arithmetic(left, Product(), (a, b) => op == "+" ? a + b : a - b);
            }

            return left;
        }

        private object? Product()
        {
            object? left = Power();
            while (Take("*", "/") is string op)
            {
                left = Arithmetic(left, Power(), (a, b) => op == "*" ? a * b : b == 0 ? new ExcelError("#DIV/0!") : a / b);
            }

            return left;
        }

        private object? Power()
        {
            object? left = Signed();
            while (Take("^") is not null)
            {
                left = Arithmetic(left, Signed(), (a, b) => a == 0 && b == 0 ? new ExcelError("#NUM!") : Math.Pow(a, b));
            }

            return left;
        }

        private object? Signed()
        {
            if (Take("-") is not null)
            {
                return Arithmetic(0.0, Signed(), (_, b) => -b);
            }

            return Take("+") is not null ? Signed() : Primary();
        }

        private object? Primary()
        {
            if (Take("(") is not null)
            {
                object? inner = Comparison();
                Expect(")");
                return inner;
            }

            if (Take("\"") is not null)
            {
                return Quoted('"');
            }

            if (Take("'") is not null)
            {
                string name = Quoted('\'');
                Expect("!");
                return Reference(name);
            }

            Assert.True(_at < text.Length, $"\"{text}\" ends too early");
            if (char.IsAsciiDigit(text[_at]) || text[_at] == '.')
            {
                return Number();
            }

            int start = _at;
            while (_at < text.Length && char.IsAsciiLetterUpper(text[_at]))
            {
                _at++;
            }

            if (_at > start && _at < text.Length && text[_at] == '(')
            {
                string function = text[start.._at++];
                return Function(function);
            }

            _at = start;
            return Reference(sheet);
        }

        private string Quoted(char quote)
        {
            string content = "";
            while (true)
            {
                int end = text.IndexOf(quote, _at);
                Assert.True(end >= 0, $"a quote in \"{text}\" is not closed");
                content += text[_at..end];
                _at = end + 1;
                if (_at == text.Length || text[_at] != quote)
                {
                    return content;
                }

                content += quote;
                _at++;
            }
        }

        private double Number()
        {
            int start = _at;
            Digits();
            if (_at < text.Length && text[_at] == '.')
            {
                _at++;
                Digits();
            }

            if (_at < text.Length && text[_at] == 'E')
            {
                _at++;
                Assert.True(text[_at] is '+' or '-', $"Excel writes a sign after the E: {text}");
                _at++;
                Digits();
            }

            return double.Parse(text.AsSpan(start, _at - start), NumberStyles.Float, CultureInfo.InvariantCulture);

            void Digits()
            {
                while (_at < text.Length && char.IsAsciiDigit(text[_at]))
                {
                    _at++;
                }
            }
        }

        private Area Reference(string on)
        {
            Assert.True(calculator.Workbook.Sheets.ContainsKey(on), $"\"{text}\" names a sheet that does not exist");
            (int row, int column) = Corner();
            (int toRow, int toColumn) = Take(":") is null ? (row, column) : Corner();
            Assert.True(toRow >= row && toColumn >= column, $"a range in \"{text}\" is upside down");
            return new Area(on, row, column, toRow, toColumn);
        }

        private (int Row, int Column) Corner()
        {
            int start = _at;
            while (_at < text.Length && (char.IsAsciiLetterUpper(text[_at]) || char.IsAsciiDigit(text[_at]) || text[_at] == '$'))
            {
                _at++;
            }

            return Workbook.Position(text[start.._at].Replace("$", "", StringComparison.Ordinal));
        }

        private object? Function(string name)
        {
            var arguments = new List<object?>();
            if (Take(")") is null)
            {
                do
                {
                    arguments.Add(Comparison());
                }
                while (Take(",") is not null);
                Expect(")");
            }

            switch (name)
            {
                case "PI" when arguments.Count == 0:
                    return Math.PI;
                case "SQRT" when arguments.Count == 1:
                    return Arithmetic(arguments[0], 0.0, (a, _) => a < 0 ? new ExcelError("#NUM!") : Math.Sqrt(a));
                case "ABS" when arguments.Count == 1:
                    return Arithmetic(arguments[0], 0.0, (a, _) => Math.Abs(a));
                case "ROUND" when arguments.Count == 2:
                    return Arithmetic(arguments[0], arguments[1], (a, digits) => Math.Round(a, (int)digits, MidpointRounding.AwayFromZero));
                case "IF" when arguments.Count == 3:
                    object? condition = Single(arguments[0]);
                    return condition is ExcelError ? condition : Single(arguments[condition is bool and true ? 1 : condition is bool ? 2 : throw Unknown(name)]);
                case "AND":
                    object?[] parts = [.. arguments.Select(Single)];
                    return parts.FirstOrDefault(p => p is ExcelError) ?? parts.All(p => p is bool b ? b : throw Unknown(name));
                case "MIN" or "MAX" or "SUM":
                    return Total(name, arguments);
                case "SUMPRODUCT" when arguments is [Area a, Area b]:
                    Assert.Equal((a.ToRow - a.FromRow, a.ToColumn - a.FromColumn), (b.ToRow - b.FromRow, b.ToColumn - b.FromColumn));
                    return a.Values(calculator).Zip(b.Values(calculator), (x, y) => (x as double? ?? 0) * (y as double? ?? 0)).Sum();
                case "COUNTIF" when arguments is [Area area, string wanted]:
                    Assert.DoesNotContain(wanted, c => c is '*' or '?' or '~' or '<' or '>' or '=');
                    return (double)area.Values(calculator).Count(v => v is string s && s.Equals(wanted, StringComparison.OrdinalIgnoreCase));
                case "INDEX" when arguments is [Area area, _]:
                    return Single(arguments[1]) switch
                    {
                        double n when n >= 1 && n <= area.Count => area.Values(calculator).ElementAt((int)n - 1),
                        ExcelError error => error,
                        _ => new ExcelError("#REF!"),
                    };
                case "MATCH" when arguments is [_, Area area, 0.0]:
                    object? sought = Single(arguments[0]);
                    int found = area.Values(calculator).ToList().FindIndex(v => v is not null && v.GetType() == sought?.GetType() && Compare(v, sought) == 0);
                    return found < 0 ? new ExcelError("#N/A") : found + 1.0;
                default:
                    throw Unknown(name);
            }
        }

        private static NotSupportedException Unknown(string name) => new($"the function {name} used this way is not known here");

        /// <summary>These skip text and empty cells in ranges.</summary>
        private object? Total(string name, List<object?> arguments)
        {
            object?[] all = [.. arguments.SelectMany(a => a is Area area ? area.Values(calculator).Where(v => v is double or ExcelError) : [Number(a)])];
            if (all.FirstOrDefault(v => v is ExcelError) is ExcelError error)
            {
                return error;
            }

            double[] numbers = [.. all.Cast<double>()];
            return name switch
            {
                "SUM" => numbers.Sum(),
                "MIN" => numbers.DefaultIfEmpty(0).Min(),
                _ => numbers.DefaultIfEmpty(0).Max(),
            };
        }

        private object? Single(object? value)
        {
            if (value is Area area)
            {
                Assert.True(area.Count == 1, $"\"{text}\" uses a range where one cell is needed");
                return calculator.Value(area.Sheet, area.FromRow, area.FromColumn);
            }

            return value;
        }

        private object? Combine(object? left, object? right, Func<object?, object?, object?> how)
        {
            (object? a, object? b) = (Single(left), Single(right));
            return a is ExcelError ? a : b is ExcelError ? b : how(a, b);
        }

        private object? Arithmetic(object? left, object? right, Func<double, double, object> how) => Combine(left, right, (a, b) =>
            (Number(a), Number(b)) is (double x, double y)
                ? how(x, y) is double result && !double.IsFinite(result) ? new ExcelError("#NUM!") : how(x, y)
                : new ExcelError("#VALUE!"));

        private static object Number(object? value) => value switch
        {
            null => 0.0,
            double number => number,
            bool truth => truth ? 1.0 : 0.0,
            ExcelError error => error,
            _ => new ExcelError("#VALUE!"),
        };

        /// <summary>Numbers come before texts and texts before truth values. An empty cell is 0 or an empty text.</summary>
        private static int Compare(object? a, object? b)
        {
            a ??= b is string ? "" : 0.0;
            b ??= a is string ? "" : 0.0;
            return (a, b) switch
            {
                (double x, double y) => x.CompareTo(y),
                (string x, string y) => string.Compare(x, y, StringComparison.OrdinalIgnoreCase),
                (bool x, bool y) => x.CompareTo(y),
                _ => Kind(a).CompareTo(Kind(b)),
            };

            static int Kind(object value) => value is double ? 0 : value is string ? 1 : 2;
        }

        private string? Take(params ReadOnlySpan<string> options)
        {
            foreach (string option in options)
            {
                if (string.CompareOrdinal(text, _at, option, 0, option.Length) == 0)
                {
                    _at += option.Length;
                    return option;
                }
            }

            return null;
        }

        private void Expect(string token) => Assert.True(Take(token) is not null, $"\"{text}\" lacks {token} at position {_at}");
    }
}
