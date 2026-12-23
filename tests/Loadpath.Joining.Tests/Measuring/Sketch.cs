using Loadpath.Model;

namespace Loadpath.Joining.Tests.Measuring;

/// <summary>A generated building as a file would show it, and what is really joined in it.</summary>
/// <param name="Strangers">Pairs of members that come close but must not be joined.</param>
internal sealed record Drawing(PhysicalModel Model, Truth Truth, IReadOnlyList<(string, string)> Strangers);

/// <summary>
/// Collects members and the joints they really have, and draws them badly: cut back from the joint, rounded, and with every end
/// off by a random error.
/// </summary>
/// <param name="sloppiness">Standard deviation of the error of each coordinate of each member end, in metres.</param>
/// <param name="cutBack">Whether members stop where the real ones do, or run on to the working points.</param>
internal sealed class Sketch(Random random, double sloppiness, bool cutBack = true)
{
    private readonly double rounding = sloppiness == 0 ? 0.001 : random.Pick(0.001, 0.005, 0.010);
    private readonly List<PhysicalMember> members = [];
    private readonly Dictionary<string, List<string>> joints = [];
    private readonly List<string> bases = [];
    private readonly List<(string, string)> strangers = [];

    public Random Random => random;

    public int Count => members.Count;

    /// <summary>Identifiers of what was drawn so far.</summary>
    public IEnumerable<string> Members => members.Select(m => m.Id);

    /// <summary>Draws a member between two working points.</summary>
    /// <param name="cutFrom">How much of the member is missing at its start.</param>
    /// <param name="at">Names of the joints this member is in. Members that use the same name are joined.</param>
    public string Draw(
        MemberRole role, SectionShape shape, Vec3 from, Vec3 to, Vec3 up, double cutFrom, double cutTo,
        params ReadOnlySpan<string> at)
    {
        string id = Convert.ToHexString(BitConverter.GetBytes(random.NextInt64()));
        Vec3 along = (to - from).Normalized();
        if (!cutBack)
            (cutFrom, cutTo) = (0, 0);
        members.Add(new(id, "", role, Blur(from + cutFrom * along), Blur(to - cutTo * along), up, shape, null, null, null, null,
            []));
        foreach (string joint in at)
            Join(joint, id);
        return id;
    }

    public void Join(string joint, string member)
    {
        if (!joints.TryGetValue(joint, out List<string>? list))
            joints.Add(joint, list = []);
        if (!list.Contains(member))
            list.Add(member);
    }

    /// <summary>
    /// Whether something this thick would clash with nothing drawn so far, except with one member that is left to the caller.
    /// </summary>
    public bool HasRoom(Vec3 from, Vec3 to, double size, string except) =>
        members.TrueForAll(m =>
            m.Id == except || Distance(from, to, m.Start, m.End) > (size + Sections.Size(m.Shape)) / 2 + 0.03);

    /// <summary>
    /// Shortest distance between two segments, close enough for this purpose: the nearest of many pairs of points.
    /// </summary>
    private static double Distance(Vec3 a, Vec3 b, Vec3 c, Vec3 d)
    {
        double shortest = double.PositiveInfinity;
        const int Steps = 200;
        Vec3 along = d - c;
        for (int i = 0; i <= Steps; i++)
        {
            Vec3 point = a + (double)i / Steps * (b - a);
            double at = Math.Clamp((point - c).Dot(along) / along.Dot(along), 0, 1);
            shortest = Math.Min(shortest, (point - c - at * along).Length);
        }

        return shortest;
    }

    public void StandOnGround(string member) => bases.Add(member);

    public void KeepApart(string a, string b) => strangers.Add((a, b));

    /// <summary>Puts the building somewhere, turned somehow, with its members in no particular order.</summary>
    public Drawing Finish()
    {
        double turn = random.Between(0, 2 * Math.PI);
        (double sine, double cosine) = Math.SinCos(turn);
        Vec3 place = new(random.Between(-500, 500), random.Between(-500, 500), random.Between(-10, 100));
        PhysicalMember[] placed =
            [.. members.Select(m => m with { Start = Turn(m.Start) + place, End = Turn(m.End) + place, Up = Turn(m.Up) })];
        random.Shuffle(placed);
        return new(
            new("generated", "none", placed, placed.Length, []),
            new([.. joints.Values.Where(j => j.Count > 1)], bases),
            strangers);

        Vec3 Turn(Vec3 v) => new(cosine * v.X - sine * v.Y, sine * v.X + cosine * v.Y, v.Z);
    }

    private Vec3 Blur(Vec3 point)
    {
        // One end in fifty is off by much more than the rest: somebody was in a hurry.
        double error = random.NextDouble() < 0.02 ? 4 * sloppiness : sloppiness;
        return new(Round(point.X + error * random.Normal()), Round(point.Y + error * random.Normal()),
            Round(point.Z + error * random.Normal()));

        double Round(double x) => Math.Round(x / rounding) * rounding;
    }
}

internal static class RandomExtensions
{
    public static double Between(this Random random, double low, double high) => low + (high - low) * random.NextDouble();

    public static bool Chance(this Random random, double probability) => random.NextDouble() < probability;

    public static T Pick<T>(this Random random, params ReadOnlySpan<T> from) => from[random.Next(from.Length)];

    public static double Normal(this Random random) =>
        Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble());
}
