using Loadpath.Model;

namespace Loadpath.Ifc;

/// <summary>What cuts and openings take out of a member between its ends.</summary>
/// <param name="Web">Largest share of the web's depth that is missing at one place; 0 for a section without a web.</param>
/// <param name="Area">Largest share of the area that is missing at one place. Copes of a web's flanges do not count.</param>
/// <param name="Hole">Length of the longest hole, along the member.</param>
/// <param name="End">How far a cope reaches into the member, or how far a slanted end is from its tip to the whole section.</param>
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
        && Web <= Losses.LargestShare + Losses.Rounding && Area <= Losses.LargestShare + Losses.Rounding;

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
/// <remarks>The section is divided into small pieces, and each cut says what it takes from the line through each of them.</remarks>
internal static class Losses
{
    public const double LongestHole = 0.040;
    public const double LargestShare = 0.25;

    /// <summary>Cuts seldom end exactly where the member does.</summary>
    public const double Slack = 1e-4;

    /// <summary>Shares are sums of many small ones.</summary>
    public const double Rounding = 1e-6;

    /// <summary>More edges than this in the cuts are not all met exactly.</summary>
    private const int MostBorders = 40;

    /// <param name="flangesCount">Whether flanges that are cut off at an end count as lost area.</param>
    public static Loss Of(Straight member, bool flangesCount, Action<long> spend)
    {
        if (member.Cuts.Count == 0 || ShapeOutline.Of(member.Shape) is not Outline whole
            || ShapeOutline.Of(WithoutFillets(member.Shape)) is not Outline outline)
        {
            return default;
        }

        Vec3 axis = (member.End - member.Start).Normalized();
        Vec3 side = member.Up.Cross(axis).Normalized();
        Vec3 up = axis.Cross(side);
        List<P2> corners = [.. member.Cuts.SelectMany(c => c.Cut.Corners).Select(p => p - member.Start)
            .Select(p => new P2(p.Dot(side), p.Dot(up)) + whole.Centroid)];
        double[] acrossBorders = Borders(corners.Select(p => p.X)), heightBorders = Borders(corners.Select(p => p.Y));
        List<(P2 At, double Weight)> cells = Cells(outline, acrossBorders, heightBorders, spend);
        List<(P2 At, double Weight)> points = Web(member.Shape, heightBorders);
        spend((cells.Count + points.Count) * member.Cuts.Sum(c => (long)c.Cut.Cost));

        Lines area = Along(cells);
        Lines web = Along(points);
        bool copes = points.Count > 0 && !flangesCount;
        List<Gap> all = [.. area.Gaps, .. web.Gaps];
        return new Loss(
            web.Absent + Most(web.Gaps), area.Absent + Most(area.Gaps.Where(gap => gap.IsHole || !copes)),
            all.Where(gap => gap.IsHole).Select(gap => gap.To - gap.From).DefaultIfEmpty(0).Max(),
            all.Where(gap => !gap.IsHole).Select(gap => gap.To - gap.From).Append(area.Slant > Slack ? area.Slant : 0).Max(),
            Math.Max(outline.Size.X, outline.Size.Y),
            Most(area.Gaps.Where(gap => gap.AtStart)) > LargestShare, Most(area.Gaps.Where(gap => gap.AtEnd)) > LargestShare);

        Lines Along(List<(P2 At, double Weight)> places)
        {
            double absent = 0;
            List<Gap> gaps = [];
            List<(double From, double To)> ranges = [];
            foreach ((P2 at, double weight) in places)
            {
                Vec3 start = member.Start + (at.X - whole.Centroid.X) * side + (at.Y - whole.Centroid.Y) * up;
                (Cut Cut, (double From, double To)[] Taken)[] cuts =
                    [.. member.Cuts.Select(c => (c.Cut, c.Cut.Along(start, axis).ToArray()))];
                if (cuts.Any(c => c.Cut.Outside is not null && c.Taken is [(double.NegativeInfinity, double.PositiveInfinity)]))
                {
                    // The body has nothing here from end to end. That is another section, but not a gap in this one.
                    absent += weight;
                    continue;
                }

                (double From, double To) range = Range(start);
                ranges.Add(range);
                gaps.AddRange(Gaps(cuts.SelectMany(c => c.Taken), range, weight));
            }

            double slant = ranges.Count == 0 ? 0
                : Math.Max(ranges.Max(r => r.From) - ranges.Min(r => r.From), ranges.Max(r => r.To) - ranges.Min(r => r.To));
            return new Lines(absent, gaps, slant);
        }

        // Where a line along the member begins and ends, which differs over the section if an end is cut at a slant.
        (double From, double To) Range(Vec3 start) => !member.Cuts.Any(c => c.IsEnd) ? (0, member.Length)
            : member.Cuts.Where(c => c.IsEnd).Aggregate(
                (From: double.NegativeInfinity, To: double.PositiveInfinity), (kept, c) => Cuts.Left(c.Cut, start, axis, kept));
    }

    /// <summary>Joins what several cuts take from one line, and leaves out what is too short to be more than a rounding error.</summary>
    private static IEnumerable<Gap> Gaps(
        IEnumerable<(double From, double To)> taken, (double From, double To) range, double weight)
    {
        List<(double From, double To)> gaps = [];
        foreach ((double from, double to) in taken
            .Select(part => (From: Math.Max(part.From, range.From), To: Math.Min(part.To, range.To)))
            .Where(part => part.To - part.From > Slack / 100).Order())
        {
            if (gaps.Count > 0 && from <= gaps[^1].To + Slack)
            {
                gaps[^1] = (gaps[^1].From, Math.Max(gaps[^1].To, to));
            }
            else
            {
                gaps.Add((from, to));
            }
        }

        return gaps.Where(gap => gap.To - gap.From > Slack)
            .Select(gap => new Gap(gap.From, gap.To, weight, gap.From <= range.From + Slack, gap.To >= range.To - Slack));
    }

    /// <summary>The largest sum of weights that are missing at one place.</summary>
    private static double Most(IEnumerable<Gap> gaps)
    {
        double most = 0;
        double now = 0;
        // Gaps that only touch are never missing at the same place.
        foreach ((double _, double change) in gaps
            .SelectMany(gap => new[] { (gap.From + Slack / 4, gap.Weight), (gap.To - Slack / 4, -gap.Weight) }).Order())
        {
            now += change;
            most = Math.Max(most, now);
        }

        return most > 1e-9 ? most : 0;
    }

    /// <summary>Many programs do not draw fillets, so a body without them lacks nothing.</summary>
    private static SectionShape WithoutFillets(SectionShape shape) => shape switch
    {
        IShape s => s with { Fillet = 0 },
        ChannelShape s => s with { Fillet = 0 },
        AngleShape s => s with { Fillet = 0 },
        TeeShape s => s with { Fillet = 0 },
        _ => shape,
    };

    /// <summary>Lines of the section on which something ends. Pieces between them are missing as a whole or not at all.</summary>
    private static double[] Borders(IEnumerable<double> values)
    {
        List<double> borders = [];
        foreach (double value in values.Order())
        {
            if (borders.Count == 0 || value - borders[^1] > Slack)
            {
                borders.Add(value);
            }
        }

        return borders.Count > MostBorders ? [] : [.. borders];
    }

    /// <summary>Small pieces of the section, with their shares of the area.</summary>
    private static List<(P2 At, double Weight)> Cells(
        Outline outline, double[] acrossBorders, double[] heightBorders, Action<long> spend)
    {
        const int Rows = 20, Steps = 100, Curved = 20;
        int columns = acrossBorders.Length > 0 ? 20 : 40;
        List<double> heights = [];
        foreach (double y in outline.Holes.Prepend(outline.Outer).SelectMany(loop => loop).Select(p => p.Y).Order())
        {
            // The corners of thin flanges have to be met, but not every point of a curve.
            if (heights.Count == 0 || y - heights[^1] > outline.Size.Y / Steps)
            {
                heights.Add(y);
            }
        }

        // Thin flanges, webs and legs hold much of the area. A curve is made of thin strips already.
        int least = heights.Count > Curved ? 1 : 10;
        int edges = outline.Outer.Count + outline.Holes.Sum(hole => hole.Count);
        List<(P2 At, double Area)> cells = [];
        foreach ((double low, double high) in heights.Zip(heights.Skip(1)))
        {
            double pitch = Math.Min(outline.Size.Y / Rows, (high - low) / least);
            foreach ((double y, double height) in Parts(low, high, heightBorders, pitch))
            {
                spend(edges);
                foreach (double[] pair in Crossings(outline, y).Chunk(2).Where(pair => pair.Length == 2))
                {
                    double width = Math.Min(outline.Size.X / columns, (pair[1] - pair[0]) / 10);
                    cells.AddRange(Parts(pair[0], pair[1], acrossBorders, width)
                        .Select(part => (new P2(part.Middle, y), part.Size * height)));
                }
            }
        }

        double area = cells.Sum(cell => cell.Area);
        return [.. cells.Select(cell => (cell.At, cell.Area / area))];
    }

    /// <summary>Divides a stretch at some borders, and what lies between them into equal parts.</summary>
    private static IEnumerable<(double Middle, double Size)> Parts(double low, double high, double[] borders, double largest)
    {
        double from = low;
        foreach (double to in borders.Where(border => border > low + Slack / 10 && border < high - Slack / 10).Append(high))
        {
            int count = Math.Max(1, (int)Math.Ceiling((to - from) / largest - 1e-9));
            for (int i = 0; i < count; i++)
            {
                yield return (from + (i + 0.5) * (to - from) / count, (to - from) / count);
            }

            from = to;
        }
    }

    private static IEnumerable<double> Crossings(Outline outline, double y) => outline.Holes.Prepend(outline.Outer)
        .SelectMany(loop => loop.Zip([.. loop.Skip(1), loop[0]]))
        .Where(edge => edge.First.Y > y != edge.Second.Y > y)
        .Select(edge => edge.First.X + (y - edge.First.Y) / (edge.Second.Y - edge.First.Y) * (edge.Second.X - edge.First.X)).Order();

    /// <summary>Points over the depth of the web, for shapes that have one.</summary>
    private static List<(P2 At, double Weight)> Web(SectionShape shape, double[] borders)
    {
        (double depth, double x) = shape switch
        {
            IShape s => (s.Depth, 0),
            TeeShape s => (s.Depth, 0),
            ChannelShape s => (s.Depth, (s.Web - s.Width) / 2),
            _ => (0.0, 0.0),
        };
        return depth == 0 ? []
            : [.. Parts(-depth / 2, depth / 2, borders, depth / 100).Select(part => (new P2(x, part.Middle), part.Size / depth))];
    }

    /// <summary>What was found along lines through the section.</summary>
    /// <param name="Absent">Share of the lines on which the body has nothing at all.</param>
    /// <param name="Slant">How much farther one line reaches than another at the same end.</param>
    private sealed record Lines(double Absent, List<Gap> Gaps, double Slant);

    /// <summary>A stretch of a line along the member where there is no material.</summary>
    private readonly record struct Gap(double From, double To, double Weight, bool AtStart, bool AtEnd)
    {
        public bool IsHole => !AtStart && !AtEnd;
    }
}
