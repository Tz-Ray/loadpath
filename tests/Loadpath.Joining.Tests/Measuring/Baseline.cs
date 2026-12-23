using Loadpath.Model;

namespace Loadpath.Joining.Tests.Measuring;

/// <summary>
/// What most conversion scripts do, with one tolerance for the whole building. The plain form merges member ends that are
/// closer than the tolerance. The better form also snaps ends to the axes of other members within the tolerance.
/// </summary>
internal sealed class Baseline
{
    public static readonly IReadOnlyList<double> Tolerances = [0.02, 0.05, 0.1, 0.15, 0.2, 0.25, 0.3, 0.4, 0.5, 0.6, 0.8, 1.0];

    private readonly IReadOnlyList<PhysicalMember> members;

    /// <summary>Pairs of an end and an axis within the largest tolerance. Ends are numbered 2m and 2m + 1.</summary>
    private readonly List<(int End, int Member, double At, double Distance)> near = [];

    private readonly List<(int End, int Other, double Distance)> close = [];

    public Baseline(PhysicalModel model)
    {
        members = model.Members;
        double furthest = Tolerances[^1];
        for (int e = 0; e < 2 * members.Count; e++)
        {
            Vec3 point = End(e);
            for (int m = 0; m < members.Count; m++)
            {
                if (m == e / 2)
                    continue;
                PhysicalMember other = members[m];
                Vec3 along = other.End - other.Start;
                double at = Math.Clamp((point - other.Start).Dot(along) / along.Dot(along), 0, 1);
                double distance = (point - other.Start - at * along).Length;
                if (distance <= furthest)
                    near.Add((e, m, at * along.Length, distance));
            }

            for (int f = e + 1; f < 2 * members.Count; f++)
            {
                double distance = (point - End(f)).Length;
                if (distance <= furthest)
                    close.Add((e, f, distance));
            }
        }
    }

    public Truth Join(double tolerance, bool snapToAxes)
    {
        int ends = 2 * members.Count;
        int[] group = [.. Enumerable.Range(0, ends + near.Count)];
        foreach ((int e, int f, double distance) in close)
        {
            if (distance <= tolerance)
                Merge(e, f);
        }

        var on = new Dictionary<int, List<(double At, int Element)>>();
        for (int i = 0; snapToAxes && i < near.Count; i++)
        {
            (int e, int m, double at, double distance) = near[i];
            if (distance > tolerance)
                continue;
            Merge(e, ends + i);
            if (!on.TryGetValue(m, out List<(double, int)>? list))
                on.Add(m, list = [(0, 2 * m), ((members[m].End - members[m].Start).Length, 2 * m + 1)]);
            list.Add((at, ends + i));
        }

        foreach (List<(double At, int Element)> list in on.Values)
        {
            list.Sort();
            for (int i = 1; i < list.Count; i++)
            {
                if (list[i].At - list[i - 1].At <= tolerance)
                    Merge(list[i].Element, list[i - 1].Element);
            }
        }

        var joints = new Dictionary<int, HashSet<string>>();
        for (int e = 0; e < ends; e++)
            Put(e, e / 2);
        foreach ((int m, List<(double, int)> list) in on)
        {
            foreach ((_, int element) in list)
                Put(element, m);
        }

        return new([.. joints.Values.Where(j => j.Count > 1).Select(j => j.ToArray())], []);

        void Put(int element, int member)
        {
            if (!joints.TryGetValue(Root(element), out HashSet<string>? joint))
                joints.Add(Root(element), joint = []);
            joint.Add(members[member].Id);
        }

        int Root(int i)
        {
            while (group[i] != i)
                i = group[i] = group[group[i]];
            return i;
        }

        void Merge(int a, int b) => group[Root(a)] = Root(b);
    }

    private Vec3 End(int e) => e % 2 == 0 ? members[e / 2].Start : members[e / 2].End;
}
