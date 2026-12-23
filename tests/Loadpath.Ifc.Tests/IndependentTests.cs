using System.Text.RegularExpressions;
using GeometryGym.Ifc;
using Loadpath.Model;

namespace Loadpath.Ifc.Tests;

/// <summary>
/// Reads the same files with an unrelated library, GeometryGymIFC, and walks from its objects to the ends of each member with
/// the few lines of geometry below. Nothing of the reader under test is used on that way.
/// </summary>
public partial class IndependentTests
{
    [Fact]
    public void The_hand_written_portal_is_read_alike() => Assert.Equal(4, Compare(File.ReadAllText(Ifc.PathOf("portal.ifc"))));

    [Fact]
    public void Every_plain_extrusion_among_all_shapes_is_read_alike() =>
        Assert.Equal(13, Compare(File.ReadAllText(Ifc.PathOf("shapes.ifc"))));

    [Theory]
    [InlineData("beam-standard-case.ifc", 18)]
    [InlineData("beam-varying-cardinal-points.ifc", 4)]
    [InlineData("beam-varying-profiles.ifc", 2)]
    [InlineData("beam-extruded-solid.ifc", 1)]
    [InlineData("column-extruded-solid.ifc", 1)]
    public void Samples_are_read_alike(string sample, int compared) =>
        Assert.Equal(compared, Compare(File.ReadAllText(Samples.PathOf(sample))));

    [Theory]
    [InlineData(ReleaseVersion.IFC2x3)]
    [InlineData(ReleaseVersion.IFC4X3_ADD2)]
    public void A_file_written_by_the_library_is_read_back(ReleaseVersion release)
    {
        // Ten columns and ten beams on a grid, each beam a little shorter than the one before.
        var file = new DatabaseIfc(release);
        var building = new IfcBuilding(file, "House");
        _ = new IfcProject(building, "Project", IfcUnitAssignment.Length.Millimetre);
        var storey = new IfcBuildingStorey(building, "Ground floor", 0);
        var steel = new IfcMaterial(file, "S355");
        var profile = new IfcIShapeProfileDef(file, "HEA200", 200, 190, 6.5, 10) { FilletRadius = 18 };
        var association = new IfcRelAssociatesMaterial(steel);
        for (int i = 0; i < 10; i++)
        {
            IfcProductDefinitionShape Shape(double length) =>
                new(new IfcShapeRepresentation(new IfcExtrudedAreaSolid(profile, new IfcDirection(file, 0, 0, 1), length)));
            var foot = new IfcCartesianPoint(file, 5000 * i, 0, 0);
            var head = new IfcCartesianPoint(file, 5000 * i, 0, 3000);
            var upright = new IfcLocalPlacement(storey.ObjectPlacement, new IfcAxis2Placement3D(foot));
            var column = new IfcColumn(storey, upright, Shape(3000)) { Name = $"C{i}" };
            var axes = new IfcAxis2Placement3D(head, new IfcDirection(file, 0, 1, 0), new IfcDirection(file, 1, 0, 0));
            var level = new IfcLocalPlacement(storey.ObjectPlacement, axes);
            var beam = new IfcBeam(storey, level, Shape(6000 - 100 * i)) { Name = $"B{i}" };
            association.RelatedObjects.Add(column);
            association.RelatedObjects.Add(beam);
        }

        PhysicalModel model = Ifc.Read(file.ToString(FormatIfcSerialization.STEP));

        Assert.Equal(20, model.Members.Count);
        foreach (PhysicalMember member in model.Members)
        {
            int i = member.Name[1] - '0';
            bool column = member.Name[0] == 'C';
            Assert.Equal(new IShape(0.19, 0.2, 0.0065, 0.01, 0.018), member.Shape);
            Assert.Equal(("S355", "Ground floor"), (member.Material, member.Storey));
            Assert.Equal(column ? MemberRole.Column : MemberRole.Beam, member.Role);
            Ifc.Near(new(5 * i, 0, column ? 0 : 3), member.Start);
            Ifc.Near(column ? new(5 * i, 0, 3) : new(5 * i, 6 - 0.1 * i, 3), member.End);
        }
    }

    /// <summary>Takes the library most of a minute, so it only runs when asked for: dotnet test ... --explicit only</summary>
    [Fact(Explicit = true)]
    public void The_clinic_has_the_same_members_and_joists_without_material()
    {
        string text = File.ReadAllText(Samples.PathOf("Clinic_Structural.ifc"));
        PhysicalModel model = Ifc.Read(text);
        var file = new DatabaseIfc(new StringReader(text));

        List<IfcElement> elements = Elements(file);
        IEnumerable<IfcRoot> associated =
            file.OfType<IfcRelAssociatesMaterial>().SelectMany(r => r.RelatedObjects).OfType<IfcRoot>();
        HashSet<string> withMaterial = [.. associated.Select(o => o.GlobalId)];
        foreach (IfcRelDefinesByType relation in file.OfType<IfcRelDefinesByType>())
        {
            if (withMaterial.Contains(relation.RelatingType.GlobalId))
            {
                withMaterial.UnionWith(relation.RelatedObjects.Select(o => o.GlobalId));
            }
        }

        Assert.Equal(elements.Select(e => e.GlobalId).Order(), model.Members.Select(m => m.Id).Order());
        Assert.Equal(
            elements.Where(e => !withMaterial.Contains(e.GlobalId)).Select(e => e.GlobalId).Order(),
            model.Members.Where(m => m.Material is null).Select(m => m.Id).Order());
        Assert.True(CompareAll(file, model) > 400);
    }

    /// <summary>Compares a file as read by both; returns for how many members the ends could be compared.</summary>
    /// <remarks>
    /// The library loses the shape of an IfcBeamStandardCase, which is an IfcBeam in all but name, and records with a comment
    /// behind them, so it is given a file without either.
    /// </remarks>
    private static int Compare(string text)
    {
        string plain = Comment().Replace(text, "").Replace("STANDARDCASE(", "(", StringComparison.Ordinal);
        return CompareAll(new DatabaseIfc(new StringReader(plain)), Ifc.Read(text));
    }

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comment();

    private static List<IfcElement> Elements(DatabaseIfc file) =>
        [.. file.OfType<IfcElement>().Where(e => e is IfcBeam or IfcColumn or IfcMember)];

    private static int CompareAll(DatabaseIfc file, PhysicalModel model)
    {
        List<IfcElement> elements = Elements(file);
        Assert.Equal(elements.Count, model.Read);
        Dictionary<string, PhysicalMember> members = model.Members.ToDictionary(m => m.Id);
        double unit = file.ScaleSI;
        int compared = 0;
        foreach (IfcElement element in elements)
        {
            if (!members.TryGetValue(element.GlobalId, out PhysicalMember? member)
                || Extrusion(element) is not var (solid, inner))
            {
                continue;
            }

            Frame plane = Of(element.ObjectPlacement).Then(inner).Then(Of(solid.Position));
            Vec3 along = solid.Depth * unit * plane.Turn(Of(solid.ExtrudedDirection)!.Value.Normalized());
            if (solid.SweptArea is IfcParameterizedProfileDef profile && !IsUneven(profile))
            {
                // The origin of these profiles is their centroid.
                Vec3 start = unit * plane.Then(Of(profile.Position)).At;
                Ifc.Near(start, member.Start, 1e-6);
                Ifc.Near(start + along, member.End, 1e-6);
                bool same = SameSize(profile, unit, member.Shape);
                Assert.True(same, $"{element.Name}: {member.Shape} is not {profile.ProfileName}");
            }

            Ifc.Near(along, member.End - member.Start, 1e-6);
            compared++;
        }

        return compared;
    }

    /// <summary>
    /// The body if it is one extrusion as it stands, with the transformation of the shared shape it comes from.
    /// </summary>
    private static (IfcExtrudedAreaSolid Solid, Frame Inner)? Extrusion(IfcElement element)
    {
        IEnumerable<IfcShapeRepresentation> bodies = element.Representation.Representations
            .OfType<IfcShapeRepresentation>()
            .Where(r => r.RepresentationIdentifier == "Body");
        List<IfcRepresentationItem> items = [.. bodies.SelectMany(r => r.Items)];
        Frame inner = Frame.Global;
        if (items is [IfcMappedItem mapped])
        {
            IfcCartesianTransformationOperator target = mapped.MappingTarget;
            bool plain = target.Axis1 is null && target.Axis2 is null
                && target.GetType() == typeof(IfcCartesianTransformationOperator3D)
                && target.Scale is double.NaN or 1;
            if (!plain)
            {
                return null;
            }

            inner = Frame.Global with { At = Of(target.LocalOrigin) };
            items = [.. mapped.MappingSource.MappedRepresentation.Items.OfType<IfcRepresentationItem>()];
        }

        return items is [IfcExtrudedAreaSolid solid] && solid.GetType() == typeof(IfcExtrudedAreaSolid) ? (solid, inner) : null;
    }

    private static bool IsUneven(IfcParameterizedProfileDef profile) => profile
        is IfcLShapeProfileDef or IfcUShapeProfileDef or IfcTShapeProfileDef or IfcCShapeProfileDef
        or IfcAsymmetricIShapeProfileDef or IfcTrapeziumProfileDef;

    private static bool SameSize(IfcParameterizedProfileDef profile, double unit, SectionShape shape)
    {
        bool Same(double stated, double read) => Math.Abs(unit * stated - read) < 1e-8;
        return (profile, shape) switch
        {
            (IfcIShapeProfileDef p, IShape s) =>
                Same(p.OverallDepth, s.Depth) && Same(p.OverallWidth, s.Width) && Same(p.WebThickness, s.Web)
                && Same(p.FlangeThickness, s.Flange) && Same(Given(p.FilletRadius), s.Fillet),
            (IfcRectangleHollowProfileDef p, BoxShape s) =>
                Same(p.YDim, s.Depth) && Same(p.XDim, s.Width) && Same(p.WallThickness, s.Wall),
            (IfcRectangleProfileDef p, RectangleShape s) => Same(p.YDim, s.Depth) && Same(p.XDim, s.Width),
            (IfcCircleHollowProfileDef p, PipeShape s) => Same(2 * p.Radius, s.Diameter) && Same(p.WallThickness, s.Wall),
            (IfcCircleProfileDef p, RoundShape s) => Same(2 * p.Radius, s.Diameter),
            _ => shape is OutlineShape,
        };
    }

    /// <summary>The library gives NaN for a coordinate that is not there.</summary>
    private static double Given(double coordinate) => double.IsNaN(coordinate) ? 0 : coordinate;

    private static Vec3 Of(IfcCartesianPoint point) => new(point.CoordinateX, point.CoordinateY, Given(point.CoordinateZ));

    private static Vec3? Of(IfcDirection? direction) =>
        direction is null ? null : new(direction.DirectionRatioX, direction.DirectionRatioY, Given(direction.DirectionRatioZ));

    private static Frame Of(IfcObjectPlacement? placement) => placement is IfcLocalPlacement local
        ? Of(local.PlacementRelTo).Then(Of((IfcAxis2Placement3D)local.RelativePlacement))
        : Frame.Global;

    private static Frame Of(IfcAxis2Placement3D? axes) => axes is null
        ? Frame.Global
        : Frame.Along(Of(axes.Location), Of(axes.Axis) ?? Vec3.UnitZ, Of(axes.RefDirection) ?? Vec3.UnitX);

    private static Frame Of(IfcAxis2Placement2D? axes) => axes is null
        ? Frame.Global
        : Frame.Along(Of(axes.Location), Vec3.UnitZ, Of(axes.RefDirection) ?? Vec3.UnitX);

    /// <summary>A place in space with three directions, in the units of the file.</summary>
    private sealed record Frame(Vec3 At, Vec3 X, Vec3 Y, Vec3 Z)
    {
        public static readonly Frame Global = new(Vec3.Zero, Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ);

        public static Frame Along(Vec3 at, Vec3 z, Vec3 towardsX)
        {
            Vec3 y = z.Cross(towardsX).Normalized();
            return new Frame(at, y.Cross(z).Normalized(), y, z.Normalized());
        }

        public Vec3 Turn(Vec3 v) => v.X * X + v.Y * Y + v.Z * Z;

        public Frame Then(Frame inner) => new(At + Turn(inner.At), Turn(inner.X), Turn(inner.Y), Turn(inner.Z));
    }
}
