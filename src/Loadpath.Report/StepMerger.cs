using System.Globalization;
using Loadpath.Steel;

namespace Loadpath.Report;

/// <summary>
/// Finds steps that say the same thing though they are different objects, because two checks each worked them out. They become
/// one line of the report, so that a number can be changed in one place and counts everywhere.
/// </summary>
internal sealed class StepMerger
{
    private readonly Dictionary<Step, Step> _first = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(string Symbol, string Meaning, Unit Unit, string? Equation, string Formula), Step> _known = [];
    private readonly Dictionary<Step, int> _numbers = new(ReferenceEqualityComparer.Instance);

    /// <summary>The first step seen that says the same as this one.</summary>
    public Step Of(Step step)
    {
        if (!_first.TryGetValue(step, out Step? first))
        {
            string formula = step.Formula.ToExcel(term => "#" + _numbers[Of(term)].ToString(CultureInfo.InvariantCulture));
            var key = (step.Symbol, step.Meaning, step.Unit, step.Equation, formula);
            if (!_known.TryGetValue(key, out first))
            {
                _known.Add(key, first = step);
                _numbers.Add(step, _numbers.Count);
            }

            _first.Add(step, first);
        }

        return first;
    }

    /// <summary>The steps a formula uses directly, each once, in the order in which it names them.</summary>
    public IReadOnlyList<Step> Terms(Expr formula)
    {
        var found = new List<Step>();
        Visit(formula);
        return found;

        void Visit(Expr expr)
        {
            switch (expr)
            {
                case Step step:
                    if (!found.Contains(Of(step), ReferenceEqualityComparer.Instance))
                    {
                        found.Add(Of(step));
                    }

                    break;
                case Binary binary:
                    Visit(binary.Left);
                    Visit(binary.Right);
                    break;
                case Call call:
                    foreach (Expr argument in call.Arguments)
                    {
                        Visit(argument);
                    }

                    break;
                case Choice choice:
                    Visit(choice.Condition.Left);
                    Visit(choice.Condition.Right);
                    Visit(choice.Then);
                    Visit(choice.Otherwise);
                    break;
                case Cited cited:
                    Visit(cited.Formula);
                    break;
            }
        }
    }
}
