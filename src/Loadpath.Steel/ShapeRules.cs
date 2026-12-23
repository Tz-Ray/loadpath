using Loadpath.Model;
using static Loadpath.Steel.Formulas;

namespace Loadpath.Steel;

/// <summary>
/// The strength of one kind of shape. x is the axis parallel to the flanges, y the one along the web, as in the specification.
/// </summary>
internal abstract class ShapeRules(Basis basis)
{
    protected Basis B { get; } = basis;

    /// <summary>Whether every axis through the centre is the same, so that moments and shears add as vectors.</summary>
    public virtual bool Round => false;

    /// <summary>Whether F1 gives no Cb for a segment bent both ways.</summary>
    public virtual bool SinglySymmetric => false;

    /// <summary>Why twisting needs no check in compression, or null if it is among the limit states.</summary>
    public virtual string? NoTwisting => null;

    /// <summary>Torsion together with the other forces, or null where that is not covered.</summary>
    public virtual OpenTorsion? Torsion => null;

    public static ShapeRules For(Basis basis)
    {
        Section s = basis.Member.Section;
        SectionShape? shape = s.Shape;
        bool torsion = shape is IShape or ChannelShape or TeeShape or BoxShape;
        bool bending = shape is IShape or ChannelShape or BoxShape or PipeShape;
        string[] lacking =
        [
            .. s.Iy > 0 && s.Iz > 0 ? Array.Empty<string>() : ["second moments of area"],
            .. s.J > 0 || !torsion ? Array.Empty<string>() : ["torsion constant"],
            .. s.Cw > 0 || shape is not (IShape or ChannelShape) ? Array.Empty<string>() : ["warping constant"],
            .. (s.Sy > 0 && s.Sz > 0 && s.Zy > 0 && s.Zz > 0) || !bending ? Array.Empty<string>() : ["section moduli"],
        ];
        if (lacking.Length > 0)
        {
            return new Uncovered(basis, $"the section is given without its {string.Join(", ", lacking)}");
        }

        return shape switch
        {
            IShape i => new IRules(basis, i),
            ChannelShape channel => new ChannelRules(basis, channel),
            TeeShape tee => new TeeRules(basis, tee),
            BoxShape box => new BoxRules(basis, box),
            PipeShape pipe => new PipeRules(basis, pipe),
            RectangleShape or RoundShape => new SolidRules(basis),
            AngleShape => new Uncovered(basis, "single angles (E5, F10, G3) are not covered"),
            null => new Uncovered(basis, "the outline of the section is not known"),
            _ => new Uncovered(basis, "sections of this outline are not covered"),
        };
    }

    public abstract Strength Compression();

    public abstract Strength BendingAboutX();

    public abstract Strength BendingAboutY();

    /// <summary>Shear along the web.</summary>
    public abstract Strength ShearAlongY();

    /// <summary>Shear along the flanges.</summary>
    public abstract Strength ShearAlongX();

    /// <summary>A plate of the section in compression.</summary>
    /// <param name="Key">Letter for its symbols.</param>
    /// <param name="Limit">Slenderness from which it is slender in uniform compression, Table B4.1a.</param>
    /// <param name="C1">Imperfection factor of Table E7.1.</param>
    /// <param name="Count">How many such plates there are.</param>
    protected sealed record Plate(string Key, string Name, Step Width, Step Thickness, Step Slenderness, Step Limit, double C1, int Count);

    protected static Step SlendernessLimit(string symbol, Expr formula, string what)
        => Let(symbol, formula, Unit.None, $"limiting slenderness: {what}");

    protected static Step CompressionLimit(string symbol, Expr formula, string what)
        => SlendernessLimit(symbol, formula.By("Table B4.1a"), what);

    protected static Step BendingLimit(string symbol, Expr formula, string what)
        => SlendernessLimit(symbol, formula.By("Table B4.1b"), what);

    /// <summary>1 compact, 2 noncompact, 3 slender.</summary>
    protected static Step BendingClass(string key, string name, Step slenderness, Step compact, Step noncompact) => Let(
        $"class{key}", If(slenderness <= compact, 1, If(slenderness <= noncompact, 2, 3)), Unit.None,
        $"{name} in bending: 1 compact, 2 noncompact, 3 slender");

    protected Step ElasticStress(string axis, Step length, Step radius) => Let($"Fe{axis}",
        (Pow(π, 2) * B.E / Pow(length / radius, 2)).By("E3-4"), Unit.Pascal, $"elastic buckling stress about {axis}");

    /// <summary>Stress of flexural-torsional buckling of a shape with one axis of symmetry.</summary>
    /// <param name="flexural">Elastic stress for buckling about the axis of symmetry, the kind that twisting joins.</param>
    /// <param name="twisting">Stiffness against twisting: of warping and of J together.</param>
    /// <param name="offset">Distance from centroid to shear centre.</param>
    protected Step CoupledStress(Step flexural, Expr twisting, Step offset)
    {
        Step ro2 = Let("ro²", (Pow(offset, 2) + (B.Ix + B.Iy) / B.Ag).By("E4-9"), Unit.SquareMetre,
            "square of the polar radius of gyration about the shear centre");
        Step h = Let("H", (1 - Pow(offset, 2) / ro2).By("E4-8"), Unit.None, "flexural constant");
        Step fez = Let("Fez", (twisting / (B.Ag * ro2)).By("E4-7"), Unit.Pascal, "elastic stress for buckling by twisting alone");
        return Let("Fet", ((flexural + fez) / (2 * h) * (1 - Sqrt(1 - 4 * flexural * fez * h / Pow(flexural + fez, 2)))).By("E4-3"),
            Unit.Pascal, "elastic stress for flexural-torsional buckling");
    }

    /// <summary>What a section with a warping constant has against twisting over its unbraced length.</summary>
    protected Expr TwistingStiffness => Pow(π, 2) * B.E * B.Cw / Pow(B.Lcz, 2) + B.G * B.J;

    /// <summary>
    /// Strength in compression from the elastic stress of each way of buckling (E3, E4), with slender plates reduced (E7).
    /// </summary>
    protected Strength Column(IReadOnlyList<Plate> plates, params (string Key, string Name, string Clause, Step Elastic)[] modes)
    {
        Step[] classes = [.. plates.Select(p => Let($"classc{p.Key}", If(p.Slenderness <= p.Limit, 1, 3), Unit.None,
            $"{p.Name} in compression: 1 nonslender, 3 slender"))];
        (Plate Plate, Step C1, Step Local)[] slender = [.. plates.Where((_, i) => classes[i].Value == 3).Select(LocalBuckling)];
        return new Strength([.. modes.Select(mode =>
        {
            Step critical = CriticalStress(mode.Key, mode.Elastic);
            if (slender.Length == 0)
            {
                return State(critical * B.Ag, $"{mode.Clause}-1", mode.Clause);
            }

            Expr area = B.Ag;
            foreach (var (plate, c1, local) in slender)
            {
                Expr ratio = Sqrt(local / critical);
                Step effective = Let($"be{plate.Key}{mode.Key}", If(plate.Slenderness <= plate.Limit * Sqrt(B.Fy / critical),
                    ((Expr)plate.Width).By("E7-2"), (plate.Width * (1 - c1 * ratio) * ratio).By("E7-3")),
                    Unit.Metre, $"effective width, {plate.Name}");
                area -= plate.Count * (plate.Width - effective) * plate.Thickness;
            }

            return State(critical * Let($"Ae{mode.Key}", area, Unit.SquareMetre, "effective area"), "E7-1", $"{mode.Clause}, E7");

            LimitState State(Expr nominal, string equation, string clause) => B.State(mode.Name, clause,
                Let($"Pn{mode.Key}", nominal.By(equation), Unit.Newton, $"nominal strength, {mode.Name}"), B.Compression, classes)
                with { Elastic = mode.Elastic };
        })]);
    }

    protected Step CriticalStress(string key, Step elastic) => Let($"Fcr{key}",
        If(B.Fy / elastic <= 2.25, (Pow(0.658, B.Fy / elastic) * B.Fy).By("E3-2"), (0.877 * elastic).By("E3-3")),
        Unit.Pascal, "critical stress");

    /// <summary>The imperfection factor of a slender plate and the stress at which it buckles by itself.</summary>
    private (Plate Plate, Step C1, Step Local) LocalBuckling(Plate plate)
    {
        Step c1 = Let($"c1{plate.Key}", ((Expr)plate.C1).By("Table E7.1"), Unit.None, $"imperfection factor, {plate.Name}");
        Step c2 = Let($"c2{plate.Key}", ((1 - Sqrt(1 - 4 * c1)) / (2 * c1)).By("E7-4"), Unit.None, $"imperfection factor, {plate.Name}");
        return (plate, c1, Let($"Fel{plate.Key}", (Pow(c2 * plate.Limit / plate.Slenderness, 2) * B.Fy).By("E7-5"), Unit.Pascal,
            $"elastic local buckling stress, {plate.Name}"));
    }

    /// <summary>
    /// The common course of lateral-torsional buckling: the full strength up to Lp, a straight line down to the strength at Lr,
    /// and elastic buckling beyond, each no more than the full strength.
    /// </summary>
    protected static Expr LateralTorsional(
        Step lb, Step cb, Step lp, Step lr, Expr full, Expr atLr, Expr elastic, string lineEquation, string elasticEquation)
        => If(lb <= lp, full, If(lb <= lr,
            Min((cb * (full - (full - atLr) * ((lb - lp) / (lr - lp)))).By(lineEquation), full),
            Min(elastic.By(elasticEquation), full)));

    /// <summary>Strength of plates in shear with the buckling coefficient Cv2 (G2.2).</summary>
    protected Step ShearCoefficient(string direction, Step slenderness, double plateBuckling)
    {
        Step kv = Given($"kv{direction}", plateBuckling, Unit.None, "plate buckling coefficient for shear");
        Expr limit = Sqrt(kv * B.E / B.Fy);
        return Let($"Cv{direction}", If(slenderness <= 1.10 * limit, ((Expr)1).By("G2-9"), If(slenderness <= 1.37 * limit,
            (1.10 * limit / slenderness).By("G2-10"), (1.51 * kv * B.E / (Pow(slenderness, 2) * B.Fy)).By("G2-11"))),
            Unit.None, "shear buckling coefficient");
    }

    protected Strength Shear(
        string direction, string what, string clause, string equation, Expr area, Step coefficient, Step? factor = null)
    {
        Step sheared = Let($"Av{direction}", area, Unit.SquareMetre, $"area in shear, {what}");
        Step nominal = Let($"Vn{direction}", (0.6 * B.Fy * sheared * coefficient).By(equation), Unit.Newton, $"nominal strength, {what}");
        return new Strength([B.State(what, clause, nominal, factor ?? B.Shear)]);
    }
}

internal sealed class Uncovered(Basis basis, string reason) : ShapeRules(basis)
{
    public override Strength Compression() => Strength.NotCovered(reason);

    public override Strength BendingAboutX() => Strength.NotCovered(reason);

    public override Strength BendingAboutY() => Strength.NotCovered(reason);

    public override Strength ShearAlongY() => Strength.NotCovered(reason);

    public override Strength ShearAlongX() => Strength.NotCovered(reason);
}

/// <summary>Solid bars, of which only axial strength is covered.</summary>
internal sealed class SolidRules(Basis basis) : ShapeRules(basis)
{
    public override string? NoTwisting => "a solid bar does not buckle by twisting";

    public override Strength Compression() => Column([],
        ("x", "flexural buckling about x", "E3", ElasticStress("x", B.Lcx, B.Rx)),
        ("y", "flexural buckling about y", "E3", ElasticStress("y", B.Lcy, B.Ry)));

    public override Strength BendingAboutX() => Strength.NotCovered("bending of solid bars (F11) is not covered");

    public override Strength BendingAboutY() => BendingAboutX();

    public override Strength ShearAlongY() => Strength.NotCovered("chapter G does not cover solid bars");

    public override Strength ShearAlongX() => ShearAlongY();
}
