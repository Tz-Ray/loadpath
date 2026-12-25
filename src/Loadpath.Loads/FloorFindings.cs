using Loadpath.Model;

namespace Loadpath.Loads;

/// <summary>Tells the reader where floor loads act, and above all where they may be missing.</summary>
internal sealed class FloorFindings(AnalysisModel frame, IReadOnlyList<Level> levels, LoadingOptions options, Func<Member, string> name)
{
    /// <summary>Beams around less than this, in square metres, are not taken for a floor of which something is missing.</summary>
    private const double Floorlike = 1;

    /// <summary>So many names or levels are spelled out in one message.</summary>
    private const int Most = 3;

    private const string HowToLeaveEmpty = "Where there is none, name a point there under openings in the project file.";

    private readonly Dictionary<string, Member> members = frame.Members.ToDictionary(m => m.Id);

    private readonly HashSet<string> held = [.. frame.Nodes.Where(n => n.Fixed != Freedoms.None).Select(n => n.Id)];

    public IEnumerable<Finding> Of(Func<Member, bool> isBeam)
    {
        if (options is { FloorDead: 0, FloorLive: 0, RoofDead: 0, RoofLive: 0 })
        {
            return [];
        }
        List<Finding> findings = [];
        if (levels.All(l => l.Bays.Count == 0))
        {
            findings.Add(new(Severity.Error, "no-bays", "", "No beams enclose an area, so no floor or roof load could be placed. The frame carries only its own weight."));
        }
        HashSet<Idle> told = [];
        findings.AddRange(Bare(told));
        findings.AddRange(Gaps(told));
        findings.AddRange(Alone(told));
        findings.AddRange(OpenBays());
        findings.AddRange(Sloping(isBeam));
        findings.AddRange(Loaded());
        findings.AddRange(NoPlates());
        return findings;
    }

    /// <summary>Levels on which nothing acts, although their beams lie around an area.</summary>
    private IEnumerable<Finding> Bare(HashSet<Idle> told)
    {
        (string Name, Idle[] Idle)[] bare = [.. levels.Where(l => l.Bays.Count == 0).Select(l => (l.Name, AboveGround(l)))];
        HashSet<string> carrying = [.. levels.SelectMany(l => l.Nodes)];
        List<Place> places = Place.Of([.. bare.SelectMany(l => l.Idle)], Floors.Heads(frame, carrying, Floors.Structures(frame)));
        foreach (Place place in places.OrderByDescending(p => Hull.Area(p.Outline)))
        {
            double loaded = levels.SelectMany(l => l.Bays).Where(b => Math.Abs(b.Heights.Average() - place.Height) < Place.SameLevel && Hull.Contains(place.Outline, Middle(b.Corners))).Sum(b => b.Area);
            double area = Hull.Area(place.Outline) - loaded;
            if (area < Floorlike)
            {
                continue;
            }
            told.UnionWith(place.Beams);
            bool roof = !levels.SelectMany(l => l.Bays).Any(b => b.Heights.Max() > place.Height + Place.SameLevel && Hull.Contains(Hull.Around(b.Corners), Middle(place.Outline)));
            double pressure = roof ? options.RoofDead + options.RoofLive : options.FloorDead + options.FloorLive;
            yield return new(Severity.Error, "level-without-floor", Source(place.Beams[0].Member), FormattableString.Invariant(
                $"No {(roof ? "roof" : "floor")} load acts on {Where(bare.First(l => l.Idle.Contains(place.Beams[0])).Name, place.Height)}, because its {Beams(place.Beams)} enclose no bay. They lie around {area:0.#} m², on which dead and live load would be {area * pressure / 1000:0} kN. Beams are missing there or are not joined. {HowToLeaveEmpty}"));
        }
    }

    /// <summary>Beams without a floor on levels that have some, such as single cantilevers.</summary>
    private IEnumerable<Finding> Alone(HashSet<Idle> told)
    {
        (Level Level, Idle[] Idle)[] alone = [.. levels.Select(l => (l, AboveGround(l).Where(i => !told.Contains(i)).ToArray()))
            .Where(l => l.Item2.Length > 0).OrderByDescending(l => l.Item2.Sum(i => i.Length))];
        if (alone.Length > 0)
        {
            Idle[] all = [.. alone.SelectMany(l => l.Idle)];
            yield return new(Severity.Warning, "beams-without-floor", Source(all[0].Member),
                $"{Capital(Beams(all, false))} {(all.DistinctBy(i => Source(i.Member)).Count() == 1 ? "carries only its" : "carry only their")} own weight, because no other beams close a bay there: {List(alone.Select(l => $"{Where(l.Level.Name, l.Idle.Average(i => i.Height))} {Beams(l.Idle)}"), "; ")}. If a floor rests there, its load is missing. {HowToLeaveEmpty}");
        }
    }

    private IEnumerable<Finding> OpenBays()
    {
        (Level Level, Bay Bay)[] open = [.. levels.SelectMany(l => l.Bays.Where(b => b.IsOpen && !b.IsOpening).Select(b => (l, b))).OrderByDescending(b => b.b.Area)];
        if (open.Length > 0)
        {
            yield return new(Severity.Warning, "open-bay", Source(open[0].Bay.Shares[0].Member), FormattableString.Invariant(
                $"{open.Length} {(open.Length == 1 ? "bay" : "bays")} of {open.Sum(b => b.Bay.Area):0.#} m² in all {(open.Length == 1 ? "lacks" : "lack")} a beam on one side. The load is taken to span between the beams beside the gap: {List(open.Select(Describe), "; ")}. {HowToLeaveEmpty}"));
        }

        string Describe((Level Level, Bay Bay) o) => FormattableString.Invariant(
            $"{Where(o.Level.Name, o.Bay.Heights.Average())} {o.Bay.Area:0.#} m² as {(o.Bay.IsRoof ? "roof" : "floor")} on {Names(o.Bay.Shares.Select(s => s.Member))}");
    }

    private IEnumerable<Finding> Gaps(HashSet<Idle> told)
    {
        Level[] with = [.. levels.Where(l => l.Gaps.Count > 0).OrderByDescending(l => l.Gaps.Sum(g => g.Area))];
        if (with.Length > 0)
        {
            told.UnionWith(with.SelectMany(l => l.Idle.Where(i => l.Gaps.Any(g => g.Beams.Contains(i.Member)))));
            int count = with.Sum(l => l.Gaps.Count);
            yield return new(Severity.Warning, "floor-gap", Source(with[0].Gaps[0].Beams[0]), FormattableString.Invariant(
                $"{count} {(count == 1 ? "place" : "places")} of {with.Sum(l => l.Gaps.Sum(g => g.Area)):0.#} m² in all {(count == 1 ? "has" : "have")} beams on every side but one and got no load, for it may be a recess in the outline: {List(with.Select(Describe), "; ")}. If there is a floor, the beam that closes it is missing. {HowToLeaveEmpty}"));
        }

        string Describe(Level l) => FormattableString.Invariant($"{Where(l.Name, l.Elevation)} {l.Gaps.Sum(g => g.Area):0.#} m² between {Names(l.Gaps.SelectMany(g => g.Beams))}");
    }

    private IEnumerable<Finding> Sloping(Func<Member, bool> isBeam)
    {
        HashSet<string> onLevels = [.. levels.SelectMany(l => l.Beams)];
        Member[] sloping = [.. frame.Members.Where(m => isBeam(m) && !onLevels.Contains(m.Id))];
        if (sloping.Length > 0)
        {
            int count = sloping.DistinctBy(m => Source(m.Id)).Count();
            yield return new(Severity.Warning, "sloping-beams", Source(sloping[0].Id),
                $"{count} {(count == 1 ? "beam leads" : "beams lead")} from one level to another, as stairs, ramps and braces do, and {(count == 1 ? "carries" : "carry")} only {(count == 1 ? "its" : "their")} own weight: {Names(sloping.Select(m => m.Id))}. The load of a stair is missing.");
        }
    }

    /// <summary>Always given, for nobody else knows how large the floors should be.</summary>
    private IEnumerable<Finding> Loaded()
    {
        (Level Level, double Floor, double Roof)[] loaded = [.. levels
            .Select(l => (l, l.Bays.Where(b => !b.IsRoof && !b.IsOpening).Sum(b => b.Area), l.Bays.Where(b => b.IsRoof && !b.IsOpening).Sum(b => b.Area)))
            .Where(l => l.Item2 + l.Item3 > 0)];
        double empty = levels.SelectMany(l => l.Bays).Where(b => b.IsOpening).Sum(b => b.Area);
        if (loaded.Length > 0 || empty > 0)
        {
            string where = loaded.Length > 0 ? $": {List(loaded.OrderByDescending(l => l.Floor + l.Roof).Select(Describe), "; ")}" : "";
            yield return new(Severity.Note, "floors", "", FormattableString.Invariant(
                $"Loads act on {loaded.Sum(l => l.Floor):0.#} m² of floor and {loaded.Sum(l => l.Roof):0.#} m² of roof{where}.{(empty > 0 ? FormattableString.Invariant($" {empty:0.#} m² are left empty as openings.") : "")} Compare that with the drawings."));
        }

        string Describe((Level Level, double Floor, double Roof) l) =>
            $"{Where(l.Level.Name, l.Level.Elevation)} {string.Join(" and ", new[] { (l.Floor, "floor"), (l.Roof, "roof") }.Where(p => p.Item1 > 0).Select(p => FormattableString.Invariant($"{p.Item1:0.#} m² of {p.Item2}")))}";
    }

    /// <summary>
    /// Floors that move with the frame instead of as one. Beams that slope would wedge between points that cannot move apart, and carry
    /// like arches, so such a floor is not made rigid. If walls are to hold the floors, they do not hold this one.
    /// </summary>
    private IEnumerable<Finding> NoPlates()
    {
        foreach (Level level in options.RigidFloors ? levels.Where(l => !l.IsFlat && l.Bays.Count > 0) : [])
        {
            string why = level.Steep.Count > 0
                ? $"{level.Steep.Count} pieces of beams in it slope by more than 2 %, such as at {Names(level.Steep)}"
                : "its beams differ in height by a metre or more";
            yield return options.FloorsHeld
                ? new(Severity.Warning, "floor-not-held", "", $"{Where(level.Name, level.Elevation)} is not held by walls although floorsHeld is set, because it is not a rigid plate: {why}. The frame has to hold it alone.")
                : new(Severity.Note, "floor-not-rigid", "", $"{Where(level.Name, level.Elevation)} does not move as a rigid plate: {why}.");
        }
    }

    /// <summary>Without beams that lie on the ground from end to end.</summary>
    private Idle[] AboveGround(Level level) => [.. level.Idle.Where(i => !held.Contains(members[i.Member].Start) || !held.Contains(members[i.Member].End))];

    private string Source(string member) => members[member].Source ?? member;

    /// <summary>"3 beams of 12.5 m in all (A, B, C)".</summary>
    private string Beams(IReadOnlyList<Idle> idle, bool named = true)
    {
        int count = idle.DistinctBy(i => Source(i.Member)).Count();
        return FormattableString.Invariant($"{count} {(count == 1 ? "beam" : "beams")} of {idle.Sum(i => i.Length):0.0} m{(count == 1 ? "" : " in all")}{(named ? $" ({Names(idle.Select(i => i.Member))})" : "")}");
    }

    private string Names(IEnumerable<string> ids) => List(ids.DistinctBy(Source).Select(i => name(members[i])).Distinct(), ", ");

    private static string List(IEnumerable<string> parts, string separator)
    {
        string[] all = [.. parts];
        return string.Join(separator, all.Take(Most)) + (all.Length > Most ? $"{separator}and {all.Length - Most} more" : "");
    }

    private static string Where(string level, double height)
    {
        string at = FormattableString.Invariant($"{height:+0.00;-0.00}");
        return level.EndsWith(at, StringComparison.Ordinal) ? level : $"{level} at {at}";
    }

    private static string Capital(string text) => char.ToUpperInvariant(text[0]) + text[1..];

    private static Point Middle(IReadOnlyList<Point> corners) => 1.0 / corners.Count * corners.Aggregate((a, b) => a + b);
}
