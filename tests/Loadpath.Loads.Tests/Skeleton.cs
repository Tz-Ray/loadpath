using Loadpath.Model;

namespace Loadpath.Loads.Tests;

/// <summary>Builds small frames of beams and columns from points. Points at Z = 0 stand on the ground.</summary>
internal sealed class Skeleton
{
    public static readonly Section Section = new("any", 0.01, 1e-4, 1e-5, 1e-6);
    public static readonly Material Steel = new("steel", 200e9, 77e9, 7850);

    private readonly List<Node> nodes = [];
    private readonly List<Member> members = [];

    public AnalysisModel Frame => new([.. nodes], [.. members], [], []);

    /// <summary>A beam or, if its name starts with "c", a column or a brace.</summary>
    public Skeleton Add(string name, Vec3 from, Vec3 to)
    {
        members.Add(new Member(name, Node(from), Node(to), Section, Steel, from.X == to.X && from.Y == to.Y ? Vec3.UnitX : Vec3.UnitZ));
        return this;
    }

    public Skeleton Without(params string[] names)
    {
        Assert.All(names, n => Assert.Contains(members, m => m.Id == n));
        members.RemoveAll(m => names.Contains(m.Id));
        nodes.RemoveAll(n => members.All(m => m.Start != n.Id && m.End != n.Id));
        return this;
    }

    public LoadedFrame Load(LoadingOptions options) => Loading.Apply(Frame, m => m.Id[0] != 'c', _ => null, options);

    /// <summary>Beams around a rectangle, "name0" along X at the lower Y and then anticlockwise.</summary>
    public Skeleton Ring(string name, double x, double y, double z, double length, double width)
    {
        Vec3[] p = [new(x, y, z), new(x + length, y, z), new(x + length, y + width, z), new(x, y + width, z)];
        for (int i = 0; i < 4; i++)
        {
            Add($"{name}{i}", p[i], p[(i + 1) % 4]);
        }
        return this;
    }

    /// <summary>Columns under the corners of a rectangle.</summary>
    public Skeleton Posts(string name, double x, double y, double from, double to, double length, double width)
    {
        Vec3[] p = [new(x, y, 0), new(x + length, y, 0), new(x + length, y + width, 0), new(x, y + width, 0)];
        for (int i = 0; i < 4; i++)
        {
            Add($"c{name}{i}", p[i] + from * Vec3.UnitZ, p[i] + to * Vec3.UnitZ);
        }
        return this;
    }

    /// <summary>Two storeys of 4 m on a square of 6 m. The beams of the floor are "f0" to "f3", those of the roof "r0" to "r3".</summary>
    public static Skeleton Box() => new Skeleton().Posts("low", 0, 0, 0, 4, 6, 6).Posts("high", 0, 0, 4, 8, 6, 6).Ring("f", 0, 0, 4, 6, 6).Ring("r", 0, 0, 8, 6, 6);

    /// <summary>A hall of 30 by 20 m, 10 m high, with a row of columns in the middle.</summary>
    public static Skeleton Hall()
    {
        Skeleton hall = new();
        for (int x = 0; x <= 30; x += 6)
        {
            for (int y = 0; y <= 20; y += 10)
            {
                hall.Add($"c{x},{y}", new(x, y, 0), new(x, y, 10));
                if (x < 30)
                {
                    hall.Add($"x{x},{y}", new(x, y, 10), new(x + 6, y, 10));
                }
                if (y < 20)
                {
                    hall.Add($"y{x},{y}", new(x, y, 10), new(x, y + 10, 10));
                }
            }
        }
        return hall;
    }

    private string Node(Vec3 p)
    {
        if (nodes.Find(n => (n.Position - p).Length < 1e-6) is Node known)
        {
            return known.Id;
        }
        nodes.Add(new Node($"n{nodes.Count}", p, p.Z == 0 ? Freedoms.All : Freedoms.None));
        return nodes[^1].Id;
    }

    /// <summary>The force of a load case, or nothing if there is no such case.</summary>
    public static Vec3 Sum(LoadedFrame frame, string name, Func<string, bool>? member = null)
    {
        Vec3 sum = Vec3.Zero;
        foreach (Load load in frame.Model.Cases.SingleOrDefault(c => c.Name == name)?.Loads ?? [])
        {
            sum += load switch
            {
                NodeLoad n => n.Force,
                LineLoad l => member is null || member(l.Member) ? (l.To - l.From) / 2 * (l.AtFrom + l.AtTo) : Vec3.Zero,
                _ => throw new NotSupportedException(),
            };
        }
        return sum;
    }
}
