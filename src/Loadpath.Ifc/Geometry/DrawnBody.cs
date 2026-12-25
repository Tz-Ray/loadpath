using Loadpath.Model;

namespace Loadpath.Ifc;

/// <summary>Where a body that is given by its faces has material, seen along lines that run with its axis.</summary>
/// <remarks>
/// A line enters a closed body through one face and leaves it through the next, whichever way the faces look, so its crossings
/// come in pairs. Pieces may overlap, which is why each is looked at alone.
/// </remarks>
/// <param name="pieces">Faces of the body in groups that are closed.</param>
/// <param name="plane">Coordinates with the section in x and y, and z along the axis.</param>
/// <param name="section">Outline of the body in these coordinates.</param>
/// <param name="tolerance">How far the body may lie beside that outline, in metres, and still fill it.</param>
internal sealed class DrawnBody(
    Mesh mesh, IReadOnlyList<IReadOnlyList<Face>> pieces, Affine plane, Outline section, double tolerance, Action<long> spend)
{
    /// <summary>The section is divided into at most this many squares both ways.</summary>
    private const int MostSquares = 32;

    private readonly List<(int Piece, double Z)> crossings = [];

    /// <summary>The faces above each square of the section.</summary>
    private List<Panel>[]? above;
    private int squares;

    /// <summary>All corners of the body, seen along the axis.</summary>
    public IReadOnlyList<P2> Places { get; } = [.. mesh.Vertices.Select(vertex => Flat(plane, vertex)).Distinct()];

    /// <summary>The stretches of a line that lie in the body, in order.</summary>
    public IReadOnlyList<(double From, double To)> Along(P2 at)
    {
        above ??= Divided([.. Panels()]);
        List<(double From, double To)> parts = [];
        Cross(at, parts);
        spend(section.Outer.Count);
        double aside = tolerance / Math.Sqrt(2);
        if (section.Holes.Prepend(section.Outer).Any(loop => Outline.Distance(loop, at) < tolerance))
        {
            foreach (P2 offset in new P2[] { new(aside, aside), new(-aside, aside), new(-aside, -aside), new(aside, -aside) })
            {
                Cross(at + offset, parts);
            }
        }

        parts.Sort();
        List<(double From, double To)> joined = [];
        foreach ((double from, double to) in parts)
        {
            if (joined.Count > 0 && from <= joined[^1].To + Losses.Slack)
            {
                joined[^1] = (joined[^1].From, Math.Max(joined[^1].To, to));
            }
            else
            {
                joined.Add((from, to));
            }
        }

        return joined;
    }

    private static P2 Flat(Affine plane, Vec3 point) => new((point - plane.Origin).Dot(plane.X), (point - plane.Origin).Dot(plane.Y));

    /// <summary>The faces that do not run along the axis.</summary>
    private IEnumerable<Panel> Panels()
    {
        P2[] places = [.. mesh.Vertices.Select(vertex => Flat(plane, vertex))];
        double[] along = [.. mesh.Vertices.Select(vertex => (vertex - plane.Origin).Dot(plane.Z))];
        for (int piece = 0; piece < pieces.Count; piece++)
        {
            foreach (Face face in pieces[piece])
            {
                Vec3 normal = mesh.AreaVector(face);
                double across = normal.Dot(plane.Z);
                if (Math.Abs(across) > 1e-9 * normal.Length)
                {
                    int first = face.Loops[0][0];
                    P2[][] loops = [.. face.Loops.Select(loop => loop.Select(i => places[i]).ToArray())];
                    spend(loops.Sum(loop => (long)loop.Length));
                    yield return new Panel(
                        piece, loops, places[first], along[first],
                        new P2(-normal.Dot(plane.X) / across, -normal.Dot(plane.Y) / across),
                        face.Loops[0].Min(i => along[i]), face.Loops[0].Max(i => along[i]),
                        new P2(loops[0].Min(p => p.X), loops[0].Min(p => p.Y)), new P2(loops[0].Max(p => p.X), loops[0].Max(p => p.Y)));
                }
            }
        }
    }

    private List<Panel>[] Divided(List<Panel> panels)
    {
        squares = Math.Clamp((int)Math.Sqrt(panels.Count), 1, MostSquares);
        List<Panel>[] divided = [.. Enumerable.Range(0, squares * squares).Select(_ => new List<Panel>())];
        foreach (Panel panel in panels)
        {
            (int left, int low) = Square(panel.Min);
            (int right, int high) = Square(panel.Max);
            spend((right - left + 1) * (high - low + 1));
            for (int column = left; column <= right; column++)
            {
                for (int row = low; row <= high; row++)
                {
                    divided[squares * column + row].Add(panel);
                }
            }
        }

        return divided;
    }

    private (int Column, int Row) Square(P2 at)
    {
        P2 place = at - section.Min;
        return (Number(place.X / section.Size.X), Number(place.Y / section.Size.Y));

        int Number(double share) => (int)(squares * Math.Clamp(share, 0, 1 - 1e-9));
    }

    private void Cross(P2 at, List<(double From, double To)> parts)
    {
        (int column, int row) = Square(at);
        crossings.Clear();
        long work = 1;
        foreach (Panel panel in above![squares * column + row])
        {
            work++;
            if (at.X < panel.Min.X || at.X > panel.Max.X || at.Y < panel.Min.Y || at.Y > panel.Max.Y)
            {
                continue;
            }

            bool inside = false;
            foreach (P2[] loop in panel.Loops)
            {
                work += loop.Length;
                inside ^= Outline.Contains(loop, at);
            }

            if (inside)
            {
                double z = panel.Z + (at - panel.Corner).Dot(panel.Slope);
                crossings.Add((panel.Piece, Math.Clamp(z, panel.Lowest, panel.Highest)));
            }
        }

        spend(work);
        crossings.Sort();
        for (int i = 0; i + 1 < crossings.Count; i++)
        {
            if (crossings[i].Piece == crossings[i + 1].Piece)
            {
                parts.Add((crossings[i].Z, crossings[i + 1].Z));
                i++;
            }
        }
    }

    /// <summary>A face that the lines go through.</summary>
    /// <param name="Z">Where a line through the corner meets it.</param>
    /// <param name="Slope">How much farther on it lies beside the corner.</param>
    /// <param name="Min">Lower left of the smallest rectangle around it.</param>
    private sealed record Panel(
        int Piece, P2[][] Loops, P2 Corner, double Z, P2 Slope, double Lowest, double Highest, P2 Min, P2 Max);
}
