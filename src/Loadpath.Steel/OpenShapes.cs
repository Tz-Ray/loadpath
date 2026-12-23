using Loadpath.Model;
using static Loadpath.Steel.Formulas;

namespace Loadpath.Steel;

/// <summary>What I-shapes and channels share: a web between two equal flanges.</summary>
internal abstract class FlangedRules : ShapeRules
{
    protected FlangedRules(Basis basis, double depth, double width, double web, double flange, double fillet) : base(basis)
    {
        D = Given("d", depth, Unit.Metre, "depth");
        Bf = Given("bf", width, Unit.Metre, "flange width");
        Tw = Given("tw", web, Unit.Metre, "web thickness");
        Tf = Given("tf", flange, Unit.Metre, "flange thickness");
        Step r = Given("r", fillet, Unit.Metre, "root radius");
        H = Let("h", D - 2 * Tf - 2 * r, Unit.Metre, "web between the fillets");
        Ho = Let("ho", D - Tf, Unit.Metre, "distance between flange centroids");
        WebSlenderness = Let("λw", H / Tw, Unit.None, "slenderness of the web");
        CompactFlange = BendingLimit("λpf", 0.38 * B.Root, "compact flange");
        CompactWeb = BendingLimit("λpw", 3.76 * B.Root, "compact web");
        NoncompactWeb = BendingLimit("λrw", 5.70 * B.Root, "noncompact web");
        WebClass = BendingClass("bw", "web", WebSlenderness, CompactWeb, NoncompactWeb);
        PlasticX = Let("Mpx", (B.Fy * B.Zx).By("F2-1"), Unit.NewtonMetre, "plastic moment about x");
        SoftX = Let("MLx", 0.7 * B.Fy * B.Sx, Unit.NewtonMetre, "moment at which residual stress brings on yield, about x");
    }

    protected Step D { get; }

    protected Step Bf { get; }

    protected Step Tw { get; }

    protected Step Tf { get; }

    protected Step H { get; }

    protected Step Ho { get; }

    protected abstract Step FlangeSlenderness { get; }

    protected Step WebSlenderness { get; }

    protected Step CompactFlange { get; }

    protected Step CompactWeb { get; }

    protected Step NoncompactWeb { get; }

    protected Step WebClass { get; }

    protected Step PlasticX { get; }

    protected Step SoftX { get; }

    protected Plate WebPlate => new("w", "web", H, Tw, WebSlenderness,
        CompressionLimit("λrcw", 1.49 * B.Root, "web in compression"), 0.18, 1);

    public override Strength BendingAboutY()
    {
        Step noncompact = BendingLimit("λrfy", B.Root, "noncompact flange, bending about y");
        Step flangeClass = BendingClass("bfy", "flange", FlangeSlenderness, CompactFlange, noncompact);
        Step plastic = Let("Mpy", Min(B.Fy * B.Zy, 1.6 * B.Fy * B.Sy), Unit.NewtonMetre, "plastic moment about y");
        var states = new List<LimitState>
        {
            B.State("yielding, bending about y", "F6", Let("MnyY", ((Expr)plastic).By("F6-1"), Unit.NewtonMetre,
                "nominal strength, yielding"), B.Bending, flangeClass),
        };
        if (flangeClass.Value > 1)
        {
            Step local = Let("MnyFLB", If(FlangeSlenderness <= noncompact,
                (plastic - (plastic - 0.7 * B.Fy * B.Sy) * ((FlangeSlenderness - CompactFlange) / (noncompact - CompactFlange))).By("F6-2"),
                (0.69 * B.E / Pow(FlangeSlenderness, 2) * B.Sy).By("F6-3")), Unit.NewtonMetre, "nominal strength, flange local buckling");
            states.Add(B.State("flange local buckling, bending about y", "F6", local, B.Bending, flangeClass));
        }

        return new Strength(states);
    }

    /// <param name="c">The coefficient of F2-8b for a channel; null for an I-shape, where it is 1.</param>
    protected Func<Step, Step, LimitState> TwistingF2(Step? c, Step[] classes)
    {
        Step lp = Let("Lp", (1.76 * B.Ry * B.Root).By("F2-5"), Unit.Metre, "longest unbraced length for full yielding");
        Step rts = Let("rts", Sqrt(Sqrt(B.Iy * B.Cw) / B.Sx).By("F2-7"), Unit.Metre, "effective radius of gyration");
        Step x = c is null
            ? Let("X", B.J / (B.Sx * Ho), Unit.None, "J/(Sx·ho), for short")
            : Let("X", B.J * c / (B.Sx * Ho), Unit.None, "J·c/(Sx·ho), for short");
        Expr low = 0.7 * B.Fy;
        Step lr = Let("Lr", (1.95 * rts * B.E / low * Sqrt(x + Sqrt(Pow(x, 2) + 6.76 * Pow(low / B.E, 2)))).By("F2-6"), Unit.Metre,
            "longest unbraced length for inelastic buckling");
        Expr full = ((Expr)PlasticX).By("F2-1");
        return (lb, cb) =>
        {
            Step critical = Let("FcrLTB", (cb * Pow(π, 2) * B.E / Pow(lb / rts, 2) * Sqrt(1 + 0.078 * x * Pow(lb / rts, 2))).By("F2-4"),
                Unit.Pascal, "critical stress, lateral-torsional buckling");
            return Twisting("F2", LateralTorsional(lb, cb, lp, lr, full, SoftX, critical * B.Sx, "F2-2", "F2-3"), classes, critical);
        };
    }

    protected LimitState Twisting(string clause, Expr nominal, Step[] classes, Step? elastic = null)
    {
        Step strength = Let("MnxLTB", nominal, Unit.NewtonMetre, "nominal strength, lateral-torsional buckling");
        return B.State("lateral-torsional buckling", clause, strength, B.Bending, classes) with { Elastic = elastic };
    }

    /// <param name="factor">φ or Ω if it is not the usual one.</param>
    protected Strength WebShear(Step? factor)
    {
        Step kv = Given("kvy", 5.34, Unit.None, "plate buckling coefficient for shear, web without stiffeners");
        Expr limit = 1.10 * Sqrt(kv * B.E / B.Fy);
        Step coefficient = Let("Cvy", If(WebSlenderness <= limit, ((Expr)1).By("G2-3"), (limit / WebSlenderness).By("G2-4")), Unit.None,
            "shear strength coefficient of the web");
        return Shear("y", "shear along the web", "G2.1", "G2-1", D * Tw, coefficient, factor);
    }

    public override Strength ShearAlongX() => Shear("x", "shear along the flanges", "G6", "G6-1", 2 * Bf * Tf,
        ShearCoefficient("x", FlangeSlenderness, 1.2));
}

/// <summary>Doubly symmetric I-shapes, rolled or welded.</summary>
internal sealed class IRules : FlangedRules
{
    private readonly bool _rolled;
    private readonly Step _kc;

    public IRules(Basis basis, IShape shape) : base(basis, shape.Depth, shape.Width, shape.Web, shape.Flange, shape.Fillet)
    {
        _rolled = shape.Fillet > 0;
        _kc = Let("kc", Min(Max(4 / Sqrt(H / Tw), 0.35), 0.76), Unit.None, "coefficient for the flange's hold in the web");
        FlangeSlenderness = Let("λf", Bf / (2 * Tf), Unit.None, "slenderness of the flange");
        Torsion = new OpenTorsion(basis, Bf, Tw, Tf, Ho);
    }

    /// <inheritdoc/>
    public override OpenTorsion Torsion { get; }

    protected override Step FlangeSlenderness { get; }

    /// <inheritdoc/>
    public override string? NoTwisting => TwistingMatters ? null
        : "the length for twisting is no more than that for buckling about y, so E4 does not apply to a rolled shape";

    private bool TwistingMatters => !_rolled || (B.Lcz > B.Lcy).Holds;

    public override Strength Compression()
    {
        Plate flange = new("f", "flange", Let("b", Bf / 2, Unit.Metre, "width of half a flange"), Tf, FlangeSlenderness,
            CompressionLimit("λrcf", _rolled ? 0.56 * B.Root : 0.64 * Sqrt(_kc * B.E / B.Fy), "flange in compression"), 0.22, 4);
        (string, string, string, Step)[] flexural =
        [
            ("x", "flexural buckling about x", "E3", ElasticStress("x", B.Lcx, B.Rx)),
            ("y", "flexural buckling about y", "E3", ElasticStress("y", B.Lcy, B.Ry)),
        ];
        return Column([flange, WebPlate], TwistingMatters
            ? [.. flexural, ("t", "torsional buckling", "E4", Let("Fet", (TwistingStiffness / (B.Ix + B.Iy)).By("E4-2"),
                Unit.Pascal, "elastic stress for buckling by twisting"))]
            : flexural);
    }

    public override Strength BendingAboutX()
    {
        Step low = Let("FL", 0.7 * B.Fy, Unit.Pascal, "stress above which residual stress brings on yield");
        Step noncompact = BendingLimit("λrf", _rolled ? B.Root : 0.95 * Sqrt(_kc * B.E / low), "noncompact flange");
        Step flangeClass = BendingClass("bf", "flange", FlangeSlenderness, CompactFlange, noncompact);
        Step[] classes = [flangeClass, WebClass];
        return WebClass.Value switch
        {
            1 => CompactWebStrength(noncompact, classes),
            2 => NoncompactWebStrength(noncompact, low, classes),
            _ => SlenderWebStrength(noncompact, classes),
        };
    }

    /// <inheritdoc/>
    public override Strength ShearAlongY()
    {
        Step stocky = SlendernessLimit("λvw", 2.24 * B.Root, "web of a rolled shape that yields in shear");
        return WebShear(!_rolled ? null : B.Factor("vw", "shear in a rolled web",
            pick => If(WebSlenderness <= stocky, ((Expr)pick(1.00, 1.50)).By("G2.1a"), ((Expr)pick(0.90, 1.67)).By("G1"))));
    }

    private Strength CompactWebStrength(Step noncompact, Step[] classes)
    {
        Func<Step, Step, LimitState> twisting = TwistingF2(null, classes);
        if (classes[0].Value == 1)
        {
            return new Strength([Yielding("F2", ((Expr)PlasticX).By("F2-1"), classes)], twisting);
        }

        Expr local = If(FlangeSlenderness <= noncompact, OnLine(PlasticX, SoftX, noncompact).By("F3-1"),
            (0.9 * B.E * _kc * B.Sx / Pow(FlangeSlenderness, 2)).By("F3-2"));
        return new Strength([LocalBuckling("F3", local, classes)], twisting);
    }

    private Strength NoncompactWebStrength(Step noncompact, Step low, Step[] classes)
    {
        Step myc = Let("Myc", (B.Fy * B.Sx).By("F4-4"), Unit.NewtonMetre, "moment at first yield");
        Step limited = Let("Mp", Min(B.Fy * B.Zx, 1.6 * B.Fy * B.Sx), Unit.NewtonMetre, "plastic moment, not above 1.6 times first yield");
        Expr ratio = limited / myc;
        Step rpc = Let("Rpc", (ratio - (ratio - 1) * ((WebSlenderness - CompactWeb) / (NoncompactWeb - CompactWeb))).By("F4-9b"),
            Unit.None, "web plastification factor");
        Step yielding = Let("Mcf", rpc * myc, Unit.NewtonMetre, "moment at which the compression flange yields");
        Step soft = Let("ML", low * B.Sx, Unit.NewtonMetre, "moment at which residual stress brings on yield");
        Expr full = ((Expr)yielding).By("F4-1");
        List<LimitState> states = [Yielding("F4", full, classes)];
        if (classes[0].Value > 1)
        {
            states.Add(LocalBuckling("F4", If(FlangeSlenderness <= noncompact, OnLine(yielding, soft, noncompact).By("F4-13"),
                (0.9 * B.E * _kc * B.Sx / Pow(FlangeSlenderness, 2)).By("F4-14")), classes));
        }

        Step rt = EffectiveRadius(WebToFlange());
        Step lp = InelasticFrom(rt);
        Step x = Let("X", B.J / (B.Sx * Ho), Unit.None, "J/(Sx·ho), for short");
        Step lr = Let("Lr", (1.95 * rt * B.E / low * Sqrt(x + Sqrt(Pow(x, 2) + 6.76 * Pow(low / B.E, 2)))).By("F4-8"), Unit.Metre,
            "longest unbraced length for inelastic buckling");
        return new Strength(states, (lb, cb) =>
        {
            Step critical = Let("FcrLTB", (cb * Pow(π, 2) * B.E / Pow(lb / rt, 2) * Sqrt(1 + 0.078 * x * Pow(lb / rt, 2))).By("F4-5"),
                Unit.Pascal, "critical stress, lateral-torsional buckling");
            return Twisting("F4", LateralTorsional(lb, cb, lp, lr, full, soft, critical * B.Sx, "F4-2", "F4-3"), classes, critical);
        });
    }

    private Strength SlenderWebStrength(Step noncompact, Step[] classes)
    {
        Step aw = WebToFlange();
        if (!(WebSlenderness <= 260).Holds || !(WebSlenderness <= 0.40 * B.E / B.Fy).Holds || !(aw <= 10).Holds)
        {
            return Strength.NotCovered("the web is more slender than F13.2 allows without stiffeners");
        }

        Step rpg = Let("Rpg", Min(1 - aw / (1200 + 300 * aw) * (WebSlenderness - 5.7 * B.Root), 1).By("F5-6"), Unit.None,
            "reduction for bending of a slender web");
        Expr full = (rpg * B.Fy * B.Sx).By("F5-1");
        List<LimitState> states = [Yielding("F5", full, classes)];
        if (classes[0].Value > 1)
        {
            Step stress = Let("FcrFLB", If(FlangeSlenderness <= noncompact, OnLine(B.Fy, 0.7 * B.Fy, noncompact).By("F5-8"),
                (0.9 * B.E * _kc / Pow(FlangeSlenderness, 2)).By("F5-9")), Unit.Pascal, "critical stress, flange local buckling");
            states.Add(LocalBuckling("F5", (rpg * stress * B.Sx).By("F5-7"), classes));
        }

        Step rt = EffectiveRadius(aw);
        Step lp = InelasticFrom(rt);
        Step lr = Let("Lr", (π * rt * Sqrt(B.E / (0.7 * B.Fy))).By("F5-5"), Unit.Metre, "longest unbraced length for inelastic buckling");
        return new Strength(states, (lb, cb) =>
        {
            Step critical = Let("FcrLTB", LateralTorsional(lb, cb, lp, lr, B.Fy, 0.7 * B.Fy, cb * Pow(π, 2) * B.E / Pow(lb / rt, 2),
                "F5-3", "F5-4"), Unit.Pascal, "critical stress, lateral-torsional buckling");
            return Twisting("F5", (rpg * critical * B.Sx).By("F5-2"), classes);
        });
    }

    private LimitState Yielding(string clause, Expr nominal, Step[] classes) => B.State("yielding, bending about x", clause,
        Let("MnxY", nominal, Unit.NewtonMetre, "nominal strength, yielding"), B.Bending, classes);

    private LimitState LocalBuckling(string clause, Expr nominal, Step[] classes) => B.State("flange local buckling, bending about x",
        clause, Let("MnxFLB", nominal, Unit.NewtonMetre, "nominal strength, flange local buckling"), B.Bending, classes);

    /// <summary>Straight line over flange slenderness from the value at the compact limit to that at the noncompact one.</summary>
    private Expr OnLine(Expr atCompact, Expr atNoncompact, Step noncompact) => atCompact
        - (atCompact - atNoncompact) * ((FlangeSlenderness - CompactFlange) / (noncompact - CompactFlange));

    private Step WebToFlange() => Let("aw", (H * Tw / (Bf * Tf)).By("F4-12"), Unit.None, "area of web over that of a flange");

    private Step EffectiveRadius(Step aw) => Let("rt", (Bf / Sqrt(12 * (1 + aw / 6))).By("F4-11"), Unit.Metre,
        "effective radius of gyration for lateral-torsional buckling");

    private Step InelasticFrom(Step rt)
        => Let("Lp", (1.1 * rt * B.Root).By("F4-7"), Unit.Metre, "longest unbraced length for full yielding");
}

internal sealed class ChannelRules(Basis basis, ChannelShape shape)
    : FlangedRules(basis, shape.Depth, shape.Width, shape.Web, shape.Flange, shape.Fillet)
{
    private Step? _slenderness;

    /// <inheritdoc/>
    public override bool SinglySymmetric => true;

    protected override Step FlangeSlenderness => _slenderness ??= Let("λf", Bf / Tf, Unit.None, "slenderness of the flange");

    public override Strength Compression()
    {
        Step fex = ElasticStress("x", B.Lcx, B.Rx);
        Step xo = Given("xo", Math.Abs(Sections.ShearCentre(shape).Y), Unit.Metre, "distance from centroid to shear centre");
        Plate flange = new("f", "flange", Bf, Tf, FlangeSlenderness,
            CompressionLimit("λrcf", 0.56 * B.Root, "flange in compression"), 0.22, 2);
        return Column([flange, WebPlate],
            ("x", "flexural buckling about x", "E3", fex),
            ("y", "flexural buckling about y", "E3", ElasticStress("y", B.Lcy, B.Ry)),
            ("t", "flexural-torsional buckling", "E4", CoupledStress(fex, TwistingStiffness, xo)));
    }

    public override Strength BendingAboutX()
    {
        Step noncompact = BendingLimit("λrf", B.Root, "noncompact flange");
        Step[] classes = [BendingClass("bf", "flange", FlangeSlenderness, CompactFlange, noncompact), WebClass];
        if (classes.Any(c => c.Value > 1))
        {
            return Strength.NotCovered("chapter F covers channels bent about x only with compact flanges and web (F2)");
        }

        Step c = Let("c", (Ho / 2 * Sqrt(B.Iy / B.Cw)).By("F2-8b"), Unit.None, "coefficient of a channel");
        LimitState yielding = B.State("yielding, bending about x", "F2",
            Let("MnxY", ((Expr)PlasticX).By("F2-1"), Unit.NewtonMetre, "nominal strength, yielding"), B.Bending, classes);
        return new Strength([yielding], TwistingF2(c, classes));
    }

    public override Strength ShearAlongY() => WebShear(null);
}

/// <summary>Tees, of which bending is not covered.</summary>
internal sealed class TeeRules : ShapeRules
{
    private readonly TeeShape _shape;
    private readonly Step _d;
    private readonly Step _bf;
    private readonly Step _tw;
    private readonly Step _tf;
    private readonly Step _flangeSlenderness;
    private readonly Step _stemSlenderness;

    public TeeRules(Basis basis, TeeShape shape) : base(basis)
    {
        _shape = shape;
        _d = Given("d", shape.Depth, Unit.Metre, "depth");
        _bf = Given("bf", shape.Width, Unit.Metre, "flange width");
        _tw = Given("tw", shape.Web, Unit.Metre, "stem thickness");
        _tf = Given("tf", shape.Flange, Unit.Metre, "flange thickness");
        _flangeSlenderness = Let("λf", _bf / (2 * _tf), Unit.None, "slenderness of the flange");
        _stemSlenderness = Let("λw", _d / _tw, Unit.None, "slenderness of the stem");
    }

    public override Strength Compression()
    {
        Step fey = ElasticStress("y", B.Lcy, B.Ry);
        Step yo = Given("yo", Math.Abs(Sections.ShearCentre(_shape).Z), Unit.Metre, "distance from centroid to shear centre");
        Plate flange = new("f", "flange", Let("b", _bf / 2, Unit.Metre, "width of half the flange"), _tf, _flangeSlenderness,
            CompressionLimit("λrcf", 0.56 * B.Root, "flange in compression"), 0.22, 2);
        Plate stem = new("w", "stem", _d, _tw, _stemSlenderness, CompressionLimit("λrcw", 0.75 * B.Root, "stem in compression"), 0.22, 1);
        return Column([flange, stem],
            ("x", "flexural buckling about x", "E3", ElasticStress("x", B.Lcx, B.Rx)),
            ("y", "flexural buckling about y", "E3", fey),
            ("t", "flexural-torsional buckling", "E4", CoupledStress(fey, B.G * B.J, yo)));
    }

    public override Strength BendingAboutX() => Strength.NotCovered("bending of tees (F9) is not covered");

    public override Strength BendingAboutY() => BendingAboutX();

    public override Strength ShearAlongY() => Shear("y", "shear along the stem", "G3", "G3-1", _d * _tw,
        ShearCoefficient("y", _stemSlenderness, 1.2));

    public override Strength ShearAlongX() => Shear("x", "shear along the flange", "G6", "G6-1", _bf * _tf,
        ShearCoefficient("x", _flangeSlenderness, 1.2));
}
