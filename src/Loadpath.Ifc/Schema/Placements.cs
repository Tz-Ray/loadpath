using Loadpath.Model;

namespace Loadpath.Ifc;

/// <summary>Reads coordinate systems and the chain of placements that puts an element into the building.</summary>
internal sealed class Placements(IfcData data)
{
    private readonly Dictionary<long, Affine> known = [];
    private readonly Dictionary<long, Unreadable> failed = [];

    /// <summary>The coordinate system of an element. Placements nest without limit, so this walks instead of recursing.</summary>
    public Affine OfElement(StepRecord element)
    {
        if (data.Optional(element, 5) is not StepRecord placement)
        {
            data.Remarks.Warn(
                "placement-missing",
                "the element has no placement; its shape is taken to be in building coordinates");
            return Affine.Identity;
        }

        List<StepRecord> chain = [];
        HashSet<long> seen = [];
        Affine around = Affine.Identity;
        try
        {
            for (StepRecord? next = placement; next is not null; next = Parent(next))
            {
                if (failed.TryGetValue(next.Id, out Unreadable? failure))
                {
                    throw new Unreadable(failure.Code, failure.Message);
                }

                if (known.TryGetValue(next.Id, out around))
                {
                    break;
                }

                if (!seen.Add(next.Id))
                {
                    throw new Unreadable("circular", $"{IfcData.Name(next)} is placed relative to itself");
                }

                around = Affine.Identity;
                chain.Add(next);
            }

            for (int i = chain.Count - 1; i >= 0; i--)
            {
                known[chain[i].Id] = around = around.After(Relative(chain[i]));
            }
        }
        catch (Unreadable failure)
        {
            chain.ForEach(link => failed.TryAdd(link.Id, failure));
            throw;
        }

        return around;
    }

    /// <summary>
    /// IfcAxis2Placement3D or 2D: a point, the direction of z and roughly that of x, all but the point optional.
    /// </summary>
    public Affine Axes(StepRecord axes)
    {
        Vec3 origin = data.Point(data.Require(axes, 0));
        if (axes.Type == "IFCAXIS2PLACEMENT2D")
        {
            Vec3 x = data.Optional(axes, 1) is StepRecord flat ? IfcData.Direction(flat) : Vec3.UnitX;
            return Affine.FromAxes(origin, Vec3.UnitZ, x);
        }

        if (axes.Type != "IFCAXIS2PLACEMENT3D")
        {
            throw new Unreadable("placement-unsupported", $"{IfcData.Name(axes)} is not a kind of placement that can be read");
        }

        Vec3 z = data.Optional(axes, 1) is StepRecord axis ? IfcData.Direction(axis) : Vec3.UnitZ;
        Vec3? towardsX = data.Optional(axes, 2) is StepRecord reference ? IfcData.Direction(reference) : null;
        if (towardsX is Vec3 hint && hint.Cross(z).Length < 1e-9)
        {
            data.Remarks.Warn(
                "axes-parallel",
                $"{IfcData.Name(axes)} gives the same direction for x and z; x was chosen by the default rule");
        }

        return Affine.FromAxes(origin, z, towardsX);
    }

    /// <summary>The axes that an optional attribute refers to, or the surrounding ones if it is not given.</summary>
    public Affine OptionalAxes(StepRecord owner, int index) =>
        data.Optional(owner, index) is StepRecord axes ? Axes(axes) : Affine.Identity;

    private StepRecord? Parent(StepRecord placement) =>
        placement.Type == "IFCLOCALPLACEMENT" ? data.Optional(placement, 0) : null;

    private Affine Relative(StepRecord placement)
    {
        if (placement.Type != "IFCLOCALPLACEMENT")
        {
            throw new Unreadable("placement-unsupported", $"{IfcData.Name(placement)}: only local placements can be read");
        }

        return Axes(data.Require(placement, 1));
    }
}
