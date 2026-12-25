using Loadpath.Model;

namespace Loadpath.Ifc;

/// <summary>What the material attached to an element says about it.</summary>
/// <param name="Profile">Record of the section, if the material comes with one.</param>
/// <param name="CardinalPoint">Number of the point of the section that lies on the reference axis.</param>
/// <param name="Taper">What is at the other end, if the file says that the section changes along the member.</param>
internal readonly record struct MaterialUse(
    string? Name, StepRecord? Profile, long? CardinalPoint, (StepRecord? Profile, long? CardinalPoint)? Taper = null);

internal sealed class Materials(IfcData data)
{
    public MaterialUse Read(StepRecord? material)
    {
        long? cardinal = null;
        (StepRecord?, long?)? taper = null;
        if (material?.Type is "IFCMATERIALPROFILESETUSAGE" or "IFCMATERIALPROFILESETUSAGETAPERING")
        {
            cardinal = material[1].Whole;
            if (material.Type == "IFCMATERIALPROFILESETUSAGETAPERING")
            {
                StepRecord? end = data.Follow(material[3]);
                taper = (end is null ? null : ProfileIn(end, [.. Parts(end)]), material[4].Whole ?? cardinal);
            }

            material = data.Optional(material, 0);
        }

        if (material is null)
        {
            return default;
        }

        List<StepRecord> parts = [.. Parts(material)];
        List<string> names =
            [.. parts.Select(part => MaterialIn(part)?[0].Text).OfType<string>().Where(n => n.Length > 0).Distinct()];
        if (names.Count > 1)
        {
            data.Remarks.Warn(
                "several-materials",
                $"the element has {names.Count} materials ({string.Join(", ", names.Take(5))}); the first one is used");
        }

        return new MaterialUse(names.FirstOrDefault(), ProfileIn(material, parts), cardinal, taper);
    }

    private StepRecord? ProfileIn(StepRecord material, List<StepRecord> parts)
    {
        List<StepRecord> profiles = [.. parts.Where(IsProfile).Select(part => data.Follow(part[3])).OfType<StepRecord>()];
        return profiles.Count == 1 ? profiles[0] : material.Type == "IFCMATERIALPROFILESET" ? data.Follow(material[3]) : null;
    }

    private IEnumerable<StepRecord> Parts(StepRecord material)
    {
        int? list = material.Type switch
        {
            "IFCMATERIALLIST" or "IFCMATERIALLAYERSET" => 0,
            "IFCMATERIALPROFILESET" or "IFCMATERIALCONSTITUENTSET" => 2,
            _ => null,
        };
        if (material.Type == "IFCMATERIALLAYERSETUSAGE")
        {
            return data.Follow(material[0]) is StepRecord set ? set[0].Items.Select(data.Follow).OfType<StepRecord>() : [];
        }

        return list is int index ? material[index].Items.Select(data.Follow).OfType<StepRecord>() : [material];
    }

    private StepRecord? MaterialIn(StepRecord part) => part.Type switch
    {
        "IFCMATERIAL" => part,
        "IFCMATERIALLAYER" or "IFCMATERIALLAYERWITHOFFSETS" => data.Follow(part[0]),
        "IFCMATERIALCONSTITUENT" => data.Follow(part[2]),
        _ => IsProfile(part) ? data.Follow(part[2]) : null,
    };

    private static bool IsProfile(StepRecord part) => part.Type is "IFCMATERIALPROFILE" or "IFCMATERIALPROFILEWITHOFFSETS";
}
