using Loadpath.Model;
using static Loadpath.Steel.Formulas;

namespace Loadpath.Steel;

/// <summary>What all checks of one member start from: its given numbers, in the symbols of the specification.</summary>
internal sealed class Basis
{
    private readonly bool _lrfd;

    public Basis(SteelMember member, DesignMethod method)
    {
        _lrfd = method == DesignMethod.Lrfd;
        Member = member;
        (Section s, Material m) = (member.Section, member.Material);
        E = Given("E", m.E, Unit.Pascal, "modulus of elasticity");
        G = Given("G", m.G, Unit.Pascal, "shear modulus");
        Fy = Given("Fy", m.Fy, Unit.Pascal, "yield strength");
        Fu = Given("Fu", m.Fu, Unit.Pascal, "tensile strength");
        Ag = Given("Ag", s.Area, Unit.SquareMetre, "gross area");
        Ix = Given("Ix", s.Iy, Unit.Metre4, "second moment of area about x");
        Iy = Given("Iy", s.Iz, Unit.Metre4, "second moment of area about y");
        J = Given("J", s.J, Unit.Metre4, "torsion constant");
        Cw = Given("Cw", s.Cw, Unit.Metre6, "warping constant");
        Sx = Given("Sx", s.Sy, Unit.CubicMetre, "elastic section modulus about x");
        Sy = Given("Sy", s.Sz, Unit.CubicMetre, "elastic section modulus about y");
        Zx = Given("Zx", s.Zy, Unit.CubicMetre, "plastic section modulus about x");
        Zy = Given("Zy", s.Zz, Unit.CubicMetre, "plastic section modulus about y");
        Rx = Let("rx", Sqrt(Ix / Ag), Unit.Metre, "radius of gyration about x");
        Ry = Let("ry", Sqrt(Iy / Ag), Unit.Metre, "radius of gyration about y");
        Lcx = EffectiveLength("x", member.Kx, member.Lx, "buckling about x");
        Lcy = EffectiveLength("y", member.Ky, member.Ly, "buckling about y");
        Lcz = EffectiveLength("z", member.Kz, member.Lz, "twisting");
        Tension = Factor("t", 0.90, 1.67, "D2", "yielding in tension");
        Rupture = Factor("tr", 0.75, 2.00, "D2", "rupture in tension");
        Compression = Factor("c", 0.90, 1.67, "E1", "compression");
        Bending = Factor("b", 0.90, 1.67, "F1", "bending");
        Shear = Factor("v", 0.90, 1.67, "G1", "shear");
    }

    public SteelMember Member { get; }

    public Step E { get; }

    public Step G { get; }

    public Step Fy { get; }

    public Step Fu { get; }

    public Step Ag { get; }

    public Step Ix { get; }

    public Step Iy { get; }

    public Step J { get; }

    public Step Cw { get; }

    public Step Sx { get; }

    public Step Sy { get; }

    public Step Zx { get; }

    public Step Zy { get; }

    public Step Rx { get; }

    public Step Ry { get; }

    public Step Lcx { get; }

    public Step Lcy { get; }

    public Step Lcz { get; }

    public Step Tension { get; }

    public Step Rupture { get; }

    public Step Compression { get; }

    public Step Bending { get; }

    public Step Shear { get; }

    /// <summary>√(E/Fy), to which all limits of slenderness refer.</summary>
    public Expr Root => Sqrt(E / Fy);

    /// <summary>The resistance factor or the safety factor, whichever the method uses.</summary>
    public Step Factor(string action, double phi, double omega, string clause, string what)
        => Factor(action, what, pick => ((Expr)pick(phi, omega)).By(clause));

    /// <summary>As above, for a factor with cases: the formula is written with a function that picks one of φ and Ω.</summary>
    public Step Factor(string action, string what, Func<Func<double, double, double>, Expr> formula) => _lrfd
        ? Let($"φ{action}", formula((phi, _) => phi), Unit.None, $"resistance factor for {what}")
        : Let($"Ω{action}", formula((_, omega) => omega), Unit.None, $"safety factor for {what}");

    /// <summary>What a nominal strength is worth in design: times φ or over Ω.</summary>
    public Expr Available(Expr nominal, Step factor) => _lrfd ? factor * nominal : nominal / factor;

    /// <summary>A limit state with its available strength, whose symbol has a c where the nominal strength has an n.</summary>
    public LimitState State(string name, string clause, Step nominal, Step factor, params Step[] classes)
    {
        int n = nominal.Symbol.IndexOf('n', StringComparison.Ordinal);
        string symbol = string.Concat(nominal.Symbol.AsSpan(0, n), "c", nominal.Symbol.AsSpan(n + 1));
        Step available = Let(symbol, Available(nominal, factor), nominal.Unit, $"available strength, {name}");
        return new LimitState(name, clause, nominal, available, classes);
    }

    private static Step EffectiveLength(string axis, double factor, double length, string what) => Let($"Lc{axis}",
        Given($"K{axis}", factor, Unit.None, $"effective length factor for {what}")
        * Given($"L{axis}", length, Unit.Metre, $"unbraced length for {what}"),
        Unit.Metre, $"effective length for {what}");
}

/// <summary>One way of failing, with its nominal and its available strength.</summary>
/// <param name="Classes">The slenderness classes that decided which equations apply.</param>
/// <param name="Elastic">The stress at which it would come if the steel never yielded, for buckling of a whole member.</param>
internal sealed record LimitState(
    string Name, string Clause, Step Nominal, Step Available, IReadOnlyList<Step> Classes, Step? Elastic = null);

/// <summary>What a member has against one kind of force: its limit states, or the reason why they are not covered.</summary>
/// <param name="Twisting">Lateral-torsional buckling for a given unbraced length and Cb, where it can occur.</param>
internal sealed record Strength(IReadOnlyList<LimitState> States, Func<Step, Step, LimitState>? Twisting = null, string? Missing = null)
{
    public static Strength NotCovered(string reason) => new([], null, reason);
}
