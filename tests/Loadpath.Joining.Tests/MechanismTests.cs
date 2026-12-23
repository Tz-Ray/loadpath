using Loadpath.Joining.Tests.Measuring;
using Loadpath.Model;

namespace Loadpath.Joining.Tests;

/// <summary>
/// Pinning ends must not leave a node free to turn, or the analysis fails on a singular matrix. A frame with fixed column bases
/// stands even if every beam in it is pinned, so its stiffness matrix must be positive definite.
/// </summary>
public class MechanismTests
{
    private const double E = 210e9, G = 81e9, Area = 0.01, Inertia = 1e-4;

    public static TheoryData<string> Families => [.. Buildings.Families.Select(f => f.Name)];

    [Theory]
    [MemberData(nameof(Families))]
    public void No_node_is_left_loose_in_a_frame_with_fixed_bases(string family)
    {
        int tried = 0;
        for (int seed = 1; seed <= 40 && tried < 3; seed++)
        {
            Drawing drawing = Buildings.Draw(Buildings.Families.Single(f => f.Name == family).Draw, seed, sloppiness: 0.002);
            JoinedModel joined = Joiner.Join(drawing.Model, Make.Options with { ColumnBase = Fixity.Rigid });
            AnalysisModel model = joined.ToAnalysisModel([], []);
            if (model.Nodes.Count > 100)
                continue;
            tried++;
            Assert.All(joined.Structures, s => Assert.True(s.Bases > 0));
            Assert.True(SmallestPivot(model) > 1e-9, $"seed {seed} is a mechanism");
        }

        Assert.True(tried > 0);
    }

    /// <summary>What is said about each end that stands on the ground has to be what the model does there.</summary>
    [Theory]
    [MemberData(nameof(Families))]
    public void Ends_on_the_ground_are_reported_as_they_are_modelled(string family)
    {
        foreach (Fixity bases in new[] { Fixity.Pinned, Fixity.Rigid })
        {
            for (int seed = 1; seed <= 5; seed++)
            {
                Drawing drawing = Buildings.Draw(Buildings.Families.Single(f => f.Name == family).Draw, seed, sloppiness: 0.002);
                JoinedModel joined = Joiner.Join(drawing.Model, Make.Options with { ColumnBase = bases });
                Dictionary<string, Freedoms> held = joined.Nodes.ToDictionary(n => n.Id, n => n.Fixed);
                Assert.All(joined.Decisions.Where(d => d.Rule == JointRule.Ground), d =>
                {
                    // The first or the last piece of the member is the one that ends here.
                    Member[] pieces = [.. joined.Members.Where(m => m.Source == d.Member)];
                    Freedoms released = d.End == MemberEnd.Start ? pieces[0].StartRelease : pieces[^1].EndRelease;
                    bool rigid = held[d.Node] == Freedoms.All && released == Freedoms.None;
                    Assert.Equal(rigid ? Fixity.Rigid : Fixity.Pinned, d.Fixity);
                });
            }
        }
    }

    [Fact]
    public void The_check_itself_finds_a_mechanism()
    {
        PhysicalMember[] portal =
        [
            Make.Column("C1", new(0, 0, 0), new(0, 0, 4)), Make.Column("C2", new(6, 0, 0), new(6, 0, 4)),
            Make.Beam("G", new(0.16, 0, 3.85), new(5.84, 0, 3.85)),
        ];

        Assert.True(Pivot(Make.Options) < 1e-9);
        Assert.True(Pivot(Make.Options with { ColumnBase = Fixity.Rigid }) > 1e-9);

        double Pivot(JoiningOptions options) => SmallestPivot(Joiner.Join(Make.Model(portal), options).ToAnalysisModel([], []));
    }

    /// <summary>Smallest pivot of a Cholesky factorisation, relative to the diagonal it started from.</summary>
    private static double SmallestPivot(AnalysisModel model)
    {
        Dictionary<string, int> index = model.Nodes.Select((n, i) => (n.Id, i)).ToDictionary(n => n.Id, n => n.i);
        Dictionary<string, Vec3> at = model.Nodes.ToDictionary(n => n.Id, n => n.Position);
        int size = 6 * model.Nodes.Count;
        var k = new double[size, size];
        foreach (Member member in model.Members)
        {
            double[,] own = Global(member, at[member.End] + member.EndOffset - at[member.Start] - member.StartOffset);
            int[] rows = [.. Enumerable.Range(6 * index[member.Start], 6), .. Enumerable.Range(6 * index[member.End], 6)];
            for (int i = 0; i < 12; i++)
            {
                for (int j = 0; j < 12; j++)
                    k[rows[i], rows[j]] += own[i, j];
            }
        }

        bool[] held = [.. model.Nodes.SelectMany(n => Enumerable.Range(0, 6).Select(d => ((int)n.Fixed >> d & 1) != 0))];
        int[] free = [.. Enumerable.Range(0, size).Where(i => !held[i])];
        double smallest = 1;
        for (int c = 0; c < free.Length; c++)
        {
            double diagonal = k[free[c], free[c]], pivot = diagonal;
            for (int m = 0; m < c; m++)
                pivot -= k[free[c], free[m]] * k[free[c], free[m]];
            smallest = Math.Min(smallest, pivot / diagonal);
            if (!(smallest > 1e-9))
                return smallest;
            double root = Math.Sqrt(pivot);
            for (int r = c + 1; r < free.Length; r++)
            {
                double sum = k[free[r], free[c]];
                for (int m = 0; m < c; m++)
                    sum -= k[free[r], free[m]] * k[free[c], free[m]];
                k[free[r], free[c]] = sum / root;
            }

            k[free[c], free[c]] = root;
        }

        return smallest;
    }

    /// <summary>
    /// Stiffness of a member with its releases, turned to global axes and moved along its rigid offsets to its nodes.
    /// </summary>
    private static double[,] Global(Member member, Vec3 along)
    {
        double length = along.Length, axial = E * Area / length, twist = G * Inertia / length;
        double a = 12 * E * Inertia / Math.Pow(length, 3), b = 6 * E * Inertia / (length * length), c = 4 * E * Inertia / length;
        var k = new double[12, 12];
        Pair(0, 6, axial);
        Pair(3, 9, twist);
        Bend(1, 5, 1);
        Bend(2, 4, -1);

        Freedoms[] released = [member.StartRelease, member.EndRelease];
        for (int i = 0; i < 12; i++)
        {
            if (((int)released[i / 6] >> i % 6 & 1) != 0)
                Condense(i);
        }

        Vec3 x = along / length, z = (member.Up - member.Up.Dot(x) * x).Normalized(), y = z.Cross(x);
        Vec3[] axes = [x, y, z];
        var t = new double[12, 12];
        for (int block = 0; block < 4; block++)
        {
            for (int row = 0; row < 3; row++)
            {
                // A turn of the node moves the end of its rigid link: u = turn cross link, and
                // axis . u = (link cross axis) . turn.
                Vec3 link = block / 2 == 0 ? member.StartOffset : member.EndOffset, lever = link.Cross(axes[row]);
                (t[3 * block + row, 3 * block], t[3 * block + row, 3 * block + 1], t[3 * block + row, 3 * block + 2]) =
                    (axes[row].X, axes[row].Y, axes[row].Z);
                if (block % 2 == 0)
                {
                    (t[3 * block + row, 3 * block + 3], t[3 * block + row, 3 * block + 4], t[3 * block + row, 3 * block + 5]) =
                        (lever.X, lever.Y, lever.Z);
                }
            }
        }

        return Times(Times(t, k, transposeFirst: true), t, transposeFirst: false);

        void Pair(int i, int j, double value) => (k[i, i], k[j, j], k[i, j], k[j, i]) = (value, value, -value, -value);

        void Bend(int move, int turn, int sign)
        {
            Pair(move, move + 6, a);
            (k[turn, turn], k[turn + 6, turn + 6], k[turn, turn + 6], k[turn + 6, turn]) = (c, c, c / 2, c / 2);
            foreach (int r in new[] { turn, turn + 6 })
            {
                k[move, r] = k[r, move] = sign * b;
                k[move + 6, r] = k[r, move + 6] = -sign * b;
            }
        }

        void Condense(int released)
        {
            double[] column = [.. Enumerable.Range(0, 12).Select(i => k[i, released])];
            for (int i = 0; i < 12; i++)
            {
                for (int j = 0; j < 12; j++)
                    k[i, j] -= column[i] * column[j] / column[released];
            }
        }
    }

    private static double[,] Times(double[,] a, double[,] b, bool transposeFirst)
    {
        var product = new double[12, 12];
        for (int i = 0; i < 12; i++)
        {
            for (int j = 0; j < 12; j++)
            {
                for (int m = 0; m < 12; m++)
                    product[i, j] += (transposeFirst ? a[m, i] : a[i, m]) * b[m, j];
            }
        }

        return product;
    }
}
