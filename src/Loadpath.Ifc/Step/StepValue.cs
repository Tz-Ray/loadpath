namespace Loadpath.Ifc;

/// <summary>What a value in a STEP file is.</summary>
public enum StepKind
{
    /// <summary>Not given, written <c>$</c>.</summary>
    Null,

    /// <summary>To be computed by the reader, written <c>*</c>.</summary>
    Derived,
    Whole,
    Real,
    Text,

    /// <summary>A name between dots, such as <c>.BEAM.</c>, or a logical value: <c>.T.</c>, <c>.F.</c>, <c>.U.</c></summary>
    Enumeration,

    /// <summary>Hexadecimal digits between double quotes.</summary>
    Binary,

    /// <summary>The number of another record, written <c>#12</c>.</summary>
    Reference,
    List,

    /// <summary>A value with the name of its type, such as <c>IFCLABEL('x')</c>.</summary>
    Typed,
}

/// <summary>
/// One attribute of a STEP record. The readers return null when the value is of another kind; typed values are unwrapped.
/// </summary>
public readonly struct StepValue
{
    private readonly object? content;
    private readonly long bits;

    private StepValue(StepKind kind, object? content, long bits)
    {
        Kind = kind;
        this.content = content;
        this.bits = bits;
    }

    public StepKind Kind { get; }

    /// <summary>The number, if this is an integer or a real.</summary>
    public double? Number => Kind switch
    {
        StepKind.Real => BitConverter.Int64BitsToDouble(bits),
        StepKind.Whole => bits,
        StepKind.Typed => Inner.Number,
        _ => null,
    };

    /// <summary>The number, if it was written without a decimal point.</summary>
    public long? Whole => Kind switch
    {
        StepKind.Whole => bits,
        StepKind.Typed => Inner.Whole,
        _ => null,
    };

    public string? Text => Kind switch
    {
        StepKind.Text => (string)content!,
        StepKind.Typed => Inner.Text,
        _ => null,
    };

    /// <summary>The name without its dots.</summary>
    public string? Enumeration => Kind switch
    {
        StepKind.Enumeration => (string)content!,
        StepKind.Typed => Inner.Enumeration,
        _ => null,
    };

    /// <summary>The hexadecimal digits of a binary value.</summary>
    public string? Binary => Kind == StepKind.Binary ? (string)content! : null;

    public bool? Logical => Enumeration switch
    {
        "T" => true,
        "F" => false,
        _ => null,
    };

    public long? Reference => Kind == StepKind.Reference ? bits : null;

    /// <summary>The members of a list; empty if this is not a list.</summary>
    public IReadOnlyList<StepValue> Items => Kind switch
    {
        StepKind.List => (StepValue[])content!,
        StepKind.Typed => Inner.Items,
        _ => [],
    };

    /// <summary>The type name of a typed value.</summary>
    public string? TypeName => Kind == StepKind.Typed ? ((Named)content!).Type : null;

    private StepValue Inner => ((Named)content!).Value;

    internal static StepValue Derived => new(StepKind.Derived, null, 0);

    internal static StepValue Of(long integer) => new(StepKind.Whole, null, integer);

    internal static StepValue Of(double real) => new(StepKind.Real, null, BitConverter.DoubleToInt64Bits(real));

    internal static StepValue OfText(string text) => new(StepKind.Text, text, 0);

    internal static StepValue OfEnumeration(string name) => new(StepKind.Enumeration, name, 0);

    internal static StepValue OfBinary(string digits) => new(StepKind.Binary, digits, 0);

    internal static StepValue OfReference(long id) => new(StepKind.Reference, null, id);

    internal static StepValue OfList(StepValue[] items) => new(StepKind.List, items, 0);

    internal static StepValue OfTyped(string type, StepValue value) => new(StepKind.Typed, new Named(type, value), 0);

    private sealed record Named(string Type, StepValue Value);
}
