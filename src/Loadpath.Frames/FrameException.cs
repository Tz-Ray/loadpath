using Loadpath.Model;

namespace Loadpath.Frames;

public enum FrameProblem
{
    /// <summary>The model contradicts itself or lacks something.</summary>
    BadModel,

    /// <summary>Some part can move without resistance.</summary>
    Mechanism,

    /// <summary>The loads are beyond the buckling load.</summary>
    Buckled,

    /// <summary>The second-order iteration did not settle.</summary>
    NotConverged,
}

public sealed class FrameException(FrameProblem problem, string message, IReadOnlyList<(string Subject, Freedoms Direction)>? loose = null)
    : Exception(message)
{
    public FrameProblem Problem { get; } = problem;

    /// <summary>For a mechanism: which nodes and members can move, and how. Directions are local for members.</summary>
    public IReadOnlyList<(string Subject, Freedoms Direction)> Loose { get; } = loose ?? [];
}
