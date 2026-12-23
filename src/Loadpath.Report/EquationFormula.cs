using Loadpath.Steel;

namespace Loadpath.Report;

/// <summary>
/// Writes an Excel formula for the number of the equation that applies. Where a rule has several cases, a changed input can move
/// a member from one to another, and a fixed number next to the new value would then be wrong.
/// </summary>
/// <param name="value">Address of the cell with the value of a step.</param>
/// <param name="equation">Address of the cell with the equation number of a step.</param>
internal sealed class EquationFormula(Func<Step, string> value, Func<Step, string> equation)
{
    /// <summary>A text in quotes if the number is always the same, otherwise a formula; null if no equation is named.</summary>
    public string? Of(Expr expr)
    {
        switch (expr)
        {
            case Step step:
                string? own = Of(step.Formula);
                return own is null || IsFixed(own) ? own : equation(step);
            case Cited cited:
                return $"\"{cited.Equation.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
            case Choice choice:
                string? then = Of(choice.Then);
                string? otherwise = Of(choice.Otherwise);
                return then == otherwise ? then : $"IF({Condition(choice.Condition)},{then ?? "\"\""},{otherwise ?? "\"\""})";
            case Call { Function: Function.Min or Function.Max } call:
                return OfExtreme(call);
            default:
                return null;
        }
    }

    public static bool IsFixed(string formula) =>
        formula[0] == '"' && formula.IndexOf('"', 1) == formula.Length - 1;

    /// <summary>The equation of the first argument that is the least or the greatest.</summary>
    private string? OfExtreme(Call call)
    {
        string?[] equations = [.. call.Arguments.Select(Of)];
        if (equations.All(e => e == equations[0]))
        {
            return equations[0];
        }

        string whole = call.ToExcel(value);
        string formula = equations[^1] ?? "\"\"";
        for (int i = equations.Length - 2; i >= 0; i--)
        {
            formula = $"IF({call.Arguments[i].ToExcel(value)}={whole},{equations[i] ?? "\"\""},{formula})";
        }

        return formula;
    }

    private string Condition(Condition condition) => condition.Left.ToExcel(value) + condition.Comparison switch
    {
        Comparison.Less => "<",
        Comparison.LessOrEqual => "<=",
        Comparison.Greater => ">",
        _ => ">=",
    } + condition.Right.ToExcel(value);
}
