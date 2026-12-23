using Loadpath.Model;

namespace Loadpath.Cli;

/// <summary>
/// Leaves out stations a picture does not need: those that lie on a straight line between others, nearly. The ends stay, and so do
/// the stations with the largest moments and the largest sag, so that the numbers people read off are the real ones.
/// </summary>
internal sealed class Thinning
{
    /// <summary>How far a curve may be off, as a share of the largest value in the member and in the whole building.</summary>
    private const double OfMember = 0.015, OfBuilding = 0.002;

    private readonly double force, moment, move;

    public Thinning(AnalysisResult result)
    {
        foreach (Station s in result.Members.Values.SelectMany(m => m.Stations))
        {
            force = Math.Max(force, Force(s));
            moment = Math.Max(moment, Moment(s));
            move = Math.Max(move, s.Displacement.Length);
        }
    }

    public IReadOnlyList<Station> Of(IReadOnlyList<Station> all)
    {
        int last = all.Count - 1;
        if (last < 2)
        {
            return all;
        }
        double[] sag = [.. all.Select(s => (s.Displacement - Between(all[0], all[last], s.At).Displacement).Length)];
        double f = Math.Max(OfMember * all.Max(Force), OfBuilding * force), m = Math.Max(OfMember * all.Max(Moment), OfBuilding * moment);
        double v = Math.Max(OfMember * sag.Max(), OfBuilding * move);
        int[] keep = [0, last, Largest(i => Math.Abs(all[i].Forces.My)), Largest(i => Math.Abs(all[i].Forces.Mz)), Largest(i => sag[i])];
        SortedSet<int> kept = [.. keep];
        foreach ((int a, int b) in kept.Zip(kept.Skip(1)).ToArray())
        {
            Split(a, b);
        }
        return kept.Count == all.Count ? all : [.. kept.Select(i => all[i])];

        int Largest(Func<int, double> of) => Enumerable.Range(0, all.Count).MaxBy(of);

        void Split(int a, int b)
        {
            (int worst, double by) = (0, 1);
            for (int i = a + 1; i < b; i++)
            {
                Station s = all[i], line = Between(all[a], all[b], s.At);
                InnerForces p = s.Forces, q = line.Forces;
                double off = Math.Max(
                    Math.Max(Off(f, p.N - q.N, p.Vy - q.Vy, p.Vz - q.Vz), Off(m, p.T - q.T, p.My - q.My, p.Mz - q.Mz)),
                    Off(v, (s.Displacement - line.Displacement).Length));
                if (off > by)
                {
                    (worst, by) = (i, off);
                }
            }
            if (worst > 0)
            {
                kept.Add(worst);
                Split(a, worst);
                Split(worst, b);
            }
        }
    }

    private static double Off(double allowed, params ReadOnlySpan<double> differences)
    {
        double most = 0;
        foreach (double d in differences)
        {
            most = Math.Max(most, Math.Abs(d));
        }
        return most == 0 ? 0 : most / allowed;
    }

    private static Station Between(Station a, Station b, double at)
    {
        double t = b.At > a.At ? (at - a.At) / (b.At - a.At) : 0;
        InnerForces p = a.Forces, q = b.Forces;
        return new(at, new(Mix(p.N, q.N), Mix(p.Vy, q.Vy), Mix(p.Vz, q.Vz), Mix(p.T, q.T), Mix(p.My, q.My), Mix(p.Mz, q.Mz)), a.Displacement + t * (b.Displacement - a.Displacement));

        double Mix(double x, double y) => x + t * (y - x);
    }

    private static double Force(Station s) => Math.Max(Math.Abs(s.Forces.N), Math.Max(Math.Abs(s.Forces.Vy), Math.Abs(s.Forces.Vz)));

    private static double Moment(Station s) => Math.Max(Math.Abs(s.Forces.T), Math.Max(Math.Abs(s.Forces.My), Math.Abs(s.Forces.Mz)));
}
