namespace Loadpath.Steel;

public enum Operator
{
    Add,
    Subtract,
    Multiply,
    Divide,
    Power,
}

public enum Function
{
    Sqrt,
    Min,
    Max,
}

public enum Comparison
{
    Less,
    LessOrEqual,
    Greater,
    GreaterOrEqual,
}

/// <summary>
/// A formula as a tree. Building it evaluates it, so the number and every printed form of the formula come from one place.
/// </summary>
public abstract class Expr
{
    private protected Expr(double value) => Value = value;

    public double Value { get; }

    /// <summary>
    /// Number of the equation that gave the value, if the formula names one. Where a formula has several cases this is the
    /// equation of the case that applied.
    /// </summary>
    public virtual string? Equation => null;

    /// <summary>The formula in ordinary notation, each quantity by its symbol or by the name given for it.</summary>
    public string ToText(Func<Step, string>? name = null) => new Notation(false, name ?? (step => step.Symbol)).Write(this);

    /// <summary>The formula as Excel understands it, without the leading equals sign.</summary>
    /// <param name="cell">Address of the cell that holds each quantity.</param>
    public string ToExcel(Func<Step, string> cell) => new Notation(true, cell).Write(this);

    public static implicit operator Expr(double value) => new Number(value);

    public static Expr operator +(Expr a, Expr b) => new Binary(Operator.Add, a, b);

    public static Expr operator -(Expr a, Expr b) => new Binary(Operator.Subtract, a, b);

    public static Expr operator *(Expr a, Expr b) => new Binary(Operator.Multiply, a, b);

    public static Expr operator /(Expr a, Expr b) => new Binary(Operator.Divide, a, b);

    public static Condition operator <(Expr a, Expr b) => new(Comparison.Less, a, b);

    public static Condition operator >(Expr a, Expr b) => new(Comparison.Greater, a, b);

    public static Condition operator <=(Expr a, Expr b) => new(Comparison.LessOrEqual, a, b);

    public static Condition operator >=(Expr a, Expr b) => new(Comparison.GreaterOrEqual, a, b);
}

public sealed class Number : Expr
{
    internal Number(double value) : base(value)
    {
    }
}

/// <summary>The circle constant.</summary>
public sealed class Pi : Expr
{
    internal Pi() : base(Math.PI)
    {
    }
}

public sealed class Binary : Expr
{
    internal Binary(Operator op, Expr left, Expr right) : base(op switch
    {
        Operator.Add => left.Value + right.Value,
        Operator.Subtract => left.Value - right.Value,
        Operator.Multiply => left.Value * right.Value,
        Operator.Divide => left.Value / right.Value,
        _ => Math.Pow(left.Value, right.Value),
    }) => (Operator, Left, Right) = (op, left, right);

    public Operator Operator { get; }

    public Expr Left { get; }

    public Expr Right { get; }
}

public sealed class Call : Expr
{
    internal Call(Function function, params Expr[] arguments) : base(function switch
    {
        Function.Sqrt => Math.Sqrt(arguments[0].Value),
        Function.Min => arguments.Min(a => a.Value),
        _ => arguments.Max(a => a.Value),
    }) => (Function, Arguments) = (function, arguments);

    public Function Function { get; }

    public IReadOnlyList<Expr> Arguments { get; }

    /// <inheritdoc/>
    public override string? Equation => Function == Function.Sqrt ? null : Arguments.FirstOrDefault(a => a.Value == Value)?.Equation;
}

/// <summary>A comparison of two values.</summary>
public sealed class Condition
{
    internal Condition(Comparison comparison, Expr left, Expr right) => (Comparison, Left, Right) = (comparison, left, right);

    public Comparison Comparison { get; }

    public Expr Left { get; }

    public Expr Right { get; }

    public bool Holds => Comparison switch
    {
        Comparison.Less => Left.Value < Right.Value,
        Comparison.LessOrEqual => Left.Value <= Right.Value,
        Comparison.Greater => Left.Value > Right.Value,
        _ => Left.Value >= Right.Value,
    };
}

/// <summary>One value if a condition holds, another if not.</summary>
public sealed class Choice : Expr
{
    internal Choice(Condition condition, Expr then, Expr otherwise) : base((condition.Holds ? then : otherwise).Value)
        => (Condition, Then, Otherwise) = (condition, then, otherwise);

    public Condition Condition { get; }

    public Expr Then { get; }

    public Expr Otherwise { get; }

    /// <inheritdoc/>
    public override string? Equation => (Condition.Holds ? Then : Otherwise).Equation;
}

/// <summary>A formula marked with the number of the equation it comes from.</summary>
public sealed class Cited : Expr
{
    internal Cited(Expr formula, string equation) : base(formula.Value) => (Formula, Equation) = (formula, equation);

    public Expr Formula { get; }

    /// <inheritdoc/>
    public override string Equation { get; }
}

/// <summary>
/// One line of a calculation: a quantity with a symbol, and the formula or the given number it comes from. Further formulas
/// refer to it by using it as a term.
/// </summary>
public sealed class Step : Expr
{
    internal Step(string symbol, string meaning, Unit unit, Expr formula) : base(formula.Value)
        => (Symbol, Meaning, Unit, Formula) = (symbol, meaning, unit, formula);

    public string Symbol { get; }

    /// <summary>What the symbol stands for, in words.</summary>
    public string Meaning { get; }

    /// <summary>Unit of <see cref="Expr.Value"/>, always SI.</summary>
    public Unit Unit { get; }

    public Expr Formula { get; }

    /// <summary>Whether this is a number put into the calculation and not worked out in it.</summary>
    public bool IsGiven => Formula is Number or Cited { Formula: Number };

    /// <inheritdoc/>
    public override string? Equation => Formula.Equation;

    /// <summary>The formula with numbers and units in place of the symbols.</summary>
    public string WithNumbers => Formula.ToText(step => step.Unit.Format(step.Value));

    /// <summary>The whole line: symbol, formula, numbers put in, value, equation.</summary>
    public override string ToString()
    {
        string value = Unit.Format(Value);
        string equation = Equation is null ? "" : $"  [{Equation}]";
        string numbers = Formula is Step or Cited { Formula: Step } ? "" : $" = {WithNumbers}";
        return IsGiven ? $"{Symbol} = {value}{equation}" : $"{Symbol} = {Formula.ToText()}{numbers} = {value}{equation}";
    }

    /// <summary>Everything the given results rest on, in an order in which it can be worked out from top to bottom.</summary>
    internal static IReadOnlyList<Step> Trace(IEnumerable<Step> results)
    {
        var found = new List<Step>();
        var seen = new HashSet<Step>(ReferenceEqualityComparer.Instance);
        foreach (Step result in results)
        {
            Visit(result);
        }

        return found;

        void Visit(Expr expr)
        {
            switch (expr)
            {
                case Step step when seen.Add(step):
                    Visit(step.Formula);
                    found.Add(step);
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

/// <summary>Words for writing formulas in code the way they are written on paper.</summary>
internal static class Formulas
{
    public static readonly Expr π = new Pi();

    public static Expr Sqrt(Expr a) => new Call(Function.Sqrt, a);

    public static Expr Min(params Expr[] of) => new Call(Function.Min, of);

    public static Expr Max(params Expr[] of) => new Call(Function.Max, of);

    public static Expr Pow(Expr a, Expr exponent) => new Binary(Operator.Power, a, exponent);

    public static Expr If(Condition condition, Expr then, Expr otherwise) => new Choice(condition, then, otherwise);

    public static Expr By(this Expr formula, string equation) => new Cited(formula, equation);

    public static Step Given(string symbol, double value, Unit unit, string meaning) => new(symbol, meaning, unit, value);

    public static Step Let(string symbol, Expr formula, Unit unit, string meaning) => new(symbol, meaning, unit, formula);
}
