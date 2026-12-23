using Loadpath.Joining;
using Loadpath.Model;
using Loadpath.Steel;

namespace Loadpath.Report;

/// <summary>Everything the report is made from. Numbers are in SI units, as everywhere.</summary>
/// <param name="Title">Heading of the report, such as the name of the building.</param>
/// <param name="Program">Name and version of the program, such as "loadpath 0.1.0".</param>
/// <param name="Building">What was read. Only the file name of its source is shown, not the folder.</param>
/// <param name="Joined">How the members were connected.</param>
/// <param name="Model">What was analysed, with load cases and combinations.</param>
/// <param name="Results">
/// For load cases and combinations of <paramref name="Model"/>, found by name. A combination may be there twice, as with a first-order
/// and a second-order result, or not at all, if the structure could not be analysed for it: that is then said on the first page, and a
/// finding should give the reason.
/// </param>
/// <param name="Checks">
/// One for each checked member. A check may name a physical member, a piece of one ("id/2"), or a run of pieces that was checked as one
/// member ("id/2-4"); places in it are measured from its own start. Physical members without any check are listed as not checked.
/// </param>
public sealed record ReportData(
    string Title, string Program, PhysicalModel Building, JoinedModel Joined, AnalysisModel Model, IReadOnlyList<AnalysisResult> Results,
    IReadOnlyList<MemberCheck> Checks)
{
    /// <summary>Assumptions a reader has to know, as plain sentences.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>Findings beyond those of <see cref="Building"/> and <see cref="Joined"/>, which are always listed.</summary>
    public IReadOnlyList<Finding> Findings { get; init; } = [];

    /// <summary>When the report was made, or null to leave it out, so that the same data give the same file.</summary>
    public DateTimeOffset? Date { get; init; }
}

public enum PaperSize
{
    A4,
    Letter,
}

public sealed record ReportOptions
{
    /// <summary>
    /// How many of the members with the highest ratios are shown with their whole calculation. Members that fail always are.
    /// </summary>
    public int InFull { get; init; } = 20;

    /// <summary>Joints with less confidence than this are marked for a look.</summary>
    public double DoubtfulBelow { get; init; } = 0.5;

    /// <summary>
    /// The longest a table may get. Longer ones are cut, which is said below them; calculations go on on another sheet instead.
    /// </summary>
    public int MostRows { get; init; } = 100_000;

    public PaperSize Paper { get; init; }
}
