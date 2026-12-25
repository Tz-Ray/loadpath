using System.Globalization;
using System.Text;

namespace Loadpath.Ifc.Tests;

/// <summary>A block across a member along z: its middle and size in the section, and where it starts and ends, in millimetres.</summary>
internal readonly record struct Block(double Y, double Depth, double From, double To, double Width = 300, double X = 0)
{
    public bool Holds(double x, double y, double z) =>
        Math.Abs(x - X) < Width / 2 && Math.Abs(y - Y) < Depth / 2 && z > From && z < To;
}

/// <summary>Writes bodies that are given by their faces, which are whatever separates what is filled from what is not.</summary>
internal static class Blocks
{
    /// <summary>The blocks of an IPE 300 without its fillets. Its depth runs along y.</summary>
    public static Block[] Ipe300(double length = 6000) =>
        [new(-144.65, 10.7, 0, length, 150), new(0, 278.6, 0, length, 7.1), new(144.65, 10.7, 0, length, 150)];

    /// <summary>An IfcFacetedBrep with this number. It takes as many of the next numbers as it needs.</summary>
    public static string Body(int id, IReadOnlyList<Block> filled, params Block[] missing)
    {
        double[][] borders =
        [
            Borders(b => (b.X - b.Width / 2, b.X + b.Width / 2)), Borders(b => (b.Y - b.Depth / 2, b.Y + b.Depth / 2)),
            Borders(b => (b.From, b.To)),
        ];
        int next = id + 2;
        var text = new StringBuilder();
        List<int> faces = [];
        Dictionary<(double, double, double), int> points = [];
        for (int axis = 0; axis < 3; axis++)
        {
            (int u, int v) = ((axis + 1) % 3, (axis + 2) % 3);
            int[] cell = new int[3];
            for (cell[axis] = 0; cell[axis] < borders[axis].Length; cell[axis]++)
            {
                for (cell[u] = 0; cell[u] < borders[u].Length - 1; cell[u]++)
                {
                    for (cell[v] = 0; cell[v] < borders[v].Length - 1; cell[v]++)
                    {
                        int[] before = [.. cell];
                        before[axis]--;
                        if (Filled(cell) != Filled(before))
                        {
                            Face(cell, u, v, turned: Filled(cell));
                        }
                    }
                }
            }
        }

        return $"#{id}=IFCFACETEDBREP(#{id + 1});#{id + 1}=IFCCLOSEDSHELL(({Numbers(faces)}));{text}";

        double[] Borders(Func<Block, (double, double)> sides) => [.. filled.Concat(missing).Select(sides)
            .SelectMany(side => new[] { side.Item1, side.Item2 }).Select(value => Math.Round(value, 6)).Distinct().Order()];

        bool Filled(int[] cell)
        {
            if (cell.Where((n, axis) => n < 0 || n > borders[axis].Length - 2).Any())
            {
                return false;
            }

            double[] middle = [.. cell.Select((n, axis) => (borders[axis][n] + borders[axis][n + 1]) / 2)];
            return filled.Any(Holds) && !missing.Any(Holds);

            bool Holds(Block block) => block.Holds(middle[0], middle[1], middle[2]);
        }

        void Face(int[] cell, int u, int v, bool turned)
        {
            List<int> corners = [];
            foreach ((int alongU, int alongV) in new[] { (0, 0), (1, 0), (1, 1), (0, 1) })
            {
                int[] corner = [.. cell];
                corner[u] += alongU;
                corner[v] += alongV;
                corners.Add(Point((borders[0][corner[0]], borders[1][corner[1]], borders[2][corner[2]])));
            }

            corners = turned ? [.. corners.AsEnumerable().Reverse()] : corners;
            text.Append(CultureInfo.InvariantCulture, $"#{next}=IFCPOLYLOOP(({Numbers(corners)}));");
            text.Append(CultureInfo.InvariantCulture, $"#{next + 1}=IFCFACEOUTERBOUND(#{next},.T.);#{next + 2}=IFCFACE((#{next + 1}));");
            faces.Add(next + 2);
            next += 3;
        }

        int Point((double X, double Y, double Z) at)
        {
            if (!points.TryGetValue(at, out int number))
            {
                points[at] = number = next++;
                text.Append(CultureInfo.InvariantCulture, $"#{number}=IFCCARTESIANPOINT(({at.X:0.0#####},{at.Y:0.0#####},{at.Z:0.0#####}));");
            }

            return number;
        }
    }

    private static string Numbers(IEnumerable<int> records) => string.Join(',', records.Select(number => $"#{number}"));
}
