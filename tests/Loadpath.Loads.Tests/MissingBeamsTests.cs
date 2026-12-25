using Loadpath.Model;

namespace Loadpath.Loads.Tests;

/// <summary>Frames in which beams do not close every bay. No load may get lost there without a word.</summary>
public class MissingBeamsTests
{
    private static readonly LoadingOptions Options = new()
    {
        FloorDead = 3500,
        FloorLive = 2400,
        RoofDead = 1000,
        RoofLive = 1100,
        Span = Span.OneWay,
    };

    /// <summary>With roof beams missing, the floor below is still a floor.</summary>
    [Theory]
    [InlineData]
    [InlineData("r0")]
    [InlineData("r0", "r2")]
    [InlineData("r1", "r3")]
    [InlineData("r1", "r2")]
    [InlineData("r0", "r1", "r2")]
    public void A_roof_without_bays_is_still_a_roof(params string[] missing)
    {
        LoadedFrame frame = Skeleton.Box().Without(missing).Load(Options);
        Assert.Equal(-2400 * 36, Skeleton.Sum(frame, "L").Z, 1e-6);
    }

    /// <summary>A bay that lacks one beam: its floor can only span between the two beams beside the gap.</summary>
    [Fact]
    public void Three_beams_carry_what_four_would()
    {
        LoadedFrame frame = Skeleton.Box().Without("r0").Load(Options);
        Assert.Equal(-1100 * 36, Skeleton.Sum(frame, "Lr").Z, 1e-6);
        Assert.Equal(-1100 * 18, Skeleton.Sum(frame, "Lr", m => m == "r1").Z, 1e-6);
        Assert.Equal(-1100 * 18, Skeleton.Sum(frame, "Lr", m => m == "r3").Z, 1e-6);
        Finding told = Assert.Single(frame.Findings, f => f.Code == "open-bay");
        Assert.Equal(Severity.Warning, told.Severity);
        Assert.Contains("36 m²", told.Message, StringComparison.Ordinal);
        Assert.Contains("r1", told.Message, StringComparison.Ordinal);
    }

    /// <summary>Two beams that face each other could be a roof or two struts. Nothing is placed on them, and that is an error.</summary>
    [Theory]
    [InlineData("r0", "r2")]
    [InlineData("r1", "r2")]
    public void A_level_without_a_load_is_an_error(params string[] missing)
    {
        LoadedFrame frame = Skeleton.Box().Without(missing).Load(Options);
        Assert.Equal(0, Skeleton.Sum(frame, "Lr").Z);
        Finding told = Assert.Single(frame.Findings, f => f.Code == "level-without-floor");
        Assert.Equal(Severity.Error, told.Severity);
        Assert.Contains("+8.00", told.Message, StringComparison.Ordinal);
        Assert.Contains("36 m²", told.Message, StringComparison.Ordinal);
        Assert.Contains("76 kN", told.Message, StringComparison.Ordinal); // 2.1 kPa
        Assert.Contains("r3", told.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void What_the_project_leaves_open_on_purpose_is_no_error()
    {
        LoadedFrame bare = Skeleton.Box().Without("r0", "r2").Load(Options with { Openings = [new(3, 3, 8)] });
        Assert.DoesNotContain(bare.Findings, f => f.Severity != Severity.Note);
        LoadedFrame open = Skeleton.Box().Without("r0").Load(Options with { Openings = [new(3, 3, 8)] });
        Assert.DoesNotContain(open.Findings, f => f.Severity != Severity.Note);
        Assert.Equal(0, Skeleton.Sum(open, "Lr").Z);
        // Where nothing at all is loaded, the area that was left empty is told all the more.
        LoadedFrame empty = Skeleton.Box().Load(Options with { Openings = [new(3, 3, 4), new(3, 3, 8)] });
        Assert.Equal((0, 0), (Skeleton.Sum(empty, "L").Z, Skeleton.Sum(empty, "Lr").Z));
        Assert.Contains("72 m² are left empty as openings", Assert.Single(empty.Findings, f => f.Code == "floors").Message, StringComparison.Ordinal);
        // The opening is in the floor, so it says nothing about the roof.
        LoadedFrame other = Skeleton.Box().Without("r0", "r2").Load(Options with { Openings = [new(3, 3, 4)] });
        Assert.Contains(other.Findings, f => f.Code == "level-without-floor");
    }

    /// <summary>A balcony of two cantilevers without an edge beam: the floor spans from one to the other.</summary>
    [Fact]
    public void A_balcony_rests_on_its_cantilevers()
    {
        Skeleton house = Skeleton.Box().Add("k0", new(0, 0, 4), new(0, -2, 4)).Add("k1", new(6, 0, 4), new(6, -2, 4));
        LoadedFrame frame = house.Load(Options);
        Assert.Equal(-2400 * (36 + 12), Skeleton.Sum(frame, "L").Z, 1e-6);
        Assert.Equal(-2400 * 6, Skeleton.Sum(frame, "L", m => m == "k0").Z, 1e-6);
        Assert.Contains(frame.Findings, f => f.Code == "open-bay" && f.Message.Contains("12 m²", StringComparison.Ordinal));
    }

    /// <summary>Cantilevers of different length, one of them slanted: all of the floor between the tips lands on them.</summary>
    [Fact]
    public void An_uneven_balcony_loses_nothing()
    {
        Skeleton house = Skeleton.Box().Without("f0").Add("fa", new(0, 0, 4), new(3, 0, 4)).Add("fb", new(3, 0, 4), new(6, 0, 4))
            .Add("k0", new(0, 0, 4), new(0, -2, 4)).Add("k1", new(3, 0, 4), new(3.2, -1.5, 4)).Add("k2", new(6, 0, 4), new(6, -1, 4));
        LoadedFrame frame = house.Load(Options);
        // By the shoelace formula, from (0,0), (0,-2), (3.2,-1.5), (6,-1), (6,0).
        double balcony = (3.2 * 2 - 0 * 1.5 + 6 * 1.5 - 3.2 * 1 + 6 * 1) / 2;
        Assert.Equal(-2400 * (36 + balcony), Skeleton.Sum(frame, "L").Z, 1e-6);
        Assert.DoesNotContain(frame.Findings, f => f.Code == "beams-without-floor");
    }

    [Fact]
    public void A_single_cantilever_is_named()
    {
        Skeleton house = Skeleton.Box().Add("k0", new(0, 0, 4), new(0, -2, 4)).Add("far", new(6, 6, 8), new(6, 7.5, 8));
        LoadedFrame frame = house.Load(Options);
        Finding told = Assert.Single(frame.Findings, f => f.Severity != Severity.Note);
        Assert.Equal((Severity.Warning, "beams-without-floor"), (told.Severity, told.Code));
        Assert.Contains("2 beams", told.Message, StringComparison.Ordinal);
        Assert.Contains("3.5 m", told.Message, StringComparison.Ordinal);
        Assert.Contains("k0", told.Message, StringComparison.Ordinal);
        Assert.Contains("far", told.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("f0", told.Message, StringComparison.Ordinal); // spans beside it, but borders a bay
    }

    /// <summary>No usual floor spans that far, so nothing is guessed.</summary>
    [Fact]
    public void Cantilevers_far_apart_carry_no_floor_between_them()
    {
        Skeleton house = new Skeleton().Posts("low", 0, 0, 0, 4, 13, 6).Ring("f", 0, 0, 4, 13, 6)
            .Add("k0", new(0, 0, 4), new(0, -2, 4)).Add("k1", new(13, 0, 4), new(13, -2, 4));
        LoadedFrame frame = house.Load(Options);
        Assert.Equal(-1100 * 13 * 6, Skeleton.Sum(frame, "Lr").Z, 1e-6);
        Assert.Contains(frame.Findings, f => f.Code == "beams-without-floor" && f.Message.Contains("k1", StringComparison.Ordinal));
    }

    /// <summary>Three bays in a row, the middle one without its outer beam. That may as well be a recess.</summary>
    [Fact]
    public void A_gap_in_a_row_of_bays_is_reported()
    {
        Skeleton row = new();
        for (int x = 0; x <= 18; x += 6)
        {
            row.Add($"across{x}", new(x, 0, 4), new(x, 6, 4)).Add($"c{x},0", new(x, 0, 0), new(x, 0, 4)).Add($"c{x},6", new(x, 6, 0), new(x, 6, 4));
            if (x < 18)
            {
                row.Add($"outer{x}", new(x, 0, 4), new(x + 6, 0, 4)).Add($"inner{x}", new(x, 6, 4), new(x + 6, 6, 4));
            }
        }
        Assert.DoesNotContain(row.Load(Options).Findings, f => f.Severity != Severity.Note);
        LoadedFrame frame = row.Without("outer6").Load(Options);
        Assert.Equal(-1100 * 72, Skeleton.Sum(frame, "Lr").Z, 1e-6);
        Finding told = Assert.Single(frame.Findings, f => f.Severity != Severity.Note);
        Assert.Equal("floor-gap", told.Code);
        Assert.Contains("36 m²", told.Message, StringComparison.Ordinal);
        Assert.Contains("inner6", told.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(row.Load(Options with { Openings = [new(9, 3, 4)] }).Findings, f => f.Severity != Severity.Note);
    }

    /// <summary>Many files draw braces as beams. They must not make one level of two, of which only one would be loaded.</summary>
    [Fact]
    public void Sloping_beams_do_not_merge_the_floors_they_join()
    {
        Skeleton box = Skeleton.Box().Add("d1", new(0, 0, 0), new(6, 0, 4)).Add("d2", new(0, 0, 4), new(6, 0, 8)).Add("stair", new(0, 6, 4), new(4, 6, 8));
        LoadedFrame plain = Skeleton.Box().Load(Options), frame = box.Load(Options);
        foreach (string load in new[] { "L", "Lr" })
        {
            Assert.Equal(0, (Skeleton.Sum(plain, load) - Skeleton.Sum(frame, load)).Length, 1e-6);
        }
        Assert.Equal(2, frame.Model.Diaphragms.Count);
        Finding told = Assert.Single(frame.Findings, f => f.Severity != Severity.Note);
        Assert.Equal("sloping-beams", told.Code);
        Assert.Contains("3 beams", told.Message, StringComparison.Ordinal);
    }

    /// <summary>Under this roof the rafters stand on the edge of an attic floor. Both need their load.</summary>
    [Fact]
    public void An_attic_has_a_floor_and_a_roof()
    {
        Skeleton attic = new();
        for (int x = 0; x <= 12; x += 6)
        {
            foreach (int y in new[] { 0, 10 })
            {
                attic.Add($"c{x},{y}", new(x, y, 0), new(x, y, 3)).Add($"rafter{x},{y}", new(x, y, 3), new(x, 5, 6));
                if (x < 12)
                {
                    attic.Add($"eave{x},{y}", new(x, y, 3), new(x + 6, y, 3));
                }
            }
            attic.Add($"tie{x}", new(x, 0, 3), new(x, 10, 3));
            if (x < 12)
            {
                attic.Add($"ridge{x}", new(x, 5, 6), new(x + 6, 5, 6));
            }
        }
        LoadedFrame frame = attic.Load(Options);
        Assert.Equal(-2400 * 120, Skeleton.Sum(frame, "L").Z, 1e-6);
        Assert.Equal(-1100 * 120, Skeleton.Sum(frame, "Lr").Z, 1e-6);
        Assert.Equal(-1100 * 120, Skeleton.Sum(frame, "Lr", m => m.StartsWith("rafter", StringComparison.Ordinal)).Z, 1e-6);
    }

    /// <summary>Beams from footing to footing lie on the ground.</summary>
    [Fact]
    public void Beams_on_the_ground_need_no_floor()
    {
        Skeleton box = Skeleton.Box().Add("tie0", new(0, 0, 0), new(6, 0, 0)).Add("tie1", new(0, 6, 0), new(6, 6, 0));
        Assert.DoesNotContain(box.Load(Options).Findings, f => f.Severity != Severity.Note);
    }

    [Fact]
    public void The_reader_is_told_how_much_is_loaded()
    {
        Finding told = Assert.Single(Skeleton.Box().Load(Options).Findings);
        Assert.Equal((Severity.Note, "floors"), (told.Severity, told.Code));
        Assert.Contains("36 m² of floor and 36 m² of roof", told.Message, StringComparison.Ordinal);
        Assert.Empty(Skeleton.Box().Load(new()).Findings); // nothing was asked for
    }
}
