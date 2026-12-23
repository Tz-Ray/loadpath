using Loadpath.Model;

namespace Loadpath.Joining.Tests;

/// <summary>Members for small cases made by hand.</summary>
internal static class Make
{
    /// <summary>300 deep and 150 wide.</summary>
    public static readonly IShape Beam300 = new(0.3, 0.15, 0.007, 0.011);

    /// <summary>300 by 300.</summary>
    public static readonly IShape Column300 = new(0.3, 0.3, 0.011, 0.019);

    public static readonly BoxShape Box100 = new(0.1, 0.1, 0.005);

    public static readonly JoiningOptions Options = new(
        _ => (new("section", 0.01, 1e-4, 1e-4, 1e-4), new("steel", 210e9, 81e9, 7850)));

    public static PhysicalMember Beam(string id, Vec3 from, Vec3 to, SectionShape? shape = null) =>
        Member(id, MemberRole.Beam, from, to, Vec3.UnitZ, shape ?? Beam300);

    public static PhysicalMember Column(string id, Vec3 from, Vec3 to, SectionShape? shape = null) =>
        Member(id, MemberRole.Column, from, to, Vec3.UnitX, shape ?? Column300);

    public static PhysicalMember Brace(string id, Vec3 from, Vec3 to) =>
        Member(id, MemberRole.Brace, from, to, Vec3.UnitZ, Box100);

    public static PhysicalModel Model(params PhysicalMember[] members) => new("hand", "none", members, members.Length, []);

    public static JoinedModel Join(params PhysicalMember[] members) => Joiner.Join(Model(members), Options);

    private static PhysicalMember Member(string id, MemberRole role, Vec3 from, Vec3 to, Vec3 up, SectionShape shape) =>
        new(id, id, role, from, to, up, shape, null, null, null, null, []);
}
