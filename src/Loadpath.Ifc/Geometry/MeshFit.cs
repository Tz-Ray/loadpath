using Loadpath.Model;

namespace Loadpath.Ifc;

/// <summary>What was made of a body that is given only by its faces.</summary>
/// <param name="Prismatic">
/// Whether every vertex lies on the outline of the section. What is missing from the prism of that section is then in the cuts of
/// the member: slanted ends as planes, and openings, notches and gaps as everything that lies outside the body.
/// </param>
/// <param name="Volume">Volume of the material, or null if the faces do not close, so that nothing can be said about it.</param>
internal sealed record MeshMember(Straight Member, bool Prismatic, double? Volume)
{
    /// <summary>Whether the body fills its section from one end to the other.</summary>
    public bool Whole => Prismatic && Member.Cuts.All(cut => cut.IsEnd);
}

/// <summary>Fits a straight member to a mesh.</summary>
/// <remarks>
/// Side faces of a prism are parallel to its axis, so the axis is the direction that the face normals avoid. Seen along that
/// axis, the faces on one side of any place cover the section at that place exactly once, whatever the shape of the end; edges
/// between two of them cancel and what remains is the outline. An opening adds faces that look at each other, so the section is
/// tried at several places, and the largest one that the whole body fits into counts.
/// </remarks>
internal static class MeshFit
{
    /// <summary>Sine of the angle up to which a face still counts as parallel to the axis.</summary>
    private const double SideFace = 0.05;

    /// <summary>Vertices this close together, in metres and seen along the axis, are one corner of the section.</summary>
    private const double SamePoint = 1e-4;

    /// <summary>At how many places the section is looked at. A lattice has more, but no section that it fits into.</summary>
    private const int MostPlaces = 16;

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
        if (high - low < SamePoint)
        {
            return null;
        }

        (Face Face, double Low, double High)[] across =
            [.. mesh.Faces.Where(face => Math.Abs(mesh.AreaVector(face).Dot(axis)) > SideFace * mesh.AreaVector(face).Length)
                .Select(face => (face, face.Loops[0].Min(i => along[i]), face.Loops[0].Max(i => along[i])))];
        Outline? outline = null;
        foreach (double at in Open(across.Select(face => (face.Low, face.High)), low, high))
        {
            List<Face> below = [.. across.Where(face => face.High < at).Select(face => face.Face)];
            spend(below.Sum(face => face.Loops.Sum(loop => (long)loop.Length)));
            Outline? found = Covered(below, place, grid.Points, asDrawn: true) ?? Covered(below, place, grid.Points, asDrawn: false);
            if (found is not null && found.Area > 1.001 * (outline?.Area ?? 0) && OnOutline(found, grid.Points, spend))
            {
                outline = found;
            }
        }

        bool prismatic = outline is not null;
        outline ??= Outline.Create(Outline.Hull(grid.Points), []);
        if (outline is null)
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
        var first = Cut.Behind(centre + low * axis, -axis);
        var last = Cut.Behind(centre + high * axis, axis);
        if (prismatic)
        {
            first = End(mesh, across.Select(face => face.Face), centre, -axis, spend) ?? first;
            last = End(mesh, across.Select(face => face.Face), centre, axis, spend) ?? last;
        }

        PlacedSection section = prismatic ? Sections.FromOutline(outline, plane) : Sections.Bare(outline, plane);
        (double Volume, IReadOnlyList<IReadOnlyList<Face>> Pieces)? closed = MeshVolume.Of(mesh, spend);
        Straight member = Straight.Create(Crossing(first), Crossing(last), section, outline.Area);
        return new MeshMember(member with { Cuts = Missing() }, prismatic, closed?.Volume);

        Vec3 Crossing(Cut end) => centre + (end.Point - centre).Dot(end.Inwards!.Value) / axis.Dot(end.Inwards.Value) * axis;

        IReadOnlyList<(Cut, bool)> Missing()
        {
            (Cut, bool)[] ends = [(first, true), (last, true)];
            bool plain = mesh.Faces.All(face => IsAlong(face) || Ends(first, face) || Ends(last, face));
            if (prismatic && plain)
            {
                return axis.Cross(first.Inwards!.Value).Length + axis.Cross(last.Inwards!.Value).Length < 1e-6 ? [] : ends;
            }

            if (closed is null)
            {
                return [];
            }

            var body = new DrawnBody(mesh, closed.Value.Pieces, plane, outline, Tolerance(outline), spend);
            var outside = new Cut(origin, null, plane.Inverse(), [], false) { Outside = body };
            return prismatic ? [.. ends, (outside, false)] : [(outside, false)];
        }

        bool IsAlong(Face face) => Math.Abs(mesh.AreaVector(face).Dot(axis)) <= 1e-6 * mesh.AreaVector(face).Length;

        bool Ends(Cut end, Face face) =>
            face.Loops[0].All(i => Math.Abs((mesh.Vertices[i] - end.Point).Dot(end.Inwards!.Value)) < SamePoint);
    }

    /// <summary>The middles of the stretches that no face crosses, the longest one first.</summary>
    private static IEnumerable<double> Open(IEnumerable<(double Low, double High)> faces, double low, double high)
    {
        List<(double From, double To)> open = [];
        double reached = low;
        foreach ((double from, double to) in faces.Order().Append((high, high)))
        {
            if (from - reached > SamePoint)
            {
                open.Add((reached, from));
            }

            reached = Math.Max(reached, to);
        }

        return open.OrderByDescending(part => part.To - part.From).Take(MostPlaces).Select(part => (part.From + part.To) / 2);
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
        return others.All(l => Outline.SignedArea(l) * area < 0 && l.All(Within)) ? Outline.Create(outer, others) : null;

        bool Within(P2 p) => Outline.Contains(outer, p) || Outline.Distance(outer, p) < SamePoint;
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
        return points.All(p => loops.Any(loop => Outline.Distance(loop, p) <= Tolerance(outline)));
    }

    /// <summary>How far a corner may lie beside the outline.</summary>
    private static double Tolerance(Outline outline) => 1e-4 + 0.002 * Math.Max(outline.Size.X, outline.Size.Y);

    /// <summary>
    /// The plane in which the line through the centroid leaves the body: a face at that end that has the whole body behind it.
    /// </summary>
    private static Cut? End(Mesh mesh, IEnumerable<Face> faces, Vec3 centre, Vec3 outwards, Action<long> spend)
    {
        Cut? end = null;
        double nearest = double.PositiveInfinity;
        foreach (Face face in faces)
        {
            Vec3 normal = mesh.AreaVector(face).Normalized();
            normal = normal.Dot(outwards) > 0 ? normal : -normal;
            Vec3 corner = mesh.Vertices[face.Loops[0][0]];
            double at = (corner - centre).Dot(normal) / outwards.Dot(normal);
            if (at < nearest - SamePoint)
            {
                int behind = 0;
                while (behind < mesh.Vertices.Count && (mesh.Vertices[behind] - corner).Dot(normal) < SamePoint)
                {
                    behind++;
                }

                spend(behind);
                if (behind == mesh.Vertices.Count)
                {
                    (end, nearest) = (Cut.Behind(corner, normal), at);
                }
            }
        }

        return end;
    }
}
