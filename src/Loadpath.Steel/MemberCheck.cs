namespace Loadpath.Steel;

public enum Outcome
{
    /// <summary>The specification does not ask for this check here, or there is no such force.</summary>
    NotRequired,

    Passed,

    /// <summary>The check may well be needed but was not made. This is never a pass.</summary>
    NotChecked,

    Failed,
}

/// <summary>One limit state of one member.</summary>
/// <param name="Clause">Section of the specification.</param>
/// <param name="Equation">Equation that gave the capacity, for combined forces the one that gave the ratio.</param>
/// <param name="Reason">Why the check was not made or not required, otherwise empty.</param>
/// <param name="Demand">In SI units, like the capacity; null where nothing was calculated.</param>
/// <param name="Combination">The combination with the highest ratio.</param>
/// <param name="At">Where along the member the demand is, from the start.</param>
/// <param name="Steps">
/// The whole calculation from the given numbers to the ratio, which is the last step. A symbol means one thing within a check.
/// Steps that checks have in common are the same objects.
/// </param>
public sealed record Check(
    string Name, string Clause, string? Equation, Outcome Outcome, string Reason, double? Demand, double? Capacity, Unit Unit,
    double? Ratio, string Combination, double At, IReadOnlyList<Step> Steps)
{
    /// <summary>Whether this is the check with the highest ratio of the member.</summary>
    public bool Governs { get; init; }
}

/// <param name="Notes">What was taken for granted, and advice of the specification that is not a limit.</param>
public sealed record MemberCheck(string Member, DesignMethod Method, IReadOnlyList<Check> Checks, IReadOnlyList<string> Notes)
{
    public const string Specification = "ANSI/AISC 360-16";

    /// <summary>Name of the entry that stands for an axial force the analysis did not find.</summary>
    internal const string AxialForce = "Axial force";

    public Check? Governing => Checks.FirstOrDefault(check => check.Governs);

    /// <summary>Failed if anything failed, passed only if everything needed was checked and passed.</summary>
    public Outcome Outcome
        => Checks.Any(check => check.Outcome == Outcome.Failed) ? Outcome.Failed
        : Checks.Any(check => check.Outcome == Outcome.NotChecked) || Governing is null ? Outcome.NotChecked
        : Outcome.Passed;

    /// <summary>Whether all was checked and passed but for an axial force that the analysis did not find. This is not a pass.</summary>
    public bool PassedButForAxialForce
        => Outcome == Outcome.NotChecked && Governing is not null
        && Checks.All(check => check.Outcome != Outcome.NotChecked || check.Name == AxialForce);
}
