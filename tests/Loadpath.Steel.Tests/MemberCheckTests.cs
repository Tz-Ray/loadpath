using Loadpath.Model;
using static Loadpath.Steel.Tests.Kit;

namespace Loadpath.Steel.Tests;

/// <summary>How forces become checks, and that nothing passes that was not looked at.</summary>
public class MemberCheckTests
{
    private const double Length = 6;

    private static SteelMember Beam => new("b", Sections.Of("s", Samples.Shapes["rolled"]), Samples.S355, Length)
    {
        DeflectionLimits = [new DeflectionLimit(360)],
    };

    /// <summary>A beam under an even load, with the sag that goes with it.</summary>
    private static Demand EvenLoad(double moment, double sag = 0, string name = "even")
    {
        Demand forces = Varying(Length, x => new InnerForces(0, 0, 4 * moment / Length * (1 - 2 * x), 0, 4 * moment * x * (1 - x), 0));
        return new Demand(name, [.. forces.Stations.Select(s => s with { Displacement = new Vec3(0, 0, -sag * Math.Sin(Math.PI * s.At / Length)) })]);
    }

    [Fact]
    public void A_member_passes_when_everything_it_needs_was_checked()
    {
        MemberCheck result = SteelChecks.Check(Beam, DesignMethod.Lrfd, [EvenLoad(30e3)], [EvenLoad(20e3, 0.010)]);
        Assert.Equal(Outcome.Passed, result.Outcome);
        Assert.Equal(result.Checks.Max(c => c.Ratio), result.Governing!.Ratio);
        Assert.Single(result.Checks, c => c.Governs);
        Assert.Equal(Outcome.Failed, SteelChecks.Check(Beam, DesignMethod.Lrfd, [EvenLoad(30e3)], [EvenLoad(20e3, 0.020)]).Outcome);
        Assert.Equal(Outcome.Failed, SteelChecks.Check(Beam, DesignMethod.Lrfd, [EvenLoad(300e3)], [EvenLoad(20e3, 0.010)]).Outcome);
    }

    [Fact]
    public void Without_service_loads_or_a_limit_deflection_is_not_checked()
    {
        Assert.Equal(Outcome.NotChecked, Lrfd(Beam, EvenLoad(30e3)).Outcome);
        SteelMember noLimit = Beam with { DeflectionLimits = null };
        Assert.Equal(Outcome.NotChecked, SteelChecks.Check(noLimit, DesignMethod.Lrfd, [EvenLoad(1e3)], [EvenLoad(1e3)]).Outcome);
        Assert.Equal(Outcome.Passed, SteelChecks.Check(noLimit with { DeflectionLimits = [] }, DesignMethod.Lrfd, [EvenLoad(1e3)]).Outcome);
    }

    public static TheoryData<string, SectionShape, string> NotCovered => new()
    {
        { "angle", new AngleShape(0.1, 0.1, 0.01, 0.012), "Compression" },
        { "angle", new AngleShape(0.1, 0.1, 0.01, 0.012), "Bending about x" },
        { "angle", new AngleShape(0.1, 0.1, 0.01, 0.012), "Shear along the web" },
        { "angle", new AngleShape(0.1, 0.1, 0.01, 0.012), "Axial force and bending" },
        { "tee", Samples.Shapes["tee"], "Bending about x" },
        { "tee", Samples.Shapes["tee"], "Bending about y" },
        { "tee", Samples.Shapes["tee"], "Axial force and bending" },
        { "flat bar", Samples.Shapes["flat bar"], "Bending about x" },
        { "flat bar", Samples.Shapes["flat bar"], "Shear along the web" },
        { "channel with a wide flange", new ChannelShape(0.3, 0.2, 0.01, 0.008), "Bending about x" },
        { "girder with a very thin web", new IShape(2.0, 0.4, 0.006, 0.02), "Bending about x" },
        { "pipe with a very thin wall", new PipeShape(1.5, 0.004), "Compression" },
        { "pipe with a very thin wall", new PipeShape(1.5, 0.004), "Bending" },
        { "triangle", new OutlineShape([(0, 0), (0.1, 0), (0, 0.1)], []), "Compression" },
    };

    [Theory]
    [MemberData(nameof(NotCovered))]
    public void What_is_not_covered_says_so_and_never_passes(string what, SectionShape shape, string name)
    {
        var member = new SteelMember(what, Sections.Of(what, shape), Samples.S355, 2);
        MemberCheck result = Lrfd(member, Uniform(2, -1000, 10, 10, 100, 100));
        Check check = Assert.Single(result.Checks, c => c.Name == name);
        Assert.Equal(Outcome.NotChecked, check.Outcome);
        Assert.NotEqual("", check.Reason);
        Assert.Null(check.Ratio);
        Assert.NotEqual(Outcome.Passed, result.Outcome);
    }

    [Fact]
    public void Missing_data_is_not_a_pass()
    {
        Demand demand = Uniform(Length, -1000, 1000);
        SteelMember noYield = Beam with { Material = Beam.Material with { Fy = 0 } };
        Assert.Equal(Outcome.NotChecked, Lrfd(noYield, demand).Named("Strength").Outcome);
        Assert.Equal(Outcome.NotChecked, Lrfd(noYield, demand).Outcome);
        SteelMember noWarping = Beam with { Section = Beam.Section with { Cw = 0 } };
        Assert.Contains("warping constant", Lrfd(noWarping, demand).Named("Compression").Reason, StringComparison.Ordinal);
        SteelMember noShape = Beam with { Section = Beam.Section with { Shape = null } };
        Assert.Equal(Outcome.NotChecked, Lrfd(noShape, demand).Named("Bending about x").Outcome);
    }

    [Fact]
    public void Rupture_is_checked_only_with_a_net_area()
    {
        Demand pull = Uniform(Length, 500e3);
        Check open = Lrfd(Beam, pull).Named("Rupture");
        Assert.Equal(Outcome.NotChecked, open.Outcome);
        double needed = 500e3 / (0.75 * 490e6) / Beam.Section.Area;
        Assert.Contains($"{Unit.None.Format(100 * needed)} %", open.Reason, StringComparison.Ordinal);
        Check closed = Lrfd(Beam with { EffectiveNetArea = 0.003 }, pull).Named("Rupture");
        Near(0.75 * 490e6 * 0.003, closed.Capacity!.Value, 1e-12);
        Assert.Equal("D2-2", closed.Equation);
    }

    /// <summary>
    /// Cb of common cases, as in the table 3-1 of the AISC manual: even load 1.14, load in the middle 1.32, brace in the middle
    /// 1.30 and 1.67, equal moments that bend the beam into an S 2.27.
    /// </summary>
    [Fact]
    public void Cb_of_common_diagrams()
    {
        static double Cb(Func<double, double> moment, params double[] braces)
        {
            Demand demand = Varying(Length, x => new InnerForces(0, 0, 0, 0, 1e4 * moment(x), 0), 200);
            return Lrfd(Beam with { Braces = braces }, demand).Named("Lateral").Steps.Single(s => s.Symbol == "Cb").Value;
        }

        Assert.Equal(1.00, Cb(_ => 1), 0.001);
        Assert.Equal(1.14, Cb(x => x * (1 - x)), 0.005);
        Assert.Equal(1.32, Cb(x => Math.Min(x, 1 - x)), 0.005);
        Assert.Equal(1.30, Cb(x => x * (1 - x), Length / 2), 0.005);
        Assert.Equal(1.67, Cb(x => Math.Min(x, 1 - x), Length / 2), 0.005);
        Assert.Equal(2.27, Cb(x => 1 - 2 * x), 0.005);
    }

    [Fact]
    public void A_channel_bent_both_ways_gets_no_benefit_from_the_diagram()
    {
        SteelMember channel = Beam with { Section = Sections.Of("c", Samples.Shapes["channel"]) };
        Demand demand = Varying(Length, x => new InnerForces(0, 0, 0, 0, 1e4 * (1 - 2 * x), 0));
        Assert.Equal(1, Lrfd(channel, demand).Value("Cb"));
    }

    [Fact]
    public void Braces_divide_the_beam_and_the_worst_part_counts()
    {
        Demand demand = Varying(Length, x => new InnerForces(0, 0, 0, 0, 1e5 * x, 0), 4);
        Check check = Lrfd(Beam with { Braces = [2] }, demand).Named("Lateral");
        Assert.Equal(4, check.Steps.Single(s => s.Symbol == "Lb").Value, 1e-12);
        Assert.Equal(6, check.At);
        // The quarter points lie between stations; the moment there is read off the straight line.
        Assert.Equal(1e5 * 3 / 6, check.Steps.Single(s => s.Symbol == "MA").Value, 1e-6);
    }

    [Fact]
    public void The_worst_combination_and_its_place_are_named()
    {
        Check check = Lrfd(Beam, EvenLoad(10e3, name: "light"), EvenLoad(40e3, name: "heavy"), EvenLoad(20e3, name: "middling"))
            .Named("Yielding, bending about x");
        Assert.Equal("heavy", check.Combination);
        Assert.Equal(Length / 2, check.At, 1e-9);
        Near(40e3, check.Demand!.Value, 1e-12);
    }

    [Fact]
    public void The_sign_of_moments_and_shears_does_not_matter()
    {
        InnerForces f = new(-1e5, 2e3, 3e3, 0, 2e4, 3e3);
        double?[] Ratios(InnerForces forces) => [.. Lrfd(Beam, Varying(Length, _ => forces, 2)).Checks.Select(c => c.Ratio)];
        Assert.Equal(Ratios(f), Ratios(f with { Vy = -f.Vy, Vz = -f.Vz, My = -f.My, Mz = -f.Mz }));
    }

    [Fact]
    public void A_pipe_does_not_care_which_way_it_is_bent()
    {
        SteelMember pipe = Beam with { Section = Sections.Of("p", Samples.Shapes["pipe, compact"]) };
        double Ratio(double angle) => Lrfd(pipe, Uniform(Length, -1e5, 2e4 * Math.Cos(angle), 2e4 * Math.Sin(angle)))
            .Named("Axial force").Ratio!.Value;
        Near(Ratio(0), Ratio(1), 1e-9);
        Near(Ratio(0), Ratio(Math.PI / 2), 1e-9);
    }

    [Fact]
    public void Deflection_is_measured_from_the_chord_or_from_an_end()
    {
        // The start settles 10 mm and the end 30 mm; the middle lies 5 mm below the line between them.
        Demand service = new("s", [new(0, default, new(0, 0, -0.010)), new(3, default, new(0, 0, -0.025)), new(6, default, new(0, 0, -0.030))]);
        double Moved(DeflectionFrom from) => SteelChecks.Check(Beam with { DeflectionLimits = [new DeflectionLimit(180, from)] },
            DesignMethod.Asd, [EvenLoad(1)], [service]).Named("Deflection").Demand!.Value;
        Assert.Equal(0.005, Moved(DeflectionFrom.Chord), 1e-12);
        Assert.Equal(0.020, Moved(DeflectionFrom.Start), 1e-12);
        Assert.Equal(0.020, Moved(DeflectionFrom.End), 1e-12);
        Check check = SteelChecks.Check(Beam, DesignMethod.Asd, [EvenLoad(1)], [service]).Named("Deflection");
        Near(Length / 360, check.Capacity!.Value, 1e-12);
        Assert.Equal(3, check.At);
    }

    /// <summary>L/360 for live load alone and L/240 for dead and live load together, each held against its own sag only.</summary>
    [Fact]
    public void A_deflection_limit_can_be_meant_for_some_combinations()
    {
        SteelMember beam = Beam with
        {
            DeflectionLimits = [new DeflectionLimit(360, Combinations: ["L"]), new DeflectionLimit(240, Combinations: ["D + L", "D + S"])],
        };
        Demand live = EvenLoad(1e3, 0.012, "L"), both = EvenLoad(1e3, 0.020, "D + L"), snow = EvenLoad(1e3, 0.022, "D + S");
        MemberCheck result = SteelChecks.Check(beam, DesignMethod.Lrfd, [EvenLoad(1e3)], [both, live, snow]);
        Check first = Assert.Single(result.Checks, c => c.Name == "Deflection, L/360 for L");
        Check second = Assert.Single(result.Checks, c => c.Name == "Deflection, L/240 for D + L, D + S");
        Assert.Equal(("L", Outcome.Passed), (first.Combination, first.Outcome));
        Near(0.012 / (Length / 360), first.Ratio!.Value, 1e-9);
        Assert.Equal(("D + S", Outcome.Passed), (second.Combination, second.Outcome));
        Near(0.022 / (Length / 240), second.Ratio!.Value, 1e-9);

        // Without names a limit counts for everything, and 22 mm is more than L/360.
        SteelMember strict = beam with { DeflectionLimits = [new DeflectionLimit(360)] };
        Check all = SteelChecks.Check(strict, DesignMethod.Lrfd, [EvenLoad(1e3)], [both, live, snow]).Named("Deflection");
        Assert.Equal(("Deflection, L/360", "D + S", Outcome.Failed), (all.Name, all.Combination, all.Outcome));
    }

    [Fact]
    public void A_deflection_limit_for_an_absent_combination_is_not_a_pass()
    {
        SteelMember beam = Beam with { DeflectionLimits = [new DeflectionLimit(360, Combinations: ["L"]), new DeflectionLimit(240)] };
        MemberCheck result = SteelChecks.Check(beam, DesignMethod.Lrfd, [EvenLoad(1e3)], [EvenLoad(1e3, 0.5, "D")]);
        Check absent = result.Named("L/360");
        Assert.Equal(Outcome.NotRequired, absent.Outcome);
        Assert.Contains("meant for L,", absent.Reason, StringComparison.Ordinal);
        Assert.Null(absent.Ratio);
        Assert.Equal(Outcome.Failed, result.Named("L/240").Outcome);

        // With no service demand at all nothing is known, so both limits stay unchecked.
        Assert.Equal(Outcome.NotChecked, Lrfd(beam, EvenLoad(1e3)).Named("Deflection").Outcome);
    }

    [Fact]
    public void Limits_from_different_ends_have_different_names()
    {
        SteelMember beam = Beam with
        {
            DeflectionLimits = [.. Enum.GetValues<DeflectionFrom>().Select(from => new DeflectionLimit(180, from))],
        };
        MemberCheck result = SteelChecks.Check(beam, DesignMethod.Lrfd, [EvenLoad(1e3)], [EvenLoad(1e3, 0.01)]);
        Assert.Equal(["Deflection, L/180", "Deflection from the start, L/180", "Deflection from the end, L/180"],
            result.Checks.Where(c => c.Clause == "L3").Select(c => c.Name));
    }

    /// <summary>
    /// Compression that is greatest at one end counts for the bending at the other, because the member buckles as a whole.
    /// </summary>
    [Fact]
    public void Axial_force_counts_for_the_whole_member()
    {
        Demand demand = Varying(Length, x => new InnerForces(-2e5 * (1 - x), 0, 0, 0, 5e4 * x, 0));
        MemberCheck result = Lrfd(Beam with { Braces = [Length / 2] }, demand);
        Check check = result.Named("Axial force");
        Near(2e5, check.Steps.Single(s => s.Symbol == "Pr").Value, 1e-12);
        Near(5e4, check.Steps.Single(s => s.Symbol == "Mrx").Value, 1e-12);
        Assert.Equal(Length, check.At);
    }

    [Fact]
    public void Slender_members_get_a_remark()
    {
        double radius = Math.Sqrt(Beam.Section.Iz / Beam.Section.Area);
        bool Remarked(string clause, double slenderness, double force) => Lrfd(Beam with { Ly = slenderness * radius }, Uniform(Length, force))
            .Notes.Any(note => note.Contains(clause, StringComparison.Ordinal));
        Assert.Equal((false, true), (Remarked("E2", 199, -1000), Remarked("E2", 201, -1000)));
        Assert.Equal((false, true), (Remarked("D1", 299, 1000), Remarked("D1", 301, 1000)));
    }

    /// <summary>Where a member is analysed in pieces, one can end a rounding error beyond the start of the next.</summary>
    [Fact]
    public void Stations_may_step_back_by_a_rounding_error()
    {
        InnerForces forces = new(0, 0, 0, 0, 30e3, 0);
        double[] places = [0, 1, 1 - 2.2e-16, Length];
        Demand stepping = new("stepping", [.. places.Select(at => new Station(at, forces, default))]);
        Demand even = new("even", [.. new[] { 0, 1, Length }.Select(at => new Station(at, forces, default))]);
        Assert.Equal(Lrfd(Beam, even).Governing!.Ratio, Lrfd(Beam, stepping).Governing!.Ratio);

        Demand mixedUp = new("mixed up", [.. new[] { 0, 2, 1, Length }.Select(at => new Station(at, forces, default))]);
        Assert.Throws<ArgumentException>(() => Lrfd(Beam, mixedUp));
    }

    [Fact]
    public void A_force_nobody_knows_is_not_a_force_of_zero()
    {
        SteelMember hidden = Beam with { AxialForceUnknown = "the floor hides it" };
        MemberCheck result = SteelChecks.Check(hidden, DesignMethod.Lrfd, [EvenLoad(30e3)], [EvenLoad(20e3, 0.010)]);
        Assert.Equal((Outcome.NotChecked, true), (result.Outcome, result.PassedButForAxialForce));
        Assert.Equal("the floor hides it", result.Named("Axial force").Reason);
        Assert.DoesNotContain(result.Checks, c => c.Reason.Contains("no combination", StringComparison.Ordinal) && c.Clause is "D2" or "E" or "H1");

        // A part of the force that is known is still checked, and a failure stays one.
        Demand pushed = EvenLoad(30e3);
        pushed = pushed with { Stations = [.. pushed.Stations.Select(s => s with { Forces = s.Forces with { N = -100e3 } })] };
        MemberCheck partly = SteelChecks.Check(hidden, DesignMethod.Lrfd, [pushed], [EvenLoad(20e3, 0.010)]);
        Assert.Contains(partly.Checks, c => c.Clause == "E3" && c.Ratio > 0);
        Assert.Equal((Outcome.NotChecked, true), (partly.Outcome, partly.PassedButForAxialForce));
        MemberCheck failed = SteelChecks.Check(hidden, DesignMethod.Lrfd, [EvenLoad(300e3)], [EvenLoad(20e3, 0.010)]);
        Assert.Equal((Outcome.Failed, false), (failed.Outcome, failed.PassedButForAxialForce));

        // Anything else that is missing is another matter.
        Assert.False(SteelChecks.Check(hidden with { DeflectionLimits = null }, DesignMethod.Lrfd, [EvenLoad(30e3)]).PassedButForAxialForce);
        Assert.False(SteelChecks.Check(Beam, DesignMethod.Lrfd, [EvenLoad(30e3)], [EvenLoad(20e3, 0.010)]).PassedButForAxialForce);
    }

    /// <summary>Pns of C2.3: all of the section, or its effective area where plates are slender.</summary>
    [Fact]
    public void The_cross_section_carries_its_yield_load_unless_plates_buckle()
    {
        Section stocky = Sections.Of("s", Samples.Shapes["tube, compact"]);
        Near(355e6 * stocky.Area, SteelChecks.CrossSectionStrength(stocky, Samples.S355), 1e-6);

        // E7 by hand for a square tube with walls of 4 mm, taken at the full yield stress.
        BoxShape thin = new(0.200, 0.200, 0.004, 0.006);
        Section slender = Sections.Of("s", thin);
        double flat = 0.200 - 2 * 0.006, root = Math.Sqrt(200e9 / 355e6), c2 = (1 - Math.Sqrt(1 - 4 * 0.20)) / (2 * 0.20);
        double local = Math.Sqrt(Math.Pow(c2 * 1.40 * root / (flat / 0.004), 2));
        double area = slender.Area - 4 * 0.004 * flat * (1 - (1 - 0.20 * local) * local);
        Near(355e6 * area, SteelChecks.CrossSectionStrength(slender, Samples.S355), 1e-6);

        // Angles are not covered by the checks. What they carry at yield is known all the same.
        Section angle = Sections.Of("s", new AngleShape(0.1, 0.1, 0.01, 0.012));
        Assert.Equal(355e6 * angle.Area, SteelChecks.CrossSectionStrength(angle, Samples.S355));
    }

    [Fact]
    public void Input_that_makes_no_sense_is_refused()
    {
        Demand good = Uniform(Length, -1000);
        void Refused(SteelMember member, params Demand[] demands) => Assert.Throws<ArgumentException>(() => Lrfd(member, demands));
        Refused(Beam);
        Refused(Beam, Uniform(Length, double.NaN));
        Refused(Beam, Uniform(Length / 2, -1000));
        Refused(Beam, new Demand("empty", []));
        Refused(Beam, good with { Stations = [.. good.Stations.Reverse()] });
        Refused(Beam with { Length = 0 }, good);
        Refused(Beam with { Kx = -1 }, good);
        Refused(Beam with { Ly = double.NaN }, good);
        Refused(Beam with { Cb = 0 }, good);
        Refused(Beam with { Braces = [7] }, good);
        Refused(Beam with { DeflectionLimits = [new DeflectionLimit(360, Combinations: [])] }, good);
        Refused(Beam with { EffectiveNetArea = 1 }, good);
        Refused(Beam with { Material = Beam.Material with { E = 0 } }, good);
        Assert.Throws<ArgumentException>(() => SteelChecks.Check(Beam, DesignMethod.Lrfd, [good], [Uniform(1)]));
    }
}
