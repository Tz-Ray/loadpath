namespace Loadpath.Ifc;

/// <summary>What the relationship records say, seen from the element.</summary>
internal sealed class Relations
{
    private static readonly string[] Connections =
        ["IFCRELCONNECTSELEMENTS", "IFCRELCONNECTSPATHELEMENTS", "IFCRELCONNECTSWITHREALIZINGELEMENTS"];

    private readonly IfcData data;
    private readonly Dictionary<long, StepRecord> types = [];
    private readonly Dictionary<long, StepRecord> materials = [];
    private readonly Dictionary<long, StepRecord> containers = [];
    private readonly Dictionary<long, List<StepRecord>> connected = [];
    private readonly Dictionary<long, List<StepRecord?>> openings = [];

    public Relations(IfcData data)
    {
        this.data = data;
        foreach (StepRecord relation in data.File.Records.Values)
        {
            switch (relation.Type)
            {
                case "IFCRELDEFINESBYTYPE":
                    Assign(types, relation[4], data.Follow(relation[5]));
                    break;
                case "IFCRELASSOCIATESMATERIAL":
                    Assign(materials, relation[4], data.Follow(relation[5]));
                    break;
                case "IFCRELCONTAINEDINSPATIALSTRUCTURE":
                    Assign(containers, relation[4], data.Follow(relation[5]));
                    break;
                case "IFCRELAGGREGATES":
                    // An element can be a part of an assembly, and the assembly be in the storey.
                    Assign(containers, relation[5], data.Follow(relation[4]));
                    break;
                case "IFCRELVOIDSELEMENT" when data.Follow(relation[4]) is StepRecord element:
                    ListOf(openings, element).Add(data.Follow(relation[5]));
                    break;
                case var type when Connections.Contains(type):
                    Connect(data.Follow(relation[5]), data.Follow(relation[6]));
                    break;
            }
        }
    }

    public StepRecord? TypeOf(StepRecord element) => types.GetValueOrDefault(element.Id);

    /// <summary>The material of an element or, if it has none of its own, of its type.</summary>
    public StepRecord? MaterialOf(StepRecord element) =>
        materials.GetValueOrDefault(element.Id)
            ?? (TypeOf(element) is StepRecord type ? materials.GetValueOrDefault(type.Id) : null);

    /// <summary>The openings in an element. One that the file does not have is null.</summary>
    public IReadOnlyList<StepRecord?> OpeningsIn(StepRecord element) => openings.GetValueOrDefault(element.Id) ?? [];

    public IReadOnlyList<StepRecord> ConnectedTo(StepRecord element) => connected.GetValueOrDefault(element.Id) ?? [];

    /// <summary>The storey that holds an element, directly or through assemblies.</summary>
    public string? StoreyOf(StepRecord element) =>
        Around(element).FirstOrDefault(at => at.Type == "IFCBUILDINGSTOREY") is StepRecord storey
            ? storey[2].Text ?? storey[7].Text ?? storey[0].Text
            : null;

    public bool IsPartOf(StepRecord element, HashSet<string> kinds) => Around(element).Any(at => kinds.Contains(at.Type));

    /// <summary>What holds an element, from the inside outwards.</summary>
    private IEnumerable<StepRecord> Around(StepRecord element)
    {
        StepRecord? at = containers.GetValueOrDefault(element.Id);
        for (int step = 0; step < IfcData.MaxDepth && at is not null; step++)
        {
            yield return at;
            at = containers.GetValueOrDefault(at.Id);
        }
    }

    private static void Assign(Dictionary<long, StepRecord> map, StepValue elements, StepRecord? value)
    {
        if (value is null)
        {
            return;
        }

        foreach (StepValue element in elements.Items)
        {
            if (element.Reference is long id)
            {
                map.TryAdd(id, value);
            }
        }
    }

    private void Connect(StepRecord? a, StepRecord? b)
    {
        if (a is null || b is null || a.Id == b.Id)
        {
            return;
        }

        ListOf(connected, a).Add(b);
        ListOf(connected, b).Add(a);
    }

    private static List<T> ListOf<T>(Dictionary<long, List<T>> map, StepRecord element)
    {
        if (!map.TryGetValue(element.Id, out List<T>? list))
        {
            map[element.Id] = list = [];
        }

        return list;
    }
}
