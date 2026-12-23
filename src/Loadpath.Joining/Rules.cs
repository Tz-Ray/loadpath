namespace Loadpath.Joining;

/// <summary>
/// Every number the rules depend on. All are proportions of the members involved: "size" is the larger of a section's depth and
/// width. docs/joining.md explains them.
/// </summary>
internal static class Rules
{
    /// <summary>A beam may stop short of what it frames into by this much of its own size.</summary>
    public const double BeamGap = 0.5;

    /// <summary>Less where it would meet the end of another beam: a wider gap is more likely an expansion joint.</summary>
    public const double BeamSpliceGap = 0.25;

    /// <summary>Less still where something else already carries one of the two ends.</summary>
    public const double CarriedSpliceGap = 0.1;

    /// <summary>Columns may stop at the underside of a floor and go on above it.</summary>
    public const double ColumnGap = 1.0;

    /// <summary>Braces stop at the edge of a gusset plate, which grows with both members' sizes.</summary>
    public const double BraceGap = 1.5;

    /// <summary>
    /// Two loose ends may be this many times further than usual from the point where their axes meet: that two lines meet at all
    /// is evidence enough.
    /// </summary>
    public const double MeetingGap = 2;

    /// <summary>An end may be drawn past the far side of the other body by this much of the other's size.</summary>
    public const double Overshoot = 0.5;

    /// <summary>
    /// The axis may pass the other body by this much of the member's half depth: a quarter of the depth still faces it.
    /// </summary>
    public const double Facing = 0.5;

    /// <summary>An end that points past a body by no more than this, in the same measure, is reported as a near miss.</summary>
    public const double Beside = 2;

    /// <summary>Bodies closer than this much of their mean size lie on each other.</summary>
    public const double Touching = 0.05;

    /// <summary>The same for the end of a member that nothing else carries: a purlin drawn a little above its rafter.</summary>
    public const double NeededTouching = 0.2;

    /// <summary>
    /// What <see cref="Facing"/> becomes for an end that would otherwise be loose: the bodies need only just miss.
    /// </summary>
    public const double NeededFacing = 1.25;

    /// <summary>A joint closer to a member's end than this much of the member's size is at the end.</summary>
    public const double Stub = 0.25;

    /// <summary>Two beams on one member share a joint if they overlap by this much of half the narrower one's width.</summary>
    public const double SamePlace = 0.5;

    /// <summary>The axes of braces may miss a joint by this much of the size of the member they are fixed to.</summary>
    public const double BraceEccentricity = 0.5;

    /// <summary>Nodes closer along a member than this much of its size become one.</summary>
    public const double ShortestPiece = 0.1;

    /// <summary>Candidates out to this many times the allowed gap are reported as near misses.</summary>
    public const double NearMiss = 2;

    /// <summary>The file's own word for a connection stretches the allowed gap by this much.</summary>
    public const double Stated = 4;

    /// <summary>Two axes with a sine below this count as parallel, about 11 degrees.</summary>
    public const double Parallel = 0.2;

    /// <summary>Rigid links shorter than this, in metres, are left out.</summary>
    public const double Negligible = 1e-4;

    /// <summary>
    /// A joint keeps at most this many members per end, nearest first, so that a heap of members stays affordable.
    /// </summary>
    public const int MostPerEnd = 8;

    /// <summary>Each contact is compared with this many of its neighbours along a member.</summary>
    public const int MostAtOnePlace = 30;

    /// <summary>Likewise for members lying across one member.</summary>
    public const int MostAcross = 50;
}
