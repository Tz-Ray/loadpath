using Loadpath.Model;

namespace Loadpath.Ifc;

/// <summary>Measures how much material the faces of a mesh enclose.</summary>
/// <remarks>
/// In many files the faces look in any direction, so neighbours are first turned to agree with each other. Bars that touch have
/// their ends drawn twice; such a pair of faces encloses nothing and is taken out, which makes one piece of the two bars. Pieces
/// that merely share an edge stay apart, because more than two faces meet there.
/// </remarks>
internal static class MeshVolume
{
    /// <returns>The sum over all pieces, or null if one of them has a gap.</returns>
    public static double? Of(Mesh mesh)
    {
        int[] corner = Corners(mesh.Vertices);
        double volume = 0;
        foreach (IReadOnlyList<Face> shell in mesh.Shells)
        {
            if (OfShell(mesh.Vertices, Unpaired(shell.Select(face => Sound(mesh, face, corner)))) is not double part)
            {
                return null;
            }

            volume += part;
        }

        return volume;
    }

    /// <summary>Files often repeat a corner for each face, so corners are told apart by where they are.</summary>
    private static int[] Corners(IReadOnlyList<Vec3> vertices)
    {
        Dictionary<Vec3, int> known = [];
        int[] corner = new int[vertices.Count];
        for (int i = 0; i < corner.Length; i++)
        {
            known.TryAdd(vertices[i], i);
            corner[i] = known[vertices[i]];
        }

        return corner;
    }

    /// <summary>The same face with its holes running against its outside.</summary>
    private static Face Sound(Mesh mesh, Face face, int[] corner)
    {
        Vec3 outside = mesh.AreaVector(new Face([face.Loops[0]]));
        IEnumerable<int[]> loops = face.Loops.Select((loop, i) =>
            i > 0 && mesh.AreaVector(new Face([loop])).Dot(outside) > 0 ? [.. loop.Reverse()] : loop);
        return new Face([.. loops.Select(loop => loop.Select(vertex => corner[vertex]).ToArray())]);
    }

    /// <summary>The faces without those that lie on each other.</summary>
    private static List<Face> Unpaired(IEnumerable<Face> faces)
    {
        Dictionary<string, Face> single = [];
        foreach (Face face in faces)
        {
            string corners = string.Join(' ', face.Loops.SelectMany(loop => loop).Distinct().Order());
            if (!single.Remove(corners))
            {
                single.Add(corners, face);
            }
        }

        return [.. single.Values];
    }

    private static double? OfShell(IReadOnlyList<Vec3> vertices, List<Face> faces)
    {
        List<Edge>[] edges = [.. faces.Select(Edges)];
        ILookup<(int, int), (int Face, bool Forward)> meeting = edges
            .SelectMany((list, face) => list.Select(edge => (edge.Ends, Use: (face, edge.Forward))))
            .ToLookup(pair => pair.Ends, pair => pair.Use);

        double volume = 0;
        int[] turned = new int[faces.Count];
        for (int first = 0; first < faces.Count; first++)
        {
            if (turned[first] != 0)
            {
                continue;
            }

            // One piece: everything that can be reached over edges where exactly two faces meet.
            double piece = 0;
            Dictionary<(int, int), int> balance = [];
            Vec3 origin = vertices[faces[first].Loops[0][0]];
            Stack<int> next = new([first]);
            turned[first] = 1;
            while (next.TryPop(out int at))
            {
                piece += turned[at] * SignedVolume(vertices, faces[at], origin);
                foreach (Edge edge in edges[at])
                {
                    int direction = edge.Forward ? turned[at] : -turned[at];
                    balance[edge.Ends] = balance.GetValueOrDefault(edge.Ends) + direction;
                    (int Face, bool Forward)[] uses = [.. meeting[edge.Ends].Take(3)];
                    if (uses.Length != 2)
                    {
                        continue;
                    }

                    (int neighbour, bool forward) = uses[0].Face == at ? uses[1] : uses[0];
                    if (turned[neighbour] == 0)
                    {
                        // Seen from two faces that agree, their common edge runs in opposite directions.
                        turned[neighbour] = forward ? -direction : direction;
                        next.Push(neighbour);
                    }
                }
            }

            if (balance.Values.Any(sum => sum != 0))
            {
                return null;
            }

            volume += Math.Abs(piece);
        }

        return volume;
    }

    private static List<Edge> Edges(Face face)
    {
        List<Edge> edges = [];
        foreach (int[] loop in face.Loops)
        {
            for (int i = 0, j = loop.Length - 1; i < loop.Length; j = i++)
            {
                if (loop[j] != loop[i])
                {
                    edges.Add(new Edge((Math.Min(loop[j], loop[i]), Math.Max(loop[j], loop[i])), loop[j] < loop[i]));
                }
            }
        }

        return edges;
    }

    /// <summary>The volume between a face and a point, positive if the face looks away from it.</summary>
    private static double SignedVolume(IReadOnlyList<Vec3> vertices, Face face, Vec3 from)
    {
        double sum = 0;
        foreach (int[] loop in face.Loops)
        {
            Vec3 a = vertices[loop[0]] - from;
            for (int i = 1; i + 1 < loop.Length; i++)
            {
                sum += a.Dot((vertices[loop[i]] - from).Cross(vertices[loop[i + 1]] - from));
            }
        }

        return sum / 6;
    }

    /// <param name="Ends">Both corners, the smaller number first.</param>
    /// <param name="Forward">Whether the face runs from the first to the second.</param>
    private readonly record struct Edge((int, int) Ends, bool Forward);
}
