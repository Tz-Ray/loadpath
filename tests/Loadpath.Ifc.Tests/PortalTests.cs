using Loadpath.Model;

namespace Loadpath.Ifc.Tests;

/// <summary>
/// Reads Files/portal.ifc, whose header says what is in it. All numbers here were worked out by hand from that.
/// </summary>
public class PortalTests
{
    private static readonly PhysicalModel Portal = Read();

    private static PhysicalModel Read()
    {
        using FileStream file = File.OpenRead(Ifc.PathOf("portal.ifc"));
        return IfcReader.Read(file, "portal.ifc");
    }

    private static PhysicalMember Named(string name) => Portal.Members.Single(m => m.Name == name);

    [Fact]
    public void All_members_are_read()
    {
        Ifc.Accounted(Portal);
        Assert.Equal(("portal.ifc", "IFC4", 4), (Portal.Source, Portal.Schema, Portal.Read));
        Assert.Equal(["C1", "C2", "B1", "D1"], Portal.Members.Select(m => m.Name));
        Assert.Empty(Portal.Findings);
    }

    [Fact]
    public void Columns_stand_where_the_nested_placements_put_them()
    {
        PhysicalMember first = Named("C1");
        PhysicalMember second = Named("C2");

        Assert.Equal((MemberRole.Column, "Ground floor", "S355"), (first.Role, first.Storey, first.Material));
        Assert.Equal(new IShape(0.2, 0.2, 0.009, 0.015, 0.018), first.Shape);
        Ifc.Near(new(10, 20, 0.5), first.Start);
        Ifc.Near(new(10, 20, 4.5), first.End);
        Ifc.Near(new(-1, 0, 0), first.Up);
        Assert.Null(first.AxisStart);

        Ifc.Near(new(10, 26, 0.5), second.Start);
        Ifc.Near(new(10, 26, 4.5), second.End);
        Ifc.Near(new(0, -1, 0), second.Up);
    }

    [Fact]
    public void The_beam_lies_below_its_axis_and_is_shorter()
    {
        PhysicalMember beam = Named("B1");

        Assert.Equal((MemberRole.Beam, "Level 1", "S355"), (beam.Role, beam.Storey, beam.Material));
        Assert.Equal(new IShape(0.3, 0.15, 0.0071, 0.0107, 0.015), beam.Shape);
        Ifc.Near(new(10, 20.1, 4.35), beam.Start);
        Ifc.Near(new(10, 25.9, 4.35), beam.End);
        Ifc.Near(new(0, 0, 1), beam.Up);
        Ifc.Near(new(10, 20, 4.5), beam.AxisStart);
        Ifc.Near(new(10, 26, 4.5), beam.AxisEnd);
    }

    [Fact]
    public void The_brace_runs_from_corner_to_corner()
    {
        PhysicalMember brace = Named("D1");

        Assert.Equal((MemberRole.Brace, "S355"), (brace.Role, brace.Material));
        Assert.Equal(new PipeShape(0.1143, 0.005), brace.Shape);
        Ifc.Near(new(10, 20, 0.5), brace.Start);
        Ifc.Near(new(10, 26, 4.5), brace.End);
    }

    [Fact]
    public void Connections_go_both_ways()
    {
        Assert.Equal([Named("B1").Id], Named("C1").ConnectedTo);
        Assert.Equal([Named("B1").Id], Named("C2").ConnectedTo);
        Assert.Equal([Named("C1").Id, Named("C2").Id], Named("B1").ConnectedTo);
        Assert.Empty(Named("D1").ConnectedTo);
    }
}
