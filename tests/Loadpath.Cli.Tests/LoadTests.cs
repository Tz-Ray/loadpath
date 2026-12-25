using Loadpath.Loads;
using Loadpath.Model;

namespace Loadpath.Cli.Tests;

/// <summary>Whether all loads reach the ground, from the drawn members to the reactions.</summary>
public class LoadTests
{
    private static readonly SectionShape Ipe300 = new IShape(0.3, 0.15, 0.0071, 0.0107, 0.015);
    private static readonly SectionShape Ipe600 = new IShape(0.6, 0.22, 0.012, 0.019, 0.024);
    private static readonly SectionShape Heb200 = new IShape(0.2, 0.2, 0.009, 0.015, 0.018);
    private static readonly SectionShape Tube = new PipeShape(0.1143, 0.005);

    /// <summary>
    /// Two storeys of 4 m on a square of 6 m, braced on all sides. On each floor a secondary beam "S" runs along Y in the middle between
    /// the girders "G". The beams "E" close the floor at both sides.
    /// </summary>
    private static PhysicalModel Box(params string[] missing)
    {
        List<PhysicalMember> members = [];
        foreach (int side in new[] { 0, 6 })
        {
            Add($"C0{side}", MemberRole.Column, new(0, side, 0), new(0, side, 8), Vec3.UnitY, Heb200);
            Add($"C6{side}", MemberRole.Column, new(6, side, 0), new(6, side, 8), Vec3.UnitY, Heb200);
            foreach (int z in new[] { 4, 8 })
            {
                Add($"G{side}/{z}", MemberRole.Beam, new(0, side, z), new(6, side, z), Vec3.UnitZ, Ipe300);
                Add($"E{side}/{z}", MemberRole.Beam, new(side, 0, z), new(side, 6, z), Vec3.UnitZ, Ipe300);
                Add($"X{side}/{z}", MemberRole.Brace, new(0, side, z - 4), new(6, side, z), Vec3.UnitY, Tube);
                Add($"Y{side}/{z}", MemberRole.Brace, new(side, 0, z - 4), new(side, 6, z), Vec3.UnitX, Tube);
                if (side == 0)
                {
                    Add($"S/{z}", MemberRole.Beam, new(3, 0, z), new(3, 6, z), Vec3.UnitZ, Ipe300);
                }
            }
        }
        Assert.All(missing, id => Assert.Contains(members, m => m.Id == id));
        members.RemoveAll(m => missing.Contains(m.Id));
        return Of(members);

        void Add(string id, MemberRole role, Vec3 from, Vec3 to, Vec3 up, SectionShape shape) => members.Add(Drawn(id, role, from, to, up, shape));
    }

    private static PhysicalMember Drawn(string id, MemberRole role, Vec3 from, Vec3 to, Vec3 up, SectionShape shape) =>
        new(id, "Member " + id, role, from, to, up, shape, "S355", null, null, null, []);

    private static PhysicalModel Of(List<PhysicalMember> members) => new("box.ifc", "IFC4", members, members.Count, []);

    private static readonly Project Usual = new()
    {
        Loads = new() { FloorDeadKPa = 3.5, FloorLiveKPa = 2.4, RoofDeadKPa = 1, RoofLiveKPa = 1, WindKPa = 1, Span = Span.OneWay },
    };

    [Theory]
    [InlineData]
    [InlineData("E0/8")]
    [InlineData("E0/8", "E6/8")]
    [InlineData("E6/4")]
    public void Beams_left_out_take_no_load_with_them(params string[] missing)
    {
        StudyResult study = Study.Run(Box(missing), Usual);
        double steel = study.Model.Members.Sum(m => m.Section.Area * 7850 * 9.80665 * Length(study.Model, m));
        Near(4500 * 36 + steel, Reaction(study, "D").Z);
        Near(2400 * 36, Reaction(study, "L").Z);
        Near(1000 * 36, Reaction(study, "Lr").Z);
        Near(-1000 * 36, Reaction(study, "WX").X);
        Near(-1000 * 36, Reaction(study, "WY").Y);
        Finding[] open = [.. study.Findings.Where(f => f.Code == "open-bay")];
        Assert.Equal(missing.Length > 0 ? 1 : 0, open.Length);
        Assert.All(open, f => Assert.Contains("Member G0/", f.Message, StringComparison.Ordinal)); // by the name people know
    }

    /// <summary>Without the girders of the roof nothing says how its load gets anywhere. The rest is right, but it is not proven.</summary>
    [Fact]
    public void A_roof_without_a_load_does_not_pass()
    {
        // Rigid floors would hide the axial force of the beams, and then nothing passes. Without them the beam S holds the girders no
        // more than they hold it, so they span 6 m unbraced and only take a lighter floor.
        Project project = Usual with { Loads = Usual.Loads with { RigidFloors = false, FloorDeadKPa = 1.8 } };
        Assert.True(Study.Run(Box(), project).AllPassed);
        StudyResult study = Study.Run(Box("G0/8", "G6/8", "S/8"), project);
        Near(2400 * 36, Reaction(study, "L").Z);
        Near(-1000 * 36, Reaction(study, "WX").X);
        Near(-1000 * 36, Reaction(study, "WY").Y);
        Assert.False(study.AllPassed);
        Finding told = Assert.Single(study.Findings, f => f.Severity == Severity.Error);
        Assert.Contains("Member E0/8", told.Message, StringComparison.Ordinal);
        using StringWriter text = new();
        Summary.Write(study, text);
        Assert.Contains(told.Message, text.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Four cantilever columns under a heavy roof. In first order the wind gives each 1.5 kN x 4 m = 6 kNm at its foot, on the moved
    /// structure about twice that. C2.2b(d) of AISC 360-16 then wants the notional loads as well.
    /// </summary>
    [Fact]
    public void Slender_frames_get_notional_loads_beside_the_wind()
    {
        List<PhysicalMember> members = [];
        Vec3[] feet = [new(0, 0, 0), new(6, 0, 0), new(6, 6, 0), new(0, 6, 0)];
        for (int i = 0; i < 4; i++)
        {
            Vec3 head = feet[i] + 4 * Vec3.UnitZ;
            members.Add(Drawn($"C{i}", MemberRole.Column, feet[i], head, Vec3.UnitX, Heb200));
            members.Add(Drawn($"B{i}", MemberRole.Beam, head, feet[(i + 1) % 4] + 4 * Vec3.UnitZ, Vec3.UnitZ, Ipe600));
        }
        Project project = new()
        {
            Loads = new() { FloorDeadKPa = 0, FloorLiveKPa = 0, RoofDeadKPa = 25, RoofLiveKPa = 0, WindKPa = 0.5, Span = Span.TwoWay },
            Joints = new() { BeamToColumn = JointChoice.Pinned, ColumnBase = JointChoice.Rigid },
        };
        StudyResult study = Study.Run(Of(members), project);
        StudyResult without = Study.Run(Of(members), project with { Loads = project.Loads with { Notional = 0 } });
        Near(6000, Foot(study, "WY"));
        double wind = 6000, push = 0.002 * 1.2 * Weight() * 4 / 4, factor = Foot(without, "1.2D + WY") / wind;
        Assert.InRange(factor, 2.0, 2.15); // above 1.7, so the notional loads may not be left out
        // They grow with the frame like the wind does.
        Assert.InRange(Foot(study, "1.2D + WY + NY") / (factor * (wind + push)), 0.995, 1.005);
        Assert.InRange(Foot(study, "1.2D + WY + NY"), 16_800, 17_200);

        static double Foot(StudyResult study, string name) => study.Results.Single(r => r.Name == name).Reactions.Values.Max(r => Math.Abs(r.Moment.X));

        // What the heads of the columns carry: the lower half of a column stands on its foot.
        double Weight() => Reaction(study, "D").Z - study.Model.Members.Where(m => m.Source![0] == 'C').Sum(m => m.Section.Area * 7850 * 9.80665 * 2);
    }

    private static Vec3 Reaction(StudyResult study, string name) => study.Results.Single(r => r.Name == name).Reactions.Values.Aggregate(Vec3.Zero, (sum, r) => sum + r.Force);

    private static double Length(AnalysisModel model, Member m)
    {
        Dictionary<string, Vec3> at = model.Nodes.ToDictionary(n => n.Id, n => n.Position);
        return (at[m.End] + m.EndOffset - at[m.Start] - m.StartOffset).Length;
    }

    private static void Near(double expected, double actual) => Assert.InRange(actual, expected - 1e-5 * Math.Abs(expected), expected + 1e-5 * Math.Abs(expected));
}
