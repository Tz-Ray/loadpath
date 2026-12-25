using System.Text.Json;
using System.Text.Json.Serialization;
using Loadpath.Loads;
using Loadpath.Steel;

namespace Loadpath.Cli;

/// <summary>Something the user has to correct. The message is meant for them.</summary>
internal sealed class UserException(string message) : Exception(message);

/// <summary>What a building file does not say, but the engineer has to: the project file.</summary>
internal sealed record Project
{
    private static readonly JsonSerializerOptions Format = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    /// <summary>Heading of the report; the name of the building file if left out.</summary>
    public string? Title { get; init; }

    public DesignMethod Method { get; init; } = DesignMethod.Lrfd;

    public ProjectLoads Loads { get; init; } = new();

    public ProjectJoints Joints { get; init; } = new();

    public ProjectDesign Design { get; init; } = new();

    public IReadOnlyList<ProjectMaterial> Materials { get; init; } = [];

    public static Project Read(string path)
    {
        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new UserException($"cannot read the project file: {e.Message}");
        }
        try
        {
            return Parse(text);
        }
        catch (JsonException e)
        {
            throw new UserException($"{path} is not a valid project file: {e.Message}");
        }
    }

    public static Project Parse(string text)
    {
        Project project = JsonSerializer.Deserialize<Project>(text, Format) ?? throw new JsonException("the file is empty");
        project.Validate();
        return project;
    }

    public string Write() => JsonSerializer.Serialize(this, Format) + "\n";

    private void Validate()
    {
        // An explicit null in the file gets past the types.
        Require(Loads is not null && Joints is not null && Design is not null && Materials is not null, "loads, joints, design and materials cannot be null");
        foreach ((string name, double value, double most) in new[]
        {
            ("floorDeadKPa", Loads!.FloorDeadKPa, 100), ("floorLiveKPa", Loads.FloorLiveKPa, 100), ("roofDeadKPa", Loads.RoofDeadKPa, 100),
            ("roofLiveKPa", Loads.RoofLiveKPa, 100), ("windKPa", Loads.WindKPa, 20), ("seismicCoefficient", Loads.SeismicCoefficient, 3),
            ("notional", Loads.Notional, 0.1),
        })
        {
            Require(value >= 0 && value <= most, $"{name} has to be between 0 and {most}");
        }
        Require(Loads.SeismicExponent is >= 1 and <= 2, "seismicExponent has to be between 1 and 2");
        Require(Loads.Openings is not null && Loads.Openings.All(o => o is { Length: 3 } && o.All(double.IsFinite)), "every opening is a point [x, y, z] in metres");
        Require(Joints!.Slack is > 0 and <= 10, "slack has to be above 0 and at most 10");
        Require(Design!.NetAreaRatio is > 0 and <= 1, "netAreaRatio has to be above 0 and at most 1");
        Require(Design.LiveDeflection is null or >= 10 and <= 10_000, "liveDeflection is the 360 in L/360");
        Require(Design.TotalDeflection is null or >= 10 and <= 10_000, "totalDeflection is the 240 in L/240");
        foreach (ProjectMaterial m in Materials!)
        {
            Require(!string.IsNullOrWhiteSpace(m?.Match), "every material needs a match: a part of its name in the building file");
            Require(m!.FyMPa is null or > 0 and < 2000 && m.FuMPa is null or > 0 and < 3000, $"the strengths of material {m.Match} make no sense");
            Require(m.StiffnessGPa is null or > 0 and < 1000 && m.DensityKgPerM3 is null or > 0 and < 25_000, $"the properties of material {m.Match} make no sense");
            Require(m.FuMPa is null || m.FyMPa is null || m.FuMPa >= m.FyMPa, $"material {m.Match} breaks before it yields");
        }

        static void Require(bool condition, string message)
        {
            if (!condition)
            {
                throw new JsonException(message);
            }
        }
    }
}

/// <summary>Pressures in kilopascals. The frame's own weight is always added.</summary>
internal sealed record ProjectLoads
{
    public double FloorDeadKPa { get; init; } = 3.5;

    public double FloorLiveKPa { get; init; } = 2.4;

    public double RoofDeadKPa { get; init; } = 1;

    public double RoofLiveKPa { get; init; } = 1;

    public double WindKPa { get; init; } = 1;

    public double SeismicCoefficient { get; init; }

    public double SeismicExponent { get; init; } = 1;

    public double Notional { get; init; } = 0.002;

    public Span Span { get; init; }

    public bool RigidFloors { get; init; } = true;

    /// <summary>Points [x, y, z] in metres inside bays that have no floor, such as stairs.</summary>
    public IReadOnlyList<double[]> Openings { get; init; } = [];
}

internal enum JointChoice
{
    /// <summary>Pinned, except where a part of the frame would be loose that way.</summary>
    Auto,
    Pinned,
    Rigid,
}

internal sealed record ProjectJoints
{
    public JointChoice BeamToColumn { get; init; }

    public JointChoice BeamToBeam { get; init; }

    public JointChoice ColumnBase { get; init; }

    /// <summary>Whether walls or a core, which are not part of the model, keep the floors from moving sideways.</summary>
    public bool FloorsHeld { get; init; }

    public double Slack { get; init; } = 1;
}

internal sealed record ProjectDesign
{
    /// <summary>Whether a floor keeps the top flange of the beams under it from moving sideways.</summary>
    public bool FloorsHoldBeams { get; init; } = true;

    /// <summary>Effective net area at the connections, as a share of the gross area.</summary>
    public double NetAreaRatio { get; init; } = 0.75;

    /// <summary>The 360 in L/360, or null for no limit.</summary>
    public double? LiveDeflection { get; init; } = 360;

    public double? TotalDeflection { get; init; } = 240;
}

internal enum MaterialKind
{
    Steel,
    Concrete,
    Timber,
    Other,
}

/// <param name="Match">A part of the material's name in the building file. Capitals do not matter.</param>
internal sealed record ProjectMaterial(string Match)
{
    /// <summary>Null to go by the name in the building file.</summary>
    public MaterialKind? Kind { get; init; }

    public double? FyMPa { get; init; }

    public double? FuMPa { get; init; }

    [JsonPropertyName("stiffnessGPa")]
    public double? StiffnessGPa { get; init; }

    public double? DensityKgPerM3 { get; init; }
}
