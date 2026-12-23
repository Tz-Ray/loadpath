namespace Loadpath.Model;

public enum MemberRole
{
    Beam,
    Column,
    Brace,
}

/// <summary>
/// A member as the building file draws it, before anything is connected. Its ends are where the drawn body ends, which is
/// seldom exactly where it meets its neighbours.
/// </summary>
/// <param name="Id">The file's own identifier (IFC GlobalId).</param>
/// <param name="Start">Centroid of the section at the start of the body, in metres.</param>
/// <param name="End">Centroid of the section at the end of the body.</param>
/// <param name="Up">Direction of the section's depth. Not necessarily a unit vector or perpendicular to the axis.</param>
/// <param name="AxisStart">Start of the reference axis, if the file gives one apart from the body.</param>
/// <param name="AxisEnd">End of the reference axis.</param>
/// <param name="Material">Name as given, or null.</param>
/// <param name="Storey">Name of the containing storey, or null.</param>
/// <param name="ConnectedTo">Identifiers of members the file itself says are connected to this one.</param>
public sealed record PhysicalMember(
    string Id, string Name, MemberRole Role, Vec3 Start, Vec3 End, Vec3 Up, SectionShape Shape, string? Material, string? Storey,
    Vec3? AxisStart, Vec3? AxisEnd, IReadOnlyList<string> ConnectedTo)
{
    /// <summary>
    /// Null if <see cref="Shape"/> is the real section. Otherwise the shape is only the outline around something open, such as a
    /// lattice joist, and this is its volume of material divided by its length, or 0 if that could not be found out.
    /// </summary>
    public double? OpenworkArea { get; init; }
}

public enum Severity
{
    /// <summary>Something was decided on the reader's behalf.</summary>
    Note,

    /// <summary>The result may be wrong and somebody should look.</summary>
    Warning,

    /// <summary>Something had to be left out.</summary>
    Error,
}

/// <summary>Anything a person should know about how the input was understood.</summary>
/// <param name="Code">Short and stable, such as "section-from-mesh", so that findings can be counted and filtered.</param>
/// <param name="Subject">Identifier of the element concerned, or an empty string.</param>
public sealed record Finding(Severity Severity, string Code, string Subject, string Message);

/// <summary>What was understood of a building file.</summary>
/// <param name="Read">Structural elements in the file: every one is in <paramref name="Members"/> or has an Error finding.</param>
public sealed record PhysicalModel(
    string Source, string Schema, IReadOnlyList<PhysicalMember> Members, int Read, IReadOnlyList<Finding> Findings);
