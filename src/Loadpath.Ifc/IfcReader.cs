using Loadpath.Model;

namespace Loadpath.Ifc;

/// <summary>Reads the beams, columns and other members of a building from an IFC file (IFC2x3, IFC4 or IFC4x3).</summary>
public static class IfcReader
{
    private static readonly HashSet<string> Structural =
    [
        "IFCBEAM", "IFCBEAMSTANDARDCASE", "IFCCOLUMN", "IFCCOLUMNSTANDARDCASE", "IFCMEMBER", "IFCMEMBERSTANDARDCASE",
    ];

    /// <summary>Elements that may carry load but are no members, with the word for them.</summary>
    private static readonly Dictionary<string, string> Others = new()
    {
        ["IFCWALL"] = "walls",
        ["IFCWALLSTANDARDCASE"] = "walls",
        ["IFCWALLELEMENTEDCASE"] = "walls",
        ["IFCSLAB"] = "slabs",
        ["IFCSLABSTANDARDCASE"] =
            "slabs",
        ["IFCSLABELEMENTEDCASE"] = "slabs",
        ["IFCPLATE"] = "plates",
        ["IFCPLATESTANDARDCASE"] = "plates",
        ["IFCFOOTING"] = "footings",
        ["IFCPILE"] = "piles",
        ["IFCBUILDINGELEMENTPROXY"] = "elements without a class",
    };

    /// <summary>
    /// Reads every structural element. Each one ends up in the members or has an Error finding, whatever is wrong with the
    /// file; only a failing stream makes this throw.
    /// </summary>
    /// <param name="file">The file in the STEP text format. It is read to its end but not closed.</param>
    /// <param name="source">Name of the file, for reports.</param>
    public static PhysicalModel Read(Stream file, string source)
    {
        StepFile step = StepFile.Read(file);
        List<Finding> findings = [.. step.Findings];
        var data = new IfcData(step);
        List<StepRecord> elements =
            [.. step.Records.Values.Where(record => Structural.Contains(record.Type)).OrderBy(record => record.Id)];
        CheckSchema(step, findings);
        Units.Read(data);
        CheckContext(data);
        findings.AddRange(Said(data.Remarks, ""));

        var relations = new Relations(data);
        var reader = new Members(data, relations);
        var ids = new HashSet<string>();
        var read = new Dictionary<long, PhysicalMember>();
        foreach (StepRecord element in elements)
        {
            data.Remarks.Clear();
            string id = Identify(element, ids, data.Remarks);
            try
            {
                read[element.Id] = reader.Read(element, id);
                findings.AddRange(Said(data.Remarks, id));
            }
            catch (Unreadable failure)
            {
                findings.AddRange(Said(data.Remarks, id));
                string message = $"{IfcData.Name(element)} is left out: {failure.Message}";
                findings.Add(new Finding(Severity.Error, failure.Code, id, message));
            }
        }

        List<PhysicalMember> members = Connected(elements, read, relations, findings);
        AddOverview(step, members, elements.Count, findings);
        return new PhysicalModel(source, step.Schema, members, elements.Count, findings);
    }

    private static IEnumerable<Finding> Said(Remarks remarks, string subject) =>
        [.. remarks.All.Select(remark => new Finding(remark.Severity, remark.Code, subject, remark.Message))];

    /// <summary>The GlobalId, made unique if the file uses it twice or leaves it out.</summary>
    private static string Identify(StepRecord element, HashSet<string> ids, Remarks remarks)
    {
        string? id = element[0].Text;
        if (string.IsNullOrWhiteSpace(id))
        {
            id = $"#{element.Id}";
            remarks.Warn("id-missing", $"the element has no GlobalId; its record number {id} is used instead");
        }

        if (!ids.Add(id))
        {
            string unique = $"{id}#{element.Id}";
            remarks.Warn("id-repeated", $"the GlobalId {id} is used by more than one element; this one is called {unique}");
            ids.Add(unique);
            return unique;
        }

        return id;
    }

    private static List<PhysicalMember> Connected(
        List<StepRecord> elements, Dictionary<long, PhysicalMember> read, Relations relations, List<Finding> findings)
    {
        List<PhysicalMember> members = [];
        int elsewhere = 0;
        foreach (StepRecord element in elements)
        {
            if (read.TryGetValue(element.Id, out PhysicalMember? member))
            {
                IReadOnlyList<StepRecord> partners = relations.ConnectedTo(element);
                List<string> known = [.. partners.Where(p => read.ContainsKey(p.Id)).Select(p => read[p.Id].Id).Distinct()];
                elsewhere += partners.Count(p => !read.ContainsKey(p.Id));
                members.Add(member with { ConnectedTo = known });
            }
        }

        if (elsewhere > 0)
        {
            string message =
                $"{elsewhere} connections lead to elements that were not read, such as walls or plates; they are left out";
            findings.Add(new Finding(Severity.Note, "connection-elsewhere", "", message));
        }

        return members;
    }

    private static void CheckSchema(StepFile step, List<Finding> findings)
    {
        if (step.Records.Count > 0 && !step.Schema.StartsWith("IFC2X3", StringComparison.Ordinal)
            && !step.Schema.StartsWith("IFC4", StringComparison.Ordinal))
        {
            string name = step.Schema.Length == 0 ? "does not name its schema" : $"follows {step.Schema}";
            findings.Add(new Finding(Severity.Warning, "schema-unknown", "", $"the file {name}; it is read as if it were IFC4"));
        }
    }

    /// <summary>
    /// Coordinates are taken as the project gives them; a world coordinate system of its own is only pointed out.
    /// </summary>
    private static void CheckContext(IfcData data)
    {
        var placements = new Placements(data);
        foreach (StepRecord context in data.File.Records.Values.Where(r => r.Type == "IFCGEOMETRICREPRESENTATIONCONTEXT"))
        {
            try
            {
                if (data.Follow(context[4]) is { Type: "IFCAXIS2PLACEMENT3D" } axes && placements.Axes(axes) != Affine.Identity)
                {
                    data.Remarks.Warn(
                        "world-coordinates-ignored",
                        "the project places its coordinate system elsewhere in the world, which is ignored");
                }
            }
            catch (Unreadable failure)
            {
                data.Remarks.Warn(
                    "world-coordinates-ignored",
                    $"the coordinate system of the project cannot be read: {failure.Message}");
            }
        }
    }

    /// <summary>Remarks on the file as a whole.</summary>
    private static void AddOverview(StepFile step, List<PhysicalMember> members, int count, List<Finding> findings)
    {
        void Say(Severity severity, string code, string message) => findings.Add(new Finding(severity, code, "", message));

        if (count == 0 && step.Records.Count > 0)
        {
            Say(Severity.Warning, "no-members", "the file has no beams, columns or members");
        }

        IEnumerable<string> others = step.Records.Values.Where(r => Others.ContainsKey(r.Type)).GroupBy(r => Others[r.Type])
            .Select(group => $"{group.Count()} {group.Key}");
        if (string.Join(", ", others) is { Length: > 0 } list)
        {
            Say(Severity.Note, "other-elements", $"the file also has {list}; they may carry load, but they are not read");
        }

        int analytical = step.Records.Values.Count(r => r.Type.StartsWith("IFCSTRUCTURALCURVEMEMBER", StringComparison.Ordinal));
        if (analytical > 0)
        {
            Say(
                Severity.Note,
                "analytical-model-ignored",
                $"the file has an analytical model with {analytical} members of its own, which is not read");
        }

        int homeless = members.Count(member => member.Storey is null);
        if (homeless > 0)
        {
            Say(Severity.Note, "storey-missing", $"{homeless} members are not in any storey");
        }

        int plain = members.Count(member => member.Material is null);
        if (plain > 0)
        {
            Say(Severity.Warning, "material-missing", $"{plain} members have no material");
        }

        // A wrong unit makes every member as short as a pencil or as long as a street.
        List<double> lengths = [.. members.Select(member => (member.End - member.Start).Length).Order()];
        if (lengths.Count > 0 && lengths[lengths.Count / 2] is < 0.2 or > 100)
        {
            Say(
                Severity.Warning,
                "size-implausible",
                $"half of the members are longer than {IfcData.Millimetres(lengths[lengths.Count / 2])}; check the units");
        }
    }
}
