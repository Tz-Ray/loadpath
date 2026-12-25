using System.Globalization;
using System.Text.Json;
using Loadpath.Frames;
using Loadpath.Joining;
using Loadpath.Model;
using Loadpath.Steel;

namespace Loadpath.Cli.Tests;

public class StudyTests
{
    private static readonly SectionShape Heavy = new IShape(0.3, 0.3, 0.011, 0.019, 0.027);
    private static readonly SectionShape Deep = new IShape(0.45, 0.19, 0.0094, 0.0146, 0.021);
    private static readonly SectionShape Light = new IShape(0.3, 0.15, 0.0071, 0.0107, 0.015);
    private static readonly SectionShape Tube = new PipeShape(0.1143, 0.005);

    private const double Bay = 6, Height = 4;

    /// <summary>
    /// Four columns with two storeys. On each floor two girders along X carry a secondary beam in their middle, and two beams
    /// along Y close the square. Braces in two sides of each direction and storey unless they are left out.
    /// </summary>
    private static PhysicalModel House(bool braced = true)
    {
        List<PhysicalMember> members = [];
        foreach ((double x, double y) in new[] { (0.0, 0.0), (Bay, 0), (Bay, Bay), (0, Bay) })
        {
            Add($"C{x}{y}", MemberRole.Column, new(x, y, 0), new(x, y, 2 * Height), Vec3.UnitY, Heavy);
        }
        for (int floor = 1; floor <= 2; floor++)
        {
            double z = floor * Height;
            foreach (double at in new[] { 0, Bay })
            {
                Add($"G{at}/{floor}", MemberRole.Beam, new(0, at, z), new(Bay, at, z), Vec3.UnitZ, Deep);
                Add($"E{at}/{floor}", MemberRole.Beam, new(at, 0, z), new(at, Bay, z), Vec3.UnitZ, Light);
                if (braced)
                {
                    Add($"X{at}/{floor}", MemberRole.Brace, new(0, at, z - Height), new(Bay, at, z), Vec3.UnitY, Tube);
                    Add($"Y{at}/{floor}", MemberRole.Brace, new(at, 0, z - Height), new(at, Bay, z), Vec3.UnitX, Tube);
                }
            }
            Add($"S{floor}", MemberRole.Beam, new(Bay / 2, 0, z), new(Bay / 2, Bay, z), Vec3.UnitZ, Light);
        }
        return new("house.ifc", "IFC4", members, members.Count, []);

        void Add(string id, MemberRole role, Vec3 from, Vec3 to, Vec3 up, SectionShape shape) =>
            members.Add(new(id, "Member " + id, role, from, to, up, shape, "S355", $"Level {(int)(Math.Max(from.Z, to.Z) / Height)}", null, null, []));
    }

    private static Project Plain => new() { Loads = new() { FloorDeadKPa = 3, FloorLiveKPa = 2, RoofDeadKPa = 1, RoofLiveKPa = 1.5, WindKPa = 0.8, Span = Loads.Span.OneWay } };

    [Fact]
    public void Everything_that_is_loaded_reaches_the_ground()
    {
        StudyResult study = Study.Run(House(), Plain);
        Assert.Empty(study.Unstable);
        Assert.DoesNotContain(study.Findings, f => f.Severity != Severity.Note);
        const double Area = Bay * Bay;
        Near(2000 * Area, Down("L"), 1e-6);
        Near(1500 * Area, Down("Lr"), 1e-6);
        double steel = study.Model.Members.Sum(m => m.Section.Area * 7850 * 9.80665 * Length(study.Model, m));
        Near(3000 * Area + 1000 * Area + steel, Down("D"), 1e-6);
        // Pushed sideways, half of the lowest storey's wind goes straight into the ground.
        Near(800 * Bay * 1.5 * Height, -study.Results.First(r => r.Name == "WX").Reactions.Values.Sum(r => r.Force.X), 1e-6);
        AnalysisResult factored = study.Results.First(r => r.Name.StartsWith("1.2D + 1.6L + 0.5Lr", StringComparison.Ordinal));
        Assert.True(factored.SecondOrder);
        Near(1.2 * Down("D") + 1.6 * Down("L") + 0.5 * Down("Lr"), factored.Reactions.Values.Sum(r => r.Force.Z), 1e-6);

        double Down(string load) => study.Results.First(r => r.Name == load).Reactions.Values.Sum(r => r.Force.Z);
    }

    /// <summary>The secondary beam, worked out by hand: a simple beam that carries half of the floor.</summary>
    [Fact]
    public void Secondary_beam_by_hand()
    {
        StudyResult study = Study.Run(House(), Plain);
        MemberCheck check = study.Checks.Single(c => c.Member == "S1");
        Check bending = check.Checks.First(c => c.Name.Contains("bending", StringComparison.OrdinalIgnoreCase) && c.Clause.StartsWith('F') && c.Demand > 1000);
        double area = Sections.Of("", Light).Area;
        double load = 1.2 * (3000 * Bay / 2 + area * 7850 * 9.80665) + 1.6 * 2000 * Bay / 2;
        Near(load * Bay * Bay / 8, bending.Demand!.Value, 2e-3);
        // The floor holds its top flange, so it reaches its plastic moment.
        Near(0.9 * 355e6 * Sections.Of("", Light).Zy, bending.Capacity!.Value, 1e-9);
        Assert.True(check.PassedButForAxialForce);

        double span = Bay;
        double sag = 5 * 2000 * (Bay / 2) * Math.Pow(span, 4) / (384 * 200e9 * Sections.Of("", Light).Iy);
        Check live = check.Checks.Single(c => c.Name.Contains("L/360", StringComparison.Ordinal));
        Assert.InRange(live.Demand!.Value, sag, 1.15 * sag); // shear adds a little
    }

    [Fact]
    public void Runs_end_where_something_holds_both_ways()
    {
        StudyResult study = Study.Run(House(), Plain);
        Run girder = Assert.Single(study.Runs, r => r.Source.Id == "G0/1");
        Assert.Equal("G0/1", girder.Id);
        Assert.Equal(2, girder.Pieces.Count);
        Near(Bay / 2, Assert.Single(girder.HeldAlongY), 1e-9);
        Assert.Empty(girder.HeldAlongZ); // a beam does not hold up another one it is hung from
        Run[] column = [.. study.Runs.Where(r => r.Source.Id == "C00")];
        Assert.Equal(["C00/1", "C00/2"], column.Select(r => r.Id));
        Assert.All(study.Runs, r => Assert.Null(r.Free));
        Assert.All(study.Runs, r => Assert.Equal(r.Length, r.Stations(study.Results[0])[^1].At, 1e-9));
    }

    [Fact]
    public void Frames_without_braces_get_rigid_joints_and_it_says_so()
    {
        StudyResult study = Study.Run(House(braced: false), Plain);
        Assert.Contains(study.Findings, f => f.Code == "joints-made-rigid");
        Assert.DoesNotContain(study.Findings, f => f.Code is "prop" or "mechanism");
        int rigid = study.Joined.Decisions.Count(d => d.Fixity == Fixity.Rigid && d.Explanation.EndsWith("because the frame would be loose otherwise.", StringComparison.Ordinal));
        // Each finding has the number of one kind of joint. The summary adds them up, for it prints only the first.
        Assert.Equal(rigid, study.Findings.Where(f => f.Code == "joints-made-rigid").Sum(f => int.Parse(f.Message.Split(' ')[0], CultureInfo.InvariantCulture)));
        Assert.Contains($"{rigid} joints are taken as rigid", Summed(study), StringComparison.Ordinal);
        Assert.DoesNotContain("taken as rigid, because", Summed(Study.Run(House(), Plain)), StringComparison.Ordinal);
        // What the project states is never changed. Then only imaginary props are left.
        StudyResult propped = Study.Run(House(braced: false), Plain with { Joints = new() { BeamToColumn = JointChoice.Pinned, BeamToBeam = JointChoice.Pinned, ColumnBase = JointChoice.Pinned } });
        Assert.DoesNotContain(propped.Findings, f => f.Code == "joints-made-rigid");
        Assert.Contains(propped.Findings, f => f.Code == "prop" && f.Severity == Severity.Error);
        Assert.False(propped.AllPassed);
    }

    /// <summary>What the joints say about a base is what the model does there, also where the frame needed a stiffer one.</summary>
    [Fact]
    public void Bases_are_reported_as_they_are_modelled()
    {
        StudyResult braced = Study.Run(House(), Plain);
        Assert.All(braced.Joined.Decisions.Where(d => d.FixityRule == FixityRule.Base), d => Assert.Equal(Fixity.Pinned, d.Fixity));
        Agree(braced);
        StudyResult bare = Study.Run(House(braced: false), Plain with { Joints = new() { BeamToColumn = JointChoice.Pinned, BeamToBeam = JointChoice.Pinned } });
        Assert.Contains(bare.Joined.Decisions, d => d.FixityRule == FixityRule.Base && d.Fixity == Fixity.Rigid);
        Agree(bare);

        static void Agree(StudyResult study)
        {
            Dictionary<string, Freedoms> held = study.Model.Nodes.ToDictionary(n => n.Id, n => n.Fixed);
            JointDecision[] bases = [.. study.Joined.Decisions.Where(d => d.Rule == JointRule.Ground && d.FixityRule == FixityRule.Base)];
            Assert.Equal(4, bases.Length);
            Assert.All(bases, d => Assert.Equal(held[d.Node] == Freedoms.All, d.Fixity == Fixity.Rigid));
        }
    }

    /// <summary>
    /// A short beam lies across the head of a column like a see-saw and carries a post on each end, which carry the roof. Its joint
    /// to the column has to become rigid. Rigid roof beams would hold it as well, but badly.
    /// </summary>
    [Fact]
    public void The_joint_that_turns_most_becomes_rigid()
    {
        PhysicalModel seesaw = new("seesaw.ifc", "IFC4",
        [
            Of("main", MemberRole.Column, new(0, 0, 0), new(0, 0, 3), Heavy), Of("across", MemberRole.Beam, new(-0.6, 0, 3), new(0.6, 0, 3), Deep),
            Of("post1", MemberRole.Column, new(-0.6, 0, 3), new(-0.6, 0, 4), Heavy), Of("post2", MemberRole.Column, new(0.6, 0, 3), new(0.6, 0, 4), Heavy),
            Of("roof1", MemberRole.Beam, new(-8, 0, 4), new(-0.6, 0, 4), Deep), Of("roof2", MemberRole.Beam, new(0.6, 0, 4), new(6, 0, 4), Deep),
            Of("far1", MemberRole.Column, new(-8, 0, 0), new(-8, 0, 4), Heavy), Of("far2", MemberRole.Column, new(6, 0, 0), new(6, 0, 4), Heavy),
        ], 8, []);
        StudyResult study = Study.Run(seesaw, Plain with { Joints = new() { ColumnBase = JointChoice.Rigid } });
        Assert.DoesNotContain(study.Findings, f => f.Code is "prop" or "mechanism");
        Assert.Equal(Fixity.Rigid, study.Joined.Decisions.Single(d => d.Member == "main" && d.End == MemberEnd.End).Fixity);
        AnalysisResult own = study.Results.First(r => r.Name == "D");
        Assert.InRange(own.Nodes.Values.Max(n => Math.Abs(n.Translation.Z)), 0, 0.01);

        static PhysicalMember Of(string id, MemberRole role, Vec3 from, Vec3 to, SectionShape shape) =>
            new(id, id, role, from, to, role == MemberRole.Column ? Vec3.UnitY : Vec3.UnitZ, shape, "S355", null, null, null, []);
    }

    /// <summary>Walls take the wind, so nothing is left for the columns but to stand.</summary>
    [Fact]
    public void A_frame_that_buckles_under_everything_gets_no_result_and_no_pass()
    {
        StudyResult study = Study.Run(House(), Plain with { Loads = Plain.Loads with { FloorDeadKPa = 20000, RoofDeadKPa = 20000 } });
        Assert.NotEmpty(study.Unstable);
        Assert.DoesNotContain(study.Results, r => study.Model.Combinations.Any(c => c.Name == r.Name && !r.Name.StartsWith("Service", StringComparison.Ordinal)));
        Assert.DoesNotContain(study.Verdicts.Values, v => v == Verdict.Passed);
    }

    [Fact]
    public void Walls_can_hold_the_floors()
    {
        StudyResult study = Study.Run(House(braced: false), Plain with { Joints = new() { FloorsHeld = true } });
        Assert.DoesNotContain(study.Findings, f => f.Severity != Severity.Note);
        AnalysisResult wind = study.Results.First(r => r.Name == "WX");
        HashSet<string> walls = [.. study.Model.Springs.Select(s => s.Node)];
        Assert.Equal(4, walls.Count);
        Near(800 * Bay * 1.5 * Height, -wind.Reactions.Where(r => walls.Contains(r.Key)).Sum(r => r.Value.Force.X), 1e-3);
    }

    /// <summary>ASD and LRFD have to agree where live load is three times the dead load, which is how the safety factors were set.</summary>
    [Fact]
    public void Methods_agree_where_they_should()
    {
        Project loads = Plain with { Loads = Plain.Loads with { FloorDeadKPa = 2, FloorLiveKPa = 6, RoofLiveKPa = 0, WindKPa = 0 } };
        double lrfd = Ratio(DesignMethod.Lrfd), asd = Ratio(DesignMethod.Asd);
        Assert.InRange(asd / lrfd, 0.96, 1.04);

        double Ratio(DesignMethod method) =>
            Study.Run(House(), loads with { Method = method }).Checks.Single(c => c.Member == "S1").Checks.First(c => c.Clause.StartsWith('F') && c.Ratio > 0.1).Ratio!.Value;
    }

    /// <summary>An angle used as a beam: its section and its axes have to be turned together, or it would sag in the wrong direction.</summary>
    [Fact]
    public void Angles_bend_about_their_principal_axes()
    {
        AngleShape angle = new(0.1, 0.1, 0.01);
        PhysicalModel alone = new("angle.ifc", "IFC4",
        [
            new("column", "Column", MemberRole.Column, Vec3.Zero, new(0, 0, 3), Vec3.UnitY, Heavy, "S355", null, null, null, []),
            new("arm", "Arm", MemberRole.Beam, new(0, 0, 3), new(2, 0, 3), Vec3.UnitZ, angle, "S355", null, null, null, []),
        ], 2, []);
        StudyResult study = Study.Run(alone, Plain with { Joints = new() { BeamToColumn = JointChoice.Rigid, ColumnBase = JointChoice.Rigid } });
        Member arm = study.Model.Members.Single(m => m.Source == "arm");
        Assert.NotEqual(1, arm.Up.Normalized().Z, 0.1);
        // From I about the legs' directions: with w down along z, uz = w L^4/(8E) Iz/(Iy Iz - Iyz^2), uy = -uz Iyz/Iz.
        Section legs = Sections.Of("", angle);
        double product = (arm.Section.Iy - arm.Section.Iz) / 2; // equal legs: the axes turn by 45 degrees
        double w = legs.Area * 7850 * 9.80665, reach = Length(study.Model, arm);
        double uz = w * Math.Pow(reach, 4) / (8 * 200e9) * legs.Iz / (legs.Iy * legs.Iz - product * product);
        AnalysisResult own = study.Results.First(r => r.Name == "D");
        Vec3 tip = own.Members[arm.Id].Stations[^1].Displacement, root = own.Members[arm.Id].Stations[0].Displacement;
        double turned = own.Nodes[arm.Start].Rotation.Y * reach; // the column leans a little
        Near(uz, root.Z - tip.Z - turned, 0.01);
        Near(uz * Math.Abs(product) / legs.Iz, Math.Abs(tip.Y - root.Y), 0.01);
    }

    [Fact]
    public void Lattices_carry_load_but_are_not_judged()
    {
        PhysicalModel house = House();
        house = house with { Members = [.. house.Members.Select(m => m.Id == "S1" ? m with { Shape = new RectangleShape(0.356, 0.0735), OpenworkArea = 0, Material = null } : m)] };
        StudyResult study = Study.Run(house, Plain);
        Assert.DoesNotContain(study.Checks, c => c.Member == "S1");
        Assert.False(study.AllPassed);
        Section joist = study.Model.Members.Single(m => m.Source == "S1").Section;
        Near(10, joist.Area * 7850, 1e-9);
        // The Steel Joist Institute gives 56 lb/ft live load at L/360 for a 14K1 over 28 ft, which means about 32 in4.
        Assert.InRange(joist.Iy / Math.Pow(0.0254, 4), 25, 60);
    }

    [Fact]
    public void Viewer_data_keep_the_contract()
    {
        StudyResult study = Study.Run(House(), Plain);
        study = study with { Title = "</script><b>" };
        string text = ViewerData.Json(study);
        Assert.DoesNotContain("<", text, StringComparison.Ordinal);
        using JsonDocument json = JsonDocument.Parse(text);
        JsonElement root = json.RootElement;
        Assert.Equal("</script><b>", root.GetProperty("title").GetString());
        int nodes = root.GetProperty("nodes").GetArrayLength(), members = root.GetProperty("members").GetArrayLength();
        Assert.Equal(study.Model.Members.Count, members);
        Assert.Equal(2 * study.Building.Members.Count, root.GetProperty("decisions").GetArrayLength());
        foreach (JsonElement member in root.GetProperty("members").EnumerateArray())
        {
            Assert.InRange(member.GetProperty("start").GetInt32(), 0, nodes - 1);
            Assert.InRange(member.GetProperty("section").GetInt32(), 0, root.GetProperty("sections").GetArrayLength() - 1);
            JsonElement check = member.GetProperty("check");
            bool beam = member.GetProperty("role").GetString() == "Beam"; // the rigid floor hides what force it has along its axis
            Assert.True(check.GetProperty("outcome").GetString() == (beam ? "NotChecked" : "Passed"), $"{member.GetProperty("name")}: {check}");
            Assert.Equal(beam, check.TryGetProperty("butForAxialForce", out JsonElement hidden) && hidden.GetBoolean());
        }
        foreach (JsonElement result in root.GetProperty("results").EnumerateArray())
        {
            Assert.Equal(3 * nodes, result.GetProperty("nodes").GetArrayLength());
            Assert.Equal(members, result.GetProperty("members").GetArrayLength());
            Assert.All(result.GetProperty("members").EnumerateArray(), m => Assert.Equal(3 * m.GetProperty("at").GetArrayLength(), m.GetProperty("move").GetArrayLength()));
        }
        Assert.Equal(["Case", "Combination"], root.GetProperty("results").EnumerateArray().Select(r => r.GetProperty("kind").GetString()!).Distinct());
        JsonElement[] modes = [.. root.GetProperty("modes").EnumerateArray()];
        Assert.Equal("Building", modes[0].GetProperty("extent").GetString());
        Assert.Contains(modes, m => m.GetProperty("kind").GetString() == "Vibration" && m.TryGetProperty("extent", out JsonElement e) && e.GetString() == "Local");
    }

    [Fact]
    public void Viewer_data_are_exact_at_map_coordinates_and_in_balance()
    {
        Vec3 there = new(512_345.6789, 5_401_234.5678, 431.2345);
        PhysicalModel house = House();
        house = house with { Members = [.. house.Members.Select(m => m with { Start = m.Start + there, End = m.End + there })] };
        StudyResult study = Study.Run(house, Plain);
        using JsonDocument json = JsonDocument.Parse(ViewerData.Json(study));
        JsonElement root = json.RootElement;
        Assert.All(root.GetProperty("nodes").EnumerateArray().Zip(study.Model.Nodes), p => Assert.InRange((Vector(p.First.GetProperty("at")) - p.Second.Position).Length, 0, 1e-4));

        JsonElement dead = root.GetProperty("loads").EnumerateArray().Single(l => l.GetProperty("name").GetString() == "D");
        double[] lengths = [.. root.GetProperty("members").EnumerateArray().Select(m => (Vector(m.GetProperty("to")) - Vector(m.GetProperty("from"))).Length)];
        double down = dead.GetProperty("ownWeight").GetDouble() - dead.GetProperty("nodes").EnumerateArray().Sum(n => Vector(n.GetProperty("force")).Z)
            - dead.GetProperty("lines").EnumerateArray().Sum(l => (Vector(l.GetProperty("a")) + Vector(l.GetProperty("b"))).Z / 2
                * (Math.Min(l.GetProperty("to").GetDouble(), lengths[l.GetProperty("member").GetInt32()]) - l.GetProperty("from").GetDouble()));
        double up = root.GetProperty("results").EnumerateArray().First(r => r.GetProperty("name").GetString() == "D")
            .GetProperty("reactions").EnumerateArray().Sum(r => Vector(r.GetProperty("force")).Z);
        Assert.InRange(down / up, 0.9999, 1.0001);
        Assert.All(root.GetProperty("loads").EnumerateArray(), l => Assert.Equal(l.GetProperty("name").GetString() == "D", l.TryGetProperty("ownWeight", out _)));

        static Vec3 Vector(JsonElement a) => new(a[0].GetDouble(), a[1].GetDouble(), a[2].GetDouble());
    }

    [Fact]
    public void The_summary_counts_members_and_not_the_parts_they_are_checked_in()
    {
        StudyResult study = Study.Run(House(), Loose);
        Assert.True(study.Runs.Count > study.Building.Members.Count); // columns are checked storey by storey
        Assert.Contains($"Members checked: {study.Building.Members.Count} passed, 0 failed, 0 not fully checked; 0 not checked at all", Summed(study), StringComparison.Ordinal);
    }

    /// <summary>Success means that every member that was read was checked and passed. Whatever is missing takes that away.</summary>
    [Fact]
    public void Only_a_building_without_gaps_passes()
    {
        PhysicalModel house = House();
        StudyResult whole = Study.Run(house, Loose);
        Assert.True(whole.AllPassed, Summed(whole));

        // A sound frame and a beam that floats beside it.
        PhysicalMember floating = new("F", "Floating", MemberRole.Beam, new(20, 0, Height), new(26, 0, Height), Vec3.UnitZ, Light, "S355", null, null, null, []);
        StudyResult gap = Study.Run(house with { Members = [.. house.Members, floating], Read = house.Read + 1 }, Loose);
        Assert.Contains("1 more could not be analysed", Summed(gap), StringComparison.Ordinal);
        Assert.Equal(Verdict.Absent, gap.Verdicts["F"]);
        Assert.False(gap.AllPassed);

        // One drawn twice, one of concrete, and one that could not be read.
        PhysicalMember twin = house.Members.Single(m => m.Id == "S1") with { Id = "S1 again" };
        Assert.False(Study.Run(house with { Members = [.. house.Members, twin], Read = house.Read + 1 }, Loose).AllPassed);
        StudyResult concrete = Study.Run(house with { Members = [.. house.Members.Select(m => m.Id == "C00" ? m with { Material = "Concrete C30/37" } : m)] }, Loose);
        Assert.Equal(Verdict.Unchecked, concrete.Verdicts["C00"]);
        Assert.False(concrete.AllPassed);
        Assert.False(Study.Run(house with { Read = house.Read + 1 }, Loose).AllPassed);

        // Members as short as pencils: the unit is wrong, whatever came out.
        Assert.False((whole with { Building = house with { Members = [.. house.Members.Select(m => m with { End = m.Start + 0.01 * (m.End - m.Start) })] } }).AllPassed);
    }

    /// <summary>What was analysed is a straight member with its whole section. Where the file draws something else, that is no pass.</summary>
    [Fact]
    public void A_member_that_is_not_drawn_as_it_was_analysed_does_not_pass()
    {
        const string Why = "an opening is too large";
        PhysicalModel house = House();
        house = house with { Members = [.. house.Members.Select(m => m.Id is "S1" or "C00" ? m with { NotAsDrawn = Why } : m)] };
        StudyResult study = Study.Run(house, Loose);
        Assert.False(study.AllPassed);
        Assert.Equal([Verdict.Partly, Verdict.Partly], [study.Verdicts["S1"], study.Verdicts["C00"]]);
        Assert.Contains("Members checked: 20 passed, 0 failed, 2 not fully checked; 0 not checked at all", Summed(study), StringComparison.Ordinal);
        foreach (MemberCheck check in study.Checks)
        {
            bool drawn = check.Member != "S1" && !check.Member.StartsWith("C00", StringComparison.Ordinal);
            Assert.Equal(drawn ? Outcome.Passed : Outcome.NotChecked, check.Outcome);
            Assert.Equal(drawn ? 0 : 1, check.Checks.Count(c => c.Reason == Why));
            Assert.NotNull(check.Governing?.Ratio); // the rest is still shown
        }
        Assert.Contains($"Section as drawn: {Why}", ViewerData.Json(study), StringComparison.Ordinal);

        // A rigid floor hides something else about the same beam. That must not be all that is said about it.
        StudyResult rigid = Study.Run(house, Plain);
        Assert.False(rigid.Checks.Single(c => c.Member == "S1").PassedButForAxialForce);
        Assert.Contains($"the rigid floor hides the force along this beam; Section as drawn: {Why}", ViewerData.Json(rigid), StringComparison.Ordinal);
    }

    /// <summary>Beams are coped to fit between the flanges of others, where they are pinned. A rigid joint needs the flanges.</summary>
    [Fact]
    public void Coped_flanges_matter_where_a_joint_is_rigid()
    {
        PhysicalModel house = House();
        house = house with { Members = [.. house.Members.Select(m => m.Role == MemberRole.Beam ? m with { StartCoped = true, EndCoped = m.Id != "G0/1" } : m)] };
        Assert.True(Study.Run(house, Loose).AllPassed);

        StudyResult study = Study.Run(house, Loose with { Joints = new() { BeamToColumn = JointChoice.Rigid } });
        Assert.Equal(Fixity.Rigid, study.Joined.Decisions.Single(d => d.Member == "G0/1" && d.End == MemberEnd.End).Fixity);
        Assert.Equal("its flanges are cut away at the start, where the joint is taken as rigid", Said("G0/1"));
        Assert.Equal("its flanges are cut away at the start, where the joint is taken as rigid; its flanges are cut away at the end, where the joint is taken as rigid", Said("G6/1"));
        Assert.Null(Said("S1")); // between girders, and pinned

        string? Said(string member) => study.Checks.Single(c => c.Member == member).Checks.SingleOrDefault(c => c.Name == "Section as drawn")?.Reason;
    }

    /// <summary>The net area of a project goes into the check for rupture: 0.75 Fu Ae by D2, and Pn/2 in ASD.</summary>
    [Theory]
    [InlineData(DesignMethod.Lrfd, 0.6, 0.75)]
    [InlineData(DesignMethod.Asd, 0.8, 0.5)]
    public void Ties_break_at_their_net_area(DesignMethod method, double part, double safety)
    {
        StudyResult study = Study.Run(House(), Plain with { Method = method, Design = new() { NetAreaRatio = part } });
        Check[] rupture = [.. study.Checks.SelectMany(c => c.Checks).Where(c => c.Name == "Rupture in tension" && c.Capacity is not null)];
        Assert.NotEmpty(rupture);
        Assert.All(rupture, c => Near(safety * 490e6 * part * Sections.Of("", Tube).Area, c.Capacity!.Value, 1e-9));
    }

    /// <summary>The worst members are looked at first, so the page has the forces behind their checks, however seldom those combinations decide.</summary>
    [Theory]
    [InlineData(10, 10)]
    [InlineData(3, 8)]
    public void The_page_has_what_decides_for_the_worst_members(int own, int shown)
    {
        StudyResult study = Study.Run(House(), Plain);
        string[] strength = [.. study.Results.Select(r => r.Name).Where(n => !Study.IsService(n) && study.Model.Combinations.Any(c => c.Name == n))];
        // The ten worst members have combinations of their own. All others share two.
        string[] order = [.. study.Building.Members.Select(m => m.Id)];
        Dictionary<string, int> place = study.Runs.ToDictionary(r => r.Id, r => Array.IndexOf(order, r.Source.Id));
        study = study with { Checks = [.. study.Checks.Select(c => c with { Checks = [.. c.Checks.Select(k => k.Governs ? Set(k, place[c.Member]) : k)] })] };
        using JsonDocument json = JsonDocument.Parse(ViewerData.Json(study));
        string[] page = [.. json.RootElement.GetProperty("results").EnumerateArray().Select(r => r.GetProperty("name").GetString()!).Where(strength.Contains)];
        Assert.Equal(shown, page.Length);
        Assert.All(strength.Take(own), name => Assert.Contains(name, page));
        Assert.Equal(own < 8, page.Contains(strength[10]) && page.Contains(strength[11]));
        Assert.Contains(json.RootElement.GetProperty("notes").EnumerateArray(), n => n.GetString()!.EndsWith($"{strength.Length - shown} more were checked.", StringComparison.Ordinal));

        Check Set(Check check, int i) => check with { Ratio = 0.9 - 0.01 * i, Combination = strength[i < 10 ? i % own : 10 + i % 2] };
    }

    /// <summary>Notional loads and the live load of the roof can bring a frame closer to buckling than the heaviest combination does.</summary>
    [Fact]
    public void The_frame_buckles_first_under_the_combination_that_is_named()
    {
        const int Storeys = 4;
        List<PhysicalMember> members = [];
        foreach ((double x, double y) in new[] { (0.0, 0.0), (Bay, 0), (Bay, Bay), (0, Bay) })
        {
            members.Add(Of($"C{x}{y}", MemberRole.Column, Heavy, new(x, y, 0), new(x, y, Storeys * Height)));
        }
        for (int floor = 1; floor <= Storeys; floor++)
        {
            foreach (double at in new[] { 0, Bay })
            {
                members.Add(Of($"X{at}/{floor}", MemberRole.Beam, Deep, new(0, at, floor * Height), new(Bay, at, floor * Height)));
                members.Add(Of($"Y{at}/{floor}", MemberRole.Beam, Deep, new(at, 0, floor * Height), new(at, Bay, floor * Height)));
            }
        }
        StudyResult study = Study.Run(new("tower.ifc", "IFC4", members, members.Count, []), new()
        {
            Loads = new() { FloorDeadKPa = 3, FloorLiveKPa = 5, RoofDeadKPa = 1, RoofLiveKPa = 1, WindKPa = 0.5 },
            Joints = new() { BeamToColumn = JointChoice.Rigid, ColumnBase = JointChoice.Rigid },
        });
        FrameAnalysis frame = new(study.Model);
        Dictionary<string, double> factors = study.Model.Combinations.Where(c => !Study.IsService(c.Name)).ToDictionary(c => c.Name, c => frame.Buckling(c, 1)[0].Factor);
        Near(factors.Values.Min(), factors[study.BucklingUnder], 1e-6);
        Near(factors.Values.Min(), study.Buckling[0].Factor, 1e-6);

        static PhysicalMember Of(string id, MemberRole role, SectionShape shape, Vec3 from, Vec3 to) =>
            new(id, id, role, from, to, role == MemberRole.Beam ? Vec3.UnitZ : Vec3.UnitY, shape, "S355", null, null, null, []);
    }

    /// <summary>A beam in a rigid floor has no force along its axis in the model. That is not the same as having none.</summary>
    [Fact]
    public void Forces_that_a_rigid_floor_hides_are_not_checked()
    {
        StudyResult rigid = Study.Run(House(), Plain);
        foreach (MemberCheck beam in rigid.Checks.Where(c => rigid.Runs.Single(r => r.Id == c.Member).Source.Role == MemberRole.Beam))
        {
            Assert.Equal((Outcome.NotChecked, true), (beam.Outcome, beam.PassedButForAxialForce));
            Assert.Contains(beam.Checks, c => c.Reason == "the rigid floor hides the force along this beam");
            Assert.DoesNotContain(beam.Checks, c => c.Reason.Contains("no combination puts the member in", StringComparison.Ordinal));
        }
        Assert.All(rigid.Checks.Where(c => !c.Member.StartsWith('G') && !c.Member.StartsWith('E') && !c.Member.StartsWith('S')), c => Assert.Equal(Outcome.Passed, c.Outcome));
        Assert.False(rigid.AllPassed);
        Assert.Contains("Members checked: 12 passed, 0 failed, 10 not fully checked; 0 not checked at all", Summed(rigid), StringComparison.Ordinal);
        Assert.Contains("10 of those not fully checked passed all but one thing: a rigid floor hides the force along them", Summed(rigid), StringComparison.Ordinal);

        // Without the plate the girder beside a brace is pushed, and that is checked.
        StudyResult soft = Study.Run(House(), Loose);
        Assert.Contains(soft.Checks.Single(c => c.Member == "G0/1").Checks, c => c.Clause.StartsWith("E3", StringComparison.Ordinal) && c.Demand > 1000);
    }

    /// <summary>A slack beam swings sideways far below the building. Its frequency says nothing about the building.</summary>
    [Fact]
    public void The_building_sways_at_its_own_frequency()
    {
        PhysicalModel house = House();
        PhysicalMember slack = new("Z", "Slack", MemberRole.Beam, new(0, Bay / 2, Height), new(Bay / 2, Bay / 2, Height), Vec3.UnitZ, new RectangleShape(0.15, 0.004), "S355", "Level 1", null, null, []);
        StudyResult study = Study.Run(house with { Members = [.. house.Members, slack], Read = house.Read + 1 }, Plain);
        VibrationMode sway = Assert.IsType<VibrationMode>(study.Sway);
        Assert.True(Math.Max(sway.MassShare.X, sway.MassShare.Y) > 0.5);
        Assert.False(sway.Shape.IsLocal);
        Assert.True(study.Vibration[0].Shape.IsLocal);
        Assert.True(study.Vibration[0].Frequency < 0.5 * sway.Frequency);
        string text = Summed(study);
        Assert.Contains(FormattableString.Invariant($"The building sways at {sway.Frequency:0.00} Hz"), text, StringComparison.Ordinal);
        Assert.Contains(FormattableString.Invariant($"Single members vibrate from {study.Vibration[0].Frequency:0.00} Hz"), text, StringComparison.Ordinal);

        Assert.Contains("No sway of the building as a whole was found", Summed(study with { Sway = null }), StringComparison.Ordinal);
    }

    /// <summary>C2.3(b) by hand: a mast under 0.7 of its yield load and a push at its top, bent with 0.8 tau_b of its stiffness.</summary>
    [Fact]
    public void Heavily_loaded_members_bend_more()
    {
        const double High = 2, Push = 1000, R = 0.7, Tau = 4 * R * (1 - R);
        Section section = Sections.Of("", Heavy);
        Material steel = new("S355", 200e9, 77.2e9, 0, 355e6, 490e6), soft = steel with { E = 0.8 * steel.E, G = 0.8 * steel.G };
        double yield = steel.Fy * section.Area;
        AnalysisModel mast = new([new("a", Vec3.Zero, Freedoms.All), new("b", new(0, 0, High))], [new("m", "a", "b", section with { ShearY = 0, ShearZ = 0 }, soft, Vec3.UnitX)],
            [new("load", [new NodeLoad("b", new(Push, 0, -R * yield))])], []);
        Combination only = new("load", new Dictionary<string, double> { ["load"] = 1 });
        AnalysisResult found = Yielding.SecondOrder(new(mast), mast, only, new Dictionary<string, double> { ["m"] = yield }, out IReadOnlyDictionary<string, double> tau);
        Near(Tau, tau["m"], 1e-6);
        double k = Math.Sqrt(R * yield / (Tau * soft.E * section.Iy));
        Near(Push * Math.Tan(k * High) / k, Math.Abs(found.Reactions["a"].Moment.Y), 1e-3);

        // At half the yield load nothing changes.
        _ = Yielding.SecondOrder(new(mast), mast, only, new Dictionary<string, double> { ["m"] = 1.45 * yield }, out tau);
        Assert.Empty(tau);
    }

    [Fact]
    public void Heavily_loaded_columns_are_softened_and_it_says_so()
    {
        PhysicalModel house = House();
        house = house with { Members = [.. house.Members.Select(m => m.Role == MemberRole.Column ? m with { Shape = new IShape(0.2, 0.2, 0.009, 0.015, 0.018), Material = "S235" } : m)] };
        foreach ((DesignMethod method, double load) in new[] { (DesignMethod.Lrfd, 95), (DesignMethod.Asd, 70) })
        {
            StudyResult study = Study.Run(house, Loose with { Method = method, Loads = Loose.Loads with { FloorDeadKPa = load, WindKPa = 0 } });
            Finding[] softened = [.. study.Findings.Where(f => f.Code == "tau-b")];
            Assert.Contains(softened, f => f.Subject == "C00");
            Assert.All(softened, f => Assert.Equal(Severity.Note, f.Severity));
            Assert.Empty(study.Unstable);
        }
    }

    /// <summary>
    /// A beam that leads from a frame into the air, with another hung from its end. Whether the solver notices that this is loose is
    /// decided by the last digits, which differ between the frame as it is and the softened one. At these angles only the second was found loose.
    /// </summary>
    [Fact]
    public void A_frame_that_only_seems_to_stand_is_not_a_crash()
    {
        foreach (double angle in new[] { 0.05, 0.65, 0.7, 0.75, 2, 2.35, 2.45 })
        {
            Vec3 across = At(0, 1, 0);
            PhysicalModel mast = new("mast.ifc", "IFC4",
            [
                Of("C1", MemberRole.Column, At(0, 0, 0), At(0, 0, 4), across, Heavy), Of("C2", MemberRole.Column, At(0, 5, 0), At(0, 5, 4), across, Heavy),
                Of("E", MemberRole.Beam, At(0, 0, 4), At(0, 5, 4), Vec3.UnitZ, Light), Of("G", MemberRole.Beam, At(0, 0, 4), At(6, 0, 5), Vec3.UnitZ, Deep),
                Of("F", MemberRole.Beam, At(6, 0, 5), At(6, 5, 5), Vec3.UnitZ, Light),
            ], 5, []);
            StudyResult study = Study.Run(mast, new() { Joints = new() { BeamToColumn = JointChoice.Pinned, BeamToBeam = JointChoice.Pinned, ColumnBase = JointChoice.Rigid } });
            Assert.False(study.AllPassed);
            Assert.Contains(study.Findings, f => f.Severity == Severity.Error);

            Vec3 At(double x, double y, double z) => new(Math.Cos(angle) * x - Math.Sin(angle) * y, Math.Sin(angle) * x + Math.Cos(angle) * y, z);
        }

        static PhysicalMember Of(string id, MemberRole role, Vec3 from, Vec3 to, Vec3 up, SectionShape shape) =>
            new(id, id, role, from, to, up, shape, "S355", null, null, null, []);
    }

    /// <summary>Ten metres drawn as ten and read as millimetres: everything lies within the reach of one joint, or is thinner than a hair.</summary>
    [Fact]
    public void Trouble_in_the_analysis_is_explained()
    {
        PhysicalModel house = House();
        PhysicalModel tiny = house with { Members = [.. house.Members.Select(m => m with { Start = 0.001 * m.Start, End = 0.001 * m.End })] };
        UserException e = Assert.Throws<UserException>(() => Study.Run(tiny, Plain));
        Assert.Contains("unit", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Pictures_need_fewer_stations_but_no_other_numbers()
    {
        foreach (AnalysisResult result in Study.Run(House(), Plain).Results)
        {
            Thinning thinning = new(result);
            (int before, int after) = (0, 0);
            foreach (IReadOnlyList<Station> all in result.Members.Values.Select(m => m.Stations))
            {
                IReadOnlyList<Station> few = thinning.Of(all);
                (before, after) = (before + all.Count, after + few.Count);
                Assert.Equal((all[0], all[^1]), (few[0], few[^1]));
                Assert.Equal(all.Max(s => Math.Abs(s.Forces.My)), few.Max(s => Math.Abs(s.Forces.My)));
                Assert.Equal(all.Max(s => Math.Abs(s.Forces.Mz)), few.Max(s => Math.Abs(s.Forces.Mz)));
                double allowed = Math.Max(0.015 * all.Max(s => Math.Max(Math.Abs(s.Forces.My), Math.Max(Math.Abs(s.Forces.Mz), Math.Abs(s.Forces.T)))), 0.002 * result.Members.Values.SelectMany(m => m.Stations).Max(s => Math.Max(Math.Abs(s.Forces.My), Math.Max(Math.Abs(s.Forces.Mz), Math.Abs(s.Forces.T)))));
                foreach (Station s in all)
                {
                    int next = Math.Max(1, few.TakeWhile(q => q.At < s.At).Count());
                    (Station a, Station b) = (few[next - 1], few[Math.Min(next, few.Count - 1)]);
                    double t = (s.At - a.At) / (b.At - a.At);
                    Assert.InRange(s.Forces.My - a.Forces.My - t * (b.Forces.My - a.Forces.My), -1.000001 * allowed, 1.000001 * allowed);
                }
            }
            Assert.True(after < 0.8 * before, $"{result.Name}: {after} of {before}");
        }
    }

    /// <summary>The same loads, but floors that may change shape in their plane, so that beams show the forces along them.</summary>
    private static Project Loose => Plain with { Loads = Plain.Loads with { RigidFloors = false } };

    private static string Summed(StudyResult study)
    {
        using StringWriter text = new();
        Summary.Write(study, text);
        return text.ToString();
    }

    private static double Length(AnalysisModel model, Member m)
    {
        Dictionary<string, Vec3> at = model.Nodes.ToDictionary(n => n.Id, n => n.Position);
        return (at[m.End] + m.EndOffset - at[m.Start] - m.StartOffset).Length;
    }

    private static void Near(double expected, double actual, double relative) =>
        Assert.InRange(actual, expected - relative * Math.Abs(expected), expected + relative * Math.Abs(expected));
}
