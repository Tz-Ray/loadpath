using System.Text.Json;

namespace Loadpath.Joining;

/// <summary>
/// What is really joined in a building, as somebody who knows it would say: made by hand for a real model, or known because
/// the model was generated.
/// </summary>
/// <param name="Joints">For every joint, the identifiers of all members in it.</param>
/// <param name="Bases">Identifiers of the members that stand on the ground.</param>
public sealed record Truth(IReadOnlyList<IReadOnlyList<string>> Joints, IReadOnlyList<string> Bases)
{
    private static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>
    /// The members whose joints have all been labelled, or null if that is every member. A large model can be judged by a
    /// sample: only joints and bases that involve these members are counted.
    /// </summary>
    public IReadOnlyList<string>? Labelled { get; init; }

    /// <summary>What a joined model says, as a first draft for somebody to correct.</summary>
    public static Truth Draft(JoinedModel model) =>
        new([.. model.Joints().Select(j => j.Order(StringComparer.Ordinal).ToArray())], Based(model));

    public static Truth FromJson(string json) =>
        JsonSerializer.Deserialize<Truth>(json, Format) is { Joints: not null, Bases: not null } truth
            ? truth
            : throw new JsonException("A truth file needs the properties \"joints\" and \"bases\".");

    public string ToJson() => JsonSerializer.Serialize(this, Format);

    internal static string[] Based(JoinedModel model) =>
        [.. model.Decisions.Where(d => d.Rule == JointRule.Ground).Select(d => d.Member).Distinct()];
}

/// <summary>How many things were found rightly, found although they are not there, and not found.</summary>
public readonly record struct Tally(int Right, int Extra, int Missed)
{
    /// <summary>The part of what was found that is right; 1 if nothing was found.</summary>
    public double Precision => Right + Extra == 0 ? 1 : (double)Right / (Right + Extra);

    /// <summary>The part of what is there that was found; 1 if nothing is there.</summary>
    public double Recall => Right + Missed == 0 ? 1 : (double)Right / (Right + Missed);

    /// <summary>The harmonic mean of the two.</summary>
    public double F1 => Right + Extra + Missed == 0 ? 1 : 2.0 * Right / (2 * Right + Extra + Missed);

    public static Tally operator +(Tally a, Tally b) => new(a.Right + b.Right, a.Extra + b.Extra, a.Missed + b.Missed);

    internal static Tally Of<T>(HashSet<T> found, HashSet<T> there)
    {
        int right = found.Count(there.Contains);
        return new(right, found.Count - right, there.Count - right);
    }
}

/// <summary>A joined model measured against the truth.</summary>
/// <param name="Connections">Pairs of members that share a joint.</param>
/// <param name="Joints">Whole joints: right only if exactly the right members are in it.</param>
/// <param name="Bases">Members that stand on the ground.</param>
public sealed record Score(Tally Connections, Tally Joints, Tally Bases)
{
    public static Score Of(JoinedModel model, Truth truth) =>
        Of(new Truth([.. model.Joints().Select(j => j.ToArray())], Truth.Based(model)), truth);

    /// <summary>
    /// Measures the outcome of any method. <see cref="Truth.Labelled"/> of <paramref name="truth"/> limits both sides.
    /// </summary>
    public static Score Of(Truth found, Truth truth)
    {
        HashSet<string>? labelled = truth.Labelled is null ? null : [.. truth.Labelled];
        return new(
            Tally.Of(Pairs(found, labelled), Pairs(truth, labelled)),
            Tally.Of(Whole(found, labelled), Whole(truth, labelled)),
            Tally.Of(Based(found, labelled), Based(truth, labelled)));
    }

    /// <summary>All pairs of members that share a joint, each in ordinal order.</summary>
    /// <param name="labelled">If given, only pairs with at least one of these members.</param>
    public static HashSet<(string, string)> Pairs(Truth of, IReadOnlySet<string>? labelled = null)
    {
        var pairs = new HashSet<(string, string)>();
        foreach (IReadOnlyList<string> joint in of.Joints)
        {
            for (int i = 0; i < joint.Count; i++)
            {
                for (int j = 0; j < joint.Count; j++)
                {
                    if (string.CompareOrdinal(joint[i], joint[j]) < 0
                        && (labelled is null || labelled.Contains(joint[i]) || labelled.Contains(joint[j])))
                        pairs.Add((joint[i], joint[j]));
                }
            }
        }

        return pairs;
    }

    private static HashSet<string> Whole(Truth of, HashSet<string>? labelled) =>
        [.. of.Joints.Where(j => j.Count > 1 && (labelled is null || j.Any(labelled.Contains)))
            .Select(j => string.Join('\n', j.Order(StringComparer.Ordinal)))];

    private static HashSet<string> Based(Truth of, HashSet<string>? labelled) =>
        [.. of.Bases.Where(b => labelled is null || labelled.Contains(b))];
}
