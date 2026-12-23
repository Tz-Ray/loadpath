using Loadpath.Model;
using static Loadpath.Steel.Formulas;

namespace Loadpath.Steel.Tests;

/// <summary>The printed forms of a calculation have to say the same as the numbers.</summary>
public class CalculationTests
{
    private static IEnumerable<Check> Calculated(string shape)
    {
        (SteelMember member, Demand demand) = Samples.Loaded(Samples.Shapes[shape]);
        demand = Samples.Twisted(member, demand, 0.02);
        Demand pulled = new("pulled", [.. demand.Stations.Select(s => s with { Forces = s.Forces with { N = -s.Forces.N } })]);
        member = member with { EffectiveNetArea = 0.8 * member.Section.Area, DeflectionLimits = [new DeflectionLimit(300)] };
        foreach (DesignMethod method in Enum.GetValues<DesignMethod>())
        {
            foreach (Demand each in new[] { demand, pulled })
            {
                foreach (Check check in SteelChecks.Check(member, method, [each], [each]).Checks.Where(c => c.Ratio is not null))
                {
                    yield return check;
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(Samples.Names), MemberType = typeof(Samples))]
    public void Excel_formulas_give_the_same_values_from_the_given_numbers(string shape)
    {
        foreach (Check check in Calculated(shape))
        {
            var cells = new Dictionary<string, double>();
            var addresses = new Dictionary<Step, string>(ReferenceEqualityComparer.Instance);
            foreach (Step step in check.Steps)
            {
                string address = $"C{addresses.Count + 1}";
                double value = step.IsGiven ? step.Value : ExcelFormula.Evaluate(step.Formula.ToExcel(s => addresses[s]), name => cells[name]);
                Assert.Equal(step.Value, value, 1e-9 * Math.Abs(step.Value));
                addresses[step] = address;
                cells[address] = value;
            }

            Assert.Equal(check.Ratio!.Value, cells[$"C{check.Steps.Count}"], 1e-9);
        }
    }

    [Theory]
    [MemberData(nameof(Samples.Names), MemberType = typeof(Samples))]
    public void Every_symbol_means_one_thing_and_every_unit_is_right(string shape)
    {
        foreach (Check check in Calculated(shape))
        {
            Assert.Equal(check.Steps.Count, check.Steps.Select(s => s.Symbol).Distinct().Count());
            Assert.All(check.Steps, step =>
            {
                Assert.NotEqual("", step.Meaning);
                if (!step.IsGiven)
                {
                    Assert.True(Dimension.Of(step.Formula) == Dimension.Of(step.Unit), $"{step} is not in {step.Unit}");
                }
            });
        }
    }

    [Theory]
    [MemberData(nameof(Samples.Names), MemberType = typeof(Samples))]
    public void A_calculation_ends_with_its_ratio_and_cites_an_equation(string shape)
    {
        foreach (Check check in Calculated(shape))
        {
            Assert.Equal(check.Ratio, check.Steps[^1].Value);
            Assert.Equal(check.Demand!.Value / check.Capacity!.Value, check.Ratio!.Value, 1e-12);
            Assert.True(check.Name.StartsWith("Deflection", StringComparison.Ordinal) || check.Equation is not null, check.Name);
        }
    }

    [Fact]
    public void Brackets_are_written_where_they_are_needed_and_only_there()
    {
        Step a = Given("a", 7, Unit.None, "a"), b = Given("b", 2, Unit.None, "b"), c = Given("c", 3, Unit.None, "c");
        (Expr Formula, string Text, string Excel)[] cases =
        [
            (a - (b - c), "a - (b - c)", "a-(b-c)"),
            (a - b - c, "a - b - c", "a-b-c"),
            (a / (b * c), "a/(b·c)", "a/(b*c)"),
            (a / b * c, "a/b·c", "a/b*c"),
            ((a + b) * c, "(a + b)·c", "(a+b)*c"),
            (Pow(a, Pow(b, c)), "a^(b^c)", "a^(b^c)"),
            (Pow(Pow(a, b), c), "(a^b)^c", "(a^b)^c"),
            (Pow(-2, b), "(-2)^b", "(-2)^b"),
            (Sqrt(a / b), "sqrt(a/b)", "SQRT(a/b)"),
            (If(a <= b, Min(a, c), 2 * π), "if(a ≤ b, min(a, c), 2·π)", "IF(a<=b,MIN(a,c),2*PI())"),
        ];
        foreach ((Expr formula, string text, string excel) in cases)
        {
            Assert.Equal(text, formula.ToText());
            Assert.Equal(excel, formula.ToExcel(s => s.Symbol));
            Assert.Equal(formula.Value, ExcelFormula.Evaluate(excel, name => name switch { "a" => 7, "b" => 2, _ => 3 }), 1e-9);
        }
    }

    [Fact]
    public void A_step_prints_as_a_line_an_engineer_can_follow()
    {
        Step fy = Given("Fy", 345e6, Unit.Pascal, "yield strength"), z = Given("Zx", 1.655e-3, Unit.CubicMetre, "plastic modulus");
        Step mp = Let("Mp", (fy * z).By("F2-1"), Unit.NewtonMetre, "plastic moment");
        Assert.Equal("Fy = 345 MPa", fy.ToString());
        Assert.Equal("Mp = Fy·Zx = 345 MPa·1655 cm³ = 571 kN·m  [F2-1]", mp.ToString());
    }

    /// <summary>Powers of force and length in a quantity.</summary>
    private readonly record struct Dimension(double Force, double Length)
    {
        public static Dimension Of(Unit unit) => unit switch
        {
            Unit.Metre => new(0, 1),
            Unit.SquareMetre => new(0, 2),
            Unit.CubicMetre => new(0, 3),
            Unit.Metre4 => new(0, 4),
            Unit.Metre6 => new(0, 6),
            Unit.Newton => new(1, 0),
            Unit.NewtonMetre => new(1, 1),
            Unit.Pascal => new(1, -2),
            _ => default,
        };

        public static Dimension Of(Expr expr)
        {
            switch (expr)
            {
                case Step step:
                    return Of(step.Unit);
                case Cited cited:
                    return Of(cited.Formula);
                case Call { Function: Function.Sqrt } root:
                    return Of(root.Arguments[0]).Times(0.5);
                case Call call:
                    return Same([.. call.Arguments]);
                case Choice choice:
                    Same(choice.Condition.Left, choice.Condition.Right);
                    return Same(choice.Then, choice.Otherwise);
                case Binary { Operator: Operator.Add or Operator.Subtract } sum:
                    return Same(sum.Left, sum.Right);
                case Binary { Operator: Operator.Power } power:
                    Assert.Equal(default, Of(power.Right));
                    return Of(power.Left).Times(power.Right.Value);
                case Binary product:
                    Dimension left = Of(product.Left), right = Of(product.Right).Times(product.Operator == Operator.Divide ? -1 : 1);
                    return new(left.Force + right.Force, left.Length + right.Length);
                default:
                    return default;
            }
        }

        private Dimension Times(double factor) => new(Force * factor, Length * factor);

        private static Dimension Same(params Expr[] terms)
        {
            Dimension first = Of(terms[0]);
            Assert.All(terms, term => Assert.Equal(first, Of(term)));
            return first;
        }
    }
}
