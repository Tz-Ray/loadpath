using Loadpath.Model;

namespace Loadpath.Ifc;

/// <summary>
/// Material taken away: one side of a plane, the inside of an extruded outline, both at once, or everything outside a body.
/// </summary>
/// <param name="Point">A point on the plane.</param>
/// <param name="Inwards">Perpendicular to the plane, towards the side that is taken away; null without a plane.</param>
/// <param name="ToOutline">From space to the axes of the outline, in which it reaches from z = 0 to 1 if it has ends.</param>
internal sealed record Cut(Vec3 Point, Vec3? Inwards, Affine? ToOutline, IReadOnlyList<P2> Boundary, bool HasEnds)
{
    public static Cut Behind(Vec3 point, Vec3 inwards) => new(point, inwards, null, [], false);

    /// <summary>How much work it is to test one line.</summary>
    public int Cost => Boundary.Count + 1;

    /// <summary>What is left, if everything else is taken away. A body given by faces is cut out of its prism like this.</summary>
    public DrawnBody? Outside { get; init; }

    /// <summary>Points on the edges of what is taken away.</summary>
    public IEnumerable<Vec3> Corners => ToOutline?.Inverse() is not Affine space ? []
        : (Outside?.Places ?? Boundary).Select(p => space.Point(p))
            .SelectMany(p => HasEnds ? new[] { p, p + space.Z } : [p]);

    /// <summary>The same cut without its outline, or null if it is a body with ends.</summary>
    public Cut? Unbounded => Inwards is null ? null : this with { ToOutline = null, Boundary = [] };

    /// <summary>The cut after a transformation that keeps shapes.</summary>
    public Cut Moved(Affine by) => this with
    {
        Point = by.Point(Point),
        Inwards = Inwards is Vec3 inwards ? by.Direction(inwards) : null,
        ToOutline = by.Inverse() is Affine back ? ToOutline?.After(back) : null,
    };

    /// <summary>The parts of a line that are taken away, as distances along <paramref name="direction"/>.</summary>
    public IEnumerable<(double From, double To)> Along(Vec3 start, Vec3 direction)
    {
        (double From, double To) limits = (double.NegativeInfinity, double.PositiveInfinity);
        if (Inwards is Vec3 inwards)
        {
            limits = Beyond((start - Point).Dot(inwards), direction.Dot(inwards));
        }

        if (ToOutline is not Affine local)
        {
            return limits.From < limits.To ? [limits] : [];
        }

        Vec3 p = local.Point(start);
        Vec3 d = local.Direction(direction);
        if (Outside is not null)
        {
            return Between([.. Outside.Along(new P2(p.X, p.Y)).Select(part => d.Z > 0
                ? (part.From - p.Z, part.To - p.Z) : (p.Z - part.To, p.Z - part.From)).Order()]);
        }

        if (HasEnds)
        {
            limits = Common(limits, Common(Beyond(p.Z, d.Z), Beyond(1 - p.Z, -d.Z)));
        }

        return Inside(new P2(p.X, p.Y), new P2(d.X, d.Y)).Select(part => Common(part, limits)).Where(part => part.From < part.To);
    }

    /// <summary>What some stretches of a line leave free.</summary>
    private static IEnumerable<(double From, double To)> Between(IReadOnlyList<(double From, double To)> parts)
    {
        double from = double.NegativeInfinity;
        foreach ((double start, double end) in parts)
        {
            yield return (from, start);
            from = end;
        }

        yield return (from, double.PositiveInfinity);
    }

    /// <summary>Where value + t * slope is positive.</summary>
    private static (double From, double To) Beyond(double value, double slope)
    {
        if (Math.Abs(slope) < 1e-9)
        {
            return value > 0 ? (double.NegativeInfinity, double.PositiveInfinity) : (0, 0);
        }

        return slope > 0 ? (-value / slope, double.PositiveInfinity) : (double.NegativeInfinity, -value / slope);
    }

    private static (double From, double To) Common((double From, double To) a, (double From, double To) b) =>
        (Math.Max(a.From, b.From), Math.Min(a.To, b.To));

    private List<(double From, double To)> Inside(P2 start, P2 direction)
    {
        if (direction.Length < 1e-9)
        {
            return Outline.Contains(Boundary, start) ? [(double.NegativeInfinity, double.PositiveInfinity)] : [];
        }

        // Seen from the line, each edge that goes from one side to the other crosses it once.
        List<double> crossings = [];
        for (int i = 0, j = Boundary.Count - 1; i < Boundary.Count; j = i++)
        {
            P2 a = Boundary[j] - start;
            P2 b = Boundary[i] - start;
            double sideA = direction.Cross(a);
            double sideB = direction.Cross(b);
            if (sideA > 0 != sideB > 0)
            {
                P2 crossing = a + sideA / (sideA - sideB) * (b - a);
                crossings.Add(crossing.Dot(direction) / direction.Dot(direction));
            }
        }

        crossings.Sort();
        return [.. crossings.Chunk(2).Select(pair => (pair[0], pair[^1]))];
    }
}

/// <summary>How a series of cuts changed a member.</summary>
/// <param name="Notches">Cuts that leave the length alone: copes, holes, and cuts that miss the member.</param>
/// <param name="Lengthwise">Planes that would remove the whole axis; they were ignored.</param>
internal readonly record struct CutCount(int Shortening, int Notches, int Lengthwise);

internal static class Cuts
{
    private const double Tolerance = 1e-6;

    /// <summary>
    /// Shortens a member to what the cuts leave of its axis. A cut counts as the new end only if it goes through the whole
    /// section; a coped flange leaves the length as it is.
    /// </summary>
    /// <returns>The member, or null if nothing is left of it.</returns>
    public static (Straight? Member, CutCount Count) Apply(Straight member, IReadOnlyList<Cut> cuts, Action<long> spend)
    {
        spend(cuts.Sum(cut => (long)cut.Cost * member.Rim.Count));
        Vec3 axis = (member.End - member.Start).Normalized();
        // Just inside the outline, because cuts often run exactly along a face of the member.
        List<Vec3> rim = [.. member.Rim.Select(p => member.Start + 0.998 * p)];
        var kept = (From: 0.0, To: member.Length);
        var count = default(CutCount);
        List<(Cut Cut, bool IsEnd)> effective = [.. member.Cuts];
        foreach (Cut cut in cuts)
        {
            Cut whole = cut;
            List<(double From, double To)> left = [.. rim.Select(p => Left(cut, p, axis, kept))];
            if (cut.Unbounded is Cut plane
                && rim.Select(p => Left(plane, p, axis, kept)).Zip(left).All(pair => Same(pair.First, pair.Second)))
            {
                whole = plane;
            }

            (double From, double To) rest = Left(whole, member.Start, axis, kept);
            bool isPlane = whole.ToOutline is null;
            if (rest.To - rest.From < Tolerance)
            {
                if (left.All(part => part.To - part.From < Tolerance))
                {
                    return (null, count);
                }

                if (isPlane)
                {
                    count = count with { Lengthwise = count.Lengthwise + 1 };
                }
                else
                {
                    count = count with { Notches = count.Notches + 1 };
                    effective.Add((cut, false));
                }

                continue;
            }

            double from = isPlane || left.All(part => part.From > kept.From + Tolerance) ? rest.From : kept.From;
            double to = isPlane || left.All(part => part.To < kept.To - Tolerance) ? rest.To : kept.To;
            bool shortens = !Same((from, to), kept);
            count = shortens
                ? count with { Shortening = count.Shortening + 1 }
                : count with { Notches = count.Notches + 1 };
            if (shortens && !effective.Exists(c => c.IsEnd))
            {
                // A slanted cut may leave a corner of the end that was there before.
                effective.InsertRange(0, [(Cut.Behind(member.Start, -axis), true), (Cut.Behind(member.End, axis), true)]);
            }

            effective.Add((cut, shortens));
            kept = (from, to);
        }

        member = member with { Start = member.Start + kept.From * axis, End = member.Start + kept.To * axis, Cuts = effective };
        return (member, count);
    }

    /// <summary>What a cut leaves of a line when only pieces at its ends are taken off.</summary>
    public static (double From, double To) Left(Cut cut, Vec3 start, Vec3 axis, (double From, double To) kept)
    {
        foreach ((double from, double to) in cut.Along(start, axis))
        {
            bool atStart = from <= kept.From + Tolerance;
            bool atEnd = to >= kept.To - Tolerance;
            if (atStart && atEnd)
            {
                return (kept.From, kept.From);
            }

            if (atStart && to > kept.From)
            {
                kept.From = to;
            }
            else if (atEnd && from < kept.To)
            {
                kept.To = from;
            }
        }

        return kept;
    }

    private static bool Same((double From, double To) a, (double From, double To) b) =>
        Math.Abs(a.From - b.From) < Tolerance && Math.Abs(a.To - b.To) < Tolerance;
}
