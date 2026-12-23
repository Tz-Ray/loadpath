using System.Globalization;

namespace Loadpath.Steel;

/// <summary>Writes a formula tree out, for people or for Excel.</summary>
internal sealed class Notation(bool excel, Func<Step, string> name)
{
    public string Write(Expr expr) => expr switch
    {
        Step step => name(step),
        Cited cited => Write(cited.Formula),
        Pi => excel ? "PI()" : "π",
        Number number => Constant(number.Value),
        Binary binary => Write(binary),
        Call call => $"{(excel ? call.Function.ToString().ToUpperInvariant() : call.Function.ToString().ToLowerInvariant())}"
            + $"({string.Join(Separator, call.Arguments.Select(Write))})",
        Choice choice => $"{(excel ? "IF" : "if")}({Write(choice.Condition)}{Separator}{Write(choice.Then)}{Separator}"
            + $"{Write(choice.Otherwise)})",
        _ => throw new NotSupportedException($"no notation for {expr.GetType().Name}"),
    };

    private string Separator => excel ? "," : ", ";

    private static string Constant(double value)
    {
        string text = value.ToString("R", CultureInfo.InvariantCulture);
        return value < 0 ? $"({text})" : text;
    }

    private string Write(Condition condition) => Write(condition.Left) + condition.Comparison switch
    {
        Comparison.Less => excel ? "<" : " < ",
        Comparison.LessOrEqual => excel ? "<=" : " ≤ ",
        Comparison.Greater => excel ? ">" : " > ",
        _ => excel ? ">=" : " ≥ ",
    } + Write(condition.Right);

    private string Write(Binary binary)
    {
        int rank = Rank(binary);
        bool power = binary.Operator == Operator.Power;
        bool ordered = power || binary.Operator is Operator.Subtract or Operator.Divide;
        string left = Bracketed(binary.Left, Rank(binary.Left) < rank || (power && Rank(binary.Left) == rank));
        string right = Bracketed(binary.Right, Rank(binary.Right) < rank || (ordered && Rank(binary.Right) == rank));
        return left + binary.Operator switch
        {
            Operator.Add => excel ? "+" : " + ",
            Operator.Subtract => excel ? "-" : " - ",
            Operator.Multiply => excel ? "*" : "·",
            Operator.Divide => "/",
            _ => "^",
        } + right;
    }

    private string Bracketed(Expr expr, bool brackets) => brackets ? $"({Write(expr)})" : Write(expr);

    /// <summary>How tightly the outermost operation binds.</summary>
    private int Rank(Expr expr) => expr switch
    {
        Cited cited => Rank(cited.Formula),
        Binary { Operator: Operator.Add or Operator.Subtract } => 1,
        Binary { Operator: Operator.Multiply or Operator.Divide } => 2,
        Binary => 3,

        // "345 MPa ^ 2" would read as if only the unit were squared.
        Step step when name(step).Contains(' ', StringComparison.Ordinal) => 3,
        _ => 4,
    };
}
