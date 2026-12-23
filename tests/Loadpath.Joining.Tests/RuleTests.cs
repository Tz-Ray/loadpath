using Loadpath.Model;

namespace Loadpath.Joining.Tests;

/// <summary>
/// One small drawing per rule. Beams are 300 deep and 150 wide, columns 300 by 300, braces 100 by 100. With tops of steel at 4 m,
/// beam axes are at 3.85 m.
/// </summary>
public class RuleTests
{
    private static readonly PhysicalMember LeftColumn = Make.Column("C1", new(0, 0, 0), new(0, 0, 4));
    private static readonly PhysicalMember RightColumn = Make.Column("C2", new(6, 0, 0), new(6, 0, 4));

    /// <summary>Stops 10 mm short of the faces of both columns, which are at 0.15 and 5.85.</summary>
    private static readonly PhysicalMember Girder = Make.Beam("G", new(0.16, 0, 3.85), new(5.84, 0, 3.85));

    [Fact]
    public void A_beam_is_joined_to_the_column_whose_face_it_stops_short_of()
    {
        JoinedModel model = Make.Join(LeftColumn, RightColumn, Girder);

        JointDecision start = Of(model, "G", MemberEnd.Start);
        Assert.Equal((JointRule.Frames, "C1"), (start.Rule, start.JoinedTo));
        Assert.Equal(0.01, start.Gap, 5);
        Assert.Equal(0.16, start.Extension, 9);
        Assert.Equal(0, start.Offset, 9);
        Assert.Equal(3.85, start.At, 9);
        Assert.Equal((Fixity.Pinned, FixityRule.BeamToColumn), (start.Fixity, start.FixityRule));

        // 10 mm of the 150 mm that half the beam's depth allows.
        Assert.Equal(1 - 0.01 / 0.15, start.Confidence, 4);

        Near(new(0, 0, 3.85), Position(model, start.Node));
        Member beam = Assert.Single(model.Members, m => m.Source == "G");
        Assert.Equal(Freedoms.RotY | Freedoms.RotZ, beam.StartRelease);
        Assert.Equal(beam.StartRelease, beam.EndRelease);

        // The column's own top is within the depth of the beam, so it ends in the same node, 150 mm lower than drawn.
        JointDecision top = Of(model, "C1", MemberEnd.End);
        Assert.Equal((start.Node, "G"), (top.Node, top.JoinedTo));
        Assert.Equal(-0.15, top.Extension, 9);
        Assert.Equal(4, model.Nodes.Count);
        Assert.Empty(model.Findings);
    }

    [Fact]
    public void A_column_that_runs_through_is_cut_at_every_floor()
    {
        JoinedModel model = Make.Join(
            Make.Column("C1", new(0, 0, 0), new(0, 0, 8)), RightColumn, Girder,
                Make.Beam("G2", new(0.16, 0, 7.85), new(3, 0, 7.85)));

        Member[] pieces = [.. model.Members.Where(m => m.Source == "C1")];
        Assert.Equal(["C1/1", "C1/2"], pieces.Select(p => p.Id));
        Assert.Equal(pieces[0].End, pieces[1].Start);
        Near(new(0, 0, 3.85), Position(model, pieces[0].End));
        Assert.All(pieces, p => Assert.Equal(Freedoms.None, p.StartRelease | p.EndRelease));
    }

    [Fact]
    public void Tops_of_steel_line_up_so_a_shallow_beam_gets_a_rigid_link_down_to_the_girder_axis()
    {
        // 200 deep: its axis is at 3.90, 50 mm above that of the girder.
        JoinedModel model = Make.Join(
            LeftColumn, RightColumn, Girder,
                Make.Beam("S", new(2, 0.01, 3.9), new(2, 3, 3.9), new IShape(0.2, 0.1, 0.006, 0.009)));

        JointDecision start = Of(model, "S", MemberEnd.Start);
        Assert.Equal((JointRule.Frames, "G"), (start.Rule, start.JoinedTo));
        Assert.Equal(1.84, start.At, 9);
        Assert.Equal(0.01, start.Extension, 9);
        Assert.Equal(0.05, start.Offset, 9);
        Near(new(2, 0, 3.85), Position(model, start.Node));
        Near(new(0, 0, 0.05), Assert.Single(model.Members, m => m.Source == "S").StartOffset);
        Assert.Equal(2, model.Members.Count(m => m.Source == "G"));
    }

    [Fact]
    public void Beams_from_both_sides_at_different_levels_share_a_node_only_if_their_depths_overlap()
    {
        PhysicalMember column = Make.Column("C1", new(0, 0, 0), new(0, 0, 8));
        PhysicalMember right = Make.Beam("R", new(0.16, 0, 3.85), new(3, 0, 3.85));

        // The left beam is 100 mm lower, sharing 200 mm of depth, and then 400 mm lower, sharing none.
        JoinedModel slightly = Make.Join(column, right, Make.Beam("L", new(-0.16, 0, 3.75), new(-3, 0, 3.75)));
        JoinedModel clearly = Make.Join(column, right, Make.Beam("L", new(-0.16, 0, 3.45), new(-3, 0, 3.45)));

        Assert.Equal(Of(slightly, "R", MemberEnd.Start).Node, Of(slightly, "L", MemberEnd.Start).Node);
        Assert.NotEqual(Of(clearly, "R", MemberEnd.Start).Node, Of(clearly, "L", MemberEnd.Start).Node);
    }

    [Fact]
    public void A_column_carries_the_beam_that_runs_over_it()
    {
        // The columns stop at the underside of the beam, at 3.70.
        JoinedModel model = Make.Join(
            Make.Column("C1", new(0, 0, 0), new(0, 0, 3.7)), Make.Column("C2", new(4, 0, 0), new(4, 0, 3.7)),
            Make.Beam("G", new(-1, 0, 3.85), new(4.15, 0, 3.85)));

        JointDecision top = Of(model, "C1", MemberEnd.End);
        Assert.Equal((JointRule.Frames, "G"), (top.Rule, top.JoinedTo));
        Assert.Equal(1, top.At, 9);
        Assert.Equal(0.15, top.Extension, 9);
        Assert.Equal((Fixity.Pinned, FixityRule.BeamToColumn), (top.Fixity, top.FixityRule));

        // The beam passes over the first column and stops over the second.
        Assert.Equal((JointRule.Loose, JointRule.Frames),
            (Of(model, "G", MemberEnd.Start).Rule, Of(model, "G", MemberEnd.End).Rule));
        Assert.Equal("C2", Of(model, "G", MemberEnd.End).JoinedTo);
        Assert.Equal(2, model.Members.Count(m => m.Source == "G"));
    }

    [Fact]
    public void Two_beams_that_meet_on_a_column_are_joined_to_it_and_not_continuous()
    {
        JoinedModel model = Make.Join(
            Make.Column("C1", new(0, 0, 0), new(0, 0, 3.7)), Make.Column("C2", new(-5, 0, 0), new(-5, 0, 3.7)),
            Make.Column("C3", new(5, 0, 0), new(5, 0, 3.7)),
            Make.Beam("L", new(-5.1, 0, 3.85), new(-0.005, 0, 3.85)), Make.Beam("R", new(0.005, 0, 3.85), new(5.1, 0, 3.85)));

        Assert.Equal(("C1", FixityRule.BeamToColumn),
            (Of(model, "L", MemberEnd.End).JoinedTo, Of(model, "L", MemberEnd.End).FixityRule));
        Assert.Equal(("C1", FixityRule.BeamToColumn),
            (Of(model, "R", MemberEnd.Start).JoinedTo, Of(model, "R", MemberEnd.Start).FixityRule));

        // With both beams pinned, the column has to hold the node.
        Assert.Equal((Fixity.Rigid, FixityRule.HoldsJoint),
            (Of(model, "C1", MemberEnd.End).Fixity, Of(model, "C1", MemberEnd.End).FixityRule));
    }

    [Theory]
    [InlineData(0.01)]
    [InlineData(0.25)] // the thickness of a slab
    public void Column_pieces_act_as_one(double gap)
    {
        JoinedModel model = Make.Join(LeftColumn, Make.Column("C3", new(0, 0, 4 + gap), new(0, 0, 8)));

        JointDecision foot = Of(model, "C3", MemberEnd.Start), head = Of(model, "C1", MemberEnd.End);
        Assert.Equal((JointRule.Splice, "C1"), (foot.Rule, foot.JoinedTo));
        Assert.Equal((JointRule.Splice, "C3"), (head.Rule, head.JoinedTo));
        Assert.Equal((Fixity.Rigid, FixityRule.Continuous), (head.Fixity, head.FixityRule));
        Assert.Equal(gap, foot.Gap, 5);

        // One base alone has to be fixed, whatever the option says.
        Assert.Equal(Freedoms.All, Assert.Single(model.Nodes, n => n.Fixed != Freedoms.None).Fixed);
    }

    [Fact]
    public void Rafters_at_a_ridge_are_rigid_because_nothing_else_holds_them()
    {
        JoinedModel model = Make.Join(
            Make.Column("C1", new(0, 0, 0), new(0, 0, 4)), Make.Column("C2", new(12, 0, 0), new(12, 0, 4)),
            Make.Beam("R1", new(0.16, 0, 3.9), new(5.995, 0, 5)), Make.Beam("R2", new(6.005, 0, 5), new(11.84, 0, 3.9)));

        JointDecision ridge = Of(model, "R1", MemberEnd.End);
        Assert.Equal((JointRule.Splice, "R2"), (ridge.Rule, ridge.JoinedTo));
        Assert.Equal((Fixity.Rigid, FixityRule.HoldsJoint), (ridge.Fixity, ridge.FixityRule));
    }

    [Fact]
    public void A_brace_goes_to_the_joint_its_axis_points_at()
    {
        // From the foot of C1 to where the axes of girder and C2 cross, short of both by half a metre.
        Vec3 foot = new(0, 0, 0), corner = new(6, 0, 3.85), along = (corner - foot).Normalized();
        JoinedModel model = Make.Join(LeftColumn, RightColumn, Girder, Make.Brace("B", foot + 0.5 * along, corner - 0.5 * along));

        JointDecision top = Of(model, "B", MemberEnd.End), bottom = Of(model, "B", MemberEnd.Start);

        // Its axis reaches the underside of the girder first. The node is the one that girder and column share.
        Assert.Equal((JointRule.Brace, "G"), (top.Rule, top.JoinedTo));
        Assert.Equal((JointRule.Brace, "C1"), (bottom.Rule, bottom.JoinedTo));
        Assert.Equal(0.5, top.Extension, 9);
        Assert.Equal(0, top.Offset, 9);
        Assert.Equal(Of(model, "G", MemberEnd.End).Node, top.Node);
        Assert.Equal(Of(model, "C1", MemberEnd.Start).Node, bottom.Node);
        Assert.Equal((Fixity.Pinned, FixityRule.Brace), (top.Fixity, top.FixityRule));
    }

    [Fact]
    public void Braces_that_end_near_the_middle_of_a_girder_split_it_once()
    {
        // Both aim at the girder's axis, but 60 mm apart, and stop 0.4 m short.
        JoinedModel model = Make.Join(LeftColumn, RightColumn, Girder, Towards("B1", new(0, 0, 0), new(2.97, 0, 3.85)),
            Towards("B2", new(6, 0, 0), new(3.03, 0, 3.85)));

        JointDecision first = Of(model, "B1", MemberEnd.End), second = Of(model, "B2", MemberEnd.End);
        Assert.Equal(("G", "G"), (first.JoinedTo, second.JoinedTo));
        Assert.Equal(first.Node, second.Node);
        Assert.Equal(2, model.Members.Count(m => m.Source == "G"));
        Near(new(3, 0, 3.85), Position(model, first.Node));

        static PhysicalMember Towards(string id, Vec3 start, Vec3 point)
        {
            Vec3 along = (point - start).Normalized();
            return Make.Brace(id, start + 0.5 * along, point - 0.4 * along);
        }
    }

    [Fact]
    public void Braces_that_cross_are_reported_but_not_joined()
    {
        JoinedModel model = Make.Join(
            LeftColumn, RightColumn, Girder, Make.Brace("B1", new(0.4, 0, 0.25), new(5.6, 0, 3.6)),
                Make.Brace("B2", new(5.6, 0, 0.25), new(0.4, 0, 3.6)));

        Assert.DoesNotContain(model.Joints(), j => j.IsSupersetOf(["B1", "B2"]));
        Assert.Contains(model.Findings, f => f is { Code: "brace-crosses", Severity: Severity.Note });
    }

    [Fact]
    public void Halves_of_a_brace_are_joined_to_the_one_that_runs_between_them()
    {
        JoinedModel model = Make.Join(
            LeftColumn, RightColumn, Girder, Make.Brace("B1", new(0.4, 0, 0.4), new(5.6, 0, 3.6)),
            Make.Brace("B2", new(5.6, 0, 0.4), new(3.13, 0, 1.92)), Make.Brace("B3", new(2.87, 0, 2.08), new(0.4, 0, 3.6)));

        Assert.Contains(model.Joints(), j => j.SetEquals(["B1", "B2", "B3"]));
    }

    [Fact]
    public void Braces_that_meet_in_mid_air_are_joined_and_stand_on_the_ground_if_they_are_level_with_a_base()
    {
        // They aim at (3, 0, 0) and stop 0.2 m short of it, 71 mm of that per half thickness: neither body reaches the other.
        Vec3 point = new(3, 0, 0), left = new Vec3(-3, 0, 3.85).Normalized(), right = new Vec3(3, 0, 3.85).Normalized();
        JoinedModel model = Make.Join(
            LeftColumn, RightColumn, Girder,
            Make.Brace("B1", point + 0.2 * left, point + 4.4 * left), Make.Brace("B2", point + 0.2 * right, point + 4.4 * right));

        JointDecision first = Of(model, "B1", MemberEnd.Start), second = Of(model, "B2", MemberEnd.Start);
        Assert.Equal(first.Node, second.Node);
        Assert.Equal(JointRule.Ground, first.Rule);
        Near(point, Position(model, first.Node));
        Assert.Equal(3, model.Structures.Single().Bases);
    }

    [Fact]
    public void Both_braces_stand_on_the_ground_if_one_ends_against_the_side_of_the_other()
    {
        // B1 runs on to 50 mm from the point where the axes meet, B2 stops against its side.
        Vec3 point = new(3, 0, 0), left = new Vec3(-3, 0, 3.85).Normalized(), right = new Vec3(3, 0, 3.85).Normalized();
        JoinedModel model = Make.Join(
            LeftColumn, RightColumn, Girder,
            Make.Brace("B1", point - 0.05 * left, point + 4.4 * left),
                Make.Brace("B2", point + 0.08 * right, point + 4.4 * right));

        Assert.Equal((JointRule.Ground, JointRule.Ground),
            (Of(model, "B1", MemberEnd.Start).Rule, Of(model, "B2", MemberEnd.Start).Rule));
        Assert.Equal(Of(model, "B1", MemberEnd.Start).Node, Of(model, "B2", MemberEnd.Start).Node);
    }

    [Fact]
    public void A_purlin_lying_on_a_beam_is_joined_and_one_passing_clear_of_it_is_not()
    {
        // Girder top at 4.00. The purlin is 160 deep, so its axis is at 4.08 when it lies on the girder.
        IShape purlin = new(0.16, 0.08, 0.005, 0.007);
        JoinedModel lying = Make.Join(LeftColumn, RightColumn, Girder, Make.Beam("P", new(3, -2, 4.08), new(3, 2, 4.08), purlin));
        JoinedModel clear = Make.Join(LeftColumn, RightColumn, Girder, Make.Beam("P", new(3, -2, 4.13), new(3, 2, 4.13), purlin));

        Assert.Contains(lying.Joints(), j => j.SetEquals(["G", "P"]));
        Assert.Contains(lying.Findings, f => f.Code == "joined-in-passing");
        Member piece = lying.Members.First(m => m.Source == "P");
        Near(new(0, 0, 0.23), piece.EndOffset);

        Assert.DoesNotContain(clear.Joints(), j => j.Contains("P"));
        Assert.Contains(clear.Findings, f => f is { Code: "isolated-member", Subject: "P" });
    }

    [Fact]
    public void The_end_of_a_purlin_that_nothing_else_carries_is_given_more_room()
    {
        // 40 mm above the girder: too far for a member that passes, not for one that ends there.
        IShape purlin = new(0.16, 0.08, 0.005, 0.007);
        JoinedModel model = Make.Join(LeftColumn, RightColumn, Girder, Make.Beam("P", new(3, 0, 4.12), new(3, 4, 4.12), purlin));

        JointDecision start = Of(model, "P", MemberEnd.Start);
        Assert.Equal((JointRule.Bearing, "G"), (start.Rule, start.JoinedTo));

        // 40 mm of a fifth of the mean size, 0.2 (0.16 + 0.30) / 2 = 46 mm.
        Assert.Equal(1 - 0.04 / 0.046, start.Confidence, 4);
    }

    [Fact]
    public void Beams_on_separate_columns_across_an_expansion_joint_stay_apart()
    {
        // The second building's column is 350 mm further on: 50 mm between the faces.
        JoinedModel model = Make.Join(
            LeftColumn, RightColumn, Girder, Make.Column("D1", new(6.35, 0, 0), new(6.35, 0, 4)),
            Make.Column("D2", new(12, 0, 0), new(12, 0, 4)),
            Make.Beam("H", new(6.51, 0, 3.85), new(11.84, 0, 3.85)));

        Assert.Equal(2, model.Structures.Count);
        Assert.Contains(model.Findings, f => f.Code == "separate-structure");
        Assert.DoesNotContain(model.Joints(), j => j.Contains("G") && (j.Contains("H") || j.Contains("D1")));
    }

    [Fact]
    public void A_beam_held_at_one_end_only_is_rigid_there()
    {
        JoinedModel model = Make.Join(LeftColumn, RightColumn, Girder, Make.Beam("K", new(6.16, 0, 3.85), new(7.5, 0, 3.85)));

        Assert.Equal((Fixity.Rigid, FixityRule.OnlySupport),
            (Of(model, "K", MemberEnd.Start).Fixity, Of(model, "K", MemberEnd.Start).FixityRule));
        Assert.Equal(JointRule.Loose, Of(model, "K", MemberEnd.End).Rule);
        Finding loose = Assert.Single(model.Findings);
        Assert.Equal(("loose-end", Severity.Note, "K"), (loose.Code, loose.Severity, loose.Subject));
    }

    [Fact]
    public void A_beam_that_stops_too_far_short_is_a_near_miss_with_the_distance_in_the_finding()
    {
        // 200 mm from the face of C2, where half its depth, 150 mm, is allowed.
        PhysicalMember girder = Make.Beam("G", new(0.16, 0, 3.85), new(5.65, 0, 3.85));
        JoinedModel model = Make.Join(LeftColumn, RightColumn, girder);

        JointDecision end = Of(model, "G", MemberEnd.End);
        Assert.Equal((JointRule.Loose, "C2"), (end.Rule, end.RunnerUp));
        Assert.Equal(0.2, end.RunnerUpGap, 5);
        Finding miss = Assert.Single(model.Findings, f => f.Code == "near-miss");
        Assert.Contains("C2 is 0.200 m ahead; at most 0.150 m is allowed", miss.Message, StringComparison.Ordinal);

        // More slack for the whole drawing joins it.
        JoinedModel loosely = Joiner.Join(Make.Model(LeftColumn, RightColumn, girder), Make.Options with { Slack = 1.5 });
        Assert.Equal("C2", Of(loosely, "G", MemberEnd.End).JoinedTo);
    }

    [Fact]
    public void Columns_stand_on_the_ground_unless_they_stand_on_something()
    {
        // C3 is planted on the girder. C4 hangs 2 m above the girder's other half.
        JoinedModel model = Make.Join(
            LeftColumn, RightColumn, Girder, Make.Column("C3", new(2, 0, 4), new(2, 0, 7)),
                Make.Column("C4", new(4, 0, 6), new(4, 0, 9)));

        Assert.Equal(JointRule.Ground, Of(model, "C1", MemberEnd.Start).Rule);
        Node foot = model.Nodes.Single(n => n.Id == Of(model, "C1", MemberEnd.Start).Node);
        Assert.Equal(Freedoms.Translations | Freedoms.RotZ, foot.Fixed);
        Assert.Equal((JointRule.Frames, "G"), (Of(model, "C3", MemberEnd.Start).Rule, Of(model, "C3", MemberEnd.Start).JoinedTo));

        JointDecision hanging = Of(model, "C4", MemberEnd.Start);
        Assert.Equal((JointRule.Loose, "G"), (hanging.Rule, hanging.RunnerUp));
        Assert.Equal(2, hanging.RunnerUpGap, 5);
        Assert.Contains(model.Findings, f => f is { Code: "no-base", Subject: "C4", Severity: Severity.Warning });
        Assert.DoesNotContain(model.ToAnalysisModel([], []).Members, m => m.Source == "C4");
    }

    [Fact]
    public void Columns_on_ground_beams_are_taken_as_bases_with_a_warning()
    {
        JoinedModel model = Make.Join(LeftColumn, RightColumn, Girder, Make.Beam("F", new(-0.3, 0, -0.15), new(6.3, 0, -0.15)));

        Assert.Equal(2, model.Structures.Single().Bases);
        Assert.Equal(["C1", "C2"], model.Findings.Where(f => f is { Code: "doubtful-base", Severity: Severity.Warning })
            .Select(f => f.Subject));
        Assert.True(Of(model, "C1", MemberEnd.Start).Confidence < 0.5);
    }

    [Fact]
    public void A_mast_is_held_against_overturning_even_if_bases_are_pinned()
    {
        JoinedModel model = Make.Join(LeftColumn);

        Assert.Equal(Freedoms.All, model.Nodes.Single(n => n.Id == Of(model, "C1", MemberEnd.Start).Node).Fixed);
        Assert.Equal(FixityRule.OnlySupport, Of(model, "C1", MemberEnd.Start).FixityRule);
    }

    [Fact]
    public void A_pinned_base_is_reported_as_pinned()
    {
        PhysicalModel portal = Make.Model(LeftColumn, RightColumn, Girder);

        JointDecision pinned = Of(Joiner.Join(portal, Make.Options), "C1", MemberEnd.Start);
        Assert.Equal((JointRule.Ground, Fixity.Pinned, FixityRule.Base), (pinned.Rule, pinned.Fixity, pinned.FixityRule));

        JointDecision held = Of(Joiner.Join(portal, Make.Options with { ColumnBase = Fixity.Rigid }), "C1", MemberEnd.Start);
        Assert.Equal((Fixity.Rigid, FixityRule.Base), (held.Fixity, held.FixityRule));

        // On a single base the structure would fall over, so that one is held whatever the option says.
        JointDecision single = Of(Make.Join(LeftColumn, Girder), "C1", MemberEnd.Start);
        Assert.Equal((Fixity.Rigid, FixityRule.OnlySupport), (single.Fixity, single.FixityRule));
    }

    [Fact]
    public void Joints_can_be_made_rigid()
    {
        PhysicalMember secondary = Make.Beam("S", new(2, 0.01, 3.85), new(2, 5, 3.85)),
            other = Make.Beam("H", new(0, 5.09, 3.85), new(6, 5.09, 3.85));
        JoiningOptions rigid =
            Make.Options with { BeamToColumn = Fixity.Rigid, BeamToBeam = Fixity.Rigid, ColumnBase = Fixity.Rigid };
        JoinedModel model = Joiner.Join(Make.Model(LeftColumn, RightColumn, Girder, secondary, other), rigid);

        Assert.All(model.Members, m => Assert.Equal(Freedoms.None, m.StartRelease | m.EndRelease));
        Assert.All(model.Nodes.Where(n => n.Fixed != Freedoms.None), n => Assert.Equal(Freedoms.All, n.Fixed));
    }

    [Fact]
    public void The_file_is_believed_when_it_states_a_connection_that_the_drawing_can_bear()
    {
        PhysicalMember near = Make.Beam("G", new(0.16, 0, 3.85), new(5.45, 0, 3.85)) with { ConnectedTo = ["C2"] };
        PhysicalMember far = Make.Beam("G", new(0.16, 0, 3.85), new(3, 0, 3.85)) with { ConnectedTo = ["C2", "unknown"] };

        JointDecision end = Of(Make.Join(LeftColumn, RightColumn, near), "G", MemberEnd.End);
        Assert.Equal((JointRule.Stated, "C2"), (end.Rule, end.JoinedTo));
        Assert.Equal(0.4, end.Gap, 5);

        JoinedModel apart = Make.Join(LeftColumn, RightColumn, far);
        Assert.Equal(JointRule.Loose, Of(apart, "G", MemberEnd.End).Rule);
        Assert.Contains(apart.Findings, f => f is { Code: "stated-connection-not-found", Subject: "G" });
    }

    [Fact]
    public void A_reference_axis_that_runs_on_to_the_grid_line_lengthens_the_reach()
    {
        // The body stops 400 mm short of the column's face, but the axis ends on the column's.
        PhysicalMember beam = Make.Beam(
            "G", new(0.16, 0, 3.85), new(5.45, 0, 3.85)) with
        { AxisStart = new(0, 0, 4), AxisEnd = new(6, 0, 4) };

        Assert.Equal("C2", Of(Make.Join(LeftColumn, RightColumn, beam), "G", MemberEnd.End).JoinedTo);
    }

    [Fact]
    public void A_channel_is_measured_from_its_outline_and_not_from_its_centroid()
    {
        // Web area 0.2 x 0.01 at 5 mm, flanges 2 x 0.09 x 0.01 at 55 mm: the centroid is 28.7 mm from the back of the web.
        // Its flanges point to -Y (up is Z and it runs along X, so y = z cross x = +Y; turned round here by running to -X).
        ChannelShape channel = new(0.2, 0.1, 0.01, 0.01);
        double toTips = 0.1 - (0.002 * 0.005 + 0.0018 * 0.055) / 0.0038;
        PhysicalMember along = Make.Beam("U", new(3, 0, 3.9), new(-3, 0, 3.9), channel);

        // A beam that ends 5 mm from the tips of the flanges, and one that ends 5 mm from the back of the web.
        JoinedModel model = Make.Join(
            along, Make.Beam("T", new(1, -toTips - 0.005, 3.85), new(1, -3, 3.85)),
                Make.Beam("W", new(-1, 0.1 - toTips + 0.005, 3.85), new(-1, 3, 3.85)));

        Assert.Equal(0.005, Of(model, "T", MemberEnd.Start).Gap, 5);
        Assert.Equal(0.005, Of(model, "W", MemberEnd.Start).Gap, 5);
    }

    internal static JointDecision Of(JoinedModel model, string member, MemberEnd end) =>
        model.Decisions.Single(d => d.Member == member && d.End == end);

    private static Vec3 Position(JoinedModel model, string node) => model.Nodes.Single(n => n.Id == node).Position;

    private static void Near(Vec3 expected, Vec3 actual) =>
        Assert.True((expected - actual).Length < 1e-6, $"expected {expected}, got {actual}");
}
