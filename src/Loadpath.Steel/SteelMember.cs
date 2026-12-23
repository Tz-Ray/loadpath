using Loadpath.Model;

namespace Loadpath.Steel;

/// <summary>Load and resistance factor design, or allowable strength design.</summary>
public enum DesignMethod
{
    Lrfd,
    Asd,
}

/// <summary>Where deflection is measured from.</summary>
public enum DeflectionFrom
{
    /// <summary>The straight line between the displaced ends.</summary>
    Chord,

    /// <summary>The displaced start, for a cantilever held there. Turning of the support counts as deflection.</summary>
    Start,

    End,
}

/// <summary>
/// A limit on deflection as a part of the length: 360 means length/360. For cantilevers most codes allow twice as much, so give
/// half the number.
/// </summary>
/// <param name="Combinations">
/// Names of the service demands the limit is meant for, such as live load alone, or null for all of them. If none of them is among
/// the demands the limit is reported as not required.
/// </param>
public sealed record DeflectionLimit(
    double SpanOver, DeflectionFrom From = DeflectionFrom.Chord, IReadOnlyList<string>? Combinations = null);

/// <summary>
/// A steel member with what the specification needs to know about it. The names follow the specification, where x is the axis
/// parallel to the flanges and y the one along the web. In <see cref="Loadpath.Model"/> these are local y and local z.
/// </summary>
/// <remarks>
/// The rules depend on the kind of shape, which is taken from the section's Shape. An I-shape with a fillet counts as rolled, one
/// without as welded from plates, which is never the less careful choice. The wall of a tube has to be the design thickness of
/// B4.2: for most cold-formed tubes 0.93 times the nominal one.
/// </remarks>
/// <param name="Length">Whole length, to which the stations of the demands refer.</param>
public sealed record SteelMember(string Id, Section Section, Material Material, double Length)
{
    /// <summary>Unbraced length for buckling about x, the strong axis of an I-shape: movement along the web.</summary>
    public double Lx { get; init; } = Length;

    /// <summary>Unbraced length for buckling about y, the weak axis of an I-shape: movement along the flanges.</summary>
    public double Ly { get; init; } = Length;

    /// <summary>Unbraced length for twisting.</summary>
    public double Lz { get; init; } = Length;

    public double Kx { get; init; } = 1;

    public double Ky { get; init; } = 1;

    public double Kz { get; init; } = 1;

    /// <summary>
    /// Distances from the start at which the compression flange is held sideways or the section is held against twist. They cut
    /// the member into the segments checked for lateral-torsional buckling. The ends always count as held.
    /// </summary>
    public IReadOnlyList<double> Braces { get; init; } = [];

    /// <summary>
    /// Factor for the shape of the moment diagram, or null to work it out for each segment. Give 1 for a cantilever whose free
    /// end is not braced.
    /// </summary>
    public double? Cb { get; init; }

    /// <summary>Effective net area at the connections, shear lag included (D3), or null if it is not known.</summary>
    public double? EffectiveNetArea { get; init; }

    /// <summary>
    /// Why the demands lack the axial force, or a part of it, such as a floor that takes it out of the analysis; null if they have it.
    /// What they do have is checked, but the axial force then counts as not checked.
    /// </summary>
    public string? AxialForceUnknown { get; init; }

    /// <summary>
    /// Empty if no limit applies, as for most columns. Null if nobody decided, in which case the check counts as not made.
    /// </summary>
    public IReadOnlyList<DeflectionLimit>? DeflectionLimits { get; init; }
}

/// <summary>Forces and displacements along a member in one load combination.</summary>
/// <param name="Stations">In order from the start of the member to its end.</param>
public sealed record Demand(string Name, IReadOnlyList<Station> Stations);
