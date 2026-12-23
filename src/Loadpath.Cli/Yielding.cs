using Loadpath.Frames;
using Loadpath.Model;

namespace Loadpath.Cli;

/// <summary>
/// The second-order analysis of C2.3(b) of AISC 360-16. A member that carries more than half of what its cross-section can has begun to
/// yield, helped by the stresses left in it from rolling, and bends more easily: its bending stiffness is multiplied by tau_b.
/// </summary>
internal static class Yielding
{
    /// <summary>
    /// Share of the strength beyond which tau_b falls no further. It would reach 0 at 1, and nothing could be calculated. A member that
    /// close to its limit fails its check in any case.
    /// </summary>
    private const double Most = 0.96;

    /// <summary>Smaller changes of tau_b are not followed up.</summary>
    private const double Settled = 0.01;

    private const int MostRounds = 12;

    /// <summary>Forces depend on the stiffness and the stiffness on the forces, so this goes round until neither changes.</summary>
    /// <param name="analysis">Of <paramref name="model"/>.</param>
    /// <param name="model">With 0.8 of the elastic stiffness already.</param>
    /// <param name="combination">With loads at the level of strength, which for ASD means 1.6 times the given ones.</param>
    /// <param name="strength">Pns of the members this applies to, by the names they have in the model.</param>
    /// <param name="reduced">tau_b of the members where it is below 1.</param>
    /// <exception cref="FrameException">The structure buckles.</exception>
    public static AnalysisResult SecondOrder(
        FrameAnalysis analysis, AnalysisModel model, Combination combination, IReadOnlyDictionary<string, double> strength,
        out IReadOnlyDictionary<string, double> reduced)
    {
        Dictionary<string, double> tau = [];
        reduced = tau;
        for (int round = 1; ; round++)
        {
            AnalysisResult result = analysis.SecondOrder(combination);
            bool settled = true;
            foreach ((string member, double most) in strength)
            {
                double share = -result.Members[member].Stations.Min(s => s.Forces.N) / most;
                if (share <= 0.5)
                {
                    continue;
                }
                double now = Factor(share), before = tau.GetValueOrDefault(member, 1);
                // It is only ever lowered, or two members could pass their load to and fro for ever.
                if (now < before)
                {
                    settled &= before - now <= Settled;
                    tau[member] = now;
                }
            }
            if (settled)
            {
                return result;
            }
            if (round == MostRounds)
            {
                throw new FrameException(FrameProblem.NotConverged, "members that begin to yield keep passing their load to others");
            }
            analysis = new FrameAnalysis(model with
            {
                Members = [.. model.Members.Select(m => tau.TryGetValue(m.Id, out double t) ? m with { Section = m.Section with { Iy = t * m.Section.Iy, Iz = t * m.Section.Iz } } : m)],
                Combinations = [],
            });
        }
    }

    /// <summary>tau_b by equations C2-2a and C2-2b.</summary>
    private static double Factor(double share)
    {
        double r = Math.Min(share, Most);
        return r <= 0.5 ? 1 : 4 * r * (1 - r);
    }
}
