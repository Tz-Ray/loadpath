using Loadpath.Model;

namespace Loadpath.Ifc;

/// <summary>A flat face: loops of vertex numbers, the outside first and then the holes.</summary>
internal sealed record Face(IReadOnlyList<int[]> Loops);

/// <summary>A body given by its faces. Each shell is a separate piece.</summary>
internal sealed record Mesh(IReadOnlyList<Vec3> Vertices, IReadOnlyList<IReadOnlyList<Face>> Shells)
{
    public IEnumerable<Face> Faces => Shells.SelectMany(shell => shell);

    /// <summary>The body between an outline and its copy at another place.</summary>
    public static Mesh Prism(Outline outline, Affine plane, Vec3 extrusion)
    {
        List<Vec3> vertices = [];
        List<int[]> bottom = [];
        List<Face> faces = [];
        foreach (IReadOnlyList<P2> loop in outline.Holes.Prepend(outline.Outer))
        {
            int first = vertices.Count;
            int count = loop.Count;
            vertices.AddRange(loop.Select(plane.Point));
            vertices.AddRange(loop.Select(p => plane.Point(p) + extrusion));
            bottom.Add([.. Enumerable.Range(first, count).Reverse()]);
            for (int i = 0; i < count; i++)
            {
                int next = (i + 1) % count;
                faces.Add(new Face([[first + i, first + next, first + count + next, first + count + i]]));
            }
        }

        faces.Add(new Face(bottom));
        faces.Add(new Face([.. bottom.Select(loop => loop.Reverse().Select(i => i + loop.Length).ToArray())]));
        return new Mesh(vertices, [faces]);
    }

    public static Mesh Together(IReadOnlyList<Mesh> meshes)
    {
        List<Vec3> vertices = [];
        List<IReadOnlyList<Face>> shells = [];
        foreach (Mesh mesh in meshes)
        {
            int shift = vertices.Count;
            vertices.AddRange(mesh.Vertices);
            shells.AddRange(mesh.Shells.Select(shell =>
                shell.Select(face => new Face([.. face.Loops.Select(loop => loop.Select(i => i + shift).ToArray())])).ToList()));
        }

        return new Mesh(vertices, shells);
    }

    public Mesh Moved(Affine by) => this with { Vertices = [.. Vertices.Select(by.Point)] };

    /// <summary>Perpendicular to a face, as long as the face is large.</summary>
    public Vec3 AreaVector(Face face)
    {
        Vec3 twice = Vec3.Zero;
        foreach (int[] loop in face.Loops)
        {
            for (int i = 1; i + 1 < loop.Length; i++)
            {
                twice += (Vertices[loop[i]] - Vertices[loop[0]]).Cross(Vertices[loop[i + 1]] - Vertices[loop[0]]);
            }
        }

        return twice / 2;
    }
}
