using Loadpath.Model;
using static Loadpath.Steel.Formulas;

namespace Loadpath.Steel;

/// <summary>Checks steel members to ANSI/AISC 360-16.</summary>
/// <remarks>
/// Covered: tension (D2), compression (E3, E4, E7), bending of I-shapes, channels and tubes (F2 to F8), shear without tension
/// field action (G), axial force with bending (H1), and deflection against a part of the length. Torsion of I-shapes (H3.3) is
/// estimated on the safe side, which can prove that a member holds but not that it fails. Whatever else a member needs is reported
/// as not checked.
/// </remarks>
public static class SteelChecks
{
    /// <summary>Checks one member for all its load combinations and keeps the worst case of each limit state.</summary>
    /// <param name="strength">
    /// Forces for strength, with factors that suit the method. H1 is meant for second-order forces found with the reduced
    /// stiffness of chapter C.
    /// </param>
    /// <param name="service">Combinations for deflection.</param>
    /// <exception cref="ArgumentException">
    /// There are no demands, or they do not run from one end of the member to the other, or some number makes no sense.
    /// </exception>
    public static MemberCheck Check(
        SteelMember member, DesignMethod method, IReadOnlyList<Demand> strength, IReadOnlyList<Demand>? service = null)
    {
        Validate(member, strength, service ?? []);
        return new MemberChecker(member, method, strength, service ?? []).Run();
    }

    /// <summary>
    /// Pns of C2.3: what a cross-section carries in compression before the member buckles as a whole, with the effective area of E7 at
    /// the yield stress if it has slender plates.
    /// </summary>
    public static double CrossSectionStrength(Section section, Material material)
    {
        double yielding = material.Fy * section.Area;
        if (!(yielding > 0))
        {
            return yielding;
        }

        // So short that only its plates can buckle.
        SteelMember stub = new("", section, material, 1e-3 * Math.Sqrt(section.Area));
        Strength strength = ShapeRules.For(new Basis(stub, DesignMethod.Lrfd)).Compression();
        return strength.Missing is null ? Math.Min(yielding, strength.States.Min(state => state.Nominal.Value)) : yielding;
    }

    private static void Validate(SteelMember member, IReadOnlyList<Demand> strength, IReadOnlyList<Demand> service)
    {
        double[] positive =
        [
            member.Length, member.Section.Area, member.Material.E, member.Material.G, member.Lx, member.Ly, member.Lz, member.Kx,
            member.Ky, member.Kz, member.Cb ?? 1, member.EffectiveNetArea ?? 1, .. (member.DeflectionLimits ?? []).Select(limit => limit.SpanOver),
        ];
        Require(positive.All(value => value > 0 && double.IsFinite(value)),
            "lengths, factors, area and stiffness have to be positive");
        Require(double.IsFinite(member.Material.Fy + member.Material.Fu), "the strengths of the material have to be numbers");
        Require(member.EffectiveNetArea is null || member.EffectiveNetArea <= member.Section.Area,
            "the effective net area is more than the gross area");
        Require((member.DeflectionLimits ?? []).All(limit => limit.Combinations is null or { Count: > 0 }),
            "a deflection limit is meant for no combination at all");
        Require(member.Braces.All(at => at >= 0 && at <= member.Length), "braces have to lie on the member");
        Require(strength.Count > 0, "there are no forces to check");
        foreach (Demand demand in strength.Concat(service))
        {
            IReadOnlyList<Station> stations = demand.Stations;
            double slack = 1e-6 * member.Length;
            Require(stations.Count >= 2 && Math.Abs(stations[0].At) <= slack && Math.Abs(stations[^1].At - member.Length) <= slack
                && stations.Zip(stations.Skip(1)).All(pair => pair.First.At <= pair.Second.At + slack),
                $"the stations of {demand.Name} do not run from the start of the member to its end");
            Require(stations.All(s => double.IsFinite(s.Forces.N + s.Forces.Vy + s.Forces.Vz + s.Forces.T + s.Forces.My + s.Forces.Mz
                + s.Displacement.X + s.Displacement.Y + s.Displacement.Z)), $"the forces of {demand.Name} are not all numbers");
        }

        void Require(bool condition, string message)
        {
            if (!condition)
            {
                throw new ArgumentException($"member {member.Id}: {message}");
            }
        }
    }
}
