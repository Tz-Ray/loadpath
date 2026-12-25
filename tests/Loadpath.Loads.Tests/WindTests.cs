using Loadpath.Model;

namespace Loadpath.Loads.Tests;

/// <summary>Wind of 1 kPa, so that square metres of outline are kilonewtons.</summary>
public class WindTests
{
    private static (double X, double Y) Wind(Skeleton frame)
    {
        LoadedFrame loaded = frame.Load(new() { FloorDead = 1000, RoofDead = 1000, Wind = 1000 });
        return (Skeleton.Sum(loaded, "WX").X / 1000, Skeleton.Sum(loaded, "WY").Y / 1000);
    }

    private static void Near((double X, double Y) expected, (double X, double Y) actual)
    {
        Assert.Equal(expected.X, actual.X, 1e-6);
        Assert.Equal(expected.Y, actual.Y, 1e-6);
    }

    /// <summary>Along X the wind meets 20 by 10 m, along Y 30 by 10 m. Half of either goes to the ground.</summary>
    [Fact]
    public void A_hall_takes_half_of_its_wall() => Near((100, 150), Wind(Skeleton.Hall()));

    /// <summary>
    /// A platform of 6 by 6 m at half the height. In its 6 m of width a quarter of the wall goes to the ground instead of half: 6 x 2.5 more.
    /// </summary>
    [Fact]
    public void A_platform_inside_does_not_shelter_the_hall() =>
        Near((115, 165), Wind(Skeleton.Hall().Posts("p", 12, 4, 0, 5, 6, 6).Ring("p", 12, 4, 5, 6, 6).Add("link", new(12, 10, 5), new(12, 10, 10))));

    /// <summary>Eaves at 6 m, ridge at 9 m, 30 by 20 m. What lies above half the wall is 20 x 3 + 20 x 3 / 2 at the gable and 30 x 6 at the side.</summary>
    [Fact]
    public void A_pitched_roof_counts_up_to_its_ridge() => Near((90, 180), Wind(Shed(ridge: true)));

    /// <summary>The same without a ridge beam: the roof still reaches that high between the rafters.</summary>
    [Fact]
    public void Rafters_carry_the_outline_between_them() => Near((90, 180), Wind(Shed(ridge: false)));

    private static Skeleton Shed(bool ridge)
    {
        Skeleton shed = new();
        for (int x = 0; x <= 30; x += 6)
        {
            foreach (int y in new[] { 0, 20 })
            {
                shed.Add($"c{x},{y}", new(x, y, 0), new(x, y, 6)).Add($"rafter{x},{y}", new(x, y, 6), new(x, 10, 9));
                if (x < 30)
                {
                    shed.Add($"eave{x},{y}", new(x, y, 6), new(x + 6, y, 6));
                }
            }
            if (ridge && x < 30)
            {
                shed.Add($"ridge{x}", new(x, 10, 9), new(x + 6, 10, 9));
            }
        }
        return shed;
    }

    /// <summary>
    /// Two storeys of 4 m, 6 by 6 m, from which beams are missing. The frame still takes all but the lowest 2 m. Two beams that face each other,
    /// or meet at a corner, show how wide the roof is.
    /// </summary>
    [Theory]
    [InlineData]
    [InlineData("r0")]
    [InlineData("r0", "r2")]
    [InlineData("r1", "r3")]
    [InlineData("r1", "r2")]
    [InlineData("f0")]
    [InlineData("f0", "f2")]
    [InlineData("f1", "f3")]
    public void Missing_beams_do_not_lower_the_wind(params string[] missing) => Near((36, 36), Wind(Skeleton.Box().Without(missing)));

    /// <summary>Along Y nothing shows how wide a roof of one beam along Y is.</summary>
    [Fact]
    public void A_single_beam_is_a_wall_from_one_side() => Near((36, 12), Wind(Skeleton.Box().Without("r0", "r1", "r2")));

    /// <summary>A wall of 2 by 4 m more, seen along X, half of it to the ground.</summary>
    [Fact]
    public void A_balcony_takes_wind() =>
        Near((40, 36), Wind(Skeleton.Box().Add("k0", new(0, 0, 4), new(0, -2, 4)).Add("k1", new(6, 0, 4), new(6, -2, 4))));

    [Fact]
    public void Braces_drawn_as_beams_take_no_wind() =>
        Near((36, 36), Wind(Skeleton.Box().Add("d1", new(0, 0, 0), new(6, 0, 4)).Add("d2", new(0, 0, 4), new(6, 0, 8))));

    [Fact]
    public void Says_how_much_the_frame_gets_and_when_it_gets_nothing()
    {
        LoadedFrame hall = Skeleton.Hall().Load(new() { Wind = 1000 });
        Assert.Contains(hall.Notes, n => n.Contains("along X and Y, in both directions. Along X it meets 200 m² and along Y 300 m²", StringComparison.Ordinal) && n.Contains("100 and 150 m²", StringComparison.Ordinal));
        LoadedFrame posts = new Skeleton().Posts("alone", 0, 0, 0, 4, 6, 6).Load(new() { Wind = 1000 });
        Assert.Contains(posts.Findings, f => f is { Severity: Severity.Error, Code: "no-wind" });
    }

    /// <summary>
    /// A house of 4 and 8 m beside each other. Along Y the low part, 10 m wide, takes 20 kN and the high part, 6 m wide, 6 x 6. Along X
    /// they stand behind each other, 6 m wide.
    /// </summary>
    [Fact]
    public void A_low_part_does_not_lower_the_high_one()
    {
        Skeleton house = Skeleton.Box().Add("a0", new(6, 0, 4), new(16, 0, 4)).Add("a1", new(16, 0, 4), new(16, 6, 4)).Add("a2", new(16, 6, 4), new(6, 6, 4))
            .Add("cx", new(16, 0, 0), new(16, 0, 4)).Add("cy", new(16, 6, 0), new(16, 6, 4));
        Near((36, 56), Wind(house));
    }

    /// <summary>Two towers on one podium, 20 m apart along X. That wind meets either of them, for the first does not shelter the second.</summary>
    [Fact]
    public void Towers_do_not_shelter_each_other()
    {
        Skeleton podium = new Skeleton().Ring("p", 0, 0, 4, 32, 6).Posts("p", 0, 0, 0, 4, 32, 6)
            .Posts("s", 0, 0, 4, 10, 6, 6).Ring("s", 0, 0, 10, 6, 6).Posts("t", 26, 0, 4, 10, 6, 6).Ring("t", 26, 0, 10, 6, 6)
            .Add("f1", new(6, 0, 4), new(6, 6, 4)).Add("f2", new(26, 0, 4), new(26, 6, 4));
        // Along X the podium is 6 by 4 m, half of it to the ground, and either tower 6 by 6 m. Along Y the podium is 32 m wide.
        Near((12 + 2 * 36, 64 + 2 * 36), Wind(podium));
    }

    [Fact]
    public void Buildings_that_stand_apart_take_their_own_wind()
    {
        Skeleton two = Skeleton.Box().Posts("q", 40, 1, 0, 5, 6, 6).Ring("q", 40, 1, 5, 6, 6);
        Near((36 + 15, 36 + 15), Wind(two));
    }

    /// <summary>
    /// Whatever stands inside a hall, the frame takes the outline less what goes to the ground, which is half of the lowest storey, strip
    /// by strip. Nothing that is added there makes the wind smaller.
    /// </summary>
    [Fact]
    public void Nothing_inside_the_outline_lowers_the_wind()
    {
        Random random = new(11);
        for (int round = 0; round < 40; round++)
        {
            Skeleton hall = Skeleton.Hall();
            (double X, double Y) before = Wind(hall);
            List<(double X, double Y, double Z, double L, double W)> inside = [];
            double[] heights = [1.2, 2.4, 3.6, 4.8, 6, 7.2];
            random.Shuffle(heights);
            for (int i = 0; i < 6; i++)
            {
                (double l, double w) = (1 + 8 * random.NextDouble(), 1 + 6 * random.NextDouble());
                (double x, double y, double z) = ((30 - l) * random.NextDouble(), (20 - w) * random.NextDouble(), heights[i] + 0.1 * random.NextDouble());
                inside.Add((x, y, z, l, w));
                hall.Posts($"p{i}", x, y, 0, z, l, w).Ring($"p{i}", x, y, z, l, w)
                    .Add($"clink{i}", new(x, y, z), new(0, 0, 10)).Add($"cother{i}", new(x + l, y + w, z), new(30, 20, 10));
                if (i % 2 == 1)
                {
                    hall.Without($"p{i}0", $"p{i}2"); // a level without a bay
                }
                (double X, double Y) after = Wind(hall);
                Assert.True(after.X >= before.X - 1e-9 && after.Y >= before.Y - 1e-9, $"{before} became {after}");
                before = after;
            }
            Near((200 - Ground(20, inside.Select(p => (p.Y, p.W, p.Z))), 300 - Ground(30, inside.Select(p => (p.X, p.L, p.Z)))), before);
        }

        static double Ground(double width, IEnumerable<(double From, double Width, double Z)> levels)
        {
            double[] cuts = [.. levels.SelectMany(l => new[] { l.From, l.From + l.Width }).Append(0).Append(width).Order()];
            return cuts.Zip(cuts.Skip(1)).Sum(c => (c.Second - c.First) / 2
                * levels.Where(l => l.From < (c.First + c.Second) / 2 && (c.First + c.Second) / 2 < l.From + l.Width).Select(l => l.Z).DefaultIfEmpty(10).Min());
        }
    }
}
