using System.Globalization;
using Loadpath.Model;
using static Loadpath.Steel.Tests.Kit;

namespace Loadpath.Steel.Tests;

/// <summary>Torsion of I-shapes: against a published example, against theory, and what becomes of the result.</summary>
public class TorsionTests
{
    private const double Length = 6;
    private const double Rounded = 0.01;

    private static readonly SteelMember Beam = new("beam", Sections.Of("s", Samples.Shapes["rolled"]), Samples.S355, Length);

    /// <summary>The torque that makes St Venant shear alone reach yield.</summary>
    private static readonly double YieldTorque = 0.6 * Samples.S355.Fy * Beam.Section.J / 0.0107;

    private static Check Torsion(MemberCheck result) => Assert.Single(result.Checks, c => c.Name == "Torsion");

    private static double Value(Check check, string symbol) => check.Steps.Single(s => s.Symbol == symbol).Value;

    /// <summary>The ratio that is given only in words when it proves nothing.</summary>
    private static double Unproven(MemberCheck result)
    {
        Check check = Torsion(result);
        Assert.Equal(Outcome.NotChecked, check.Outcome);
        Assert.Null(check.Ratio);
        Assert.Empty(check.Steps);
        Assert.Contains("does not prove failure", check.Reason, StringComparison.Ordinal);
        string after = check.Reason[(check.Reason.IndexOf("a ratio of ", StringComparison.Ordinal) + 11)..];
        return double.Parse(after[..after.IndexOf(',', StringComparison.Ordinal)], CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// W10x49 over 15 ft on supports that hold it against twist but let it warp, with 15 kip in the middle, 6 in off its axis (ASD:
    /// 10 kip). Example 5.1 of AISC design guide 9 and H.6 of the AISC design examples, whose results are given beside those of
    /// STAAD.Pro at https://docs.bentley.com/LiveContent/web/STAAD.Pro%20Help-v20/ja/GUID-4D4D85C1-B698-4364-BC41-CF62FF1BEF07.html;
    /// those for ASD are quoted at https://www.dlubal.com/en/support-and-learning/support/knowledge-base/001544.
    /// </summary>
    /// <remarks>
    /// The example uses that the ends can warp and finds a ratio of 0.973. The estimate, good for any ends, is 10 % higher and so
    /// proves nothing here. In shear it is about twice as high, for it gives the whole torque to both ways of carrying it.
    /// </remarks>
    [Fact]
    public void Published_beam_with_a_load_off_its_axis()
    {
        var shape = new IShape(9.98 * Inch, 10.0 * Inch, 0.340 * Inch, 0.560 * Inch, 0.5 * Inch);
        Section section = With(shape, 14.4, 272, 93.4, 54.6, 60.4, 18.7, 28.3, 1.39, 2070);
        var member = new SteelMember("b", section, Grade(50), 15 * Foot);
        Demand Loaded(double kips)
        {
            Station At(double x, int side, double moment)
                => new(x * member.Length, new InnerForces(0, 0, side * kips / 2 * Kip, side * kips * 3 * KipInch, moment * KipInch, 0), default);
            return new Demand("load", [At(0, 1, 0), At(0.5, 1, 45 * kips), At(0.5, -1, 45 * kips), At(1, -1, 0)]);
        }

        // A tenth of the load passes, so that the steps can be read.
        Check tenth = Torsion(Lrfd(member, Loaded(1.5)));
        Assert.Equal(Outcome.Passed, tenth.Outcome);
        Near(62.1 * Inch, Value(tenth, "a"), Rounded);
        Near(23.6 * Inch2, Value(tenth, "Wno"), Rounded);
        Near(127.4 * Ksi, Value(tenth, "FcrLTB"), Rounded);

        // The example has 28.0 ksi. Its ends let the estimate be reduced by tanh(L/2a).
        double warping = 10 * Value(tenth, "fw");
        Near(28.0 * Ksi, warping * Math.Tanh(member.Length / 2 / Value(tenth, "a")), 0.02);
        Near(1.14 * 28.0 * Ksi, warping, Rounded);

        // The example has 43.8 of 45 ksi in the flange, and 11.4 of 27 ksi in shear.
        Near(1.10 * 43.8 / 45, Unproven(Lrfd(member, Loaded(15))), Rounded);
        Assert.InRange(10 * Value(tenth, "fv") / (11.4 * Ksi), 1.8, 2.2);

        // ASD: 26.9 ksi, without the growth near buckling.
        Check service = Torsion(Asd(member, Loaded(1)));
        Near(1.10 * 26.9 * Ksi, 10 * (Value(service, "fw") + Value(service, "Mrx") / Value(service, "Sx")), Rounded);
    }

    /// <summary>
    /// The differential equation of torsion, solved by finite differences for torques of any course, on ends that let the member
    /// warp, hold it or do something in between, never asks for more than the estimate. Some come close to it.
    /// </summary>
    [Fact]
    public void No_ends_and_no_course_of_the_torque_go_beyond_the_estimate()
    {
        var random = new Random(9);
        double nearestWarping = 0, nearestShare = 0;
        for (int i = 0; i < 300; i++)
        {
            double length = Math.Pow(10, 2 * random.NextDouble() - 0.5);
            Check check = Torsion(Lrfd(Beam with { Length = length, Lx = 1, Ly = 1, Lz = 1 }, Uniform(length, t: 0.02 * YieldTorque)));
            double greatest = Value(check, "Tr"), a = Value(check, "a");

            // Steps at a few places, as single loads give, or a new value at each point.
            int pieces = random.Next(3) switch { 0 => 1, 1 => random.Next(2, 6), _ => 800 };
            double[] levels = [.. Enumerable.Range(0, pieces).Select(_ => greatest * Math.Clamp(3 * random.NextDouble() - 1.5, -1, 1))];
            (double bimoment, double share) = Solve(length, a, [.. Enumerable.Range(0, 800).Select(j => levels[j * pieces / 800])], End(), End());

            Section s = Beam.Section;
            double warping = bimoment * Value(check, "Wno") / s.Cw;
            Assert.InRange(warping, 0, 1.0001 * Value(check, "fw"));
            Assert.InRange(share, 0, 1.0001 * greatest);
            nearestWarping = Math.Max(nearestWarping, warping / Value(check, "fw"));
            nearestShare = Math.Max(nearestShare, share / greatest);
        }

        Assert.True(nearestWarping > 0.9 && nearestShare > 0.9, $"{nearestWarping} and {nearestShare}");

        double End() => random.Next(3) switch { 0 => 0, 1 => 1e9, _ => Math.Pow(10, 2 * random.NextDouble() - 1) };
    }

    /// <summary>
    /// A member that a moment bends and an axial force compresses, twisted by single loads and by one end that turns against the
    /// other. Its equilibrium in the deformed state, solved as a sum of sines, is a theory of second order that the estimate does
    /// not go below: E·Iy·u″ + P·u + M·θ = 0 and E·Cw·θ⁗ - (G·J - P·ro²)·θ″ + M·u″ = torque per length.
    /// </summary>
    [Fact]
    public void Theory_of_second_order_does_not_go_beyond_the_estimate()
    {
        var random = new Random(10);
        double nearest = 0;
        int solved = 0;
        for (int i = 0; i < 300; i++)
        {
            // So strong a steel that buckling decides, and the steps can be read.
            Section s = Sections.Of("s",
                i % 2 == 0 ? new IShape(0.3, 0.15, 0.012, 0.018, 0.015) : new IShape(0.15, 0.15, 0.010, 0.014, 0.010));
            Material steel = Samples.S355 with { Fy = 1500e6, Fu = 0 };
            double length = 2 + 6 * random.NextDouble();
            double torsional = steel.G * s.J, sideways = steel.E * s.Iz, warping = steel.E * s.Cw;
            double k2 = Math.Pow(Math.PI / length, 2), ro2 = (s.Iy + s.Iz) / s.Area;
            double p = 0.4 * random.NextDouble() * random.Next(2) * Math.Min(sideways * k2, (warping * k2 + torsional) / ro2);
            double m = 0.7 * random.NextDouble() * Math.Sqrt((sideways * k2 - p) * (warping * k2 + torsional - p * ro2));

            double torque = 0.1 * steel.Fy * s.J / 0.018;
            double turned = random.Next(2) * random.NextDouble() * torque * length / torsional;
            (double At, double Torque)[] loads = [.. Enumerable.Range(0, random.Next(3))
                .Select(_ => (random.NextDouble() * length, torque * (2 * random.NextDouble() - 1)))];
            double[] places = [0, .. loads.SelectMany(l => new[] { l.At, l.At }).Order(), length];
            Station Of(double at, bool after) => new(at, new InnerForces(-p, 0, 0, torsional * turned / length
                + loads.Sum(l => l.Torque * ((l.At > at || (l.At == at && !after) ? 1 : 0) - l.At / length)), m, 0), default);
            var demand = new Demand("d", [.. places.Select((at, j) => Of(at, j % 2 == 0))]);

            Check check = Torsion(Lrfd(new SteelMember("m", s, steel, length) { Cb = 1 }, demand));
            if (check.Outcome != Outcome.Passed)
            {
                continue;
            }

            solved++;
            const int Terms = 100;
            double[] u = new double[Terms + 1], twist = new double[Terms + 1];
            for (int n = 1; n <= Terms; n++)
            {
                double a2 = n * n * k2, line = turned * 2 / (n * Math.PI) * (n % 2 == 0 ? -1 : 1);
                double load = loads.Sum(l => l.Torque * 2 / length * Math.Sin(n * Math.PI * l.At / length)) / a2;
                double b = sideways * a2 - p, c = warping * a2 + torsional - p * ro2;
                twist[n] = (load + m * m * line / b) / (c - m * m / b);
                u[n] = m * (twist[n] + line) / b;
            }

            double greatest = 0;
            for (double x = 0; x <= 1; x += 0.02)
            {
                double about = turned * x * m, bimoment = 0;
                for (int n = 1; n <= Terms; n++)
                {
                    double sine = Math.Sin(n * Math.PI * x);
                    about += (m * twist[n] + p * u[n]) * sine;
                    bimoment += warping * n * n * k2 * twist[n] * sine;
                }

                greatest = Math.Max(greatest, Math.Abs(about) / s.Sz + Math.Abs(bimoment) * Value(check, "Wno") / s.Cw);
            }

            Assert.InRange(greatest / Value(check, "fs"), 0, 1);
            nearest = Math.Max(nearest, greatest / Value(check, "fs"));
        }

        Assert.True(solved > 100 && nearest > 0.8, $"{solved} solved, nearest {nearest}");
    }

    /// <summary>Greatest bimoment and greatest St Venant share for a torque given at the middle of equal pieces.</summary>
    /// <param name="start">How stiffly the start is held against warping, from 0 for not at all, in units of G·J·a.</param>
    private static (double Bimoment, double Share) Solve(double length, double a, double[] torque, double start, double end)
    {
        // Ts - a²·Ts″ = T for the share Ts in the middle of each piece, with a·Ts′ = ±(stiffness)·Ts at the ends.
        int n = torque.Length;
        double h = length / n, k = a * a / (h * h);
        double Hold(double stiffness) => a * a / h * (stiffness / a) / (1 + stiffness / a * h / 2);
        double[] upper = new double[n], share = new double[n];
        for (int i = 0; i < n; i++)
        {
            double diagonal = 1 + (i > 0 ? k : Hold(start)) + (i < n - 1 ? k : Hold(end));
            double pivot = diagonal - (i > 0 ? k * upper[i - 1] : 0);
            upper[i] = k / pivot;
            share[i] = (torque[i] + (i > 0 ? k * share[i - 1] : 0)) / pivot;
        }

        for (int i = n - 2; i >= 0; i--)
        {
            share[i] += upper[i] * share[i + 1];
        }

        double bimoment = Math.Max(h * Hold(start) * Math.Abs(share[0]), h * Hold(end) * Math.Abs(share[^1]));
        for (int i = 0; i + 1 < n; i++)
        {
            bimoment = Math.Max(bimoment, a * a / h * Math.Abs(share[i + 1] - share[i]));
        }

        return (bimoment, share.Max(Math.Abs));
    }

    /// <summary>Every force at once, worked out again in plain arithmetic from the strengths that the other checks give.</summary>
    [Theory]
    [InlineData(DesignMethod.Lrfd, 0.90)]
    [InlineData(DesignMethod.Asd, 1 / 1.67)]
    public void The_ratio_by_hand(DesignMethod method, double factor)
    {
        SteelMember member = Beam with { Braces = [2.5], Lz = 4 };
        Section s = member.Section;
        (double e, double g, double fy) = (200e9, 77.2e9, 355e6);
        (double n, double mx, double my) = (60e3 * factor, 20e3 * factor, 3e3 * factor);
        (double vx, double vy, double t) = (8e3 * factor, 40e3 * factor, 0.03 * YieldTorque * factor);
        MemberCheck result = SteelChecks.Check(member, method, [Uniform(Length, -n, -mx, my, vy, vx, -t)]);
        Check check = Torsion(result);

        // The longer segment is 3.5 m long.
        (double ho, double bf, double tw, double tf) = (0.300 - 0.0107, 0.150, 0.0071, 0.0107);
        double k2 = Math.Pow(Math.PI / 3.5, 2);
        double critical = Math.Sqrt(e * s.Iz * k2 * (e * s.Cw * k2 + g * s.J));
        double near = n / (factor * e * s.Iz * Math.Pow(Math.PI / Length, 2)) + mx / (factor * critical);
        double growth = 1 / (1 - near);
        double warping = t * Math.Sqrt(e * s.Cw / (g * s.J)) * ho * bf / 4 / s.Cw;
        double sideways = growth * (my / s.Sz + mx * t * Length / (g * s.J) / s.Sz + warping);
        double shear = vy * (s.Zy / 2) / (s.Iy * tw) + vx * (s.Zz / 2) / (s.Iz * 2 * tf)
            + growth * t * (tf / s.J + 2 * 1.5 / (ho * bf * tf));
        double normal = (n / s.Area + mx / s.Sy + sideways) / (factor * fy);
        double buckling = n / result.Capacity("buckling about") + mx / result.Capacity("Lateral-torsional") + sideways / (factor * fy);

        // F2-4 rounds the theory of lateral-torsional buckling a little.
        Near(shear, Value(check, "fv"), 0.002);
        Near(normal, Value(check, "rn"), 0.002);
        Near(buckling, Value(check, "rb"), 0.002);
        Assert.Equal(Outcome.Passed, check.Outcome);
        Assert.Equal(("H3.3", "H3-9", "uniform"), (check.Clause, check.Equation, check.Combination));
        Assert.Equal(check.Ratio!.Value, Math.Max(Value(check, "rv"), Math.Max(Value(check, "rn"), Value(check, "rb"))));
        Assert.InRange(check.Ratio.Value, 0.3, 1);
    }

    [Fact]
    public void Torsion_is_neglected_only_when_it_is_tiny()
    {
        Check small = Torsion(Lrfd(Beam, Uniform(Length, mx: 1e4, t: 0.005 * YieldTorque)));
        Assert.Equal(Outcome.NotRequired, small.Outcome);
        Assert.Contains("0.5 %", small.Reason, StringComparison.Ordinal);

        MemberCheck more = Lrfd(Beam, Uniform(Length, mx: 1e4, t: 0.02 * YieldTorque));
        Assert.Equal(Outcome.Passed, Torsion(more).Outcome);
        Assert.Contains(more.Notes, note => note.Contains("warp", StringComparison.Ordinal));

        MemberCheck much = Lrfd(Beam, Uniform(Length, mx: 1e4, t: 0.5 * YieldTorque));
        Assert.True(Unproven(much) > 1);
        Assert.Equal(Outcome.NotChecked, much.Outcome);
    }

    [Theory]
    [InlineData("rolled", null)]
    [InlineData("rolled, noncompact flange", null)]
    [InlineData("rolled, slender flange", "slender")]
    [InlineData("welded, compact", null)]
    [InlineData("welded, noncompact web and flange", null)]
    [InlineData("welded, slender web", "slender")]
    [InlineData("channel", "only for I-shapes")]
    [InlineData("tee", "only for I-shapes")]
    [InlineData("tube, compact", "only for I-shapes")]
    [InlineData("pipe, compact", "only for I-shapes")]
    public void Torsion_is_covered_for_some_shapes_and_the_others_say_so(string shape, string? reason)
    {
        (SteelMember member, Demand demand) = Samples.Loaded(Samples.Shapes[shape]);
        Check check = Torsion(Lrfd(member, Samples.Twisted(member, demand, 0.02)));
        Assert.Equal(reason is null ? Outcome.Passed : Outcome.NotChecked, check.Outcome);
        Assert.Contains(reason ?? "", check.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void An_I_shape_without_its_warping_constant_says_what_is_missing()
    {
        SteelMember member = Beam with { Section = Beam.Section with { Cw = 0 } };
        Assert.Contains("warping constant", Torsion(Lrfd(member, Uniform(Length, t: YieldTorque))).Reason, StringComparison.Ordinal);
    }

    /// <summary>The worst is looked for in all combinations with a torque that counts, whatever the signs.</summary>
    [Fact]
    public void The_worst_combination_is_named()
    {
        Demand Case(string name, double part, double mx) => Uniform(Length, -50e3, mx, t: part * YieldTorque) with { Name = name };
        Demand[] cases = [Case("most torque", 0.04, 1e3), Case("both", -0.03, -15e3), Case("most moment", 0.002, 30e3)];
        Check check = Torsion(Lrfd(Beam, cases));
        Assert.Equal("both", check.Combination);
        Near(Torsion(Lrfd(Beam, Case("alone", 0.03, 15e3))).Ratio!.Value, check.Ratio!.Value, 1e-12);

        // Pulled, a member does not buckle by the axial force.
        Check pulled = Torsion(Lrfd(Beam, Uniform(Length, 50e3, 15e3, t: 0.03 * YieldTorque)));
        Assert.True(pulled.Ratio < check.Ratio);
        Assert.DoesNotContain(pulled.Steps, s => s.Symbol is "Pc" or "Pce");
    }

    /// <summary>
    /// A report that follows changed numbers calls the check open if a step that stands for a class no longer has its value. Above
    /// a ratio of 1 that has to happen, as nothing is proven there.
    /// </summary>
    [Fact]
    public void Changed_numbers_that_prove_nothing_can_be_told_from_a_failure()
    {
        Check check = Torsion(Lrfd(Beam, Uniform(Length, mx: 15e3, t: 0.03 * YieldTorque)));
        Assert.Equal((1, 1), Again(1));
        Assert.Equal((1, 1), Again(1.5));
        Assert.Equal((0, 0), Again(20));

        (double Proof, double Holds) Again(double timesTheTorque)
        {
            string[] symbols = [.. check.Steps.Select(s => s.Symbol)];
            var cells = new Dictionary<string, double>();
            foreach (Step step in check.Steps)
            {
                cells[Cell(step)] = !step.IsGiven ? ExcelFormula.Evaluate(step.Formula.ToExcel(Cell), name => cells[name])
                    : step.Value * (step.Symbol is "Tr" or "Tm" ? timesTheTorque : 1);
            }

            return (cells[$"A{Array.IndexOf(symbols, "proof")}"], cells[$"A{Array.IndexOf(symbols, "ratio")}"] <= 1 ? 1 : 0);

            string Cell(Step step) => $"A{Array.IndexOf(symbols, step.Symbol)}";
        }
    }
}
