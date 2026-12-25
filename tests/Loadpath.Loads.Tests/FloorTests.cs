using Loadpath.Model;

namespace Loadpath.Loads.Tests;

public class FloorTests
{
    private static readonly Section Beam = new("beam", 0.01, 1e-4, 1e-5, 1e-6);
    private static readonly Material Steel = new("steel", 200e9, 77e9, 7850);

    /// <summary>A frame from points and pairs of them. Vertical members are columns, points at Z = 0 stand on the ground.</summary>
    private static AnalysisModel Frame(Vec3[] points, params (int, int)[] members) => new(
        [.. points.Select((p, i) => new Node($"{i}", p, p.Z == 0 ? Freedoms.All : Freedoms.None))],
        [.. members.Select(m => new Member($"{m.Item1}-{m.Item2}", $"{m.Item1}", $"{m.Item2}", Beam, Steel, IsVertical(points[m.Item1], points[m.Item2]) ? Vec3.UnitX : Vec3.UnitZ))],
        [], []);

    private static bool IsVertical(Vec3 a, Vec3 b) => a.X == b.X && a.Y == b.Y;

    private static IReadOnlyList<Level> Find(AnalysisModel frame, Span span = Span.Auto, params Vec3[] openings)
    {
        Dictionary<string, Vec3> at = frame.Nodes.ToDictionary(n => n.Id, n => n.Position);
        return Floors.Find(frame, m => !IsVertical(at[m.Start], at[m.End]), _ => null, span, openings);
    }

    /// <summary>Area carried by a member, from its shares.</summary>
    private static double Carried(IEnumerable<Bay> bays, string member) =>
        bays.SelectMany(b => b.Shares).Where(s => s.Member == member).Sum(s => (s.WidthFrom + s.WidthTo) / 2 * (s.To - s.From));

    private static double Carried(IEnumerable<Bay> bays) => bays.SelectMany(b => b.Shares).Sum(s => (s.WidthFrom + s.WidthTo) / 2 * (s.To - s.From));

    private static Vec3[] Rectangle(double l, double w, double z = 3) => [new(0, 0, z), new(l, 0, z), new(l, w, z), new(0, w, z)];

    [Fact]
    public void A_square_rests_on_four_beams_alike()
    {
        AnalysisModel frame = Frame(Rectangle(6, 6), (0, 1), (2, 1), (2, 3), (3, 0));
        Bay bay = Assert.Single(Assert.Single(Find(frame)).Bays);
        Assert.Equal(36, bay.Area, 1e-12);
        Assert.Equal(Span.TwoWay, bay.Span);
        foreach (string m in new[] { "0-1", "2-1", "2-3", "3-0" })
        {
            Assert.Equal(9, Carried([bay], m), 1e-12);
            Assert.Equal(3, bay.Shares.Where(s => s.Member == m).Max(s => Math.Max(s.WidthFrom, s.WidthTo)), 1e-12); // a triangle, highest in the middle
        }
    }

    [Fact]
    public void A_long_bay_rests_on_its_long_sides()
    {
        AnalysisModel frame = Frame(Rectangle(9, 3), (0, 1), (1, 2), (2, 3), (3, 0));
        Bay auto = Assert.Single(Find(frame)[0].Bays);
        Assert.Equal(Span.OneWay, auto.Span);
        Assert.Equal(13.5, Carried([auto], "0-1"), 1e-12);
        Assert.Equal(0, Carried([auto], "1-2"), 1e-12);
        Share share = Assert.Single(auto.Shares, s => s.Member == "2-3");
        Assert.Equal((0, 9, 1.5, 1.5), (share.From, share.To, share.WidthFrom, share.WidthTo));

        // Two ways: triangles on the short sides, trapezoids on the long ones.
        Bay two = Assert.Single(Find(frame, Span.TwoWay)[0].Bays);
        Assert.Equal(1.5 * 3 / 2, Carried([two], "1-2"), 1e-12);
        Assert.Equal(1.5 * (9 + 6) / 2, Carried([two], "0-1"), 1e-12);
    }

    /// <summary>Whatever the shape, all of the floor must land on beams, and its weight must act where the floor is.</summary>
    [Fact]
    public void Nothing_is_lost_on_odd_shapes()
    {
        Random random = new(5);
        for (int round = 0; round < 300; round++)
        {
            int n = random.Next(3, 9);
            bool convex = round % 2 == 0;
            double turn = random.NextDouble() * 6;
            Vec3[] p = [.. Enumerable.Range(0, n).Select(i =>
            {
                double angle = turn + 2 * Math.PI * (i + 0.6 * random.NextDouble()) / n;
                double r = convex ? 5 : 1 + 6 * random.NextDouble();
                return new Vec3(10 + 2 * r * Math.Cos(angle), r * Math.Sin(angle), 3);
            })];
            AnalysisModel frame = Frame(p, [.. Enumerable.Range(0, n).Select(i => round % 3 == 0 ? ((i + 1) % n, i) : (i, (i + 1) % n))]);
            foreach (Span span in new[] { Span.Auto, Span.OneWay, Span.TwoWay })
            {
                Bay bay = Assert.Single(Find(frame, span)[0].Bays);
                double area = Enumerable.Range(0, n).Sum(i => p[i].X * p[(i + 1) % n].Y - p[(i + 1) % n].X * p[i].Y) / 2;
                Assert.Equal(area, bay.Area, 1e-9);
                Assert.Equal(area, Carried([bay]), 1e-9);
                Assert.All(bay.Shares, s => Assert.True(s.WidthFrom >= -1e-9 && s.WidthTo >= -1e-9 && s.From <= s.To));
            }
        }
    }

    [Fact]
    public void Finds_every_bay_of_a_floor_with_secondary_beams_and_a_cantilever()
    {
        // Two bays of 6 by 4, one of them cut by a secondary beam that the girders are not split for, and a beam sticking out.
        Vec3[] p =
        [
            new(0, 0, 3), new(6, 0, 3), new(12, 0, 3), new(0, 4, 3), new(6, 4, 3), new(12, 4, 3), new(8, 0, 3), new(8, 4, 3), new(12, 2, 3), new(14, 2, 3),
        ];
        AnalysisModel frame = Frame(p, (0, 1), (1, 6), (6, 2), (3, 4), (4, 5), (0, 3), (1, 4), (2, 5), (6, 7), (8, 9));
        IReadOnlyList<Level> levels = Find(frame);
        Assert.Equal(2, levels.Count); // the cantilever is not joined to the rest
        Level floor = levels.Single(l => l.Bays.Count > 0);
        Assert.Equal([8, 16, 24], floor.Bays.Select(b => Math.Round(b.Area, 9)).Order());
        Assert.Equal(48, Carried(floor.Bays), 1e-9);
        Assert.True(floor.IsFlat);

        // Joined to the edge beam it hangs out of the outline, and still encloses nothing.
        AnalysisModel joined = Frame(p, (0, 1), (1, 6), (6, 2), (3, 4), (4, 5), (0, 3), (1, 4), (2, 8), (8, 5), (6, 7), (8, 9));
        Level one = Assert.Single(Find(joined));
        Assert.Equal(3, one.Bays.Count);
        Assert.Equal(0, Carried(one.Bays, "8-9"));
    }

    [Fact]
    public void Beams_that_cross_unjoined_still_divide_the_floor()
    {
        Vec3[] p = [.. Rectangle(8, 8), new(4, 0, 3), new(4, 8, 3), new(0, 4, 3), new(8, 4, 3)];
        AnalysisModel frame = Frame(p, (0, 4), (4, 1), (1, 7), (7, 2), (2, 5), (5, 3), (3, 6), (6, 0), (4, 5), (6, 7));
        Level level = Assert.Single(Find(frame));
        Assert.Equal(4, level.Bays.Count);
        Assert.Equal(64, Carried(level.Bays), 1e-9);
        Assert.Equal(16, Carried(level.Bays, "4-5"), 1e-9);
    }

    [Fact]
    public void Two_beams_on_one_line_do_no_harm()
    {
        AnalysisModel frame = Frame(Rectangle(4, 4), (0, 1), (1, 2), (2, 3), (3, 0));
        frame = frame with { Members = [.. frame.Members, frame.Members[0] with { Id = "twin" }] };
        Bay bay = Assert.Single(Assert.Single(Find(frame)).Bays);
        Assert.Equal(16, Carried([bay]), 1e-12);
    }

    [Fact]
    public void Tells_roofs_from_floors_and_leaves_openings_empty()
    {
        Vec3[] p = [.. Rectangle(6, 6), .. Rectangle(6, 6, 6), new(12, 0, 3), new(12, 6, 3)];
        AnalysisModel frame = Frame(p, (0, 1), (1, 2), (2, 3), (3, 0), (4, 5), (5, 6), (6, 7), (7, 4), (0, 4), (1, 5), (2, 6), (3, 7), (1, 8), (8, 9), (9, 2));
        IReadOnlyList<Level> levels = Find(frame, Span.Auto, new Vec3(9, 3, 3.2));
        Assert.Equal([3, 6], levels.Select(l => l.Elevation));
        Bay under = levels[0].Bays.Single(b => b.Corners.All(c => c.X <= 6));
        Bay beside = levels[0].Bays.Single(b => b.Corners.Any(c => c.X > 6));
        Assert.False(under.IsRoof);
        Assert.True(beside.IsRoof);
        Assert.True(levels[1].Bays[0].IsRoof);
        Assert.True(beside.IsOpening);
        Assert.Empty(beside.Shares);
    }

    /// <summary>A stair tower or a platform that stands free inside a bay, with a smaller one inside it.</summary>
    [Fact]
    public void A_bay_inside_another_is_loaded_once()
    {
        Vec3[] p = [.. Rectangle(12, 10), .. Ring(4, 7, 3), .. Ring(5, 6, 3.2), .. Ring(8, 9, 4)];
        AnalysisModel frame = Frame(p, [.. Enumerable.Range(0, 4).SelectMany(Sides)]);
        IReadOnlyList<Level> levels = Find(frame);
        Assert.Equal(4, levels.Count);
        Assert.Equal([1, 1, 8, 111], levels.SelectMany(l => l.Bays).Select(b => b.Area).Order(), (a, b) => Math.Abs(a - b) < 1e-9); // the last lies too high to be part of the floor
        foreach (Bay bay in levels.SelectMany(l => l.Bays))
        {
            Assert.Equal(bay.Area, Carried([bay]), 1e-9);
        }
        // The floor of the outer bay spans 10 m, except in the 3 m where the inner beams stop it: 4 m on one side of them and 3 m on the other.
        Bay around = levels.SelectMany(l => l.Bays).MaxBy(b => b.Area)!;
        Assert.Equal([51, 0, 49.5, 0, 6, 0, 4.5, 0], frame.Members.Take(8).Select(m => Carried([around], m.Id)), (x, y) => Math.Abs(x - y) < 1e-9);
    }

    [Fact]
    public void An_opening_empties_only_the_bay_in_which_it_lies()
    {
        Vec3[] p = [.. Ring(0, 12, 3), .. Ring(4, 7, 3)];
        AnalysisModel frame = Frame(p, [.. Enumerable.Range(0, 2).SelectMany(Sides)]);
        Assert.Equal(135, Carried(Find(frame, Span.Auto, new Vec3(5, 5, 3)).SelectMany(l => l.Bays)), 1e-9);
        Assert.Equal(9, Carried(Find(frame, Span.Auto, new Vec3(1, 1, 3)).SelectMany(l => l.Bays)), 1e-9);
    }

    /// <summary>Unjoined rings that only touch, or that cut across each other, are not one inside the other.</summary>
    [Fact]
    public void Bays_beside_each_other_keep_their_floor()
    {
        AnalysisModel beside = Frame([.. Ring(0, 5, 3), .. Ring(5, 7, 3)], [.. Enumerable.Range(0, 2).SelectMany(Sides)]);
        Assert.Equal(29, Carried(Find(beside).SelectMany(l => l.Bays)), 1e-9);
        AnalysisModel across = Frame([.. Ring(0, 5, 3), .. Ring(4, 7, 3)], [.. Enumerable.Range(0, 2).SelectMany(Sides)]);
        Assert.Equal(34, Carried(Find(across).SelectMany(l => l.Bays)), 1e-9);
    }

    private static Vec3[] Ring(double from, double to, double z) => [new(from, from, z), new(to, from, z), new(to, to, z), new(from, to, z)];

    private static IEnumerable<(int, int)> Sides(int ring) => Enumerable.Range(0, 4).Select(i => (4 * ring + i, 4 * ring + (i + 1) % 4));

    [Fact]
    public void Sloping_beams_carry_the_plan_area()
    {
        // A roof that rises 3 m over 4 m: 20 m2 in plan, though its surface is larger.
        Vec3[] p = [new(0, 0, 3), new(5, 0, 3), new(5, 4, 6), new(0, 4, 6)];
        Level level = Assert.Single(Find(Frame(p, (0, 1), (1, 2), (2, 3), (3, 0)), Span.TwoWay));
        Assert.False(level.IsFlat);
        Assert.Equal(2, level.Steep.Count);
        Assert.Equal(20, level.Bays[0].Area, 1e-12);
        Assert.Equal(20, Carried(level.Bays), 1e-12);
        Assert.Equal(5, level.Bays[0].Shares.Where(s => s.Member == "1-2").Max(s => s.To), 1e-12); // along the slope
    }
}
