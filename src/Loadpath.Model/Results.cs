namespace Loadpath.Model;

/// <summary>
/// Forces inside a member at one cross-section, in local axes: what the part towards the end does to the part towards the
/// start. Axial force is positive in tension. My bends about local y, the strong axis of an upright I-shape.
/// </summary>
/// <remarks>Positive My puts the +z side in tension, and positive Mz the -y side: stress = N/A + My z/Iy - Mz y/Iz.</remarks>
public readonly record struct InnerForces(double N, double Vy, double Vz, double T, double My, double Mz);

/// <param name="At">Distance from the start of the member.</param>
/// <param name="Displacement">Movement of the member's axis, in global axes.</param>
public readonly record struct Station(double At, InnerForces Forces, Vec3 Displacement);

public readonly record struct Movement(Vec3 Translation, Vec3 Rotation);

public sealed record MemberResult(string Member, double Length, IReadOnlyList<Station> Stations);

/// <summary>What one load case or combination does to the structure.</summary>
/// <param name="Reactions">Force and moment the ground puts on each supported node, springs included.</param>
/// <param name="Residual">Largest unbalanced force on any free node, relative to the largest applied force. Near 1e-10 is healthy.</param>
public sealed record AnalysisResult(
    string Name, bool SecondOrder, IReadOnlyDictionary<string, Movement> Nodes,
    IReadOnlyDictionary<string, (Vec3 Force, Vec3 Moment)> Reactions, IReadOnlyDictionary<string, MemberResult> Members, double Residual);

/// <summary>How the structure moves in a mode, to any scale.</summary>
/// <param name="Members">Points along each member, evenly spaced from start to end.</param>
public sealed record ModeShape(IReadOnlyDictionary<string, Movement> Nodes, IReadOnlyDictionary<string, IReadOnlyList<Vec3>> Members)
{
    /// <summary>Whether members bow out between nodes that move less than half as much, so that the structure as a whole stays put.</summary>
    public bool IsLocal => Nodes.Values.Select(n => n.Translation.Length).DefaultIfEmpty(0).Max()
        < 0.5 * Members.Values.SelectMany(m => m).Select(v => v.Length).DefaultIfEmpty(0).Max();
}

/// <param name="Factor">The loads times this make the structure buckle, if it stays elastic.</param>
public sealed record BucklingMode(double Factor, ModeShape Shape);

/// <param name="Frequency">In hertz.</param>
/// <param name="MassShare">Share of the whole mass that takes part when the ground shakes along X, Y or Z.</param>
public sealed record VibrationMode(double Frequency, Vec3 MassShare, ModeShape Shape);
