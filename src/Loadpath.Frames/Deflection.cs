using Loadpath.Model;

namespace Loadpath.Frames;

/// <summary>Loads on one element, in its local axes and measured from its start.</summary>
internal sealed class ElementLoad
{
    public List<(double From, double To, Vec3 AtFrom, Vec3 AtTo)> Lines { get; } = [];

    public List<(double At, Vec3 Force, Vec3 Moment)> Points { get; } = [];
}

/// <summary>Everything about one cross-section: forces in it, its translation and its rotation, in local axes.</summary>
internal readonly record struct Cut(InnerForces Forces, Vec3 Move, Vec3 Turn);

/// <summary>
/// The exact state along an element, as polynomials between the places where the load changes. They follow from integrating
/// the equations of the beam from its start.
/// </summary>
internal sealed class Deflection
{
    private readonly List<Segment> segments = [];

    /// <param name="start">State at the start, before any point load there.</param>
    /// <param name="tension">Axial force whose moment about the deflected axis is included; 0 in a first-order analysis.</param>
    public Deflection(Element element, IReadOnlyList<(double Factor, ElementLoad Load)> loads, Cut start, double tension = 0)
    {
        SortedSet<double> breaks = [0, element.Length];
        foreach ((_, ElementLoad load) in loads)
        {
            breaks.UnionWith(load.Points.Select(p => p.At));
            breaks.UnionWith(load.Lines.SelectMany(l => new[] { l.From, l.To }));
        }
        Cut cut = start;
        double[] at = [.. breaks];
        for (int i = 0; i + 1 < at.Length; i++)
        {
            Cut before = cut;
            cut = cut with { Forces = Jump(cut.Forces, loads, at[i]) };
            Segment segment = new(element, loads, at[i], at[i + 1], cut, tension, jumps: before != cut);
            segments.Add(segment);
            cut = segment.At(segment.To - segment.From);
        }
        End = cut with { Forces = Jump(cut.Forces, loads, element.Length) };
    }

    /// <summary>The state at the end, after any point load there.</summary>
    public Cut End { get; }

    private static InnerForces Jump(InnerForces f, IReadOnlyList<(double Factor, ElementLoad Load)> loads, double at)
    {
        foreach ((double factor, ElementLoad load) in loads)
        {
            foreach ((double where, Vec3 force, Vec3 moment) in load.Points)
            {
                if (where == at)
                {
                    f = new InnerForces(
                        f.N - factor * force.X, f.Vy - factor * force.Y, f.Vz - factor * force.Z,
                        f.T - factor * moment.X, f.My - factor * moment.Y, f.Mz - factor * moment.Z);
                }
            }
        }
        return f;
    }

    /// <summary>
    /// The state at the ends and middle of each segment and wherever a force or bending moment is largest or smallest. A place
    /// where a point load acts comes twice, before and after it.
    /// </summary>
    public IEnumerable<(double At, Cut Cut)> Stations(bool last)
    {
        for (int i = 0; i < segments.Count; i++)
        {
            Segment s = segments[i];
            double length = s.To - s.From;
            SortedSet<double> places = [0, length / 2, .. s.Peaks()];
            if (i + 1 < segments.Count ? segments[i + 1].Jumps : last)
            {
                places.Add(length);
            }
            double previous = double.NegativeInfinity;
            foreach (double t in places)
            {
                if (t - previous > 1e-9 * length)
                {
                    yield return (s.From + t, s.At(t));
                    previous = t;
                }
            }
        }
    }

    private sealed class Segment
    {
        private readonly double[] n;
        private readonly double[] vy;
        private readonly double[] vz;
        private readonly double torque;
        private double[] my;
        private double[] mz;
        private double[] ry;
        private double[] rz;
        private double[] uy;
        private double[] uz;
        private readonly double[] ux;
        private readonly double[] rx;

        public Segment(
            Element e, IReadOnlyList<(double Factor, ElementLoad Load)> loads, double from, double to, Cut start, double tension, bool jumps)
        {
            From = from;
            To = to;
            Jumps = jumps;
            Vec3 q0 = default;
            Vec3 slope = default;
            foreach ((double factor, ElementLoad load) in loads)
            {
                foreach ((double a, double b, Vec3 atA, Vec3 atB) in load.Lines)
                {
                    if (a <= from && to <= b && a < b)
                    {
                        Vec3 rate = factor / (b - a) * (atB - atA);
                        slope += rate;
                        q0 += factor * atA + (from - a) * rate;
                    }
                }
            }
            InnerForces f = start.Forces;
            n = Integral([-q0.X, -slope.X], f.N);
            vy = Integral([-q0.Y, -slope.Y], f.Vy);
            vz = Integral([-q0.Z, -slope.Z], f.Vz);
            torque = f.T;
            double e1 = e.Material.E;
            ux = Integral(Times(n, 1 / (e1 * e.Section.Area)), start.Move.X);
            rx = [start.Turn.X, torque / (e.Material.G * e.Section.J)];

            double[] linearMy = Integral(vz, f.My);
            double[] linearMz = Integral(Times(vy, -1), f.Mz);
            my = linearMy;
            mz = linearMz;
            // In a second-order analysis the moment depends on the deflection it causes. Repeating the integration sums the
            // power series of the exact solution, which converges very fast for a piece of a member.
            for (int round = 0; ; round++)
            {
                ry = Integral(Times(my, 1 / (e1 * e.Section.Iy)), start.Turn.Y);
                rz = Integral(Times(mz, 1 / (e1 * e.Section.Iz)), start.Turn.Z);
                uy = Add(Integral(rz, start.Move.Y + e.ShearY * f.Mz), Times(mz, -e.ShearY));
                uz = Add(Integral(Times(ry, -1), start.Move.Z - e.ShearZ * f.My), Times(my, e.ShearZ));
                if (tension == 0 || round == 6)
                {
                    break;
                }
                my = Add(linearMy, Times(uz, -tension));
                my[0] = f.My;
                mz = Add(linearMz, Times(uy, tension));
                mz[0] = f.Mz;
            }
        }

        public double From { get; }

        public double To { get; }

        /// <summary>Whether a point load acts at the start.</summary>
        public bool Jumps { get; }

        public Cut At(double t) => new(
            new InnerForces(Value(n, t), Value(vy, t), Value(vz, t), torque, Value(my, t), Value(mz, t)),
            new Vec3(Value(ux, t), Value(uy, t), Value(uz, t)), new Vec3(Value(rx, t), Value(ry, t), Value(rz, t)));

        /// <summary>Where a force or bending moment has a maximum or minimum, looked for between eighths of the segment.</summary>
        public IEnumerable<double> Peaks()
        {
            foreach (double[] force in new[] { my, mz, vy, vz, n })
            {
                double[] rate = Derivative(force);
                double low = 0;
                for (int i = 1; i <= 8; i++)
                {
                    double high = (To - From) * i / 8;
                    if (Value(rate, low) * Value(rate, high) < 0)
                    {
                        double a = low;
                        double b = high;
                        for (int k = 0; k < 50; k++)
                        {
                            double middle = (a + b) / 2;
                            (a, b) = Value(rate, a) * Value(rate, middle) <= 0 ? (a, middle) : (middle, b);
                        }
                        yield return a;
                    }
                    low = high;
                }
            }
        }

        // Polynomials, as coefficients of rising powers.

        private static double Value(double[] p, double t)
        {
            double sum = 0;
            for (int i = p.Length - 1; i >= 0; i--)
            {
                sum = sum * t + p[i];
            }
            return sum;
        }

        private static double[] Integral(double[] p, double constant)
        {
            double[] result = new double[p.Length + 1];
            result[0] = constant;
            for (int i = 0; i < p.Length; i++)
            {
                result[i + 1] = p[i] / (i + 1);
            }
            return result;
        }

        private static double[] Derivative(double[] p)
        {
            double[] result = new double[p.Length - 1];
            for (int i = 1; i < p.Length; i++)
            {
                result[i - 1] = i * p[i];
            }
            return result;
        }

        private static double[] Times(double[] p, double factor)
        {
            double[] result = new double[p.Length];
            for (int i = 0; i < p.Length; i++)
            {
                result[i] = factor * p[i];
            }
            return result;
        }

        private static double[] Add(double[] a, double[] b)
        {
            double[] result = new double[Math.Max(a.Length, b.Length)];
            a.CopyTo(result, 0);
            for (int i = 0; i < b.Length; i++)
            {
                result[i] += b[i];
            }
            return result;
        }
    }
}
