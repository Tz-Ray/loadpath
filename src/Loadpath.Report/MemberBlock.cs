using Loadpath.Steel;

namespace Loadpath.Report;

/// <summary>One line of a calculation on the sheet.</summary>
/// <param name="From">The line above that this one repeats, or null if the step is worked out here.</param>
internal sealed record CalculationLine(int Row, Step Step, CalculationLine? From);

/// <summary>The lines of one check, or the given numbers that several checks use.</summary>
/// <param name="Rows">For every step that the formulas of this section use, the row that holds it.</param>
/// <param name="Deciding">
/// Steps that no formula uses, but by which the program chose the formulas: whether a flange is compact, for example. The
/// calculation holds only as long as they keep their values.
/// </param>
internal sealed record CalculationSection(
    Check? Check, int HeadingRow, IReadOnlyList<CalculationLine> Lines, IReadOnlyDictionary<Step, int> Rows, IReadOnlyList<Step> Deciding);

/// <summary>
/// Decides which row of the sheet holds which step of a member's calculation. Formulas refer to rows further down and other
/// sheets to rows in here, so all this has to be known before the first cell is written.
/// </summary>
/// <remarks>
/// Every step is worked out once, in the first check that needs it. A later check repeats the result in a line of its own, so
/// that each check can be read from top to bottom without searching for its numbers.
/// </remarks>
internal sealed class MemberBlock
{
    /// <summary>Title, description, an empty row, headings.</summary>
    private const int RowsBeforeChecks = 4;

    private readonly StepMerger _merger = new();

    public MemberBlock(MemberCheck check, MemberLabel label, IReadOnlyList<string> notes, string sheet, int firstRow)
    {
        (Member, Label, Notes, Sheet, FirstRow) = (check, label, notes, sheet, firstRow);
        ChecksFrom = firstRow + RowsBeforeChecks;
        ChecksTo = ChecksFrom + check.Checks.Count - 1;

        Check[] calculated = [.. check.Checks.Where(c => c.Steps.Count > 0)];
        Step[][] traces = [.. calculated.Select(c => c.Steps.Select(_merger.Of).Distinct(ReferenceEqualityComparer.Instance).Cast<Step>().ToArray())];
        int row = ChecksTo + 2;
        var sections = new List<CalculationSection>();
        var home = new Dictionary<Step, CalculationLine>(ReferenceEqualityComparer.Instance);
        var common = new Dictionary<Step, int>(ReferenceEqualityComparer.Instance);

        Step[] given = CommonInputs(traces);
        if (given.Length > 0)
        {
            int heading = row++;
            foreach (Step step in given)
            {
                home.Add(step, new CalculationLine(row, step, null));
                common.Add(step, row++);
            }

            sections.Add(new(null, heading, [.. given.Select(step => home[step])], common, []));
            row++;
        }

        for (int i = 0; i < calculated.Length; i++)
        {
            int heading = row++;
            Step[] own = [.. traces[i].Where(step => !home.ContainsKey(step))];
            var used = own.SelectMany(step => _merger.Terms(step.Formula)).Append(traces[i][^1]).ToHashSet<Step>(ReferenceEqualityComparer.Instance);
            var lines = new List<CalculationLine>();
            foreach (Step step in traces[i].Where(step => used.Contains(step) && home.ContainsKey(step) && !common.ContainsKey(step)))
            {
                lines.Add(new CalculationLine(row++, step, home[step]));
            }

            foreach (Step step in own)
            {
                var line = new CalculationLine(row++, step, null);
                lines.Add(line);
                home.Add(step, line);
            }

            var rows = new Dictionary<Step, int>(common, ReferenceEqualityComparer.Instance);
            lines.ForEach(line => rows.Add(line.Step, line.Row));
            sections.Add(new(calculated[i], heading, lines, rows, Deciding(traces[i])));
            row++;
        }

        Sections = sections;
        Homes = home;
        NotesFrom = row;
        LastRow = notes.Count > 0 ? row + notes.Count : row - 2;
    }

    public MemberCheck Member { get; }

    public MemberLabel Label { get; }

    /// <summary>What applies to this member and not to all of them.</summary>
    public IReadOnlyList<string> Notes { get; }

    public string Sheet { get; }

    /// <summary>Holds the name of the member, its highest ratio and its result.</summary>
    public int FirstRow { get; }

    public int LastRow { get; }

    /// <summary>First row of the list of checks.</summary>
    public int ChecksFrom { get; }

    public int ChecksTo { get; }

    /// <summary>Row of the heading above the notes, if there are any.</summary>
    public int NotesFrom { get; }

    public IReadOnlyList<CalculationSection> Sections { get; }

    /// <summary>Where each step is worked out.</summary>
    public IReadOnlyDictionary<Step, CalculationLine> Homes { get; }

    /// <summary>The section with the calculation of a check, or null if nothing was calculated.</summary>
    public CalculationSection? SectionOf(Check check) => Sections.FirstOrDefault(s => ReferenceEquals(s.Check, check));

    /// <summary>The step as it is known in <see cref="CalculationSection.Rows"/> and <see cref="Homes"/>.</summary>
    public Step Merged(Step step) => _merger.Of(step);

    private Step[] Deciding(Step[] trace)
    {
        var used = trace.SelectMany(step => _merger.Terms(step.Formula)).ToHashSet<Step>(ReferenceEqualityComparer.Instance);
        return [.. trace[..^1].Where(step => !used.Contains(step) && double.IsInteger(step.Value))];
    }

    /// <summary>
    /// Given numbers that more than one check uses. If a symbol stands for different things in different checks, it is left
    /// where it is used. Like stands with like: materials, lengths, properties of the section, factors, forces.
    /// </summary>
    private static Step[] CommonInputs(Step[][] traces)
    {
        var uses = new Dictionary<Step, int>(ReferenceEqualityComparer.Instance);
        var inOrder = new List<Step>();
        foreach (Step step in traces.SelectMany(trace => trace))
        {
            if (uses.TryAdd(step, 0))
            {
                inOrder.Add(step);
            }

            uses[step]++;
        }

        ILookup<string, Step> symbols = inOrder.ToLookup(step => step.Symbol);
        return
        [
            .. inOrder.Where(step => step.IsGiven && uses[step] > 1 && symbols[step.Symbol].Count() == 1)
                .OrderBy(step => step.Unit switch
                {
                    Unit.Pascal => -1,
                    Unit.None => (int)Unit.Newton - 0.5,
                    _ => (double)step.Unit,
                }),
        ];
    }
}
