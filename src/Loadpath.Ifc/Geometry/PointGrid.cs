namespace Loadpath.Ifc;

/// <summary>Gives the same number to points that lie within a tolerance of each other.</summary>
internal sealed class PointGrid(double tolerance)
{
    private readonly Dictionary<(long, long), List<int>> cells = [];
    private readonly List<P2> points = [];

    public IReadOnlyList<P2> Points => points;

    public int Add(P2 point)
    {
        long column = (long)Math.Floor(point.X / tolerance);
        long row = (long)Math.Floor(point.Y / tolerance);
        for (long x = column - 1; x <= column + 1; x++)
        {
            for (long y = row - 1; y <= row + 1; y++)
            {
                if (cells.TryGetValue((x, y), out List<int>? near)
                    && near.FindIndex(i => (points[i] - point).Length <= tolerance) is >= 0 and var found)
                {
                    return near[found];
                }
            }
        }

        if (!cells.TryGetValue((column, row), out List<int>? cell))
        {
            cells[(column, row)] = cell = [];
        }

        cell.Add(points.Count);
        points.Add(point);
        return points.Count - 1;
    }
}
