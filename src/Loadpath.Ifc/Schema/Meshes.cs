using Loadpath.Model;

namespace Loadpath.Ifc;

/// <summary>Reads bodies that are given by their faces: Breps, surface models and tessellations.</summary>
internal sealed class Meshes(IfcData data, Curves curves)
{
    /// <summary>The mesh of an item, or null if it is not of this kind.</summary>
    public Mesh? Read(StepRecord item) => item.Type switch
    {
        "IFCFACETEDBREP" or "IFCADVANCEDBREP" => Shells([data.Require(item, 0)]),
        "IFCFACETEDBREPWITHVOIDS" or "IFCADVANCEDBREPWITHVOIDS" => WithoutCavities(item),
        "IFCFACEBASEDSURFACEMODEL" or "IFCSHELLBASEDSURFACEMODEL" =>
            Shells([.. item[0].Items.Select(data.Follow).OfType<StepRecord>()]),
        "IFCTRIANGULATEDFACESET" => Triangles(item),
        "IFCPOLYGONALFACESET" => Polygons(item),
        _ => null,
    };

    private Mesh WithoutCavities(StepRecord item)
    {
        data.Remarks.Differs("cavities-ignored", $"the body has {item[1].Items.Count} cavities inside, which are taken as solid");
        return Shells([data.Require(item, 0)]);
    }

    private Mesh Shells(List<StepRecord> shells)
    {
        var vertices = new List<Vec3>();
        var numbers = new Dictionary<long, int>();
        var faces = new List<IReadOnlyList<Face>>();
        int missing = 0;
        foreach (StepRecord shell in shells)
        {
            List<Face> pieces = [];
            foreach (StepValue value in shell[0].Items)
            {
                StepRecord? face = data.Follow(value);
                List<int[]> loops = [.. (face?[0].Items ?? []).Select(bound => Loop(data.Follow(bound), vertices, numbers))
                    .Where(loop => loop.Length >= 3)];
                if (loops.Count > 0)
                {
                    pieces.Add(new Face(loops));
                }
                else
                {
                    missing++;
                }
            }

            faces.Add(pieces);
        }

        if (missing > 0)
        {
            data.Remarks.Differs("faces-missing", $"{missing} faces of the body could not be read");
        }

        return new Mesh(vertices, faces);
    }

    private int[] Loop(StepRecord? bound, List<Vec3> vertices, Dictionary<long, int> numbers)
    {
        if (bound is null || data.Follow(bound[0]) is not StepRecord loop)
        {
            return [];
        }

        data.Spend(loop[0].Items.Count);
        List<int> corners = [];
        foreach (StepRecord part in loop[0].Items.Select(data.Follow).OfType<StepRecord>())
        {
            if (loop.Type == "IFCPOLYLOOP")
            {
                corners.Add(Number(part, () => data.Point(part), vertices, numbers));
            }
            else if (loop.Type == "IFCEDGELOOP")
            {
                AddEdge(part, corners, vertices, numbers);
            }
        }

        // Faces share corners; the drawing direction of this face alone may be turned round by its bound.
        return IfcData.Flag(bound, 1) ? [.. corners] : [.. Enumerable.Reverse(corners)];
    }

    /// <summary>Adds the start of an edge, and points along it if it is an arc.</summary>
    private void AddEdge(StepRecord oriented, List<int> corners, List<Vec3> vertices, Dictionary<long, int> numbers)
    {
        StepRecord edge = data.Require(oriented, 2);
        StepRecord start = data.Require(edge, 0);
        StepRecord end = data.Require(edge, 1);
        bool forward = IfcData.Flag(oriented, 3);
        StepRecord first = forward ? start : end;
        corners.Add(Number(first, () => Corner(first), vertices, numbers));
        IReadOnlyList<Vec3> between = edge.Type == "IFCEDGECURVE"
            ? curves.Between(data.Require(edge, 2), Corner(start), Corner(end), IfcData.Flag(edge, 3))
            : [];
        foreach (Vec3 point in forward ? between : between.Reverse())
        {
            corners.Add(vertices.Count);
            vertices.Add(point);
        }
    }

    private Vec3 Corner(StepRecord vertex) => data.Point(data.Require(vertex, 0));

    private static int Number(StepRecord point, Func<Vec3> read, List<Vec3> vertices, Dictionary<long, int> numbers)
    {
        if (!numbers.TryGetValue(point.Id, out int number))
        {
            numbers[point.Id] = number = vertices.Count;
            vertices.Add(read());
        }

        return number;
    }

    private Mesh Triangles(StepRecord set)
    {
        List<Vec3> vertices = Coordinates(set);
        Func<StepValue, int> number = Numbering(set, vertices.Count, 4);
        data.Spend(set[3].Items.Count);
        return new Mesh(vertices, [[.. set[3].Items.Select(corners => new Face([[.. corners.Items.Select(number)]]))
            .Where(face => face.Loops[0].Length >= 3)]]);
    }

    private Mesh Polygons(StepRecord set)
    {
        List<Vec3> vertices = Coordinates(set);
        Func<StepValue, int> number = Numbering(set, vertices.Count, 3);
        List<Face> faces = [];
        foreach (StepRecord face in set[2].Items.Select(data.Follow).OfType<StepRecord>())
        {
            List<int[]> loops = [.. face[1].Items.Select(hole => hole.Items).Prepend(face[0].Items)
                .Select(loop => loop.Select(number).ToArray()).Where(loop => loop.Length >= 3)];
            data.Spend(loops.Sum(loop => (long)loop.Length));
            if (loops.Count > 0)
            {
                faces.Add(new Face(loops));
            }
        }

        return new Mesh(vertices, [faces]);
    }

    private List<Vec3> Coordinates(StepRecord set)
    {
        StepRecord list = data.Require(set, 0);
        data.Spend(list[0].Items.Count);
        return [.. list[0].Items.Select(item => data.LengthUnit * IfcData.Coordinates(list, item))];
    }

    /// <summary>Reads vertex numbers, which count from 1 and may go through a second list.</summary>
    private static Func<StepValue, int> Numbering(StepRecord set, int count, int indirection)
    {
        IReadOnlyList<StepValue> through = set[indirection].Items;
        bool indirect = through.Count > 0 && through[0].Whole is not null;
        return value =>
        {
            long? number = value.Whole;
            if (indirect && number is long at)
            {
                number = at >= 1 && at <= through.Count ? through[(int)at - 1].Whole : null;
            }

            return number is long found && found >= 1 && found <= count
                ? (int)found - 1
                : throw new Unreadable("missing-part", $"{IfcData.Name(set)} refers to a point that is not in its list");
        };
    }
}
