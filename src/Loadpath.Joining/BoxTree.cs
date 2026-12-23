using Loadpath.Model;

namespace Loadpath.Joining;

/// <summary>A box along the global axes.</summary>
internal readonly record struct Box(Vec3 Low, Vec3 High)
{
    public static Box Around(Vec3 a, Vec3 b) => new(
        new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z)),
        new(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z)));

    public Box Grow(double by) => Grow(new Vec3(by, by, by));

    public Box Grow(Vec3 by) => new(Low - by, High + by);

    public Box With(Box other) => new(
        new(Math.Min(Low.X, other.Low.X), Math.Min(Low.Y, other.Low.Y), Math.Min(Low.Z, other.Low.Z)),
        new(Math.Max(High.X, other.High.X), Math.Max(High.Y, other.High.Y), Math.Max(High.Z, other.High.Z)));

    public bool Overlaps(in Box other) =>
        Low.X <= other.High.X && other.Low.X <= High.X &&
        Low.Y <= other.High.Y && other.Low.Y <= High.Y &&
        Low.Z <= other.High.Z && other.Low.Z <= High.Z;
}

/// <summary>Finds which of many boxes overlap a given one, by halving the set again and again.</summary>
internal sealed class BoxTree
{
    private const int LeafSize = 8;

    private readonly Box[] boxes;
    private readonly int[] order;
    private readonly List<(Box Bounds, int From, int Count, int Right)> branches = [];

    public BoxTree(IEnumerable<Box> boxes)
    {
        this.boxes = [.. boxes];
        order = [.. Enumerable.Range(0, this.boxes.Length)];
        if (order.Length > 0)
            Split(0, order.Length);
    }

    /// <summary>Indices of the overlapping boxes, in ascending order.</summary>
    public List<int> Find(Box where)
    {
        var found = new List<int>();
        if (branches.Count > 0)
            Collect(0, where, found);
        found.Sort();
        return found;
    }

    private void Collect(int branch, in Box where, List<int> found)
    {
        (Box bounds, int from, int count, int right) = branches[branch];
        if (!bounds.Overlaps(where))
            return;
        if (right == 0)
        {
            foreach (int i in order.AsSpan(from, count))
            {
                if (boxes[i].Overlaps(where))
                    found.Add(i);
            }

            return;
        }

        Collect(branch + 1, where, found);
        Collect(right, where, found);
    }

    private void Split(int from, int count)
    {
        Box bounds = boxes[order[from]];
        foreach (int i in order.AsSpan(from, count))
            bounds = bounds.With(boxes[i]);

        int branch = branches.Count;
        branches.Add((bounds, from, count, 0));
        if (count <= LeafSize)
            return;

        Vec3 size = bounds.High - bounds.Low;
        Func<Box, double> middle = size.X >= size.Y && size.X >= size.Z ? b => b.Low.X + b.High.X
            : size.Y >= size.Z ? b => b.Low.Y + b.High.Y
            : b => b.Low.Z + b.High.Z;
        int[] part = order[from..(from + count)];
        double[] keys = Array.ConvertAll(part, i => middle(boxes[i]));
        Array.Sort(keys, part);
        part.CopyTo(order, from);

        int half = count / 2;
        Split(from, half);
        branches[branch] = (bounds, from, count, branches.Count);
        Split(from + half, count - half);
    }
}
