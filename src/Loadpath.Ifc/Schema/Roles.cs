using Loadpath.Model;

namespace Loadpath.Ifc;

/// <summary>Decides whether a member is a beam, a column or a brace.</summary>
internal static class Roles
{
    /// <summary>Within ten degrees a member counts as upright or level.</summary>
    private static readonly double Close = Math.Sin(Math.PI / 18);

    public static MemberRole Of(string type, string? predefined, Vec3 axis, Remarks remarks)
    {
        double rise = Math.Abs(axis.Normalized().Z);
        bool upright = rise > Math.Sqrt(1 - Close * Close);
        bool level = rise < Close;
        MemberRole seen = upright ? MemberRole.Column : level ? MemberRole.Beam : MemberRole.Brace;

        MemberRole? named = type switch
        {
            _ when type.StartsWith("IFCCOLUMN", StringComparison.Ordinal) => MemberRole.Column,
            _ when type.StartsWith("IFCBEAM", StringComparison.Ordinal) => MemberRole.Beam,
            _ => predefined switch
            {
                "BRACE" or "STAY_CABLE" or "SUSPENDER" or "SUSPENSION_CABLE" or "TIEBAR" => MemberRole.Brace,
                "POST" or "STUD" => MemberRole.Column,
                "CHORD" or "COLLAR" or "PURLIN" or "RAFTER" or "STRINGER" => MemberRole.Beam,
                _ => null,
            },
        };

        if (named is null)
        {
            remarks.Note(
                "role-from-geometry",
                $"the file does not say what the member does; its direction makes it a {Name(seen)}");
            return seen;
        }

        // A sloping beam is still a beam, and a raking column a column. Only the opposite direction is plainly wrong.
        bool wrong = (named == MemberRole.Beam && upright) || (named == MemberRole.Column && level);
        if (wrong)
        {
            string stated = predefined is null ? type : $"{type} {predefined}";
            remarks.Warn(
                "role-corrected",
                $"the file calls this {stated}, a {Name(named.Value)}, but its direction makes it a {Name(seen)}");
        }

        return wrong ? seen : named.Value;
    }

    private static string Name(MemberRole role) => role switch
    {
        MemberRole.Beam => "beam",
        MemberRole.Column => "column",
        _ => "brace",
    };
}
