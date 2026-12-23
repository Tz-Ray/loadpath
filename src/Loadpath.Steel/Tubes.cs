using Loadpath.Model;
using static Loadpath.Steel.Formulas;

namespace Loadpath.Steel;

/// <summary>
/// Square and rectangular tubes. Boxes welded from plates get the rules of tubes too, whose limits are the lower ones where the
/// two differ.
/// </summary>
internal sealed class BoxRules : ShapeRules
{
    private readonly Step _t;
    private readonly Step _compactFlange;
    private readonly Step _noncompactFlange;
    private readonly Step _compactWeb;
    private readonly Step _noncompactWeb;
    private readonly Wall _across;
    private readonly Wall _upright;

    public BoxRules(Basis basis, BoxShape shape) : base(basis)
    {
        _t = Given("t", shape.Wall, Unit.Metre, "design wall thickness");
        Step corner = Given("ro", shape.OuterRadius, Unit.Metre, "outside corner radius");
        _across = Side("b", "B", shape.Width, "wall across");
        _upright = Side("h", "H", shape.Depth, "upright wall");
        _compactFlange = BendingLimit("λpf", 1.12 * B.Root, "compact flange");
        _noncompactFlange = BendingLimit("λrf", 1.40 * B.Root, "noncompact flange");
        _compactWeb = BendingLimit("λpw", 2.42 * B.Root, "compact web");
        _noncompactWeb = BendingLimit("λrw", 5.70 * B.Root, "noncompact web");

        Wall Side(string key, string symbol, double outside, string name)
        {
            Step overall = Given(symbol, outside, Unit.Metre, $"outside dimension, {name}");
            Step flat = Let(key, overall - 2 * Max(corner, _t), Unit.Metre, $"flat width, {name}");
            return new Wall(key, name, overall, flat, Let($"λ{key}", flat / _t, Unit.None, $"slenderness, {name}"));
        }
    }

    /// <param name="Outside">Outside dimension of the tube along this wall.</param>
    private sealed record Wall(string Key, string Name, Step Outside, Step Flat, Step Slenderness);

    private sealed record Moduli(string Key, Step I, Step S, Step Z, Step AcrossRadius, bool Strong);

    public override string? NoTwisting => "a closed section does not buckle by twisting";

    public override Strength Compression()
    {
        Step limit = CompressionLimit("λrc", 1.40 * B.Root, "wall in compression");
        return Column([PlateOf(_across), PlateOf(_upright)],
            ("x", "flexural buckling about x", "E3", ElasticStress("x", B.Lcx, B.Rx)),
            ("y", "flexural buckling about y", "E3", ElasticStress("y", B.Lcy, B.Ry)));

        Plate PlateOf(Wall wall) => new(wall.Key, wall.Name, wall.Flat, _t, wall.Slenderness, limit, 0.20, 2);
    }

    public override Strength BendingAboutX()
        => Bending(_across, _upright, new Moduli("x", B.Ix, B.Sx, B.Zx, B.Ry, (B.Ix > B.Iy).Holds));

    public override Strength BendingAboutY()
        => Bending(_upright, _across, new Moduli("y", B.Iy, B.Sy, B.Zy, B.Rx, (B.Iy > B.Ix).Holds));

    public override Strength ShearAlongY() => WallShear("y", _upright, "shear along the upright walls");

    public override Strength ShearAlongX() => WallShear("x", _across, "shear along the walls across");

    private Strength WallShear(string direction, Wall wall, string what)
        => Shear(direction, what, "G4", "G4-1", 2 * wall.Flat * _t, ShearCoefficient(direction, wall.Slenderness, 5));

    private Strength Bending(Wall flange, Wall web, Moduli about)
    {
        // F7 has no limit of its own, and far beyond this one its reduction for slender webs falls below zero.
        if (!(web.Slenderness <= 260).Holds)
        {
            return Strength.NotCovered("the web is more slender than 260, the limit of F13.2 for I-shapes without stiffeners");
        }

        string axis = about.Key;
        Step flangeClass = BendingClass($"bf{axis}", "flange", flange.Slenderness, _compactFlange, _noncompactFlange);
        Step webClass = BendingClass($"bw{axis}", "web", web.Slenderness, _compactWeb, _noncompactWeb);
        Step[] classes = [flangeClass, webClass];
        Step plastic = Let($"Mp{axis}", (B.Fy * about.Z).By("F7-1"), Unit.NewtonMetre, $"plastic moment about {axis}");
        Step first = Let($"My{axis}", B.Fy * about.S, Unit.NewtonMetre, $"moment at first yield about {axis}");
        Expr full = ((Expr)plastic).By("F7-1");
        List<LimitState> states = [State("yielding", "Y", full)];
        if (flangeClass.Value > 1)
        {
            states.Add(State("flange local buckling", "FLB", If(flange.Slenderness <= _noncompactFlange,
                Min((plastic - (plastic - first) * (3.57 * flange.Slenderness * Sqrt(B.Fy / B.E) - 4.0)).By("F7-2"), full),
                (B.Fy * EffectiveModulus(flange, web, about)).By("F7-3"))));
        }

        if (webClass.Value == 2)
        {
            states.Add(State("web local buckling", "WLB",
                Min((plastic - (plastic - first) * (0.305 * web.Slenderness * Sqrt(B.Fy / B.E) - 0.738)).By("F7-6"), full)));
        }
        else if (webClass.Value == 3)
        {
            Step aw = Let($"aw{axis}", Min(2 * web.Flat / flange.Flat, 10), Unit.None, "area of the webs over that of the flange");
            Step rpg = Let($"Rpg{axis}", Min(1 - aw / (1200 + 300 * aw) * (web.Slenderness - 5.7 * B.Root), 1).By("F5-6"), Unit.None,
                "reduction for bending of slender webs");
            Expr buckling = 0.9 * B.E * 4 / Pow(flange.Slenderness, 2);
            states.Add(State("web local buckling", "WLB", If(buckling < B.Fy,
                (rpg * buckling * about.S).By("F7-8"), (rpg * B.Fy * about.S).By("F7-7"))));
        }

        if (!about.Strong)
        {
            return new Strength(states);
        }

        Expr root = Sqrt(B.J * B.Ag);
        Step lp = Let("Lp", (0.13 * B.E * about.AcrossRadius * root / plastic).By("F7-12"), Unit.Metre,
            "longest unbraced length for full yielding");
        Step soft = Let("ML", 0.7 * first, Unit.NewtonMetre, "moment at which residual stress brings on yield");
        Step lr = Let("Lr", (2 * B.E * about.AcrossRadius * root / soft).By("F7-13"), Unit.Metre,
            "longest unbraced length for inelastic buckling");
        return new Strength(states, (lb, cb) => State("lateral-torsional buckling", "LTB", LateralTorsional(lb, cb, lp, lr, full, soft,
            2 * B.E * cb * root / (lb / about.AcrossRadius), "F7-10", "F7-11")));

        LimitState State(string name, string key, Expr nominal) => B.State($"{name}, bending about {axis}", "F7",
            Let($"Mn{axis}{key}", nominal, Unit.NewtonMetre, $"nominal strength, {name}"), B.Bending, classes);
    }

    /// <summary>Elastic modulus on the compression side once part of a slender flange is left out.</summary>
    private Step EffectiveModulus(Wall flange, Wall web, Moduli about)
    {
        string axis = about.Key;
        Step effective = Let($"be{axis}", Min(1.92 * _t * B.Root * (1 - 0.38 / flange.Slenderness * B.Root), flange.Flat).By("F7-4"),
            Unit.Metre, "effective width of the compression flange");
        Step lost = Let($"Al{axis}", (flange.Flat - effective) * _t, Unit.SquareMetre, "area of flange left out");
        Step arm = Let($"zl{axis}", (web.Outside - _t) / 2, Unit.Metre, "its distance from the centroid");
        Step shift = Let($"e{axis}", lost * arm / (B.Ag - lost), Unit.Metre, "shift of the centroid");
        Step inertia = Let($"Ie{axis}", about.I - lost * Pow(arm, 2) - lost * Pow(_t, 2) / 12 - (B.Ag - lost) * Pow(shift, 2), Unit.Metre4,
            "second moment of what is left");
        return Let($"Se{axis}", inertia / (web.Outside / 2 + shift), Unit.CubicMetre, "effective section modulus");
    }
}

/// <summary>Round tubes and pipes. Moments and shears about two axes are taken together as one.</summary>
internal sealed class PipeRules : ShapeRules
{
    private readonly Step _d;
    private readonly Step _slenderness;

    public PipeRules(Basis basis, PipeShape shape) : base(basis)
    {
        _d = Given("D", shape.Diameter, Unit.Metre, "outside diameter");
        _slenderness = Let("λ", _d / Given("t", shape.Wall, Unit.Metre, "design wall thickness"), Unit.None, "slenderness of the wall");
    }

    public override bool Round => true;

    public override string? NoTwisting => "a closed section does not buckle by twisting";

    private bool TooSlender => !(_slenderness < 0.45 * B.E / B.Fy).Holds;

    public override Strength Compression()
    {
        if (TooSlender)
        {
            return Strength.NotCovered("the wall is more slender than E7.2 covers");
        }

        Step limit = CompressionLimit("λrc", 0.11 * B.E / B.Fy, "wall in compression");
        Step wallClass = Let("classc", If(_slenderness <= limit, 1, 3), Unit.None, "wall in compression: 1 nonslender, 3 slender");
        bool slender = wallClass.Value == 3;

        // Just above the limit E7-7 gives more than the whole area.
        Expr area = slender
            ? Let("Ae", Min(((0.038 * B.E / (B.Fy * _slenderness) + (Expr)2 / 3) * B.Ag).By("E7-7"), ((Expr)B.Ag).By("E7-6")),
                Unit.SquareMetre, "effective area")
            : B.Ag;
        return new Strength([Mode("x", B.Lcx, B.Rx), Mode("y", B.Lcy, B.Ry)]);

        LimitState Mode(string axis, Step length, Step radius)
        {
            Step critical = CriticalStress(axis, ElasticStress(axis, length, radius));
            return B.State($"flexural buckling about {axis}", slender ? "E3, E7" : "E3", Let($"Pn{axis}",
                (critical * area).By(slender ? "E7-1" : "E3-1"), Unit.Newton, $"nominal strength, flexural buckling about {axis}"),
                B.Compression, wallClass);
        }
    }

    public override Strength BendingAboutX()
    {
        if (TooSlender)
        {
            return Strength.NotCovered("the wall is more slender than F8 covers");
        }

        Step compact = BendingLimit("λp", 0.07 * B.E / B.Fy, "compact wall");
        Step noncompact = BendingLimit("λr", 0.31 * B.E / B.Fy, "noncompact wall");
        Step wallClass = BendingClass("b", "wall", _slenderness, compact, noncompact);
        List<LimitState> states = [State("yielding", "Y", (B.Fy * B.Zx).By("F8-1"))];
        if (wallClass.Value > 1)
        {
            states.Add(State("local buckling", "LB", If(_slenderness <= noncompact,
                ((0.021 * B.E / _slenderness + B.Fy) * B.Sx).By("F8-2"), (0.33 * B.E / _slenderness * B.Sx).By("F8-3"))));
        }

        return new Strength(states);

        LimitState State(string name, string key, Expr nominal) => B.State($"{name}, bending", "F8",
            Let($"Mn{key}", nominal, Unit.NewtonMetre, $"nominal strength, {name}"), B.Bending, wallClass);
    }

    public override Strength BendingAboutY() => BendingAboutX();

    public override Strength ShearAlongY()
    {
        Step length = Given("Lv", B.Member.Length, Unit.Metre, "distance from greatest to no shear, taken as the whole length");
        Expr longTube = (1.60 * B.E / (Sqrt(length / _d) * Pow(_slenderness, 1.25))).By("G5-2a");
        Expr shortTube = (0.78 * B.E / Pow(_slenderness, 1.5)).By("G5-2b");
        Step critical = Let("Fcrv", Min(0.6 * B.Fy, Max(longTube, shortTube)), Unit.Pascal, "critical stress in shear");
        return new Strength([B.State("shear", "G5", Let("Vn", (critical * B.Ag / 2).By("G5-1"), Unit.Newton, "nominal strength, shear"),
            B.Shear)]);
    }

    public override Strength ShearAlongX() => ShearAlongY();
}
