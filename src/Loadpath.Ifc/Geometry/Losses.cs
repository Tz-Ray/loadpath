using Loadpath.Model;

namespace Loadpath.Ifc;

/// <summary>What cuts and openings take out of a member between its ends.</summary>
/// <param name="Web">Largest share of the web's depth that is missing at one place; 0 for a section without a web.</param>
/// <param name="Area">Largest share of the area that is missing at one place. Copes of a web's flanges do not count.</param>
/// <param name="Hole">Length of the longest hole, along the member.</param>
/// <param name="End">How far a cope or a slanted end reaches into the member.</param>
/// <param name="Depth">The larger of depth and width of the section.</param>
/// <param name="StartCoped">Whether a cope takes more than a quarter of the area at the start.</param>
/// <param name="EndCoped">The same at the end.</param>
internal readonly record struct Loss(double Web, double Area, double Hole, double End, double Depth, bool StartCoped, bool EndCoped)
{
    /// <summary>
    /// Whether the member can still be checked as if it were whole: bolt holes and small copes, but no opening for a duct.
    /// The README states these limits.
    /// </summary>
    public bool IsSmall => Hole <= Losses.LongestHole + Losses.Slack && End <= Depth + Losses.Slack
        && Web <= Losses.LargestShare && Area <= Losses.LargestShare;

    public override string ToString()
    {
        List<string> parts = [];
        if (Web > 0)
        {
            parts.Add($"up to {Web:P0} of the web's depth");
        }

        if (Area > 0)
        {
            parts.Add($"up to {Area:P0} of the area");
        }

        if (Hole > 0)
        {
            parts.Add($"holes up to {IfcData.Millimetres(Hole)} long");
        }

        if (End > 0)
        {
            parts.Add($"up to {IfcData.Millimetres(End)} at an end");
        }

        return string.Join(", ", parts);
    }
}

/// <summary>Measures how much of the section is left where a member was cut without becoming shorter.</summary>
internal static class Losses
{
    public const double LongestHole = 0.040;
    public const double LargestShare = 0.25;

    /// <summary>Cuts seldom end exactly where the member does.</summary>
    public const double Slack = 1e-4;

    private const int WebPoints = 100;

    /// <param name="flangesCount">Whether flanges that are cut off at an end count as lost area.</param>
    public static Loss Of(Straight member, bool flangesCount, Action<long> spend)
    {
        if (member.Cuts.Count == 0 || ShapeOutline.Of(member.Shape) is not Outline outline)
        {
            return default;
        }

        List<(P2 At, double Weight)> area = Cells(outline, spend);
        List<(P2 At, double Weight)> web = Web(member.Shape);
        spend((area.Count + web.Count) * member.Cuts.Sum(c => (long)c.Cut.Cost));
        Vec3 axis = (member.End - member.Start).Normalized();
        Vec3 side = member.Up.Cross(axis).Normalized();
        Vec3 up = axis.Cross(side);
        bool copes = web.Count > 0 && !flangesCount;
        List<Gap> gaps = [.. area.SelectMany(cell => Gaps(cell.At, cell.Weight))];
        List<Gap> inWeb = [.. web.SelectMany(point => Gaps(point.At, point.Weight))];
        double reach = area.Select(cell => Range(Place(cell.At))).Max(range => Math.Max(range.From, member.Length - range.To));
        List<Gap> all = [.. gaps, .. inWeb];
        return new Loss(
            Most(inWeb), Most(gaps.Where(gap => gap.IsHole || !copes)),
            all.Where(gap => gap.IsHole).Select(gap => gap.To - gap.From).DefaultIfEmpty(0).Max(),
            all.Where(gap => !gap.IsHole).Select(gap => gap.To - gap.From).Append(reach > Slack ? reach : 0).Max(),
            Math.Max(outline.Size.X, outline.Size.Y),
            Most(gaps.Where(gap => gap.AtStart)) > LargestShare, Most(gaps.Where(gap => gap.AtEnd)) > LargestShare);

        Vec3 Place(P2 at) => member.Start + (at.X - outline.Centroid.X) * side + (at.Y - outline.Centroid.Y) * up;

        // Where a line along the member begins and ends, which differs over the section if an end is cut at a slant.
        (double From, double To) Range(Vec3 start) => member.Cuts.Where(c => c.IsEnd)
            .Aggregate((From: 0.0, To: member.Length), (kept, c) => Cuts.Left(c.Cut, start, axis, kept));

        IEnumerable<Gap> Gaps(P2 at, double weight)
        {
            Vec3 start = Place(at);
            (double from, double to) = Range(start);
            Gap? open = null;
            foreach ((double a, double b) in member.Cuts.SelectMany(c => c.Cut.Along(start, axis))
                .Select(part => (Math.Max(part.From, from), Math.Min(part.To, to))).Where(part => part.Item2 - part.Item1 > Slack / 100).Order())
            {
                if (open is Gap last && a <= last.To + Slack)
                {
                    open = last with { To = Math.Max(last.To, b) };
                    continue;
                }

                if (open is Gap done)
                {
                    yield return Judged(done);
                }

                open = new Gap(a, b, weight, false, false);
            }

            if (open is Gap final)
            {
                yield return Judged(final);
            }

            Gap Judged(Gap gap) => gap with { AtStart = gap.From <= from + Slack, AtEnd = gap.To >= to - Slack };
        }
    }

    /// <summary>The largest sum of weights that are missing at one place.</summary>
    private static double Most(IEnumerable<Gap> gaps)
    {
        double most = 0;
        double now = 0;
        foreach ((double _, double change) in gaps.SelectMany(gap => new[] { (gap.From, gap.Weight), (gap.To, -gap.Weight) }).Order())
        {
            now += change;
            most = Math.Max(most, now);
        }

        return most > 1e-9 ? most : 0;
    }

    /// <summary>Small pieces of the section, with their shares of the area.</summary>
    private static List<(P2 At, double Weight)> Cells(Outline outline, Action<long> spend)
    {
        const int Rows = 20, Columns = 40;
        List<double> heights = [];
        foreach (double y in outline.Holes.Prepend(outline.Outer).SelectMany(loop => loop).Select(p => p.Y).Order())
        {
            // The corners of thin flanges have to be met, but not every step of a fillet.
            if (heights.Count == 0 || y - heights[^1] > outline.Size.Y / 400)
            {
                heights.Add(y);
            }
        }

        spend((heights.Count + Rows) * (outline.Outer.Count + outline.Holes.Sum(hole => (long)hole.Count)));
        List<(P2 At, double Area)> cells = [];
        foreach ((double low, double high) in heights.Zip(heights.Skip(1)))
        {
            int rows = (int)Math.Ceiling((high - low) / outline.Size.Y * Rows);
            for (int row = 0; row < rows; row++)
            {
                double y = low + (row + 0.5) * (high - low) / rows;
                foreach (double[] part in Crossings(outline, y).Chunk(2).Where(pair => pair.Length == 2))
                {
                    double width = part[1] - part[0];
                    int columns = Math.Max(2, (int)Math.Ceiling(width / outline.Size.X * Columns));
                    cells.AddRange(Enumerable.Range(0, columns).Select(i =>
                        (new P2(part[0] + (i + 0.5) * width / columns, y), width / columns * (high - low) / rows)));
                }
            }
        }

        double area = cells.Sum(cell => cell.Area);
        return [.. cells.Select(cell => (cell.At, cell.Area / area))];
    }

    private static IEnumerable<double> Crossings(Outline outline, double y) => outline.Holes.Prepend(outline.Outer)
        .SelectMany(loop => loop.Zip([.. loop.Skip(1), loop[0]]))
        .Where(edge => edge.First.Y > y != edge.Second.Y > y)
        .Select(edge => edge.First.X + (y - edge.First.Y) / (edge.Second.Y - edge.First.Y) * (edge.Second.X - edge.First.X)).Order();

    /// <summary>Points over the depth of the web, for shapes that have one.</summary>
    private static List<(P2 At, double Weight)> Web(SectionShape shape)
    {
        (double depth, double x) = shape switch
        {
            IShape s => (s.Depth, 0),
            TeeShape s => (s.Depth, 0),
            ChannelShape s => (s.Depth, (s.Web - s.Width) / 2),
            _ => (0.0, 0.0),
        };
        return depth == 0 ? []
            : [.. Enumerable.Range(0, WebPoints).Select(i => (new P2(x, ((i + 0.5) / WebPoints - 0.5) * depth), 1.0 / WebPoints))];
    }

    /// <summary>A stretch of a line along the member where there is no material.</summary>
    private readonly record struct Gap(double From, double To, double Weight, bool AtStart, bool AtEnd)
    {
        public bool IsHole => !AtStart && !AtEnd;
    }
}
