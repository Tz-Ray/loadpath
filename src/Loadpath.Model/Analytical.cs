namespace Loadpath.Model;

/// <summary>Directions of movement. On nodes they are global; on member ends they are the member's local axes.</summary>
[Flags]
public enum Freedoms
{
    None = 0,
    X = 1,
    Y = 2,
    Z = 4,
    RotX = 8,
    RotY = 16,
    RotZ = 32,
    Translations = X | Y | Z,
    Rotations = RotX | RotY | RotZ,
    All = Translations | Rotations,
}

/// <param name="Fixed">Directions in which the ground holds this node.</param>
public sealed record Node(string Id, Vec3 Position, Freedoms Fixed = Freedoms.None);

/// <summary>
/// A straight member between two nodes.
/// </summary>
/// <remarks>
/// Local axes: x runs from start to end. z is the part of <paramref name="Up"/> perpendicular to x, and y = z cross x, so
/// that x, y, z are right-handed. An I-shape has its web along z.
/// </remarks>
/// <param name="Source">Identifier of the physical member this is part of, or null.</param>
public sealed record Member(string Id, string Start, string End, Section Section, Material Material, Vec3 Up, string? Source = null)
{
    /// <summary>What the joint does not hold. RotY and RotZ on both ends make a pinned member.</summary>
    public Freedoms StartRelease { get; init; }

    public Freedoms EndRelease { get; init; }

    /// <summary>Rigid link from the start node to where the member really starts, in global axes.</summary>
    public Vec3 StartOffset { get; init; }

    public Vec3 EndOffset { get; init; }
}

/// <summary>A floor that is rigid in its own horizontal plane: its nodes move in X and Y, and turn about Z, as one.</summary>
public sealed record Diaphragm(string Id, IReadOnlyList<string> Nodes);

/// <summary>An elastic support: it pushes back along X, Y and Z in proportion to how far the node moves, and likewise as it turns.</summary>
/// <param name="Stiffness">Newtons per metre.</param>
/// <param name="Turning">Newton metres per radian, about X, Y and Z.</param>
public sealed record Spring(string Node, Vec3 Stiffness, Vec3 Turning = default)
{
    /// <summary>Along X, Y, Z, then about X, Y, Z.</summary>
    public IReadOnlyList<double> All => [Stiffness.X, Stiffness.Y, Stiffness.Z, Turning.X, Turning.Y, Turning.Z];
}

public abstract record Load;

public sealed record NodeLoad(string Node, Vec3 Force, Vec3 Moment = default) : Load;

/// <summary>A movement forced on a node in a direction in which it is fixed: metres and radians.</summary>
public sealed record SupportMovement(string Node, Vec3 Translation, Vec3 Rotation = default) : Load;

/// <summary>
/// A load along a member in global axes, newtons per metre of member length, varying linearly. From and To are distances from
/// the start of the member; To may be infinite to mean the end.
/// </summary>
public sealed record LineLoad(string Member, Vec3 AtFrom, Vec3 AtTo, double From = 0, double To = double.PositiveInfinity) : Load;

/// <summary>A force and moment in global axes at a distance from the start of a member.</summary>
public sealed record PointLoad(string Member, double At, Vec3 Force, Vec3 Moment = default) : Load;

/// <param name="SelfWeight">How much of every member's own weight acts, downwards: usually 0 or 1.</param>
public sealed record LoadCase(string Name, IReadOnlyList<Load> Loads, double SelfWeight = 0);

/// <summary>A sum of load cases, each with a factor.</summary>
public sealed record Combination(string Name, IReadOnlyDictionary<string, double> Factors);

public sealed record AnalysisModel(
    IReadOnlyList<Node> Nodes, IReadOnlyList<Member> Members, IReadOnlyList<LoadCase> Cases, IReadOnlyList<Combination> Combinations)
{
    public IReadOnlyList<Diaphragm> Diaphragms { get; init; } = [];

    public IReadOnlyList<Spring> Springs { get; init; } = [];
}
