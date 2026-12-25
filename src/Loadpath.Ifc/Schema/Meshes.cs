using Loadpath.Model;

namespace Loadpath.Ifc;

/// <summary>Reads bodies that are given by their faces: Breps, surface models and tessellations.</summary>
internal sealed class Meshes(IfcData data, Placements placements, Curves curves)
{
    /// <summary>Corners this close together, in metres, are one when a bent face is seen along its straight lines.</summary>
    private const double SamePlace = 1e-5;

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
                    pieces.AddRange(Flat(face!, loops, vertices));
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

    /// <summary>A face as flat ones. Its edges were made of chords already, so a face that is bent one way becomes strips.</summary>
    private IEnumerable<Face> Flat(StepRecord face, List<int[]> loops, List<Vec3> vertices)
    {
        StepRecord? surface = data.Follow(face[1]);
        if (face.Type is not ("IFCADVANCEDFACE" or "IFCFACESURFACE") || surface?.Type == "IFCPLANE")
        {
            return [new Face(loops)];
        }

        Vec3? straight = surface?.Type switch
        {
            "IFCCYLINDRICALSURFACE" => placements.Axes(data.Require(surface, 0)).Z,
            "IFCSURFACEOFLINEAREXTRUSION" =>
                placements.OptionalAxes(surface, 1).Direction(IfcData.Direction(data.Require(surface, 2))),
            _ => null,
        };
        data.Spend(loops.Sum(loop => (long)loop.Length));
        if (straight is Vec3 direction && Strips(loops, vertices, direction) is IReadOnlyList<Face> strips)
        {
            return strips;
        }

        data.Remarks.Differs("curved-face", $"faces on {surface?.Type ?? "an unknown surface"} are taken as flat");
        return [new Face(loops)];
    }

    /// <summary>
    /// The strips of a face that is straight in one direction. Seen along it, each piece of an edge has to have one other piece
    /// of an edge behind it; if not, the result is null.
    /// </summary>
    private static IReadOnlyList<Face>? Strips(List<int[]> loops, List<Vec3> vertices, Vec3 straight)
    {
        Affine across = Affine.FromAxes(Vec3.Zero, straight, null);
        var places = new PointGrid(SamePlace);
        Dictionary<int, int> place = loops.SelectMany(loop => loop).Distinct()
            .ToDictionary(i => i, i => places.Add(new P2(vertices[i].Dot(across.X), vertices[i].Dot(across.Y))));
        Dictionary<(int, int), List<(int From, int To)>> edges = [];
        foreach (int[] loop in loops)
        {
            for (int i = 0, j = loop.Length - 1; i < loop.Length; j = i++)
            {
                (int a, int b) = (place[loop[j]], place[loop[i]]);
                if (a != b)
                {
                    (int, int) key = (Math.Min(a, b), Math.Max(a, b));
                    if (!edges.TryGetValue(key, out List<(int From, int To)>? pair))
                    {
                        edges[key] = pair = [];
                    }

                    pair.Add((loop[j], loop[i]));
                }
            }
        }

        if (edges.Count == 0 || edges.Values.Any(pair => pair.Count != 2))
        {
            return null;
        }

        // The second piece runs back in most files, and is turned round where it does not.
        return [.. edges.Values.Select(pair => place[pair[0].From] == place[pair[1].To] ? (pair[0], pair[1])
                : (pair[0], (From: pair[1].To, To: pair[1].From)))
            .Select(pair => new Face([[pair.Item1.From, pair.Item1.To, pair.Item2.From, pair.Item2.To]]))];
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
        data.Count(set, set[3].Items.Count);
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
