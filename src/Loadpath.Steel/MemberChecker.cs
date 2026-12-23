using Loadpath.Model;
using static Loadpath.Steel.Formulas;

namespace Loadpath.Steel;

/// <summary>The checks of one member, from its forces to the list of results.</summary>
internal sealed class MemberChecker
{
    /// <summary>Forces below this part of the yield strength are rounding errors of the analysis.</summary>
    private const double Nothing = 1e-6;

    /// <summary>Part of the yield strength in shear up to which torsion is neglected: a judgement, not a rule.</summary>
    private const double NegligibleTorsion = 0.01;

    private const string TorsionClause = "H3.3";

    private readonly SteelMember _member;
    private readonly DesignMethod _method;
    private readonly Basis _basis;
    private readonly ShapeRules _rules;
    private readonly IReadOnlyList<Demand> _strength;
    private readonly IReadOnlyList<Demand> _service;
    private readonly (double From, double To, Step Length)[] _segments;
    private readonly double _noForce;
    private readonly double _noMoment;
    private readonly LimitState _yielding;
    private readonly LimitState? _rupture;
    private readonly Lazy<Strength> _compression;
    private readonly Lazy<Strength> _bendingX;
    private readonly Lazy<Strength> _bendingY;
    private readonly List<Check> _checks = [];

    public MemberChecker(SteelMember member, DesignMethod method, IReadOnlyList<Demand> strength, IReadOnlyList<Demand> service)
    {
        (_member, _method, _strength, _service) = (member, method, strength, service);
        _basis = new Basis(member, method);
        _rules = ShapeRules.For(_basis);
        _yielding = _basis.State("yielding in tension", "D2",
            Let("PntY", (_basis.Fy * _basis.Ag).By("D2-1"), Unit.Newton, "nominal strength, yielding in tension"), _basis.Tension);
        _rupture = member.EffectiveNetArea is double net && member.Material.Fu > 0
            ? RuptureOf(Given("Ae", net, Unit.SquareMetre, "effective net area")) : null;
        _compression = new(_rules.Compression);
        _bendingX = new(_rules.BendingAboutX);
        _bendingY = new(_rules.BendingAboutY);
        _noForce = Nothing * member.Material.Fy * member.Section.Area;
        _noMoment = _noForce * Math.Sqrt(member.Section.Area);

        double[] held = [.. member.Braces.Append(0).Append(member.Length).Order()];
        _segments = [.. held.Zip(held.Skip(1), (from, to) => (from, to, length: to - from)).Where(s => s.length > 1e-6 * member.Length)
            .Select(s => (s.from, s.to, Given("Lb", s.length, Unit.Metre, "length between braces of the compression flange")))];
    }

    public MemberCheck Run()
    {
        if (_member.Material.Fy > 0)
        {
            if (_member.AxialForceUnknown is string why)
            {
                _checks.Add(Unchecked(MemberCheck.AxialForce, "H1", why));
            }

            Tension();
            Compression();
            Bending();
            Shear();
            Torsion();
            Combined();
        }
        else
        {
            _checks.Add(Unchecked("Strength", "", "the yield strength of the material is not known"));
        }

        Deflection();
        Check? governing = _checks.Where(check => check.Ratio is not null).MaxBy(check => check.Ratio);
        return new MemberCheck(_member.Id, _method,
            [.. _checks.Select(check => ReferenceEquals(check, governing) ? check with { Governs = true } : check)], [.. Notes()]);
    }

    private void Tension()
    {
        Peak peak = Largest(_strength, f => f.N);
        if (peak.Value <= _noForce)
        {
            NotRequiredIfKnown("Tension", "D2", "no combination puts the member in tension");
            return;
        }

        Step demand = Given("Pr", peak.Value, Unit.Newton, "greatest tension");
        _checks.Add(Ratio(_yielding, demand, peak));
        if (_rupture is not null)
        {
            _checks.Add(Ratio(_rupture, demand, peak));
        }
        else
        {
            string reason = _member.EffectiveNetArea is null
                ? "the net area at the connections is not known" : "the tensile strength is not known";
            if (_basis.Fu.Value > 0)
            {
                double part = peak.Value / RuptureOf(_basis.Ag).Available.Value;
                reason += $"; this force needs an effective net area of {Percent(part)} of the gross area";
            }

            _checks.Add(Unchecked("Rupture in tension", "D2", reason));
        }
    }

    /// <summary>That there is no axial force can only be said if it is known.</summary>
    private void NotRequiredIfKnown(string name, string clause, string reason)
    {
        if (_member.AxialForceUnknown is null)
        {
            _checks.Add(NotRequired(name, clause, reason));
        }
    }

    private LimitState RuptureOf(Step area) => _basis.State("rupture in tension", "D2",
        Let("PntR", (_basis.Fu * area).By("D2-2"), Unit.Newton, "nominal strength, rupture in tension"), _basis.Rupture);

    private void Compression()
    {
        Peak peak = Largest(_strength, f => -f.N);
        if (peak.Value <= _noForce)
        {
            NotRequiredIfKnown("Compression", "E", "no combination puts the member in compression");
            return;
        }

        Strength strength = _compression.Value;
        if (strength.Missing is string reason)
        {
            _checks.Add(Unchecked("Compression", "E", reason));
            return;
        }

        Step demand = Given("Pr", peak.Value, Unit.Newton, "greatest compression");
        _checks.AddRange(strength.States.Select(state => Ratio(state, demand, peak)));
        if (_rules.NoTwisting is string noTwisting)
        {
            _checks.Add(NotRequired("Torsional buckling", "E4", noTwisting));
        }
    }

    private void Bending()
    {
        if (_rules.Round)
        {
            Bending("Bending", "Mr", "greatest moment, about whichever axis", Resultant, _bendingX);
            return;
        }

        Bending("Bending about x", "Mrx", "greatest moment about x", f => f.My, _bendingX);
        Bending("Bending about y", "Mry", "greatest moment about y", f => f.Mz, _bendingY);
    }

    private void Bending(string name, string symbol, string meaning, Func<InnerForces, double> moment, Lazy<Strength> rule)
    {
        Peak peak = Largest(_strength, f => Math.Abs(moment(f)));
        if (peak.Value <= _noMoment)
        {
            _checks.Add(NotRequired(name, "F", "no combination bends the member this way"));
            return;
        }

        Strength strength = rule.Value;
        if (strength.Missing is string reason)
        {
            _checks.Add(Unchecked(name, "F", reason));
            return;
        }

        Step demand = Given(symbol, peak.Value, Unit.NewtonMetre, meaning);
        _checks.AddRange(strength.States.Select(state => Ratio(state, demand, peak)));
        if (strength.Twisting is not null)
        {
            (double Ratio, LimitState State, Peak Peak) worst = (-1, null!, default);
            foreach (Demand combination in _strength)
            {
                foreach (var segment in _segments)
                {
                    var diagram = new Diagram(combination, moment, segment.From, segment.To);
                    if (diagram.Largest.Value > _noMoment)
                    {
                        LimitState state = strength.Twisting(segment.Length, ShapeFactor(diagram));
                        double ratio = diagram.Largest.Value / state.Available.Value;
                        worst = ratio > worst.Ratio ? (ratio, state, diagram.Largest) : worst;
                    }
                }
            }

            Step inSegment = Given(symbol, worst.Peak.Value, Unit.NewtonMetre, "greatest moment in the segment");
            _checks.Add(Ratio(worst.State, inSegment, worst.Peak));
        }
    }

    private static double Resultant(InnerForces forces) => Math.Sqrt(forces.My * forces.My + forces.Mz * forces.Mz);

    /// <summary>Cb for a segment, F1-1.</summary>
    private Step ShapeFactor(Diagram diagram)
    {
        const string Meaning = "factor for the shape of the moment diagram";
        if (_member.Cb is double given)
        {
            return Given("Cb", given, Unit.None, Meaning);
        }

        if (diagram.Largest.Value <= _noMoment || (_rules.SinglySymmetric && diagram.BendsBothWays(_noMoment)))
        {
            return Given("Cb", 1, Unit.None, Meaning);
        }

        Step most = Given("Mmax", diagram.Largest.Value, Unit.NewtonMetre, "greatest moment in the segment");
        Step a = Given("MA", diagram.AtPart(0.25), Unit.NewtonMetre, "moment at the first quarter point");
        Step b = Given("MB", diagram.AtPart(0.5), Unit.NewtonMetre, "moment in the middle");
        Step c = Given("MC", diagram.AtPart(0.75), Unit.NewtonMetre, "moment at the last quarter point");
        return Let("Cb", (12.5 * most / (2.5 * most + 3 * a + 4 * b + 3 * c)).By("F1-1"), Unit.None, Meaning);
    }

    private void Shear()
    {
        if (_rules.Round)
        {
            Shear("Shear", "Vr", f => Math.Sqrt(f.Vy * f.Vy + f.Vz * f.Vz), _rules.ShearAlongY);
            return;
        }

        Shear("Shear along the web", "Vry", f => f.Vz, _rules.ShearAlongY);
        Shear("Shear along the flanges", "Vrx", f => f.Vy, _rules.ShearAlongX);
    }

    private void Shear(string name, string symbol, Func<InnerForces, double> shear, Func<Strength> rule)
    {
        Peak peak = Largest(_strength, f => Math.Abs(shear(f)));
        if (peak.Value <= _noForce)
        {
            _checks.Add(NotRequired(name, "G", "no combination shears the member this way"));
            return;
        }

        Strength strength = rule();
        if (strength.Missing is string reason)
        {
            _checks.Add(Unchecked(name, "G", reason));
            return;
        }

        Step demand = Given(symbol, peak.Value, Unit.Newton, "greatest shear");
        _checks.AddRange(strength.States.Select(state => Ratio(state, demand, peak)));
    }

    private void Torsion()
    {
        Peak peak = Largest(_strength, f => Math.Abs(f.T));
        if (peak.Value <= _noMoment)
        {
            _checks.Add(NotRequired("Torsion", "H3", "no combination twists the member"));
            return;
        }

        double perTorque = TorsionLever(_member.Section) / _member.Section.J / (0.6 * _member.Material.Fy);
        double part = peak.Value * perTorque;
        string torsion = $"torsion of up to {Unit.NewtonMetre.Format(peak.Value)}"
            + (double.IsFinite(part) ? $" stresses the section to about {Percent(part)} of yield in shear" : "");
        if (part <= NegligibleTorsion)
        {
            _checks.Add(NotRequired("Torsion", "H3", $"{torsion}, which is neglected") with { Combination = peak.Combination, At = peak.At });
        }
        else if (TorsionNotCovered() is string reason)
        {
            _checks.Add(Unchecked("Torsion", "H3", $"{torsion}; {reason}") with { Combination = peak.Combination, At = peak.At });
        }
        else
        {
            Interaction worst = _strength
                .Select(combination => (combination, torque: new Diagram(combination, f => f.T, 0, _member.Length)))
                .Where(c => c.torque.Largest.Value * perTorque > NegligibleTorsion)
                .SelectMany(c => _segments.Select(segment => Twisted(c.combination, c.torque, segment)))
                .MaxBy(i => i.Ratio!.Value)!;
            _checks.Add(Judged(worst, torsion));
        }
    }

    /// <summary>The estimate can prove that a member holds, but not that it fails.</summary>
    private static Check Judged(Interaction worst, string torsion)
    {
        Step ratio = worst.Ratio!;
        if (!(ratio.Value <= 1))
        {
            string estimate = $"with the other forces an estimate on the safe side gives a ratio of {Unit.None.Format(ratio.Value)}";
            Check open = Unchecked("Torsion", worst.Clause, $"{torsion}; {estimate}, which does not prove failure");
            return open with { Combination = worst.Peak.Combination, At = worst.Peak.At };
        }

        // Stands among the classes, so that a report that follows changed numbers says "not checked" and not "failed" above 1.
        Step proof = Let("proof", If(ratio.Formula <= 1, 1, 0), Unit.None, "1 if this proves the strength, 0 if it proves nothing");
        return new Check("Torsion", worst.Clause, ratio.Equation, Outcome.Passed, "", ratio.Value, 1, Unit.None, ratio.Value,
            worst.Peak.Combination, worst.Peak.At, Step.Trace([.. worst.States.SelectMany(s => s.Classes), proof, ratio]));
    }

    /// <summary>Why H3.3 cannot be judged for this section, or null if it can.</summary>
    private string? TorsionNotCovered() => _rules.Torsion is null
        ? _member.Section.Shape is IShape ? _compression.Value.Missing : "it is covered only for I-shapes"
        : _bendingX.Value.Missing ?? _bendingY.Value.Missing ?? _compression.Value.Missing
        ?? (_bendingX.Value.States[0].Classes.Any(c => c.Value == 3) ? "it is not covered for slender flanges or webs" : null);

    /// <summary>H3.3 for one combination and segment. As in H1, only the moment about x is that of the segment.</summary>
    private Interaction Twisted(Demand combination, Diagram torque, (double From, double To, Step Length) segment)
    {
        var diagram = new Diagram(combination, f => f.My, segment.From, segment.To);
        LimitState twisting = _bendingX.Value.Twisting!(segment.Length, ShapeFactor(diagram));
        LimitState[] aboutX = [.. _bendingX.Value.States, twisting];
        IReadOnlyList<LimitState> aboutY = _bendingY.Value.States;
        Buckling? bending = diagram.Largest.Value <= _noMoment ? null
            : new(Given("Mrx", diagram.Largest.Value, Unit.NewtonMetre, "greatest moment in the segment"),
                Least("Mcx", aboutX.Select(s => s.Available), "available strength in bending"), twisting.Elastic!);

        Step? axial = Acting("Pr", f => f.N, Unit.Newton, _noForce, "greatest axial force");
        IReadOnlyList<LimitState> column = Largest([combination], f => -f.N).Value > _noForce ? _compression.Value.States : [];
        Buckling? compression = column.Count == 0 ? null
            : new(axial!, Least("Pc", column.Select(s => s.Available), "available axial strength"),
                Least("Fe", column.Select(s => s.Elastic!), "least elastic buckling stress"));

        Step ratio = _rules.Torsion!.Ratio(
            Given("Tr", torque.Largest.Value, Unit.NewtonMetre, "greatest torque"),
            Math.Abs(torque.Mean) <= _noMoment ? null : Given("Tm", Math.Abs(torque.Mean), Unit.NewtonMetre, "mean torque over the length"),
            axial, compression, bending,
            Acting("Mry", f => f.Mz, Unit.NewtonMetre, _noMoment, "greatest moment about y"),
            Least("Mcy", aboutY.Select(s => s.Available), "available strength in bending about y"),
            Acting("Vrx", f => f.Vy, Unit.Newton, _noForce, "greatest shear along the flanges"),
            Acting("Vry", f => f.Vz, Unit.Newton, _noForce, "greatest shear along the web"));
        return new Interaction(ratio, [.. column, .. aboutX, .. aboutY], torque.Largest, TorsionClause, null);

        Step? Acting(string symbol, Func<InnerForces, double> force, Unit unit, double nothing, string meaning)
        {
            double greatest = Largest([combination], f => Math.Abs(force(f))).Value;
            return greatest > nothing ? Given(symbol, greatest, unit, meaning) : null;
        }
    }

    private static Step Least(string symbol, IEnumerable<Step> of, string meaning)
    {
        Step[] all = [.. of];
        return Let(symbol, all.Length == 1 ? all[0] : Min([.. all]), all[0].Unit, meaning);
    }

    /// <summary>
    /// Length that times T/J gives about the greatest shear stress: the wall thickness if open, half the size if closed.
    /// </summary>
    private static double TorsionLever(Section section) => section.Shape switch
    {
        IShape s => Math.Max(s.Web, s.Flange),
        ChannelShape s => Math.Max(s.Web, s.Flange),
        TeeShape s => Math.Max(s.Web, s.Flange),
        AngleShape s => s.Thickness,
        BoxShape s => Math.Max(s.Depth, s.Width) / 2,
        PipeShape s => s.Diameter / 2,
        RoundShape s => s.Diameter / 2,
        RectangleShape s => Math.Min(s.Depth, s.Width),
        _ => double.PositiveInfinity,
    };

    /// <summary>
    /// H1 for every combination and segment. The moment about x is the greatest in the segment, held against the strength of that
    /// segment. The other forces buckle the member as a whole, so the greatest of each anywhere in the member is taken with it.
    /// </summary>
    private void Combined()
    {
        const string Name = "Axial force and bending";
        Interaction[] all =
            [.. _strength.SelectMany(combination => _segments.SelectMany(segment => Interactions(combination, segment)))];
        if (all.Length == 0)
        {
            NotRequiredIfKnown(Name, "H1", "no combination has forces that need to be taken together");
        }
        else if (all.FirstOrDefault(i => i.Missing is not null) is { Missing: string reason })
        {
            _checks.Add(Unchecked(Name, "H1", reason));
        }
        else
        {
            Interaction worst = all.MaxBy(i => i.Ratio!.Value)!;
            Step ratio = worst.Ratio!;
            _checks.Add(new Check(Name, worst.Clause, ratio.Equation, ratio.Value <= 1 ? Outcome.Passed : Outcome.Failed, "",
                ratio.Value, 1, Unit.None, ratio.Value, worst.Peak.Combination, worst.Peak.At,
                Step.Trace([.. worst.States.SelectMany(s => s.Classes), ratio])));
        }
    }

    private IEnumerable<Interaction> Interactions(Demand combination, (double From, double To, Step Length) segment)
    {
        (string Symbol, Diagram Moment, Lazy<Strength> Rule)[] bending = _rules.Round
            ? [("r", InMember(Resultant), _bendingX)]
            :
            [
                ("rx", new Diagram(combination, f => f.My, segment.From, segment.To), _bendingX),
                ("ry", InMember(f => f.Mz), _bendingY),
            ];
        bending = [.. bending.Where(b => b.Moment.Largest.Value > _noMoment)];
        if (bending.Length == 0)
        {
            yield break;
        }

        double tension = Largest([combination], f => f.N).Value, compression = Largest([combination], f => -f.N).Value;
        if (tension > _noForce)
        {
            yield return Together("H1.2", Given("Pr", tension, Unit.Newton, "greatest tension"),
                new Strength(_rupture is null ? [_yielding] : [_yielding, _rupture]));
        }

        if (compression > _noForce)
        {
            yield return Together("H1.1", Given("Pr", compression, Unit.Newton, "greatest compression"), _compression.Value);
        }

        if (tension <= _noForce && compression <= _noForce && bending.Length > 1)
        {
            yield return Together("H1.1", null, null);
        }

        Diagram InMember(Func<InnerForces, double> force) => new(combination, force, 0, _member.Length);

        Interaction Together(string clause, Step? axial, Strength? against)
        {
            Peak peak = bending[0].Moment.Largest;
            if (bending.Select(b => b.Rule.Value).Append(against).FirstOrDefault(s => s?.Missing is not null)
                is { Missing: string reason })
            {
                return new Interaction(null, [], peak, clause, reason);
            }

            var states = new List<LimitState>();
            Expr? sum = null;
            foreach (var (symbol, moment, rule) in bending)
            {
                Strength strength = rule.Value;
                LimitState[] own = strength.Twisting is null ? [.. strength.States]
                    : [.. strength.States, strength.Twisting(segment.Length, ShapeFactor(moment))];
                states.AddRange(own);
                string meaning = symbol == "rx" ? "greatest moment in the segment" : "greatest moment";
                Expr part = Given($"M{symbol}", moment.Largest.Value, Unit.NewtonMetre, meaning)
                    / Least($"Mc{symbol[1..]}", own.Select(state => state.Available), "available strength in bending");
                sum = sum is null ? part : sum + part;
            }

            Expr formula = sum!.By("H1-1b");
            if (axial is not null)
            {
                states.AddRange(against!.States);
                Step available = Least("Pc", against.States.Select(state => state.Available), "available axial strength");
                formula = If(axial / available >= 0.2, (axial / available + (Expr)8 / 9 * sum!).By("H1-1a"),
                    (axial / (2 * available) + sum!).By("H1-1b"));
            }

            return new Interaction(Let("ratio", formula, Unit.None, "all forces together, 1 at the limit"), states, peak, clause, null);
        }
    }

    private void Deflection()
    {
        const string Name = "Deflection";
        if (_member.DeflectionLimits is { Count: 0 })
        {
            _checks.Add(NotRequired(Name, "L3", "no limit applies to this member"));
            return;
        }

        if (_member.DeflectionLimits is null || _service.Count == 0)
        {
            _checks.Add(Unchecked(Name, "L3", _member.DeflectionLimits is null ? "no limit is given" : "no service combination is given"));
            return;
        }

        Step length = Given("L", _member.Length, Unit.Metre, "length of the member");
        foreach (DeflectionLimit limit in _member.DeflectionLimits)
        {
            string name = Title(limit);
            Demand[] meant = [.. _service.Where(demand => limit.Combinations?.Contains(demand.Name) ?? true)];
            if (meant.Length == 0)
            {
                string absent = string.Join(", ", limit.Combinations!);
                _checks.Add(NotRequired(name, "L3", $"the limit is meant for {absent}, which is not among the service combinations"));
                continue;
            }

            Peak worst = default;
            foreach (Demand combination in meant)
            {
                (Vec3 start, Vec3 end) = (combination.Stations[0].Displacement, combination.Stations[^1].Displacement);
                foreach (Station station in combination.Stations)
                {
                    Vec3 reference = limit.From switch
                    {
                        DeflectionFrom.Start => start,
                        DeflectionFrom.End => end,
                        _ => start + station.At / _member.Length * (end - start),
                    };
                    double moved = (station.Displacement - reference).Length;
                    worst = worst.Combination is null || moved > worst.Value ? new Peak(moved, combination.Name, station.At) : worst;
                }
            }

            Step deflection = Given("Δ", worst.Value, Unit.Metre, "greatest deflection");
            Step allowed = Let("Δa", length / Given("n", limit.SpanOver, Unit.None, "allowed part of the length, one in"), Unit.Metre,
                "allowed deflection");
            _checks.Add(Ratio(name, "L3", null, deflection, allowed, worst, []));
        }

        static string Title(DeflectionLimit limit)
        {
            string from = limit.From switch
            {
                DeflectionFrom.Start => " from the start",
                DeflectionFrom.End => " from the end",
                _ => "",
            };
            string meantFor = limit.Combinations is null ? "" : $" for {string.Join(", ", limit.Combinations)}";
            return $"{Name}{from}, L/{Unit.None.Format(limit.SpanOver)}{meantFor}";
        }
    }

    private IEnumerable<string> Notes()
    {
        yield return "Forces are used as given. H1 expects second-order ones, found with the stiffness reduction of chapter C.";
        yield return "Taken for granted: supports prevent twisting, flanges have no holes, webs have no stiffeners or openings.";
        if (_checks.Exists(check => check.Clause == TorsionClause))
        {
            yield return "Torsion is judged with the torque of the analysis, for which members are free to warp at their ends. Rigid "
                + "joints that hold the flanges as well make them stiffer and can draw more torque to them.";
        }

        switch (_member.Section.Shape)
        {
            case IShape { Fillet: 0 }:
                yield return "The section has no fillet radius, so it is taken as welded from plates, whose limits are lower.";
                break;
            case BoxShape or PipeShape:
                yield return "The wall is taken as the design thickness, by B4.2 0.93 of the nominal one for most cold-formed tubes.";
                break;
            case ChannelShape:
                yield return "Loads are taken to act through the shear centre, which lies outside the channel. Elsewhere they twist it.";
                break;
        }

        double most = Math.Max(_basis.Lcx.Value / _basis.Rx.Value, _basis.Lcy.Value / _basis.Ry.Value);
        bool compressed = Largest(_strength, f => -f.N).Value > _noForce;
        if (compressed && most > 200)
        {
            yield return $"Slenderness Lc/r is {most:F0}; E2 advises no more than 200 in compression.";
        }
        else if (most > 300)
        {
            yield return $"Slenderness L/r is {most:F0}; D1 advises no more than 300 in tension.";
        }
    }

    private static string Percent(double part) => $"{Unit.None.Format(100 * part)} %";

    private static Check Unchecked(string name, string clause, string reason) => Blank(name, clause, Outcome.NotChecked, reason);

    private static Check NotRequired(string name, string clause, string reason) => Blank(name, clause, Outcome.NotRequired, reason);

    private static Check Blank(string name, string clause, Outcome outcome, string reason)
        => new(name, clause, null, outcome, reason, null, null, Unit.None, null, "", 0, []);

    private static Check Ratio(LimitState state, Step demand, Peak peak) => Ratio(char.ToUpperInvariant(state.Name[0]) + state.Name[1..],
        state.Clause, state.Nominal.Equation, demand, state.Available, peak, state.Classes);

    private static Check Ratio(
        string name, string clause, string? equation, Step demand, Step capacity, Peak peak, IReadOnlyList<Step> classes)
    {
        Step ratio = Let("ratio", demand / capacity, Unit.None, "demand over capacity");
        return new Check(name, clause, equation, ratio.Value <= 1 ? Outcome.Passed : Outcome.Failed, "", demand.Value, capacity.Value,
            demand.Unit, ratio.Value, peak.Combination, peak.At, Step.Trace([.. classes, ratio]));
    }

    private static Peak Largest(IReadOnlyList<Demand> demands, Func<InnerForces, double> of)
    {
        Peak largest = new(double.NegativeInfinity, "", 0);
        foreach (Demand demand in demands)
        {
            foreach (Station station in demand.Stations)
            {
                double value = of(station.Forces);
                largest = value > largest.Value ? new Peak(value, demand.Name, station.At) : largest;
            }
        }

        return largest;
    }
}

/// <summary>Forces taken together in one segment: the ratio, or what is missing to find it.</summary>
internal sealed record Interaction(Step? Ratio, IReadOnlyList<LimitState> States, Peak Peak, string Clause, string? Missing);

/// <summary>The greatest value of a force and where it is.</summary>
internal readonly record struct Peak(double Value, string Combination, double At);

/// <summary>One force over one part of a member, straight between stations.</summary>
internal sealed class Diagram
{
    private readonly List<(double At, double Value)> _points = [];
    private readonly double _from;
    private readonly double _length;

    public Diagram(Demand demand, Func<InnerForces, double> force, double from, double to)
    {
        (_from, _length) = (from, to - from);
        IReadOnlyList<Station> stations = demand.Stations;
        for (int i = 0; i + 1 < stations.Count; i++)
        {
            (double a, double b) = (stations[i].At, stations[i + 1].At);
            (double low, double high) = (Math.Max(a, from), Math.Min(b, to));
            if (high > low)
            {
                (double atA, double atB) = (force(stations[i].Forces), force(stations[i + 1].Forces));
                _points.Add((low, atA + (atB - atA) * (low - a) / (b - a)));
                _points.Add((high, atA + (atB - atA) * (high - a) / (b - a)));
            }
        }

        (double where, double value) = _points.MaxBy(p => Math.Abs(p.Value));
        Largest = new Peak(Math.Abs(value), demand.Name, where);
    }

    /// <summary>The value furthest from zero, without its sign.</summary>
    public Peak Largest { get; }

    /// <summary>The value at a part of the length, without its sign.</summary>
    public double AtPart(double part)
    {
        double at = _from + part * _length;
        double largest = 0;
        for (int i = 0; i < _points.Count; i += 2)
        {
            ((double a, double atA), (double b, double atB)) = (_points[i], _points[i + 1]);
            if (at >= a && at <= b)
            {
                largest = Math.Max(largest, Math.Abs(atA + (atB - atA) * (at - a) / (b - a)));
            }
        }

        return largest;
    }

    /// <summary>The mean over the length, with its sign.</summary>
    public double Mean => _points.Chunk(2).Sum(p => (p[0].Value + p[1].Value) / 2 * (p[1].At - p[0].At)) / _length;

    public bool BendsBothWays(double tolerance) => _points.Exists(p => p.Value > tolerance) && _points.Exists(p => p.Value < -tolerance);
}
