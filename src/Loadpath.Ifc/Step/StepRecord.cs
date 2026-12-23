namespace Loadpath.Ifc;

/// <summary>One record of a STEP file: a type name in capitals and its attributes in the order of the schema.</summary>
/// <param name="Id">The number after the <c>#</c>, or 0 for a header record.</param>
/// <param name="Line">Line on which the record starts, counted from 1.</param>
/// <param name="Type">Empty for a complex instance, whose <see cref="Parts"/> carry the names.</param>
public sealed record StepRecord(long Id, int Line, string Type, IReadOnlyList<StepValue> Attributes)
{
    /// <summary>The parts of a complex instance, <c>#1=(A(...)B(...));</c> Empty for an ordinary record.</summary>
    public IReadOnlyList<StepRecord> Parts { get; init; } = [];

    /// <summary>An attribute, or a null value if the record has fewer. Older schemas often have fewer attributes.</summary>
    public StepValue this[int index] => index < Attributes.Count ? Attributes[index] : default;
}
