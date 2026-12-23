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
/// <param name="Reactions">Force and moment the ground puts on each supported node.</param>
/// <param name="Residual">Largest unbalanced force on any free node, relative to the largest applied force. Near 1e-10 is healthy.</param>
public sealed record AnalysisResult(
    string Name, bool SecondOrder, IReadOnlyDictionary<string, Movement> Nodes,
    IReadOnlyDictionary<string, (Vec3 Force, Vec3 Moment)> Reactions, IReadOnlyDictionary<string, MemberResult> Members, double Residual);
