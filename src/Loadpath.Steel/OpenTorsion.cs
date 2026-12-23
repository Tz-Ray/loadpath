using static Loadpath.Steel.Formulas;

namespace Loadpath.Steel;

/// <summary>H3.3 for doubly symmetric I-shapes, estimated on the safe side.</summary>
/// <remarks>
/// <para>
/// How St Venant shear and warping share the torque T depends on how freely the ends can warp, which is not known. Each stress is
/// therefore the greatest that any ends allow. With a² = E·Cw/(G·J), the share Ts of St Venant shear follows from
/// Ts - a²·Ts″ = T, and the flanges bend sideways with the bimoment a²·Ts′. An end that warps freely (Ts′ = 0) or not at all
/// (Ts = 0) acts as a mirror, behind which T goes on with the same or the opposite sign. The member is thus a piece of an endless
/// one in which T is nowhere greater. There Ts(x) = ∫ T(s)·exp(-|x - s|/a) ds/(2a), so that Ts is at most T, the bimoment at
/// most a·T, and the share T - Ts of warping at most 2·T. An end that holds warping back like a spring lies in between.
/// </para>
/// <para>
/// The length of the member would be a second limit to the bimoment, but not where warping goes on into the next piece of a column.
/// </para>
/// <para>
/// Two effects of the twist itself are not in the analysis. Where one end is turned against the other by θ, the moment about x
/// has a part M·θ about y (SCI P385, 3.1.1); θ is what the analysis finds, with the stiffness of St Venant torsion alone. And
/// twist and sideways bending feed each other as buckling comes near, by which they grow to 1/(1 - M/Mcr - P/Pe) times as much
/// (AISC design guide 9, 4.7.3, here with the axial force added).
/// </para>
/// </remarks>
internal sealed class OpenTorsion
{
    private readonly Basis _b;
    private readonly Step _factor;
    private readonly Step _length;
    private readonly Step _bf;
    private readonly Step _tw;
    private readonly Step _tf;
    private readonly Step _ho;
    private readonly Step _decay;
    private readonly Step _warping;

    public OpenTorsion(Basis basis, Step bf, Step tw, Step tf, Step ho)
    {
        (_b, _bf, _tw, _tf, _ho) = (basis, bf, tw, tf, ho);
        _factor = basis.Factor("T", 0.90, 1.67, "H3.3", "torsion of open sections");
        _length = Given("L", basis.Member.Length, Unit.Metre, "length of the member");
        _decay = Let("a", Sqrt(basis.E * basis.Cw / (basis.G * basis.J)), Unit.Metre, "length over which held warping dies out");
        _warping = Let("Wno", ho * bf / 4, Unit.SquareMetre, "warping function at the flange tips");
    }

    /// <summary>The highest of the three ratios of H3.3. Forces that do not occur are null.</summary>
    /// <param name="tr">Greatest torque.</param>
    /// <param name="mean">Mean torque over the length of the member.</param>
    /// <param name="pr">Axial force of either sign.</param>
    /// <param name="compression">The same if it is compression.</param>
    /// <param name="mcy">Available strength in bending about y, which local buckling of the flanges can lower.</param>
    public Step Ratio(
        Step tr, Step? mean, Step? pr, Buckling? compression, Buckling? bendingX, Step? mry, Step mcy, Step? vrx, Step? vry)
    {
        Step? turn = mean is null ? null : Let("θ", mean * _length / (_b.G * _b.J), Unit.None, "twist of one end against the other");
        Step warping = Let("fw", tr * _decay * _warping / _b.Cw, Unit.Pascal, "warping stress at the flange tips");
        Expr sideways = Sum(Over(mry, _b.Sy), bendingX is null || turn is null ? null : bendingX.Force * turn / _b.Sy, warping)!;
        Expr shear = tr * Max(_tw, _tf) / _b.J + 3 * tr / (_ho * _bf * _tf);
        Step? pce = compression is null ? null : Let("Pce", _b.Available(compression.ElasticStress * _b.Ag, _factor), Unit.Newton,
            "available axial strength if the steel never yielded");
        Step? mce = bendingX is null ? null : Let("Mce", _b.Available(bendingX.ElasticStress * _b.Sx, _factor), Unit.NewtonMetre,
            "available strength in bending if the steel never yielded");
        if (Sum(Over(compression?.Force, pce), Over(bendingX?.Force, mce)) is Expr nearness)
        {
            // The limit of 0.01 keeps the sign right beyond buckling, where H3-9 is exceeded in any case.
            Step growth = Let("Bt", 1 / Max(1 - nearness, 0.01), Unit.None, "growth of twist and sideways bending near buckling");
            (sideways, shear) = (growth * sideways, growth * shear);
        }

        Step fs = Let("fs", sideways, Unit.Pascal, "stress from sideways bending of the flanges, by warping and about y");
        Step fn = Let("fn", Sum(Over(pr, _b.Ag), Over(bendingX?.Force, _b.Sx), fs)!, Unit.Pascal, "greatest normal stress");
        Step fv = Let("fv", Sum(vry is null ? null : vry * _b.Zx / (2 * _b.Ix * _tw),
            vrx is null ? null : vrx * _b.Zy / (4 * _b.Iy * _tf), shear)!, Unit.Pascal, "greatest shear stress, from shear and torsion");
        Step flange = Let("Fcs", Min(_b.Available(_b.Fy, _factor), mcy / _b.Sy), Unit.Pascal, "available stress in sideways bending");
        Step[] ratios =
        [
            Let("rn", (fn / _b.Available(_b.Fy, _factor)).By("H3-7"), Unit.None, "ratio for yielding under normal stress"),
            Let("rv", (fv / _b.Available(0.6 * _b.Fy, _factor)).By("H3-8"), Unit.None, "ratio for yielding under shear stress"),
            Let("rb", Sum(Over(compression?.Force, compression?.Available), Over(bendingX?.Force, bendingX?.Available), fs / flange)!
                .By("H3-9"), Unit.None, "ratio for buckling"),
        ];
        return Let("ratio", Max([.. ratios]), Unit.None, "all forces together, 1 at the limit");
    }

    private static Expr? Over(Step? force, Step? by) => force is null ? null : force / by!;

    private static Expr? Sum(params Expr?[] terms) => terms.Aggregate((sum, term) => sum is null ? term : term is null ? sum : sum + term);
}

/// <summary>A force that can buckle the member.</summary>
/// <param name="Available">The strength available against it.</param>
/// <param name="ElasticStress">The stress at which it would buckle the member if the steel never yielded.</param>
internal sealed record Buckling(Step Force, Step Available, Step ElasticStress);
