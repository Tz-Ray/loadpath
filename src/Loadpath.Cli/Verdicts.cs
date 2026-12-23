using Loadpath.Model;
using Loadpath.Steel;

namespace Loadpath.Cli;

/// <summary>What came out for a member of the building. Only the first is a pass.</summary>
internal enum Verdict
{
    Passed,
    Failed,

    /// <summary>All was checked and passed but for the axial force, which a rigid floor hides.</summary>
    AxialForceHidden,

    /// <summary>Something else that was needed was not checked, or a part of the member was not.</summary>
    Partly,

    /// <summary>It carries load, but no check is made: concrete, timber, lattice joists.</summary>
    Unchecked,

    /// <summary>It is not in the analysis at all: joined to nothing that stands, drawn twice, or left out.</summary>
    Absent,
}

internal static class Verdicts
{
    /// <summary>One for every member that could be read. A column is checked storey by storey and counts once, with the worst that was found.</summary>
    public static IReadOnlyDictionary<string, Verdict> Of(PhysicalModel building, IEnumerable<Run> runs, IEnumerable<MemberCheck> checks)
    {
        Dictionary<string, MemberCheck> found = checks.ToDictionary(c => c.Member);
        ILookup<string, MemberCheck?> parts = runs.ToLookup(r => r.Source.Id, r => found.GetValueOrDefault(r.Id));
        return building.Members.ToDictionary(m => m.Id, m => Of([.. parts[m.Id]]));
    }

    private static Verdict Of(MemberCheck?[] parts) =>
        parts.Length == 0 ? Verdict.Absent
        : parts.Any(c => c?.Outcome == Outcome.Failed) ? Verdict.Failed
        : parts.All(c => c is null) ? Verdict.Unchecked
        : parts.All(c => c?.Outcome == Outcome.Passed) ? Verdict.Passed
        : parts.All(c => c is not null && (c.Outcome == Outcome.Passed || c.PassedButForAxialForce)) ? Verdict.AxialForceHidden
        : Verdict.Partly;
}
