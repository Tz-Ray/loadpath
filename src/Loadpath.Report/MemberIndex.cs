using System.Globalization;
using System.Text.RegularExpressions;
using Loadpath.Model;

namespace Loadpath.Report;

/// <summary>What a reader needs to recognise a member.</summary>
/// <param name="Source">The physical member it is, or is a part of.</param>
internal sealed record MemberLabel(string Id, string Source, string Name, string Role, string Storey, string Section, string Material);

/// <summary>
/// Finds names for the identifiers of members, of the pieces they were cut into, such as "id/2", and of runs of pieces that were
/// checked as one, such as "id/2-4".
/// </summary>
internal sealed partial class MemberIndex
{
    private readonly Dictionary<string, PhysicalMember> _physical = [];
    private readonly Dictionary<string, int> _names = [];
    private readonly Dictionary<string, Member> _pieces = [];
    private readonly Dictionary<string, Member> _firstPieces = [];

    public MemberIndex(ReportData data)
    {
        foreach (PhysicalMember member in data.Building.Members)
        {
            if (_physical.TryAdd(member.Id, member))
            {
                _names[member.Name] = _names.GetValueOrDefault(member.Name) + 1;
            }
        }

        foreach (Member piece in data.Model.Members.Concat(data.Joined.Members))
        {
            _pieces.TryAdd(piece.Id, piece);
            _firstPieces.TryAdd(piece.Source ?? piece.Id, piece);
        }
    }

    /// <summary>The physical member an identifier belongs to, or the identifier itself if there is none.</summary>
    public string Source(string id) => (_pieces.GetValueOrDefault(id) ?? FirstOfRun(id))?.Source ?? id;

    public MemberLabel Of(string id)
    {
        string source = Source(id);
        PhysicalMember? physical = _physical.GetValueOrDefault(source);
        Member? piece = _pieces.GetValueOrDefault(id) ?? _firstPieces.GetValueOrDefault(id) ?? FirstOfRun(id);
        string name = string.IsNullOrWhiteSpace(physical?.Name) ? source : physical.Name;
        if (id.Length > source.Length + 1 && id.StartsWith(source + "/", StringComparison.Ordinal))
        {
            string part = id[(source.Length + 1)..];
            name += part.Contains('-', StringComparison.Ordinal) ? $", parts {part.Replace("-", " to ", StringComparison.Ordinal)}" : $", part {part}";
        }

        return new(id, source, name, physical?.Role.ToString() ?? "", physical?.Storey ?? "", piece?.Section.Name ?? "",
            piece?.Material.Name ?? physical?.Material ?? "");
    }

    /// <summary>The name of a member, or an empty text for null.</summary>
    public string Name(string? id) => id is null ? "" : Of(id).Name;

    /// <summary>
    /// A sentence with names in place of the identifiers in it. Where several members share a name the identifier is kept
    /// next to it.
    /// </summary>
    public string WithNames(string sentence) => GlobalId().Replace(sentence, match =>
        !_physical.TryGetValue(Source(match.Value), out PhysicalMember? member) || string.IsNullOrWhiteSpace(member.Name) ? match.Value
        : _names[member.Name] == 1 ? Of(match.Value).Name
        : $"{Of(match.Value).Name} ({match.Value})");

    /// <summary>The first piece of a run, or null if this does not name one: both ends must be pieces of the same member.</summary>
    private Member? FirstOfRun(string id)
    {
        int slash = id.LastIndexOf('/');
        int dash = id.LastIndexOf('-');
        return slash > 0 && dash > slash
            && int.TryParse(id.AsSpan(slash + 1, dash - slash - 1), NumberStyles.None, CultureInfo.InvariantCulture, out int from)
            && int.TryParse(id.AsSpan(dash + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int to) && from < to
            && _pieces.TryGetValue(id[..dash], out Member? first) && first.Source == id[..slash]
            && _pieces.TryGetValue(id[..(slash + 1)] + id[(dash + 1)..], out Member? last) && last.Source == first.Source ? first : null;
    }

    /// <summary>Identifiers in building files are 22 of these characters. The number of a piece or a run may follow.</summary>
    [GeneratedRegex("(?<![0-9A-Za-z_$])[0-9A-Za-z_$]{22}(?:/[0-9]+(?:-[0-9]+)?)?(?![0-9A-Za-z_$])")]
    private static partial Regex GlobalId();
}
