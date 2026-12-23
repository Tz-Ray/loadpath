using Loadpath.Model;

namespace Loadpath.Ifc;

/// <summary>What was made of a body that is given only by its faces.</summary>
/// <param name="Prismatic">Whether every vertex lies on the outline, so that the section really is the same all along.</param>
internal sealed record MeshMember(Straight Member, bool Prismatic);

/// <summary>Fits a straight member to a mesh.</summary>
/// <remarks>
/// Side faces of a prism are parallel to its axis, so the axis is the direction that the face normals avoid. Seen along that
/// axis, the faces at one end cover the section exactly once, whatever the shape of the end; edges between two of them cancel
/// and what remains is the outline.
/// </remarks>
internal static class MeshFit
{
    /// <summary>Sine of the angle up to which a face still counts as parallel to the axis.</summary>
    private const double SideFace = 0.05;

    /// <summary>Vertices this close together, in metres and seen along the axis, are one corner of the section.</summary>
    private const double SamePoint = 1e-4;

    /// <param name="spend">Told how much work is about to be done; it may refuse by throwing.</param>
    /// <returns>Null if the vertices have no extent in all three directions.</returns>
    public static MeshMember? Fit(Mesh mesh, Action<long> spend)
    {
        spend(mesh.Vertices.Count + mesh.Faces.Sum(face => face.Loops.Sum(loop => (long)loop.Length)));
        if (mesh.Vertices.Count < 4)
        {
            return null;
        }

        Vec3 axis = Axis(mesh);
        Vec3 origin = mesh.Vertices[0];
        // Upright for a lying member; for one along z, y is the depth, as for a profile.
        Vec3 up = Affine.FromAxes(origin, axis, Math.Abs(axis.Z) < 0.9 ? Vec3.UnitZ : Vec3.UnitY).X;
        var plane = new Affine(origin, up.Cross(axis), up, axis);

        // Every vertex as a place in the section and a distance along the axis.
        var grid = new PointGrid(SamePoint);
        int[] place = new int[mesh.Vertices.Count];
        double[] along = new double[mesh.Vertices.Count];
        for (int i = 0; i < place.Length; i++)
        {
            Vec3 p = mesh.Vertices[i] - origin;
            place[i] = grid.Add(new P2(p.Dot(plane.X), p.Dot(plane.Y)));
            along[i] = p.Dot(axis);
        }

        double low = along.Min();
        double high = along.Max();
        double middle = (low + high) / 2;
        List<Face> ends =
            [.. mesh.Faces.Where(face => Math.Abs(mesh.AreaVector(face).Dot(axis)) > SideFace * mesh.AreaVector(face).Length)];
        List<Face> lower = [.. ends.Where(face => face.Loops[0].All(i => along[i] < middle))];
        List<Face> upper = [.. ends.Where(face => face.Loops[0].All(i => along[i] > middle))];

        Outline? outline = Covered(lower, place, grid.Points, asDrawn: true)
            ?? Covered(lower, place, grid.Points, asDrawn: false);
        bool prismatic = outline is not null && OnOutline(outline, grid.Points, spend);
        if (!prismatic)
        {
            outline = Outline.Create(Outline.Hull(grid.Points), []);
        }

        if (outline is null || high - low < SamePoint)
        {
            return null;
        }

        // Only the coordinate axes said so far which side is up. The longer one makes the better depth.
        if (outline.Size.X > 1.001 * outline.Size.Y && outline.Transformed(p => new P2(p.Y, -p.X)) is Outline turned)
        {
            outline = turned;
            plane = plane with { X = plane.Y, Y = -plane.X };
        }

        Vec3 centre = plane.Point(outline.Centroid);
        Vec3 start = centre + (prismatic ? End(mesh, lower, centre, axis) ?? low : low) * axis;
        Vec3 end = centre + (prismatic ? End(mesh, upper, centre, axis) ?? high : high) * axis;
        PlacedSection section = prismatic ? Sections.FromOutline(outline, plane) : Sections.Bare(outline, plane);
        return new MeshMember(Straight.Create(start, end, section, outline.Area), prismatic);
    }

    private static Vec3 Axis(Mesh mesh)
    {
        List<Vec3> normals = [.. mesh.Faces.Select(mesh.AreaVector)];
        Vec3 axis = Directions.Avoided(normals) ?? Directions.Spread(mesh.Vertices);

        // Sloping ends pull the first guess aside; without the end faces the second one is exact for a prism.
        for (int round = 0; round < 3; round++)
        {
            axis = Directions.Avoided(normals.Where(n => Math.Abs(n.Dot(axis)) < 0.35 * n.Length)) ?? axis;
        }

        double largest = Math.Max(Math.Abs(axis.X), Math.Max(Math.Abs(axis.Y), Math.Abs(axis.Z)));
        double sign = axis.X + largest < 1e-6 || axis.Y + largest < 1e-6 || axis.Z + largest < 1e-6 ? -1 : 1;
        return sign * axis;
    }

    /// <summary>
    /// The part of the section covered by some faces, or null if they do not form one piece. Drawn faces turn the same way
    /// round in a sound file; if they do not, each is turned to count as positive.
    /// </summary>
    private static Outline? Covered(List<Face> faces, int[] place, IReadOnlyList<P2> points, bool asDrawn)
    {
        var edges = new Dictionary<(int From, int To), int>();
        foreach (Face face in faces)
        {
            bool turn = !asDrawn && Outline.SignedArea([.. face.Loops[0].Select(i => points[place[i]])]) < 0;
            foreach (int[] loop in face.Loops)
            {
                for (int i = 0, j = loop.Length - 1; i < loop.Length; j = i++)
                {
                    (int from, int to) = turn ? (place[loop[i]], place[loop[j]]) : (place[loop[j]], place[loop[i]]);
                    if (from != to && !Cancel(edges, (to, from)))
                    {
                        edges[(from, to)] = edges.GetValueOrDefault((from, to)) + 1;
                    }
                }
            }
        }

        List<IReadOnlyList<P2>> loops = [.. Loops(edges).Select(loop => (IReadOnlyList<P2>)[.. loop.Select(i => points[i])])];
        if (loops.Count == 0)
        {
            return null;
        }

        IReadOnlyList<P2> outer = loops.MaxBy(loop => Math.Abs(Outline.SignedArea(loop)))!;
        double area = Outline.SignedArea(outer);
        List<IReadOnlyList<P2>> others =
            [.. loops.Where(l => l != outer && Math.Abs(Outline.SignedArea(l)) > 1e-3 * Math.Abs(area))];
        return others.All(l => Outline.SignedArea(l) * area < 0) ? Outline.Create(outer, others) : null;
    }

    private static bool Cancel(Dictionary<(int From, int To), int> edges, (int From, int To) edge)
    {
        if (!edges.TryGetValue(edge, out int count))
        {
            return false;
        }

        if (count == 1)
        {
            edges.Remove(edge);
        }
        else
        {
            edges[edge] = count - 1;
        }

        return true;
    }

    /// <summary>Strings edges together into closed loops. Edges that lead nowhere are dropped.</summary>
    private static List<List<int>> Loops(Dictionary<(int From, int To), int> edges)
    {
        ILookup<int, int> leaving = edges.ToLookup(e => e.Key.From, e => e.Key.To);
        Dictionary<int, Stack<int>> next = leaving.ToDictionary(g => g.Key, g => new Stack<int>(g));
        List<List<int>> loops = [];
        foreach (int start in next.Keys)
        {
            while (next[start].Count > 0)
            {
                List<int> loop = [start];
                int at = next[start].Pop();
                while (at != start && next.TryGetValue(at, out Stack<int>? onward) && onward.Count > 0)
                {
                    loop.Add(at);
                    at = onward.Pop();
                }

                if (at == start)
                {
                    loops.Add(loop);
                }
            }
        }

        return loops;
    }

    private static bool OnOutline(Outline outline, IReadOnlyList<P2> points, Action<long> spend)
    {
        List<IReadOnlyList<P2>> loops = [outline.Outer, .. outline.Holes];
        spend((long)points.Count * loops.Sum(loop => loop.Count));
        double tolerance = 1e-4 + 0.002 * Math.Max(outline.Size.X, outline.Size.Y);
        return points.All(p => loops.Any(loop => Outline.Distance(loop, p) <= tolerance));
    }

    /// <summary>Where the line through the centroid leaves the body, if the end is a single plane.</summary>
    private static double? End(Mesh mesh, List<Face> faces, Vec3 centre, Vec3 axis)
    {
        if (faces.Count == 0)
        {
            return null;
        }

        Vec3 normal = mesh.AreaVector(faces[0]).Normalized();
        Vec3 corner = mesh.Vertices[faces[0].Loops[0][0]];
        bool plane = faces.All(face => face.Loops[0].All(i => Math.Abs((mesh.Vertices[i] - corner).Dot(normal)) < 1e-4));
        return plane ? (corner - centre).Dot(normal) / axis.Dot(normal) : null;
    }
}
